using DbLens.Core.Analysis.Migration;
using DbLens.Core.Models;

namespace DbLens.Tests;

/// <summary>
/// A column of a scratch table, and the statement that changes its type. Each case has a table of its own, so the
/// cases do not depend on the order they run in. They are the entries of the rules in <c>ColumnTypeChange</c>, and
/// the changes next to them that the rules leave to the rewrite.
/// </summary>
internal sealed record TypeChangeCase(string From, bool Nullable, string To, bool? NotNull, string Value, string Using = "");

internal static class TypeChangeCases
{
    public const string Schema = "shop";

    public static IReadOnlyList<TypeChangeCase> For(DatabaseDialect dialect) => dialect == DatabaseDialect.PostgreSql ? PostgreSql : SqlServer;

    private static readonly TypeChangeCase[] PostgreSql =
    [
        new("character varying(20)", true, "varchar(50)", null, "'v' || g"),
        new("character varying(50)", true, "varchar(20)", null, "'v' || g"),
        new("character varying(20)", true, "varchar", null, "'v' || g"),
        new("character varying(20)", true, "text", null, "'v' || g"),
        new("text", true, "varchar(100)", null, "'v' || g"),
        new("character varying(20)", true, "varchar(50)", null, "'v' || g", "upper(c)"),
        new("numeric(10,2)", true, "numeric(12,2)", null, "g"),
        new("numeric(10,2)", true, "numeric(10,3)", null, "g"),
        new("numeric(10,2)", true, "numeric(8,2)", null, "g"),
        new("numeric(10,2)", true, "numeric", null, "g"),
        new("integer", true, "bigint", null, "g"),
        new("integer", true, "integer", null, "g"),
        new("integer", true, "text", null, "g", "c::text"),
        new("timestamp(3) without time zone", true, "timestamp(6)", null, "now()"),
        new("timestamp(6) without time zone", true, "timestamp(3)", null, "now()"),
        new("timestamp(3) with time zone", true, "timestamptz(6)", null, "now()"),
    ];

    private static readonly TypeChangeCase[] SqlServer =
    [
        new("nvarchar(20)", true, "nvarchar(50)", false, "'v' + CAST(g AS varchar(10))"),
        new("nvarchar(20)", true, "nvarchar(50)", true, "'v' + CAST(g AS varchar(10))"),
        new("nvarchar(50)", true, "nvarchar(20)", false, "'v' + CAST(g AS varchar(10))"),
        new("nvarchar(20)", false, "nvarchar(50)", true, "'v' + CAST(g AS varchar(10))"),
        new("nvarchar(20)", true, "nvarchar(max)", false, "'v' + CAST(g AS varchar(10))"),
        new("varchar(20)", true, "varchar(50)", false, "'v' + CAST(g AS varchar(10))"),
        new("int", true, "bigint", false, "g"),
        new("int", true, "int", true, "g"),
        new("int", false, "int", false, "g"),
        new("int", true, "int", false, "g"),
        new("decimal(10, 2)", true, "decimal(12, 2)", false, "g"),
    ];

    public static string TableName(int index) => $"tc_{index + 1}";

    /// <summary>The tables of the cases, filled with the rows <paramref name="source"/> yields (a column <c>g</c>).</summary>
    public static string Setup(DatabaseDialect dialect, string source)
    {
        var quote = dialect == DatabaseDialect.PostgreSql ? (Func<string, string>)(n => n) : n => $"[{n}]";
        return string.Join("\n", For(dialect).Select((c, i) =>
            $"CREATE TABLE {Schema}.{TableName(i)} (id int NOT NULL PRIMARY KEY, c {c.From}{(c.Nullable ? "" : " NOT NULL")});\n" +
            $"INSERT INTO {Schema}.{TableName(i)} (id, c) SELECT g, {c.Value} FROM {source};"));
    }

    public static IReadOnlyList<GroundTruthUnit> Units(DatabaseDialect dialect) =>
        [.. For(dialect).Select((c, i) =>
        {
            var table = TableName(i);
            var sql = dialect == DatabaseDialect.PostgreSql
                ? $"ALTER TABLE {Schema}.{table} ALTER COLUMN c TYPE {c.To}{(c.Using.Length > 0 ? " USING " + c.Using : "")};"
                : $"ALTER TABLE [{Schema}].[{table}] ALTER COLUMN [c] {c.To}{(c.NotNull is { } nn ? (nn ? " NOT NULL" : " NULL") : "")};";
            var statement = DdlClassifier.Classify(sql, dialect).Single();
            return new GroundTruthUnit(statement, sql, Label: $"{c.From}{(c.Nullable ? "" : " NOT NULL")} -> {c.To}{(c.NotNull is { } n ? (n ? " NOT NULL" : " NULL") : "")}{(c.Using.Length > 0 ? " USING" : "")}");
        })];
}

/// <summary>
/// UPDATE and DELETE on a table that has rows to touch: with no WHERE the writes grow with the table, with a WHERE that matches
/// few rows they do not, and with one that matches them all they do (which the script alone cannot tell). The last case empties
/// the table, so it runs last.
/// </summary>
internal static class DataChangeCases
{
    public const int SmallRows = 500;
    public const int LargeRows = 5_000;

    public static readonly (string Statement, string Label)[] Cases =
    [
        ("UPDATE shop.{0} SET c = c + 1 WHERE id <= 10", "UPDATE WHERE id <= 10"),
        ("UPDATE shop.{0} SET c = c + 1 WHERE id > 0", "UPDATE WHERE id > 0"),
        ("UPDATE shop.{0} SET c = c + 1", "UPDATE"),
        ("DELETE FROM shop.{0}", "DELETE"),
    ];

    public static string Setup(DatabaseDialect dialect, string source) =>
        dialect == DatabaseDialect.PostgreSql
            ? $"CREATE TABLE shop.dml_large (id int PRIMARY KEY, c int); INSERT INTO shop.dml_large SELECT g, g FROM generate_series(1, {LargeRows}) g;\n" +
              $"CREATE TABLE shop.dml_small (id int PRIMARY KEY, c int); INSERT INTO shop.dml_small SELECT g, g FROM generate_series(1, {SmallRows}) g;"
            : $"CREATE TABLE shop.dml_large (id int NOT NULL PRIMARY KEY, c int); INSERT INTO shop.dml_large SELECT g, g FROM {source};";

    public static IReadOnlyList<GroundTruthUnit> Units(DatabaseDialect dialect) =>
        [.. Cases.Select(c =>
        {
            var sql = string.Format(c.Statement, "dml_large");
            var statement = DdlClassifier.Classify(sql, dialect).Single();
            return new GroundTruthUnit(statement, sql, Label: c.Label, SmallSql: dialect == DatabaseDialect.PostgreSql ? sql.Replace("dml_large", "dml_small") : null);
        })];
}
