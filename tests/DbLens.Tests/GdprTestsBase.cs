using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Gdpr;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>The GDPR scan on the demo, the same on both engines: what is the same is here, what the engines do differently is asserted in the derived class.</summary>
public abstract class GdprTestsBase(IDatabaseFixture fixture)
{
    private bool ShouldSkip => !fixture.IsReachable;

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_UsersTable_DetectsPiiColumns()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: fixture.UserSchema, Tables: ["users"]));

        var piiColumns = result.Signals
            .Where(f => f.RuleId != "missing-gdpr-controls")
            .SelectMany(f => f.Columns ?? [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        piiColumns.Should().Contain("email",         "users.email is PII (contact)");
        piiColumns.Should().Contain("first_name",    "users.first_name is PII (direct identifier)");
        piiColumns.Should().Contain("last_name",     "users.last_name is PII (direct identifier)");
        piiColumns.Should().Contain("phone",         "users.phone is PII (contact)");
        piiColumns.Should().Contain("date_of_birth", "users.date_of_birth is PII (direct identifier)");
        piiColumns.Should().Contain("fiscal_code",   "users.fiscal_code is PII (national id)");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_ExcludeTables_RemovesTableFromResults()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(
                Schema: fixture.UserSchema,
                ExcludeTables: ["users", "addresses", "audit_logs", "payments"]));

        var tables = result.Signals
            .Select(f => f.Table.Split('.')[1])
            .Distinct()
            .ToList();

        tables.Should().NotContain("users");
        tables.Should().NotContain("addresses");
        tables.Should().NotContain("audit_logs");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_Summary_ContainsAllRuleKeys()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: fixture.UserSchema));

        result.Summary.ByRule.Keys.Should().Contain(
            ["pii-identifier", "pii-contact", "pii-financial",
             "pii-special-category", "pii-location", "missing-gdpr-controls"],
            "all 6 rule IDs must be present in the summary even when count is 0");

        result.Summary.BySeverity.Keys.Should().Contain(
            Enum.GetNames<Severity>(),
            "all severity values must be present in the summary");
    }
}
