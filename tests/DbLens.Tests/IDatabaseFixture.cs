using DbLens.Core.Abstractions;

namespace DbLens.Tests;

/// <summary>
/// What a dialect-neutral integration test needs from a database fixture. Lets one abstract test
/// class run unchanged against every dialect, so the two cannot quietly drift apart.
/// </summary>
public interface IDatabaseFixture
{
    bool IsReachable { get; }

    /// <summary>What a result says its dialect is: the literal, not read back from the inspector under test.</summary>
    string DialectName { get; }

    IDatabaseInspector? Inspector { get; }

    /// <summary>The demo schema holding the deliberately flawed tables: "public" or "dbo".</summary>
    string UserSchema { get; }

    /// <summary>An inspector on the administrator login, which can write.</summary>
    IDatabaseInspector CreateAdminInspector(bool readOnlyLoginOnLocalhost = false);

    /// <summary>Scans one index of another table, so the database has seen a workload (<see cref="IndexWorkload"/>).</summary>
    Task RunWorkloadAsync();
}
