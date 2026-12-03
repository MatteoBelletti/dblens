namespace DbLens.Core.Analysis.Migration;

public enum MigrationOperationKind
{
    /// <summary>The statement shape was not recognized; no lock claim is made about it.</summary>
    Unknown,
    CreateTable,
    DropTable,
    TruncateTable,
    DropSchema,
    AddColumn,
    DropColumn,
    AlterColumnType,
    SetNotNull,
    DropNotNull,
    SetColumnDefault,
    RenameColumn,
    RenameTable,
    CreateIndex,
    DropIndex,
    AddForeignKey,
    AddCheckConstraint,
    AddPrimaryKey,
    AddUniqueConstraint,
    DropConstraint,
    ValidateConstraint,
    CreateSequence,
    /// <summary>UPDATE of rows of a table: a data change, not a structure change.</summary>
    UpdateRows,
    /// <summary>DELETE of rows of a table (not TRUNCATE).</summary>
    DeleteRows,
}

/// <summary>
/// One DDL statement, classified by shape. This is a shape matcher, not a SQL parser:
/// <see cref="MigrationOperationKind.Unknown"/> means "not recognized", never "safe".
/// </summary>
public sealed record MigrationStatement(
    string RawSql,
    MigrationOperationKind Kind,
    string? Schema,
    string? Table,
    /// <summary>Index, constraint or column name the statement targets, when identifiable.</summary>
    string? ObjectName,
    /// <summary>CONCURRENTLY (PostgreSQL) or WITH (ONLINE = ON) (SQL Server).</summary>
    bool IsConcurrent,
    /// <summary>NOT VALID (PostgreSQL) — defers the validating scan.</summary>
    bool IsNotValid,
    /// <summary>The added column carries a DEFAULT.</summary>
    bool HasDefault,
    /// <summary>The added column is declared NOT NULL.</summary>
    bool IsNotNull,
    /// <summary>The DEFAULT expression is non-constant (function call), which forces a rewrite.</summary>
    bool HasVolatileDefault,
    /// <summary>The added column is computed from others and stored (PostgreSQL STORED, SQL Server PERSISTED): every row is computed.</summary>
    bool IsStoredComputed = false,
    /// <summary>
    /// The type a column is changed to, as the script writes it. Null when the script does not state one that can be
    /// compared (a COLLATE clause, a shape the classifier does not read).
    /// </summary>
    string? NewType = null,
    /// <summary>The type change converts with a USING expression: the new values are computed, so every row is rewritten.</summary>
    bool HasUsing = false,
    /// <summary>SQL Server restates nullability in ALTER COLUMN: true for NOT NULL, false for NULL, null when the script says nothing.</summary>
    bool? NewNotNull = null,
    /// <summary>An UPDATE or DELETE with a WHERE clause of its own. Without one it touches every row of the table.</summary>
    bool HasWhere = false
);
