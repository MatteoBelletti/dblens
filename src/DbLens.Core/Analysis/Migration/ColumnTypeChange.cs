using System.Text.RegularExpressions;
using DbLens.Core.Models;

namespace DbLens.Core.Analysis.Migration;

/// <summary>A column type split into its name and its arguments: <c>character varying(20)</c> is <c>("character varying", ["20"])</c>.</summary>
internal sealed record ColumnType(string Name, IReadOnlyList<string> Args)
{
    public bool IsMax => Args.Count == 1 && Args[0] == "max";

    public int? Length => Args.Count == 1 && int.TryParse(Args[0], out var n) ? n : null;
}

/// <summary>What changing a column from one type to another costs, and why.</summary>
/// <param name="Rewrite">Every row is written again.</param>
/// <param name="Certain">The rewrite is a fact of the statement (a USING expression). Otherwise the change is only not known to avoid one.</param>
/// <param name="ScansForNotNull">The change makes the column NOT NULL, which reads every row to check it (no row is written).</param>
internal sealed record TypeChangeVerdict(bool Rewrite, bool ScansForNotNull, string Reason, bool Certain = false);

/// <summary>
/// Compares the type a column has, read from the catalog, with the type a script gives it. A change is known not to
/// rewrite the table only when it is on the lists below; each entry names the documentation that says so and is
/// confirmed against a real server by <c>MigrationGroundTruthTests</c> (the type-change cases). Everything else is
/// reported as a rewrite, which can over-report: it never claims a change is cheap without a source and a measurement.
/// </summary>
internal static partial class ColumnTypeChange
{
    // PostgreSQL: ALTER TABLE, "Notes": a rewrite is not needed when the old type is binary coercible to the new one and no USING changes the
    // contents; the 9.2 release notes name the cases that avoid it: a longer or removed limit of varchar, a greater precision of numeric or
    // unconstrained numeric. text is varchar without a limit.
    // SQL Server: a longer length of a variable-length column that stays below the maximum is a change of metadata (ALTER TABLE, column_definition
    // remarks); a change of nullability alone is metadata, and NULL to NOT NULL reads the column to check it.

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["varchar"] = "character varying",
        ["char"] = "character",
        ["bpchar"] = "character",
        ["int"] = "integer",
        ["int4"] = "integer",
        ["int2"] = "smallint",
        ["int8"] = "bigint",
        ["decimal"] = "numeric",
        ["bool"] = "boolean",
        ["float8"] = "double precision",
        ["float4"] = "real",
        ["timestamptz"] = "timestamp with time zone",
        ["timestamp"] = "timestamp without time zone",
    };

    [GeneratedRegex(@"^(?<a>[A-Za-z_][A-Za-z0-9_ ]*?)\s*(?:\((?<args>[^)]*)\))?\s*(?<b>(?:with|without)\s+time\s+zone)?$", RegexOptions.IgnoreCase)]
    private static partial Regex TypeRx();

    /// <summary>Null for what is not a plain type: an array, a domain name with a schema, a quoted name.</summary>
    public static ColumnType? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains('[') && text.Contains("[]")) return null;
        var m = TypeRx().Match(text.Trim().Trim('[', ']'));
        if (!m.Success) return null;

        var name = (m.Groups["a"].Value + " " + m.Groups["b"].Value).Trim();
        name = Regex.Replace(name, @"\s+", " ").ToLowerInvariant();
        if (Aliases.TryGetValue(name, out var canonical)) name = canonical;

        var args = m.Groups["args"].Success
            ? m.Groups["args"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(a => a.ToLowerInvariant()).ToList()
            : [];

        // "character" on its own is character(1).
        if (args.Count == 0 && name is "character" or "nchar") args = ["1"];
        return new(name, args);
    }

    /// <summary>Null when the comparison cannot be made: the caller then keeps the answer it has without the catalog.</summary>
    public static TypeChangeVerdict? Decide(
        DatabaseDialect dialect, string currentType, bool currentNullable, string newType, bool? newNotNull, bool hasUsing)
    {
        var from = Parse(currentType);
        var to = Parse(newType);
        if (from is null || to is null) return null;

        return dialect == DatabaseDialect.PostgreSql
            ? Postgres(from, to, hasUsing)
            : SqlServer(from, to, currentNullable, newNotNull);
    }

    private static TypeChangeVerdict Postgres(ColumnType from, ColumnType to, bool hasUsing)
    {
        if (hasUsing)
            return new(true, false, "a USING expression computes the new values, so every row is written again", Certain: true);

        if (Same(from, to))
            return new(false, false, "the type is the same");

        if (from.Name == "character varying" && (to.Name == "text" || (to.Name == "character varying" && to.Args.Count == 0)))
            return new(false, false, "varchar without its limit, or text, holds every value the old type held");

        if (from.Name == "character varying" && to.Name == "character varying" && from.Length is { } oldLength && to.Length is { } newLength && newLength >= oldLength)
            return new(false, false, "a longer limit of varchar needs no change of the stored values");

        if (from.Name == "numeric" && to.Name == "numeric")
        {
            if (to.Args.Count == 0)
                return new(false, false, "numeric without precision holds every value the old type held");
            if (from.Args.Count == 2 && to.Args.Count == 2 && from.Args[1] == to.Args[1]
                && int.TryParse(from.Args[0], out var oldPrecision) && int.TryParse(to.Args[0], out var newPrecision) && newPrecision >= oldPrecision)
                return new(false, false, "a greater precision with the same scale needs no change of the stored values");
        }

        if (from.Name == to.Name && from.Name is "timestamp without time zone" or "timestamp with time zone" or "interval"
            && TimePrecision(to) >= TimePrecision(from))
            return new(false, false, "a greater precision of a time type needs no change of the stored values");

        return new(true, false, $"{Describe(from)} is not known to convert to {Describe(to)} without writing every row");
    }

    private static int TimePrecision(ColumnType type) => type.Length ?? 6;

    private static TypeChangeVerdict SqlServer(ColumnType from, ColumnType to, bool currentNullable, bool? newNotNull)
    {
        // Without NULL or NOT NULL the statement gives the column the nullability of the session's defaults, which the script does not show.
        if (newNotNull is null)
            return new(true, false, "the statement does not state NULL or NOT NULL, so the nullability it leaves is not known");

        var scans = newNotNull == true && currentNullable;

        if (Same(from, to))
            return new(false, scans, "the type is the same; only the nullability changes");

        // Measured: a longer length that also makes the column NOT NULL writes every row, so only a change that leaves nullability alone is metadata.
        var variable = from.Name == to.Name && from.Name is "character varying" or "nvarchar" or "varbinary";
        if (variable && !scans && !from.IsMax && !to.IsMax && from.Length is { } oldLength && to.Length is { } newLength && newLength > oldLength)
            return new(false, false, "a longer length of a variable-length column below the maximum is a change of metadata");

        return new(true, false, $"{Describe(from)} is not known to convert to {Describe(to)} without writing every row");
    }

    private static bool Same(ColumnType a, ColumnType b) => a.Name == b.Name && a.Args.SequenceEqual(b.Args);

    private static string Describe(ColumnType type) => type.Args.Count == 0 ? type.Name : $"{type.Name}({string.Join(", ", type.Args)})";
}
