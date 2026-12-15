global using Mma.Cli.Shared.Schema;
using Mma.Cli.Bff.Projects;

namespace Mma.Cli.Bff.CodeGen;

public sealed record EntitySyncStatusDto(
    string EntityName,
    bool Applied,
    int PendingPropertyCount,
    int AppliedPropertyCount,
    bool PendingCodeGenUpdate = false);

public sealed record SchemaSyncStateDto(
    int TotalEntities,
    int AppliedEntities,
    int PendingEntities,
    int PendingProperties,
    int PendingRelations,
    IReadOnlyList<EntitySyncStatusDto> Entities,
    int PendingCodeGenUpdates = 0);

public sealed record ProjectSchemaResponseDto(
    ProjectSummaryDto Project,
    SchemaModelDto Schema,
    SchemaSyncStateDto SyncState);

public sealed record SaveSchemaResponseDto(
    DateTime UpdatedAtUtc,
    SchemaSyncStateDto SyncState);
