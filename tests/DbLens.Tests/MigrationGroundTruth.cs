using System.Text.RegularExpressions;
using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Migration;
using DbLens.Core.Models;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace DbLens.Tests;

/// <summary>One operation of a script, with the text to run to measure it.</summary>
internal sealed record GroundTruthUnit(MigrationStatement Statement, string Sql, string? Label = null, string? SmallSql = null);

/// <summary>What an engine did when the statement ran: the table lock it took and whether it touched every row.</summary>
/// <param name="Rewrite">Null when the measurement is not stable, with the reason in <paramref name="Evidence"/>.</param>
internal sealed record Observed(string LockMode, bool BlocksWrites, bool BlocksReads, bool? Rewrite, string Evidence);

/// <summary>
/// What the engines do with a migration statement, measured and not read from their documentation: the lock mode
/// each takes on the tables, and whether it rewrites or touches every row. A test only: dblens never runs a script.
///
/// Every statement runs inside a transaction that is rolled back, and then for real, so the next one finds the
/// tables as the script leaves them. PostgreSQL: the lock modes are read from <c>pg_locks</c>, and a rewrite is a
/// table whose <c>relfilenode</c> changed. SQL Server: the lock modes come from <c>sys.dm_tran_locks</c>, and
/// writes proportional to the data (a rewrite, an index build) are the transaction log growing with the rows,
/// measured on two sizes of the same tables, twice on each after a warm-up run. A read-only scan (a constraint's
/// validation, the check of a NOT NULL) logs nothing and is not seen. A measurement that is not stable is excluded
/// with its reason, and its tolerance is not widened.
/// </summary>
internal static partial class MigrationGroundTruth
{
    public const double Stability = 0.15;

    /// <summary>Statements cut from a script, each with the text up to its end (SQL Server) or its own text (PostgreSQL).</summary>
    public static IReadOnlyList<GroundTruthUnit> Units(string script, IReadOnlyList<MigrationStatement> statements, DatabaseDialect dialect)
    {
        List<GroundTruthUnit> units = [];
        var cursor = 0;

        foreach (var statement in statements)
        {
            var at = script.IndexOf(statement.RawSql, cursor, StringComparison.Ordinal);
            if (at < 0) throw new InvalidOperationException($"The script does not hold its statement as classified: {statement.RawSql}");

            var end = at + statement.RawSql.Length;
            // SQL Server's EF script reads a default constraint's name into a variable before it drops it: the unit is the whole batch.
            units.Add(new(statement, dialect == DatabaseDialect.SqlServer ? TransactionControl().Replace(script[cursor..end], "") : statement.RawSql));
            cursor = end;
        }

        return units;
    }

    [GeneratedRegex(@"^\s*(?:BEGIN\s+TRANSACTION|COMMIT)\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex TransactionControl();

    // ── PostgreSQL ────────────────────────────────────────────────────────────

    private static readonly string[] PostgresModes =
        ["AccessShareLock", "RowShareLock", "RowExclusiveLock", "ShareUpdateExclusiveLock", "ShareLock", "ShareRowExclusiveLock", "ExclusiveLock", "AccessExclusiveLock"];

    // What cannot run inside a transaction block, and so is not measured.
    private static readonly Regex PostgresOutsideTransaction = new(@"\bCONCURRENTLY\b|^\s*(?:VACUUM|CREATE\s+DATABASE|DROP\s+DATABASE)\b", RegexOptions.IgnoreCase);

    public static async Task<IReadOnlyList<Observed>> PostgresAsync(string connectionString, IReadOnlyList<GroundTruthUnit> units, Func<int, GroundTruthUnit, Task> beforeEach)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        List<Observed> observed = [];

        foreach (var (unit, at) in units.Select((u, i) => (u, i)))
        {
            await beforeEach(at, unit);

            if (unit.SmallSql is not null)
            {
                observed.Add(await PostgresWalAsync(conn, unit));
                await Run(conn, null, unit.Sql);
                continue;
            }

            if (PostgresOutsideTransaction.IsMatch(unit.Sql))
            {
                observed.Add(new("-", false, false, null, "cannot run inside a transaction block"));
                await Run(conn, null, unit.Sql);
                continue;
            }

            await using (var tx = await conn.BeginTransactionAsync())
            {
                var before = await Filenodes(conn, tx);
                await Run(conn, tx, unit.Sql);
                var locks = await PostgresLocks(conn, tx);
                var after = await Filenodes(conn, tx);
                await tx.RollbackAsync();

                var rewritten = after.Where(a => before.TryGetValue(a.Key, out var old) && old != a.Value).Select(a => a.Key).ToList();
                var strongest = locks.Select(l => Array.IndexOf(PostgresModes, l.Mode)).DefaultIfEmpty(-1).Max();
                var mode = strongest < 0 ? "none" : PostgresModes[strongest];
                observed.Add(new(mode, strongest >= Array.IndexOf(PostgresModes, "ShareLock"), mode == "AccessExclusiveLock", rewritten.Count > 0,
                    rewritten.Count > 0 ? "relfilenode changed" : "relfilenode unchanged"));
            }

            await Run(conn, null, unit.Sql);
        }

        return observed;
    }

    // A statement that changes rows writes to the file of the table in place: what grows with the rows it touches is the WAL, measured
    // on the same statement run on a table ten times smaller (warm-up first: the first change of a page after a checkpoint writes the page whole).
    private static async Task<Observed> PostgresWalAsync(NpgsqlConnection conn, GroundTruthUnit unit)
    {
        await Wal(conn, unit.SmallSql!);
        await Wal(conn, unit.Sql);

        // The insert position is the whole server's: whatever else writes meanwhile (the other tests) adds to the count and never
        // takes from it, so the two lowest of five runs are the ones to compare.
        var mode = "none";
        async Task<(long, long)> TwoLowest(string sql)
        {
            var bytes = new List<long>();
            for (var i = 0; i < 5; i++)
            {
                var (m, b) = await Wal(conn, sql);
                mode = m;
                bytes.Add(b);
            }

            bytes.Sort();
            return (bytes[0], bytes[1]);
        }

        var (small1, small2) = await TwoLowest(unit.SmallSql!);
        var (large1, large2) = await TwoLowest(unit.Sql);

        var (rewrite, evidence) = Verdict(small1, small2, large1, large2, DataChangeCases.SmallRows, DataChangeCases.LargeRows);
        return new(mode, false, false, rewrite, evidence.Replace("log", "WAL"));
    }

    private static async Task<(string Mode, long Bytes)> Wal(NpgsqlConnection conn, string sql)
    {
        await using var tx = await conn.BeginTransactionAsync();
        string start;
        await using (var lsn = new NpgsqlCommand("SELECT pg_current_wal_insert_lsn()::text", conn, tx))
            start = (string)(await lsn.ExecuteScalarAsync())!;

        await Run(conn, tx, sql);

        var locks = await PostgresLocks(conn, tx);
        await using var diff = new NpgsqlCommand("SELECT pg_wal_lsn_diff(pg_current_wal_insert_lsn(), @start::pg_lsn)::bigint", conn, tx);
        diff.Parameters.AddWithValue("start", start);
        var bytes = Convert.ToInt64(await diff.ExecuteScalarAsync());
        await tx.RollbackAsync();

        var strongest = locks.Select(l => Array.IndexOf(PostgresModes, l.Mode)).DefaultIfEmpty(-1).Max();
        return (strongest < 0 ? "none" : PostgresModes[strongest], bytes);
    }

    private static async Task<Dictionary<long, long>> Filenodes(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT c.oid::bigint, pg_relation_filenode(c.oid)::bigint FROM pg_class c WHERE c.relnamespace = 'shop'::regnamespace AND c.relkind IN ('r', 'p')", conn, tx);
        await using var reader = await cmd.ExecuteReaderAsync();
        Dictionary<long, long> nodes = [];
        while (await reader.ReadAsync()) nodes[reader.GetInt64(0)] = reader.IsDBNull(1) ? 0 : reader.GetInt64(1);
        return nodes;
    }

    private static async Task<List<(string Table, string Mode)>> PostgresLocks(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT c.relname, l.mode FROM pg_locks l JOIN pg_class c ON c.oid = l.relation " +
            "WHERE l.pid = pg_backend_pid() AND l.locktype = 'relation' AND l.granted AND c.relkind IN ('r', 'p') AND c.relnamespace = 'shop'::regnamespace", conn, tx);
        await using var reader = await cmd.ExecuteReaderAsync();
        List<(string, string)> locks = [];
        while (await reader.ReadAsync()) locks.Add((reader.GetString(0), reader.GetString(1)));
        return locks;
    }

    private static async Task Run(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx) { CommandTimeout = 120 };
        await cmd.ExecuteNonQueryAsync();
    }

    // ── SQL Server ────────────────────────────────────────────────────────────

    private static readonly string[] SqlServerWriteBlockers = ["Sch-M", "S", "X", "SIX", "U"];

    public static async Task<IReadOnlyList<Observed>> SqlServerAsync(
        string smallConnection, string largeConnection, IReadOnlyList<GroundTruthUnit> units, long smallRows, long largeRows, Func<int, GroundTruthUnit, Task> beforeEach)
    {
        await using var small = new SqlConnection(smallConnection);
        await using var large = new SqlConnection(largeConnection);
        await small.OpenAsync();
        await large.OpenAsync();
        List<Observed> observed = [];

        foreach (var (unit, at) in units.Select((u, i) => (u, i)))
        {
            await beforeEach(at, unit);
            // The first run of a statement on tables nobody has touched yet logs differently from the ones after it (page allocation): it is not counted.
            await Measure(small, unit.Sql);
            await Measure(large, unit.Sql);
            var (modes, small1) = await Measure(small, unit.Sql);
            var (_, small2) = await Measure(small, unit.Sql);
            var (_, large1) = await Measure(large, unit.Sql);
            var (_, large2) = await Measure(large, unit.Sql);

            var mode = modes.Count == 0 ? "none" : string.Join("+", modes.Distinct().Order());
            var (rewrite, evidence) = Verdict(small1, small2, large1, large2, smallRows, largeRows);
            observed.Add(new(mode, modes.Any(SqlServerWriteBlockers.Contains), modes.Any(m => m is "Sch-M" or "X"), rewrite, evidence));

            await Apply(small, unit.Sql);
            await Apply(large, unit.Sql);
        }

        return observed;
    }

    /// <summary>The transaction log grows with the rows, or does not. Anything between is not a verdict.</summary>
    internal static (bool? Rewrite, string Evidence) Verdict(long small1, long small2, long large1, long large2, long smallRows, long largeRows)
    {
        var evidence = $"log {small1} B at {smallRows} rows, {large1} B at {largeRows}";
        if (!Stable(small1, small2) || !Stable(large1, large2)) return (null, $"{evidence}; not stable between two runs ({small2}, {large2})");

        var rowsRatio = (double)largeRows / smallRows;
        var ratio = (double)large1 / Math.Max(small1, 1);
        if (ratio >= rowsRatio / 5) return (true, evidence);
        if (ratio <= 2) return (false, evidence);
        return (null, $"{evidence}; between constant and proportional");
    }

    private static bool Stable(long a, long b) => Math.Abs(a - b) <= Stability * Math.Max(a, b);

    private static async Task<(List<string> Modes, long LogBytes)> Measure(SqlConnection conn, string sql)
    {
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        await RunBatches(conn, tx, sql);

        List<string> modes = [];
        await using (var locks = new SqlCommand(
            "SELECT l.request_mode FROM sys.dm_tran_locks l JOIN sys.objects o ON o.object_id = l.resource_associated_entity_id " +
            "WHERE l.request_session_id = @@SPID AND l.resource_database_id = DB_ID() AND l.resource_type = 'OBJECT' AND l.request_status = 'GRANT' " +
            "AND o.type = 'U' AND o.schema_id = SCHEMA_ID('shop')", conn, tx))
        await using (var reader = await locks.ExecuteReaderAsync())
            while (await reader.ReadAsync()) modes.Add(reader.GetString(0));

        await using var log = new SqlCommand(
            "SELECT ISNULL(MAX(database_transaction_log_bytes_used), 0) FROM sys.dm_tran_database_transactions " +
            "WHERE transaction_id = (SELECT transaction_id FROM sys.dm_tran_current_transaction) AND database_id = DB_ID()", conn, tx);
        var bytes = Convert.ToInt64(await log.ExecuteScalarAsync());

        await tx.RollbackAsync();
        return (modes, bytes);
    }

    private static Task Apply(SqlConnection conn, string sql) => RunBatches(conn, null, sql);

    private static async Task RunBatches(SqlConnection conn, SqlTransaction? tx, string sql)
    {
        foreach (var batch in SqlServerAdmin.Batches(sql))
        {
            await using var cmd = new SqlCommand(batch, conn, tx) { CommandTimeout = 300 };
            await cmd.ExecuteNonQueryAsync();
        }
    }
}

/// <summary>What dblens says of one statement, on a table large enough for any rule to speak.</summary>
internal sealed record Declared(bool Rewrite, bool? BlocksWrites, string Rules)
{
    private static readonly string[] Locking = [MigrationRuleIds.TableRewrite, MigrationRuleIds.BlockingLock, MigrationRuleIds.IndexNotConcurrent, MigrationRuleIds.UnvalidatedConstraint];

    /// <summary>
    /// PostgreSQL: a table rewrite, which the file of the table shows. SQL Server: writes in proportion to the rows,
    /// which the log shows, so an index build counts as well as a rewrite.
    /// </summary>
    /// <param name="columns">The columns of the statement's table as the catalog has them just before the statement runs.</param>
    public static Declared Of(MigrationStatement statement, DatabaseDialect dialect, IReadOnlyList<ColumnDetail>? columns = null)
    {
        Dictionary<(string, string), MigrationTableContext> tables = [];
        if (statement.Table is not null)
            tables[(statement.Schema ?? "shop", statement.Table)] = new(statement.Schema ?? "shop", statement.Table, 5_000_000, 1_000_000_000, 0, columns);

        var rules = MigrationSafetyEngine.Analyze([statement], tables, new CheckMigrationSafetyRequest(statement.RawSql, "shop"), dialect)
            .Findings.Where(f => f.RuleId != MigrationRuleIds.Summary).ToList();
        var ids = rules.Select(f => f.RuleId).ToList();

        // A rule that says the statement holds a lock while it works claims writes are blocked; the others (a drop, an unrecognized statement) claim nothing about locks.
        // A primary key or a unique constraint builds an index over the whole table; the lock rule says so in its text, and only that text is read here.
        // A change of rows without a WHERE writes in proportion to the table; with one, the rows it matches are not known.
        var rewrites = ids.Contains(MigrationRuleIds.TableRewrite)
            || rules.Any(f => f.RuleId == MigrationRuleIds.DataBackfill && f.Metadata!["hasWhere"] is false)
            || (dialect == DatabaseDialect.SqlServer && (ids.Contains(MigrationRuleIds.IndexNotConcurrent) || rules.Any(f => f.Description.Contains("index over the whole table", StringComparison.Ordinal))));
        return new(rewrites, ids.Any(Locking.Contains) ? true : null, ids.Count == 0 ? "none" : string.Join("+", ids.Select(r => r["migration-".Length..])));
    }
}

/// <summary>One line of the table the bench produces: the statement, what dblens says, what the engine did, and whether they agree.</summary>
internal sealed record GroundTruthRow(string Statement, Declared Declared, Observed Observed)
{
    public string Agreement =>
        Observed.Rewrite is { } rewrite && Declared.Rewrite != rewrite ? $"no: rewrite declared {Yes(Declared.Rewrite)}, observed {Yes(rewrite)}"
        : Declared.BlocksWrites is { } claim && claim != Observed.BlocksWrites ? $"no: blocks writes declared {Yes(claim)}, observed {Yes(Observed.BlocksWrites)}"
        : Observed.Rewrite is null ? "yes (rewrite not measured)"
        : "yes";

    public static string Yes(bool value) => value ? "yes" : "no";

    public string DeclaredText => $"rewrite {Yes(Declared.Rewrite)}, writes {(Declared.BlocksWrites is { } w ? Yes(w) : "no claim")} ({Declared.Rules})";

    public string ObservedText => Observed.Rewrite is null
        ? $"excluded: {Observed.Evidence}"
        : $"rewrite {Yes(Observed.Rewrite.Value)}, lock {Observed.LockMode} ({Observed.Evidence})";
}
