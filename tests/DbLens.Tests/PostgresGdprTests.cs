using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Gdpr;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for PostgresInspector.ScanGdprAsync.
/// Requires the dblens-postgres container running with the demo schema.
/// Skipped automatically when PostgreSQL is not reachable.
/// </summary>
public sealed class PostgresGdprTests(PostgresFixture fixture) : GdprTestsBase(fixture), IClassFixture<PostgresFixture>
{
    private readonly PostgresFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;

    // --- result always contains Disclaimer ---

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_Result_AlwaysContainsDisclaimer()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "public"));

        result.Disclaimer.Should().NotBeNullOrWhiteSpace();
        result.Disclaimer.Should().Contain("automated");
    }

    // --- PII detection on the demo schema ---

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_UsersTable_FiscalCode_IsNationalId()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "public", Tables: ["users"]));

        var fiscalCodeFinding = result.Signals.FirstOrDefault(
            f => f.Columns?.Contains("fiscal_code") == true);

        fiscalCodeFinding.Should().NotBeNull("fiscal_code should be detected");
        fiscalCodeFinding!.RuleId.Should().Be("pii-identifier");
        fiscalCodeFinding.Severity.Should().Be(Severity.Critical,
            "national IDs are always Critical");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_AuditLogs_IpAddress_DetectedAsOnlineId()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "public", Tables: ["audit_logs"]));

        var ipFinding = result.Signals.FirstOrDefault(
            f => f.Columns?.Contains("ip_address") == true);

        ipFinding.Should().NotBeNull("audit_logs.ip_address should be detected as PII");
        ipFinding!.RuleId.Should().Be("pii-contact");
    }

    // --- gap analysis ---

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_UsersTable_MissingGdprControls_SoftDeleteAbsent()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "public", Tables: ["users"]));

        var gapFinding = result.Signals.FirstOrDefault(f => f.RuleId == "missing-gdpr-controls");

        gapFinding.Should().NotBeNull(
            "users table has PII but no soft-delete column");
        gapFinding!.Table.Should().Contain("users");
    }

    // --- excludeTables ---

    // --- minConfidence ---

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_HighMinConfidence_ProducesFewerFindings()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var lowConf = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "public", MinConfidence: 0.5));
        var highConf = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "public", MinConfidence: 0.95));

        highConf.Signals.Count(f => f.RuleId != "missing-gdpr-controls")
            .Should().BeLessThanOrEqualTo(
                lowConf.Signals.Count(f => f.RuleId != "missing-gdpr-controls"),
                "higher confidence threshold should suppress low-confidence matches");
    }

    // --- summary always-keys ---

    // --- FindingCategory is always Compliance ---

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_AllFindings_HaveComplianceCategory()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "public"));

        result.Signals.Should().AllSatisfy(f =>
            f.Category.Should().Be(FindingCategory.Compliance));
    }
}
