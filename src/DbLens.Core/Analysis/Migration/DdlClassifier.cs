using System.Text;
using System.Text.RegularExpressions;
using DbLens.Core.Models;

namespace DbLens.Core.Analysis.Migration;

/// <summary>
/// Classifies DDL statements by shape. Deliberately not a SQL parser — it recognizes the
/// common migration forms and returns <see cref="MigrationOperationKind.Unknown"/> for
/// everything else, so an unrecognized statement is never reported as safe.
/// </summary>
public static class DdlClassifier
{
    private const RegexOptions Opts =
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline;

    // Identifier: bare, "quoted" or [bracketed], optionally schema-qualified.
    private const string Ident = @"(?:\[[^\]]+\]|""[^""]+""|[A-Za-z_][A-Za-z0-9_$]*)";
    private const string QualifiedName = $@"(?:(?<schema>{Ident})\s*\.\s*)?(?<name>{Ident})";

    private static readonly Regex AlterTableRx =
        new($@"^\s*ALTER\s+TABLE\s+(?:IF\s+EXISTS\s+)?(?:ONLY\s+)?{QualifiedName}\s+(?<rest>.*)$", Opts);

    private static readonly Regex CreateIndexRx =
        new($@"^\s*CREATE\s+(?<unique>UNIQUE\s+)?(?<concurrent>CONCURRENTLY\s+)?INDEX\s+" +
            $@"(?<concurrent2>CONCURRENTLY\s+)?(?:IF\s+NOT\s+EXISTS\s+)?(?<index>{Ident})?\s*" +
            $@"ON\s+{QualifiedName}(?<rest>.*)$", Opts);

    private static readonly Regex DropIndexRx =
        new($@"^\s*DROP\s+INDEX\s+(?<concurrent>CONCURRENTLY\s+)?(?:IF\s+EXISTS\s+)?{QualifiedName}(?<rest>.*)$", Opts);

    private static readonly Regex CreateTableRx =
        new($@"^\s*CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?{QualifiedName}", Opts);

    private static readonly Regex DropTableRx =
        new($@"^\s*DROP\s+TABLE\s+(?:IF\s+EXISTS\s+)?{QualifiedName}", Opts);

    private static readonly Regex DropTableListRx =
        new(@"^(?<head>\s*DROP\s+TABLE\s+(?:IF\s+EXISTS\s+)?)(?<names>.*?)(?<tail>\s+(?:CASCADE|RESTRICT))?\s*$", Opts);

    private static readonly Regex TruncateRx =
        new($@"^\s*TRUNCATE\s+(?:TABLE\s+)?(?:ONLY\s+)?{QualifiedName}", Opts);

    private static readonly Regex UpdateRx =
        new($@"^\s*UPDATE\s+(?:ONLY\s+)?{QualifiedName}\s+(?:(?:AS\s+)?{Ident}\s+)?SET\b", Opts);

    // T-SQL allows DELETE without FROM; DELETE TOP (n) is a batch of its own and is not read.
    private static readonly Regex DeleteRx =
        new($@"^\s*DELETE\s+(?:FROM\s+)?(?:ONLY\s+)?(?!TOP\b){QualifiedName}(?:\s|;|$)", Opts);

    // UPDATE p SET ... FROM shop.products p JOIN ...: the name after the verb is the alias of a table of the FROM clause.
    private static readonly Regex FromAliasRx =
        new($@"\bFROM\s+{QualifiedName}(?:\s+AS)?\s+(?!(?:WHERE|FROM|JOIN|INNER|LEFT|RIGHT|FULL|CROSS|OUTER|ON|SET|WITH|GROUP|ORDER|UNION|OUTPUT)\b)(?<alias>{Ident})\b", Opts);

    private static readonly Regex WhereRx = new(@"\bWHERE\b", Opts);

    private static readonly Regex CreateSequenceRx =
        new($@"^\s*CREATE\s+SEQUENCE\s+(?:IF\s+NOT\s+EXISTS\s+)?{QualifiedName}", Opts);

    // SQL Server renames through a stored procedure: EF writes sp_rename N'[schema].[table]', N'new' for a table
    // (EF 8 names no type, later majors add 'OBJECT') and N'[schema].[table].[column]', N'new', N'COLUMN' for a column.
    private static readonly Regex SpRenameRx =
        new(@"^\s*EXEC(?:UTE)?\s+(?:\[?sys\]?\s*\.\s*)?sp_rename\s+N?'(?<old>[^']*)'\s*,\s*N?'[^']*'(?:\s*,\s*N?'(?<type>[^']*)')?\s*;?\s*$", Opts);

    private static readonly Regex DropSchemaRx =
        new($@"^\s*DROP\s+(?:SCHEMA|DATABASE)\s+(?:IF\s+EXISTS\s+)?(?<name>{Ident})", Opts);

    // Statements that change nothing by themselves: not reported, not counted as unrecognized.
    private static readonly Regex TransactionControlRx =
        new(@"^\s*(?:BEGIN|START\s+TRANSACTION|COMMIT|END)(?:\s+(?:TRAN|TRANSACTION|WORK))?\s*$", Opts);

    // EF Core's bookkeeping in `dotnet ef migrations script`, matched whole and in EF's exact shape:
    // its history row, and on SQL Server the variable it reads a column's default constraint name into.
    // Not reported, not counted either.
    private static readonly Regex EfHistoryRowRx =
        new($@"^\s*(?:INSERT\s+INTO\s+(?:{Ident}\s*\.\s*)?{EfHistory}\s*\([^;()]*\)\s*VALUES\s*\((?:[^;()']|'[^']*')*\)" +
            $@"|DELETE\s+FROM\s+(?:{Ident}\s*\.\s*)?{EfHistory}\s+WHERE\s+[\[""]?MigrationId[\]""]?\s*=\s*N?'[^']*')\s*;?\s*$", Opts);

    private static readonly Regex EfDeclareRx =
        new(@"^\s*DECLARE\s+@(?<var>\w+)\s+(?:sysname|nvarchar\s*\(\s*max\s*\))\s*;?\s*$", Opts);

    private static readonly Regex EfDefaultLookupRx =
        new(@"^\s*SELECT\s+@(?<var>\w+)\s*=\s*(?:QUOTENAME\s*\(\s*)?\[d\]\.\[name\]\s*\)?\s+FROM\s+\[sys\]\.\[default_constraints\]\s+\[d\]" +
            @"\s+INNER\s+JOIN\s+\[sys\]\.\[columns\]\s+\[c\]\s+ON\s+\[d\]\.\[parent_column_id\]\s*=\s*\[c\]\.\[column_id\]" +
            @"\s+AND\s+\[d\]\.\[parent_object_id\]\s*=\s*\[c\]\.\[object_id\]\s+WHERE\s*\(\s*\[d\]\.\[parent_object_id\]\s*=\s*" +
            @"OBJECT_ID\s*\(\s*N'[^']*'\s*\)\s+AND\s+\[c\]\.\[name\]\s*=\s*N'[^']*'\s*\)\s*;?\s*$", Opts);

    private const string EfHistory = @"[\[""]?__EFMigrationsHistory[\]""]?";

    // ...which it then drops through EXEC: classified as the ALTER TABLE it runs, named by the variable,
    // and reported with the script's own text.
    private static readonly Regex EfDropDefaultRx =
        new($@"^\s*IF\s+@(?<var>\w+)\s+IS\s+NOT\s+NULL\s+EXEC\s*\(\s*N?'(?<alter>ALTER\s+TABLE\s+{QualifiedName}\s+DROP\s+CONSTRAINT\s+)" +
            @"\[?'\s*\+\s*@\k<var>\s*\+\s*'\]?;?'\s*\)\s*;?\s*$", Opts);

    // EF writes migrationBuilder.Sql(...) as it was given, and a text without its own semicolon runs into the next operation,
    // which it is separated from by a blank line. Cut there so the operation behind it is classified too. Only a line that
    // starts an operation of its own is a cut: a blank line before DROP COLUMN or ALTER COLUMN is the author's, inside an ALTER TABLE.
    private static readonly Regex RunTogetherRx =
        new(@"\r?\n[ \t]*\r?\n(?=[ \t]*(?:CREATE|TRUNCATE|UPDATE|DELETE|INSERT)\b" +
            @"|[ \t]*ALTER\s+(?:TABLE|SEQUENCE|INDEX|VIEW|MATERIALIZED|FUNCTION|PROCEDURE|SCHEMA|TYPE|EXTENSION|DOMAIN|TRIGGER|DATABASE|ROLE|USER|POLICY)\b" +
            @"|[ \t]*DROP\s+(?:TABLE|SEQUENCE|INDEX|VIEW|MATERIALIZED|FUNCTION|PROCEDURE|SCHEMA|TYPE|EXTENSION|DOMAIN|TRIGGER|DATABASE|ROLE|USER|POLICY)\b)", Opts);

    private static readonly Regex SpRenameNameRx = new(Ident, Opts);

    // ── T-SQL scripts: GO ends a batch, and statements need no separator ──────

    private static readonly Regex BatchSeparatorRx =
        new(@"^[ \t]*GO(?:[ \t]+\d+)?[ \t]*\r?$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    // A module must be alone in its batch, and its body is statements of its own.
    private static readonly Regex ModuleRx =
        new(@"^\s*(?:CREATE|ALTER)\s+(?:OR\s+ALTER\s+)?(?:PROC|PROCEDURE|FUNCTION|TRIGGER|VIEW)\b", Opts);

    private static readonly Regex StatementStartRx =
        new(@"^(?=[ \t]*(?:ALTER|CREATE|DROP|TRUNCATE|UPDATE|DELETE|INSERT|MERGE|EXEC|EXECUTE)\b)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    // The verb an ALTER TABLE action starts with; SQL Server lets later actions omit it (ADD a INT, b INT).
    private static readonly Regex ActionVerbRx =
        new(@"^\s*(?<verb>ADD|DROP\s+COLUMN|DROP\s+CONSTRAINT|DROP|ALTER|RENAME|VALIDATE|SET|ENABLE|DISABLE|" +
            @"ATTACH|DETACH|OWNER|WITH|CHECK|NOCHECK|SWITCH|REBUILD)\b", Opts);

    // ALTER TABLE sub-clauses.
    private static readonly Regex AddColumnRx =
        new($@"^\s*ADD\s+(?:COLUMN\s+)?(?:IF\s+NOT\s+EXISTS\s+)?(?<column>{Ident})\s+(?<rest>.*)$", Opts);

    // The negative lookahead keeps DROP CONSTRAINT / DROP DEFAULT / DROP NOT NULL from being
    // read as a column named "CONSTRAINT", "DEFAULT" or "NOT".
    private static readonly Regex DropColumnRx =
        new($@"^\s*DROP\s+(?:COLUMN\s+)?(?:IF\s+EXISTS\s+)?(?!CONSTRAINT\b|DEFAULT\b|NOT\s+NULL\b|INDEX\b)" +
            $@"(?<column>{Ident})", Opts);

    private static readonly Regex AlterColumnTypeRx =
        new($@"^\s*(?:ALTER|MODIFY)\s+(?:COLUMN\s+)?(?<column>{Ident})\s+(?:SET\s+DATA\s+)?TYPE\s+(?<type>.*)$", Opts);

    private static readonly Regex UsingRx = new(@"\bUSING\b", Opts);

    private static readonly Regex CollateRx = new(@"\bCOLLATE\b", Opts);

    // What follows the type in an ALTER COLUMN: the clauses that end it.
    private static readonly Regex TypeEndRx = new(@"\s+(?:USING|COLLATE)\b.*$", Opts);

    private static readonly Regex NullRx = new(@"\bNULL\b", Opts);

    private static readonly Regex AlterColumnSetNotNullRx =
        new($@"^\s*ALTER\s+(?:COLUMN\s+)?(?<column>{Ident})\s+SET\s+NOT\s+NULL", Opts);

    private static readonly Regex AlterColumnDropNotNullRx =
        new($@"^\s*ALTER\s+(?:COLUMN\s+)?(?<column>{Ident})\s+DROP\s+NOT\s+NULL", Opts);

    private static readonly Regex AlterColumnSetDefaultRx =
        new($@"^\s*ALTER\s+(?:COLUMN\s+)?(?<column>{Ident})\s+(?:SET|DROP)\s+DEFAULT", Opts);

    // SQL Server folds type changes into ALTER COLUMN <name> <type> with no TYPE keyword.
    private static readonly Regex SqlServerAlterColumnRx =
        new($@"^\s*ALTER\s+COLUMN\s+(?<column>{Ident})\s+(?!(?:ADD|DROP|SET|RESET|RESTART)\b)(?<type>[A-Za-z]\w*(?:\s*\([^)]*\))?)\s*(?<rest>.*)$", Opts);

    // SQL Server's default is a constraint added FOR a column: ADD DEFAULT 0 FOR c, or ADD CONSTRAINT df DEFAULT 0 FOR c.
    private static readonly Regex AddDefaultForRx =
        new($@"^\s*ADD\s+(?:CONSTRAINT\s+{Ident}\s+)?DEFAULT\s+.*?\s+FOR\s+(?<column>{Ident})\s*(?:WITH\s+VALUES\s*)?$", Opts);

    // A column computed from others and kept on disk: PostgreSQL's STORED, SQL Server's PERSISTED. Adding one
    // computes every row. A virtual column (SQL Server AS <expr>) costs nothing.
    private static readonly Regex StoredComputedRx =
        new(@"\bGENERATED\s+ALWAYS\s+AS\s*\(.*\)\s*STORED\b|^\s*AS\b.*\bPERSISTED\b", Opts);

    private static readonly Regex ComputedRx =
        new(@"\bGENERATED\s+ALWAYS\s+AS\s*\(|^\s*AS\b", Opts);

    private static readonly Regex AddConstraintRx =
        new($@"^\s*(?:WITH\s+(?<check>NOCHECK|CHECK)\s+)?ADD\s+(?:CONSTRAINT\s+(?<name>{Ident})\s+)?(?<rest>.*)$", Opts);

    // PostgreSQL's second half of NOT VALID: scans under SHARE UPDATE EXCLUSIVE, which blocks
    // neither reads nor writes. Recognized so the safe pattern is not reported as unknown.
    private static readonly Regex ValidateConstraintRx =
        new($@"^\s*VALIDATE\s+CONSTRAINT\s+(?<name>{Ident})", Opts);

    private static readonly Regex DropConstraintRx =
        new($@"^\s*DROP\s+CONSTRAINT\s+(?:IF\s+EXISTS\s+)?(?<name>{Ident})", Opts);

    private static readonly Regex RenameColumnRx =
        new($@"^\s*RENAME\s+(?:COLUMN\s+)?(?<column>{Ident})\s+TO\s+", Opts);

    private static readonly Regex RenameTableRx =
        new(@"^\s*RENAME\s+TO\s+", Opts);

    private static readonly Regex OnlineRx =
        new(@"ONLINE\s*=\s*ON", Opts);

    private static readonly Regex NotValidRx =
        new(@"NOT\s+VALID", Opts);

    private static readonly Regex DefaultRx =
        new(@"\bDEFAULT\b", Opts);

    private static readonly Regex NotNullRx =
        new(@"\bNOT\s+NULL\b", Opts);

    /// <summary>
    /// A default containing a call is evaluated per row and forces a table rewrite. EF writes the constant of a
    /// SQL Server numeric or bit column as CAST(0 AS bigint): a conversion of a literal is still a constant.
    /// </summary>
    private static readonly Regex VolatileDefaultRx =
        new(@"\bDEFAULT\s+(?!NULL\b)(?!CAST\s*\(\s*(?:N?'[^']*'|[-+]?\d[\d.]*)\s+AS\b)" +
            @"(?:[A-Za-z_][A-Za-z0-9_]*\s*\(|NEXT\s+VALUE\s+FOR\b)", Opts);

    private static readonly Regex TransactionStartRx =
        new(@"^\s*(?:BEGIN(?:\s+(?:TRAN|TRANSACTION|WORK))?|START\s+TRANSACTION)\s*$", Opts);

    /// <summary>The script opens a transaction itself (EF Core wraps its migrations in one), so what it locks stays locked until it commits.</summary>
    public static bool OpensTransaction(string ddl, DatabaseDialect dialect) =>
        Statements(ddl, dialect).Any(s => TransactionStartRx.IsMatch(s));

    public static IReadOnlyList<MigrationStatement> Classify(string ddl, DatabaseDialect dialect)
    {
        List<string> statements = [.. Statements(ddl, dialect).Where(s => !TransactionControlRx.IsMatch(s))];

        return [.. statements
            .Where((s, i) => !IsEfBookkeeping(statements, i))
            .SelectMany(s => EfDropDefaultRx.Match(s) is { Success: true } drop
                ? [ClassifyOne($"{drop.Groups["alter"].Value}[@{drop.Groups["var"].Value}]", dialect) with { RawSql = s.Trim() }]
                : Expand(s, dialect).Select(e => ClassifyOne(e, dialect)))];
    }

    // A DECLARE is EF's only when its default-constraint lookup into the same variable comes next.
    private static bool IsEfBookkeeping(List<string> statements, int i) =>
        EfHistoryRowRx.IsMatch(statements[i])
        || EfDefaultLookupRx.IsMatch(statements[i])
        || (EfDeclareRx.Match(statements[i]) is { Success: true } declare
            && i + 1 < statements.Count
            && EfDefaultLookupRx.Match(statements[i + 1]) is { Success: true } lookup
            && lookup.Groups["var"].Value == declare.Groups["var"].Value);

    private static IEnumerable<string> Statements(string ddl, DatabaseDialect dialect)
    {
        if (dialect != DatabaseDialect.SqlServer)
            return SqlText.SplitStatements(ddl, dialect).SelectMany(s => SplitRunTogether(s, dialect));

        return BatchSeparatorRx.Split(SqlText.StripComments(ddl, dialect))
            .Where(batch => batch.Trim().Length > 0)
            .SelectMany(batch => ModuleRx.IsMatch(batch)
                ? [batch.Trim()]
                : SqlText.SplitStatements(batch, dialect)
                    .SelectMany(s => StatementStartRx.Split(s))
                    .Select(s => s.Trim())
                    .Where(s => s.Length > 0));
    }

    private static IEnumerable<string> SplitRunTogether(string statement, DatabaseDialect dialect)
    {
        List<string> parts = [];
        var current = new StringBuilder();
        var depth = 0;

        foreach (var segment in SqlText.Segments(statement, dialect))
        {
            if (segment.Kind != SqlSegmentKind.Code)
            {
                current.Append(segment.Kind == SqlSegmentKind.Comment ? " " : segment.Source);
                continue;
            }

            var text = segment.Text;
            var from = 0;
            foreach (Match cut in RunTogetherRx.Matches(text))
            {
                if (depth + Depth(text[from..cut.Index]) != 0) continue;

                current.Append(text, from, cut.Index - from);
                parts.Add(current.ToString().Trim());
                current.Clear();
                depth = 0;
                from = cut.Index + cut.Length;
            }

            depth += Depth(text[from..]);
            current.Append(text, from, text.Length - from);
        }

        parts.Add(current.ToString().Trim());
        return parts.Where(p => p.Length > 0);
    }

    private static readonly Regex OtherStatementRx =
        new(@"\b(?:DROP|ALTER|CREATE|TRUNCATE|EXEC|EXECUTE|INSERT|MERGE|GRANT|REVOKE|SELECT|IF|WHILE|BEGIN|PRINT|DECLARE|WAITFOR|RETURN|GOTO)\b", Opts);

    // SQL Server runs statements together without a separator: an UPDATE or DELETE that names another statement's verb is
    // not read as the data change alone, and stays unrecognized.
    // A subquery's SELECT is inside parentheses: only what stands at the top of the statement counts.
    private static bool IsOnlyDataChange(string sql, DatabaseDialect dialect) =>
        !OtherStatementRx.IsMatch(WithoutParentheses(SqlText.StripCommentsAndStrings(sql, dialect)));

    private static string WithoutParentheses(string code)
    {
        var top = new StringBuilder();
        var depth = 0;
        foreach (var c in code)
        {
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (depth == 0) top.Append(c);
        }

        return top.ToString();
    }

    private static MigrationStatement ClassifyData(string sql, MigrationOperationKind kind, Match match, DatabaseDialect dialect)
    {
        var (schema, table) = Qualified(match);

        // The target may be the alias of a table in the FROM clause: the table is what the catalog knows.
        if (table is not null && FromAliasRx.Matches(sql).FirstOrDefault(m => string.Equals(Clean(m.Groups["alias"].Value), table, StringComparison.OrdinalIgnoreCase)) is { } from)
            (schema, table) = Qualified(from);

        return Build(sql, kind, schema, table, table, false) with { HasWhere = HasTopLevelWhere(sql, dialect) };
    }

    /// <summary>A WHERE of the statement itself: not one inside a subquery's parentheses, a string or a comment.</summary>
    private static bool HasTopLevelWhere(string sql, DatabaseDialect dialect)
    {
        var code = SqlText.StripCommentsAndStrings(sql, dialect);
        var depth = 0;
        var from = 0;

        for (var i = 0; i <= code.Length; i++)
        {
            if (i < code.Length && code[i] is not ('(' or ')')) continue;

            if (depth == 0 && WhereRx.IsMatch(code[from..i])) return true;
            if (i < code.Length) depth += code[i] == '(' ? 1 : -1;
            from = i + 1;
        }

        return false;
    }

    private static int Depth(string code) => code.Count(c => c == '(') - code.Count(c => c == ')');

    /// <summary>
    /// One statement per object changed: an ALTER TABLE with several actions and a DROP TABLE with
    /// several names would otherwise be classified by their first part alone.
    /// </summary>
    private static IEnumerable<string> Expand(string statement, DatabaseDialect dialect)
    {
        if (DropTableListRx.Match(statement) is { Success: true } drop)
        {
            foreach (var name in SqlText.SplitTopLevel(drop.Groups["names"].Value, ',', dialect))
                yield return drop.Groups["head"].Value + name + drop.Groups["tail"].Value;
            yield break;
        }

        if (AlterTableRx.Match(statement) is not { Success: true } alter)
        {
            yield return statement;
            yield break;
        }

        var head = statement[..alter.Groups["rest"].Index];
        string? verb = null;

        foreach (var action in SqlText.SplitTopLevel(alter.Groups["rest"].Value, ',', dialect))
        {
            var own = ActionVerbRx.Match(action);
            if (own.Success) verb = own.Groups["verb"].Value;

            yield return head + (own.Success || verb is null ? action : $"{verb} {action}");
        }
    }

    public static MigrationStatement ClassifyOne(string statement, DatabaseDialect dialect)
    {
        var sql = statement.Trim();

        if (CreateIndexRx.Match(sql) is { Success: true } ci)
        {
            var concurrent = ci.Groups["concurrent"].Success
                             || ci.Groups["concurrent2"].Success
                             || OnlineRx.IsMatch(ci.Groups["rest"].Value);
            var (schema, table) = Qualified(ci);

            return Build(sql, MigrationOperationKind.CreateIndex, schema, table,
                Clean(ci.Groups["index"].Value), concurrent);
        }

        if (DropIndexRx.Match(sql) is { Success: true } di)
        {
            var concurrent = di.Groups["concurrent"].Success || OnlineRx.IsMatch(di.Groups["rest"].Value);
            var (schema, name) = Qualified(di);

            return Build(sql, MigrationOperationKind.DropIndex, schema, null, name, concurrent);
        }

        if (CreateTableRx.Match(sql) is { Success: true } ct)
        {
            var (schema, table) = Qualified(ct);
            return Build(sql, MigrationOperationKind.CreateTable, schema, table, table, false);
        }

        if (DropTableRx.Match(sql) is { Success: true } dt)
        {
            var (schema, table) = Qualified(dt);
            return Build(sql, MigrationOperationKind.DropTable, schema, table, table, false);
        }

        if (TruncateRx.Match(sql) is { Success: true } tr)
        {
            var (schema, table) = Qualified(tr);
            return Build(sql, MigrationOperationKind.TruncateTable, schema, table, table, false);
        }

        if (UpdateRx.Match(sql) is { Success: true } up && IsOnlyDataChange(sql, dialect))
            return ClassifyData(sql, MigrationOperationKind.UpdateRows, up, dialect);

        if (DeleteRx.Match(sql) is { Success: true } del && IsOnlyDataChange(sql, dialect))
            return ClassifyData(sql, MigrationOperationKind.DeleteRows, del, dialect);

        if (CreateSequenceRx.Match(sql) is { Success: true } cs)
        {
            var (schema, sequence) = Qualified(cs);
            return Build(sql, MigrationOperationKind.CreateSequence, schema, null, sequence, false);
        }

        if (SpRenameRx.Match(sql) is { Success: true } sr && ClassifySpRename(sql, sr) is { } renamed)
            return renamed;

        if (DropSchemaRx.Match(sql) is { Success: true } ds)
            return Build(sql, MigrationOperationKind.DropSchema, null, null, Clean(ds.Groups["name"].Value), false);

        if (AlterTableRx.Match(sql) is { Success: true } at)
        {
            var (schema, table) = Qualified(at);
            return ClassifyAlterTable(sql, schema, table, at.Groups["rest"].Value.Trim());
        }

        return Build(sql, MigrationOperationKind.Unknown, null, null, null, false);
    }

    // Only a table (no type, or OBJECT) and a column are read; sp_rename also renames indexes and constraints, which stay Unknown.
    private static MigrationStatement? ClassifySpRename(string sql, Match rename)
    {
        List<string> parts = [.. SpRenameNameRx.Matches(rename.Groups["old"].Value).Select(m => Clean(m.Value)!)];
        var type = rename.Groups["type"].Value;

        if (type.Equals("COLUMN", StringComparison.OrdinalIgnoreCase) && parts.Count is 2 or 3)
            return Build(sql, MigrationOperationKind.RenameColumn,
                parts.Count == 3 ? parts[0] : null, parts[^2], parts[^1], false);

        if ((type.Length == 0 || type.Equals("OBJECT", StringComparison.OrdinalIgnoreCase)) && parts.Count is 1 or 2)
            return Build(sql, MigrationOperationKind.RenameTable,
                parts.Count == 2 ? parts[0] : null, parts[^1], parts[^1], false);

        return null;
    }

    private static MigrationStatement ClassifyAlterTable(
        string sql, string? schema, string? table, string rest)
    {
        if (AlterColumnTypeRx.Match(rest) is { Success: true } act)
        {
            var typeText = act.Groups["type"].Value;
            return Build(sql, MigrationOperationKind.AlterColumnType, schema, table,
                Clean(act.Groups["column"].Value), OnlineRx.IsMatch(rest)) with
            {
                NewType = CollateRx.IsMatch(typeText) ? null : TypeEndRx.Replace(typeText, "").Trim().TrimEnd(';').Trim(),
                HasUsing = UsingRx.IsMatch(typeText),
            };
        }

        if (AlterColumnSetNotNullRx.Match(rest) is { Success: true } snn)
            return Build(sql, MigrationOperationKind.SetNotNull, schema, table,
                Clean(snn.Groups["column"].Value), false);

        if (AlterColumnDropNotNullRx.Match(rest) is { Success: true } dnn)
            return Build(sql, MigrationOperationKind.DropNotNull, schema, table,
                Clean(dnn.Groups["column"].Value), false);

        if (AlterColumnSetDefaultRx.Match(rest) is { Success: true } sd)
            return Build(sql, MigrationOperationKind.SetColumnDefault, schema, table,
                Clean(sd.Groups["column"].Value), false);

        if (RenameColumnRx.Match(rest) is { Success: true } rc)
            return Build(sql, MigrationOperationKind.RenameColumn, schema, table,
                Clean(rc.Groups["column"].Value), false);

        if (RenameTableRx.IsMatch(rest))
            return Build(sql, MigrationOperationKind.RenameTable, schema, table, table, false);

        if (DropConstraintRx.Match(rest) is { Success: true } dcon)
            return Build(sql, MigrationOperationKind.DropConstraint, schema, table,
                Clean(dcon.Groups["name"].Value), false);

        if (ValidateConstraintRx.Match(rest) is { Success: true } vc)
            return Build(sql, MigrationOperationKind.ValidateConstraint, schema, table,
                Clean(vc.Groups["name"].Value), false);

        if (DropColumnRx.Match(rest) is { Success: true } dc)
            return Build(sql, MigrationOperationKind.DropColumn, schema, table,
                Clean(dc.Groups["column"].Value), false);

        // SQL Server writes a type change as ALTER COLUMN <name> <type>, with no TYPE keyword. The other actions of ALTER COLUMN
        // (ADD GENERATED AS IDENTITY, DROP IDENTITY, SET STATISTICS, ADD MASKED...) start with a verb, not a type.
        if (rest.StartsWith("ALTER COLUMN", StringComparison.OrdinalIgnoreCase)
            && SqlServerAlterColumnRx.Match(rest) is { Success: true } ssac)
        {
            var after = ssac.Groups["rest"].Value;
            var notNull = NotNullRx.IsMatch(after);
            var kind = notNull ? MigrationOperationKind.SetNotNull : MigrationOperationKind.AlterColumnType;

            return Build(sql, kind, schema, table, Clean(ssac.Groups["column"].Value), false) with
            {
                NewType = CollateRx.IsMatch(after) ? null : ssac.Groups["type"].Value.Trim(),
                NewNotNull = notNull ? true : NullRx.IsMatch(after) ? false : null,
            };
        }

        if (AddDefaultForRx.Match(rest) is { Success: true } adf)
            return Build(sql, MigrationOperationKind.SetColumnDefault, schema, table,
                Clean(adf.Groups["column"].Value), false);

        if (AddConstraintRx.Match(rest) is { Success: true } ac)
        {
            var body = ac.Groups["rest"].Value;
            var name = Clean(ac.Groups["name"].Value);
            var notValid = NotValidRx.IsMatch(rest)
                           || string.Equals(ac.Groups["check"].Value, "NOCHECK", StringComparison.OrdinalIgnoreCase);

            if (body.StartsWith("FOREIGN KEY", StringComparison.OrdinalIgnoreCase))
                return Build(sql, MigrationOperationKind.AddForeignKey, schema, table, name, false, notValid);

            if (body.StartsWith("CHECK", StringComparison.OrdinalIgnoreCase))
                return Build(sql, MigrationOperationKind.AddCheckConstraint, schema, table, name, false, notValid);

            if (body.StartsWith("PRIMARY KEY", StringComparison.OrdinalIgnoreCase))
                return Build(sql, MigrationOperationKind.AddPrimaryKey, schema, table, name, OnlineRx.IsMatch(rest));

            if (body.StartsWith("UNIQUE", StringComparison.OrdinalIgnoreCase))
                return Build(sql, MigrationOperationKind.AddUniqueConstraint, schema, table, name, OnlineRx.IsMatch(rest));

            // Not a constraint: an ADD COLUMN, possibly without the optional COLUMN keyword. A named constraint of a
            // kind not read above (EXCLUDE...) is no column.
            if (!ac.Groups["name"].Success && AddColumnRx.Match(rest) is { Success: true } addCol)
            {
                var colRest = addCol.Groups["rest"].Value;
                var computed = ComputedRx.IsMatch(colRest);
                return new MigrationStatement(
                    RawSql: sql,
                    Kind: MigrationOperationKind.AddColumn,
                    Schema: schema,
                    Table: table,
                    ObjectName: Clean(addCol.Groups["column"].Value),
                    IsConcurrent: false,
                    IsNotValid: false,
                    HasDefault: DefaultRx.IsMatch(colRest),
                    IsNotNull: !computed && NotNullRx.IsMatch(colRest),
                    HasVolatileDefault: VolatileDefaultRx.IsMatch(colRest),
                    IsStoredComputed: StoredComputedRx.IsMatch(colRest));
            }
        }

        return Build(sql, MigrationOperationKind.Unknown, schema, table, null, false);
    }

    private static MigrationStatement Build(
        string sql, MigrationOperationKind kind, string? schema, string? table,
        string? objectName, bool concurrent, bool notValid = false) =>
        new(sql, kind, schema, table, objectName, concurrent, notValid,
            HasDefault: false, IsNotNull: false, HasVolatileDefault: false);

    private static (string? Schema, string? Name) Qualified(Match match) =>
        (Clean(match.Groups["schema"].Value), Clean(match.Groups["name"].Value));

    private static string? Clean(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return null;
        return identifier.Trim().Trim('[', ']', '"');
    }
}
