using Microsoft.EntityFrameworkCore;

using Mma.Cli.Shared.Builders;
using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Data;
using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;
using Mma.Cli.Shared.IO;
using Mma.Cli.Shared.Reporting;

namespace Mma.Cli.Bff.CodeGen;

public sealed record PendingEntityDto(
    string EntityName,
    string PkType,
    bool HasService,
    bool HasApi,
    IReadOnlyList<string> ServiceMethods);

public sealed record PendingPropertyDto(string EntityName, string ColumnName, string DataType, bool Nullable);

public sealed record PendingRelationDto(string ParentEntity, string ChildEntity, string ForeignKey, string ForeignKeyType);

public sealed record CodeGenPreviewDto(
    IReadOnlyList<PendingEntityDto> PendingEntities,
    IReadOnlyList<PendingPropertyDto> PendingProperties,
    IReadOnlyList<PendingRelationDto> PendingRelations,
    IReadOnlyList<string> EquivalentCommands,
    IReadOnlyList<PendingEntityDto>? PendingCodeGenUpdates = null,
    IReadOnlyList<FileChangeRecord>? FileDiffs = null);

public sealed record CodeGenApplyRequest(
    bool RunEfMigration = false,
    string? MigrationName = null,
    bool SplitPartial = false);

public sealed record CodeGenStepLogDto(
    string Kind,
    string Target,
    bool Succeeded,
    string Message);

public sealed record CodeGenApplyResultDto(
    bool Succeeded,
    IReadOnlyList<CodeGenStepLogDto> Steps,
    SchemaSyncStateDto SyncState);

public sealed class MmaCodeGenOrchestrator(CliDbContext dbContext, IEfMigrationRunner efMigrationRunner)
{
    public async Task<CodeGenPreviewDto> PreviewAsync(int projectId, CancellationToken cancellationToken)
    {
        var project = await dbContext.Projects
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken)
            ?? throw new MmaCliException("project_not_found", $"Project {projectId} was not found.", exitCode: 66);

        var mapper = Directory.Exists(project.Path) ? BuildHelper.DetectMapper(project.Path) : Mappers.AutoMapper;

        var entities = await dbContext.Entities
            .AsNoTracking()
            .Include(e => e.Rows)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.EntityName)
            .ToListAsync(cancellationToken);

        var entityIds = entities.Select(e => e.Id).ToHashSet();
        var relations = await dbContext.Relations
            .AsNoTracking()
            .Include(r => r.ParentEntity)
            .Include(r => r.ChiledEntity)
            .Where(r => !r.Applied && r.ParentId.HasValue && entityIds.Contains(r.ParentId.Value))
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var pendingEntities = new List<PendingEntityDto>();
        var pendingCodeGenUpdates = new List<PendingEntityDto>();
        var pendingProperties = new List<PendingPropertyDto>();
        var pendingRelations = new List<PendingRelationDto>();
        var commands = new List<string>();

        foreach (var entity in entities)
        {
            if (!entity.Applied)
            {
                var options = EntityCodeGenOptions.FromServiceMethodsCsv(
                    entity.HasService,
                    entity.HasApi,
                    entity.ServiceMethods);
                pendingEntities.Add(new PendingEntityDto(
                    entity.EntityName,
                    entity.PkType,
                    options.GenerateService,
                    options.EffectiveGenerateApiController,
                    options.GenerateService ? options.GetEnabledMethodNames() : []));
                var extraFlags = options.ToCliFlags();
                var suffix = extraFlags.Count > 0 ? $" {string.Join(" ", extraFlags)}" : string.Empty;
                commands.Add($"mma g e {entity.EntityName} {entity.PkType} --mapper {mapper}{suffix}");
            }
            else if (MmaSchemaMapper.HasPendingCodeGenUpdate(entity))
            {
                var options = EntityCodeGenOptions.FromServiceMethodsCsv(
                    entity.HasService,
                    entity.HasApi,
                    entity.ServiceMethods);
                pendingCodeGenUpdates.Add(new PendingEntityDto(
                    entity.EntityName,
                    entity.PkType,
                    options.GenerateService,
                    options.EffectiveGenerateApiController,
                    options.GenerateService ? options.GetEnabledMethodNames() : []));
                var extraFlags = options.ToCliFlags();
                var suffix = extraFlags.Count > 0 ? $" {string.Join(" ", extraFlags)}" : string.Empty;
                commands.Add($"# update service/controller: mma g e {entity.EntityName} {entity.PkType} --mapper {mapper}{suffix}");
            }

            foreach (var row in entity.Rows.Where(r => !r.Applied && !r.IsForeignKey && !string.IsNullOrWhiteSpace(r.ColumnName)))
            {
                var colType = string.IsNullOrWhiteSpace(row.DataType) ? PkTypes.STRING : row.DataType!;
                pendingProperties.Add(new PendingPropertyDto(entity.EntityName, row.ColumnName!, colType, row.Nullable));
                commands.Add($"mma g p {entity.EntityName} {row.ColumnName} {colType} {row.Nullable.ToString().ToLowerInvariant()}");
            }
        }

        foreach (var rel in relations)
        {
            if (rel.ParentEntity is null || rel.ChiledEntity is null)
            {
                continue;
            }

            var fkName = $"{rel.ParentEntity.EntityName}Id";
            pendingRelations.Add(new PendingRelationDto(
                rel.ParentEntity.EntityName,
                rel.ChiledEntity.EntityName,
                fkName,
                rel.ParentEntity.PkType));
            commands.Add($"mma g r {rel.ParentEntity.EntityName} {rel.ChiledEntity.EntityName} {fkName} {rel.ParentEntity.PkType}");
        }

        IReadOnlyList<FileChangeRecord>? fileDiffs = null;
        if (Directory.Exists(project.Path) && (pendingEntities.Count > 0 || pendingProperties.Count > 0 || pendingRelations.Count > 0))
        {
            fileDiffs = TryComputeDryRunDiffs(project.Path, mapper, pendingEntities, pendingProperties, pendingRelations);
        }

        return new CodeGenPreviewDto(pendingEntities, pendingProperties, pendingRelations, commands, pendingCodeGenUpdates, fileDiffs);
    }

    private static IReadOnlyList<FileChangeRecord>? TryComputeDryRunDiffs(
        string solutionPath,
        string mapper,
        IReadOnlyList<PendingEntityDto> pendingEntities,
        IReadOnlyList<PendingPropertyDto> pendingProperties,
        IReadOnlyList<PendingRelationDto> pendingRelations)
    {
        try
        {
            BuildHelper.CheckSolutionPath(solutionPath);
            var dryRunWriter = new DryRunCodeGenFileWriter();

            foreach (var entity in pendingEntities)
            {
                var args = new List<string> { "g", "e", entity.EntityName, entity.PkType, Flags.MapperFlag, mapper };
                EntityBuilder.New(args.ToArray(), solutionPath)
                    .WithFileWriter(dryRunWriter)
                    .GenerateModels()
                    .GenerateValidator()
                    .GenerateEntity()
                    .GenerateEntityConfig()
                    .DbContextMapping()
                    .GenerateService()
                    .GenerateController();
            }

            foreach (var prop in pendingProperties)
            {
                PropertiesBuilder.New(["g", "p", prop.EntityName, prop.ColumnName, prop.DataType, prop.Nullable.ToString().ToLowerInvariant()], mapper, solutionPath)
                    .WithFileWriter(dryRunWriter)
                    .UpdateEntityModels()
                    .UpdateEntity()
                    .UpdateEntityConfig();
            }

            foreach (var rel in pendingRelations)
            {
                RelationsBuilder.New(["g", "r", rel.ParentEntity, rel.ChildEntity, rel.ForeignKey, rel.ForeignKeyType], solutionPath)
                    .WithFileWriter(dryRunWriter)
                    .UpdateParentDtos()
                    .UpdateChildDtos()
                    .UpdateParentEntity()
                    .UpdateChildEntity()
                    .UpdateParentEntityConfig();
            }

            return dryRunWriter.GetRecordedChanges();
        }
        catch
        {
            // Best-effort preview diffs: never fail preview if target solution directory is incomplete.
            return null;
        }
    }

    public async Task<CodeGenApplyResultDto> ApplyAsync(
        int projectId,
        CodeGenApplyRequest request,
        CancellationToken cancellationToken)
    {
        var project = await dbContext.Projects
            .FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken)
            ?? throw new MmaCliException("project_not_found", $"Project {projectId} was not found.", exitCode: 66);

        BuildHelper.CheckSolutionPath(project.Path);
        var mapper = BuildHelper.DetectMapper(project.Path);

        var entities = await dbContext.Entities
            .Include(e => e.Rows)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.Id)
            .ToListAsync(cancellationToken);

        var entityIds = entities.Select(e => e.Id).ToHashSet();
        var relations = await dbContext.Relations
            .Include(r => r.ParentEntity)
            .Include(r => r.ChiledEntity)
            .Where(r => !r.Applied && r.ParentId.HasValue && entityIds.Contains(r.ParentId.Value))
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var steps = new List<CodeGenStepLogDto>();
        var allSucceeded = true;

        // 1. Sequentially generate unapplied entities
        foreach (var entity in entities.Where(e => !e.Applied))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var options = EntityCodeGenOptions.FromServiceMethodsCsv(
                    entity.HasService,
                    entity.HasApi,
                    entity.ServiceMethods);
                var args = new List<string> { "g", "e", entity.EntityName, entity.PkType, Flags.MapperFlag, mapper };
                if (request.SplitPartial) args.Add(Flags.SplitPartialFlag);
                args.AddRange(options.ToCliFlags());

                EntityBuilder.New(args.ToArray(), project.Path)
                    .WithCodeGenOptions(options)
                    .GenerateModels()
                    .GenerateValidator()
                    .GenerateEntity()
                    .GenerateEntityConfig()
                    .DbContextMapping()
                    .GenerateService()
                    .GenerateController();

                entity.Applied = true;
                entity.AppliedCodeGenState = options.ToStateKey();
                await dbContext.SaveChangesAsync(cancellationToken);
                steps.Add(new CodeGenStepLogDto("entity", entity.EntityName, true, $"Generated entity '{entity.EntityName}'."));
            }
            catch (Exception ex)
            {
                allSucceeded = false;
                steps.Add(new CodeGenStepLogDto("entity", entity.EntityName, false, ex.Message));
            }
        }

        // 1b. Sequentially apply CodeGen updates (service/controller regeneration) on already-applied entities
        foreach (var entity in entities.Where(MmaSchemaMapper.HasPendingCodeGenUpdate))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var options = EntityCodeGenOptions.FromServiceMethodsCsv(
                    entity.HasService,
                    entity.HasApi,
                    entity.ServiceMethods);
                var args = new List<string> { "g", "e", entity.EntityName, entity.PkType, Flags.MapperFlag, mapper };
                if (request.SplitPartial) args.Add(Flags.SplitPartialFlag);
                args.AddRange(options.ToCliFlags());

                var builder = EntityBuilder.New(args.ToArray(), project.Path)
                    .WithCodeGenOptions(options);

                string message;
                if (options.GenerateService && options.EffectiveGenerateApiController)
                {
                    builder.GenerateService().GenerateController();
                    message = $"Regenerated service and API controller for '{entity.EntityName}'.";
                }
                else if (options.GenerateService)
                {
                    builder.GenerateService();
                    message = $"Regenerated service for '{entity.EntityName}'. API controller disabled (existing controller file left untouched if present).";
                }
                else
                {
                    message = $"Service and API controller disabled for '{entity.EntityName}' (existing generated files left untouched if present).";
                }

                entity.AppliedCodeGenState = options.ToStateKey();
                await dbContext.SaveChangesAsync(cancellationToken);
                steps.Add(new CodeGenStepLogDto("codegen", entity.EntityName, true, message));
            }
            catch (Exception ex)
            {
                allSucceeded = false;
                steps.Add(new CodeGenStepLogDto("codegen", entity.EntityName, false, ex.Message));
            }
        }

        // 2. Sequentially generate unapplied non-FK properties on applied entities
        foreach (var entity in entities.Where(e => e.Applied))
        {
            foreach (var row in entity.Rows.Where(r => !r.Applied && !r.IsForeignKey && !string.IsNullOrWhiteSpace(r.ColumnName)).ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = $"{entity.EntityName}.{row.ColumnName}";
                try
                {
                    var colType = string.IsNullOrWhiteSpace(row.DataType) ? PkTypes.STRING : row.DataType!;
                    string[] args = ["g", "p", entity.EntityName, row.ColumnName!, colType, row.Nullable.ToString().ToLowerInvariant()];

                    PropertiesBuilder.New(args, mapper, project.Path)
                        .UpdateEntityModels()
                        .UpdateEntity()
                        .UpdateEntityConfig();

                    row.Applied = true;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    steps.Add(new CodeGenStepLogDto("property", target, true, $"Generated property '{target}'."));
                }
                catch (Exception ex)
                {
                    allSucceeded = false;
                    steps.Add(new CodeGenStepLogDto("property", target, false, ex.Message));
                }
            }
        }

        // 3. Sequentially generate unapplied relations when both parent & child are applied
        foreach (var rel in relations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rel.ParentEntity is null || rel.ChiledEntity is null)
            {
                continue;
            }

            if (!rel.ParentEntity.Applied || !rel.ChiledEntity.Applied)
            {
                allSucceeded = false;
                steps.Add(new CodeGenStepLogDto(
                    "relation",
                    rel.Name,
                    false,
                    $"Skipped relation '{rel.Name}' because parent or child entity is not yet applied."));
                continue;
            }

            var target = $"{rel.ParentEntity.EntityName} -> {rel.ChiledEntity.EntityName}";
            try
            {
                string[] args =
                [
                    "g", "r",
                    rel.ParentEntity.EntityName,
                    rel.ChiledEntity.EntityName,
                    $"{rel.ParentEntity.EntityName}Id",
                    rel.ParentEntity.PkType,
                ];

                RelationsBuilder.New(args, project.Path)
                    .UpdateParentDtos()
                    .UpdateChildDtos()
                    .UpdateParentEntity()
                    .UpdateChildEntity()
                    .UpdateParentEntityConfig();

                rel.Applied = true;
                await dbContext.SaveChangesAsync(cancellationToken);
                steps.Add(new CodeGenStepLogDto("relation", target, true, $"Generated relation '{target}'."));
            }
            catch (Exception ex)
            {
                allSucceeded = false;
                steps.Add(new CodeGenStepLogDto("relation", target, false, ex.Message));
            }
        }

        // 4. Refresh .mma/project.mma snapshot
        project.UpdatedAtUtc = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.DumpProject(projectId, project.Path);

        // 5. Optional EF Core migration
        if (request.RunEfMigration && allSucceeded)
        {
            var shortName = project.Name.Split('.')[^1];
            var migrationName = string.IsNullOrWhiteSpace(request.MigrationName)
                ? $"{shortName}_{DateTime.UtcNow:yyyyMMddHHmmss}"
                : request.MigrationName.Trim();

            var efResult = await efMigrationRunner.AddMigrationAsync(project.Path, project.Name, migrationName, cancellationToken);
            if (!efResult.Succeeded)
            {
                allSucceeded = false;
            }

            steps.Add(new CodeGenStepLogDto(
                "ef-migration",
                migrationName,
                efResult.Succeeded,
                efResult.Succeeded
                    ? (string.IsNullOrWhiteSpace(efResult.Output) ? $"Created EF migration '{migrationName}'." : efResult.Output)
                    : (efResult.Error ?? "EF Core migration failed.")));
        }

        var syncState = await MmaSchemaMapper.ComputeSyncStateAsync(dbContext, projectId, cancellationToken);
        return new CodeGenApplyResultDto(allSucceeded, steps, syncState);
    }
}
