using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Mma.Cli.Bff.CodeGen;
using Mma.Cli.Bff.Projects;
using Mma.Cli.Shared.Solutions;

using System.Net;
using System.Net.Http.Json;

using Xunit;

namespace Mma.Cli.Bff.Tests;

public sealed class MmaCodeGenOrchestratorTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _dataDir;
    private readonly string _workDir;

    public MmaCodeGenOrchestratorTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mma-codegen-tests-{Guid.NewGuid():N}");
        _dataDir = Path.Combine(_tempRoot, "data");
        _workDir = Path.Combine(_tempRoot, "work");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_workDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MMA_CLI_DATA_DIR"] = _dataDir,
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDotnetTemplateRunner>();
                services.AddSingleton<IDotnetTemplateRunner, FakeDotnetTemplateRunner>();
            });
        });

    [Fact]
    public async Task PreviewAndApply_GeneratesEntityAndPropertySequentially_AndMarksApplied()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var createRes = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest("Acme.Inventory", _workDir, "AutoMapper"));
        createRes.EnsureSuccessStatusCode();
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectSummaryDto>())!;

        var schema = new SchemaModelDto(
            Id: $"project-{project.Id}",
            Name: project.Name,
            Engine: "mssql",
            Description: "",
            UpdatedAt: DateTime.UtcNow.ToString("O"),
            Tables:
            [
                new SchemaTableDto(
                    Id: "t_item",
                    Name: "Item",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: new TableCodeGenConfigDto(true, null, true),
                    Color: "emerald",
                    Comment: "",
                    X: 100,
                    Y: 100,
                    Columns:
                    [
                        new SchemaColumnDto("c_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                        new SchemaColumnDto("c_sku", "Sku", "nvarchar(64)", false, false, true, false, "", "", ""),
                    ]),
            ],
            Relations: []);

        var putRes = await client.PutAsJsonAsync($"/api/projects/{project.Id}/schema", schema);
        putRes.EnsureSuccessStatusCode();

        // 1. Preview
        var previewRes = await client.PostAsync($"/api/projects/{project.Id}/generate/preview", null);
        Assert.Equal(HttpStatusCode.OK, previewRes.StatusCode);
        var preview = await previewRes.Content.ReadFromJsonAsync<CodeGenPreviewDto>();
        Assert.NotNull(preview);
        Assert.Single(preview!.PendingEntities);
        Assert.Single(preview.PendingProperties);
        Assert.Contains(preview.EquivalentCommands, c => c.Contains("mma g e Item Guid"));
        Assert.Contains(preview.EquivalentCommands, c => c.Contains("mma g p Item Sku string false"));

        // 2. Apply
        var applyRes = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/generate/apply",
            new CodeGenApplyRequest(RunEfMigration: false));
        Assert.Equal(HttpStatusCode.OK, applyRes.StatusCode);

        var apply = await applyRes.Content.ReadFromJsonAsync<CodeGenApplyResultDto>();
        Assert.NotNull(apply);
        Assert.True(apply!.Succeeded);
        Assert.Equal(1, apply.SyncState.AppliedEntities);
        Assert.Equal(0, apply.SyncState.PendingEntities);
        Assert.Equal(0, apply.SyncState.PendingProperties);

        var entityFile = Path.Combine(project.Path, "Acme.Inventory", "Acme.Inventory.Core", "Database", "Tables", "Item.cs");
        Assert.True(File.Exists(entityFile));
        Assert.Contains("Sku", File.ReadAllText(entityFile));
    }

    [Fact]
    public async Task PreviewAndApply_GeneratesRelationBetweenEntities_AndMarksApplied()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var createRes = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest("Acme.Crm", _workDir, "AutoMapper"));
        createRes.EnsureSuccessStatusCode();
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectSummaryDto>())!;

        var schema = new SchemaModelDto(
            Id: $"project-{project.Id}",
            Name: project.Name,
            Engine: "mssql",
            Description: "",
            UpdatedAt: DateTime.UtcNow.ToString("O"),
            Tables:
            [
                new SchemaTableDto(
                    Id: "t_contact",
                    Name: "Contact",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: new TableCodeGenConfigDto(true, null, true),
                    Color: "emerald",
                    Comment: "",
                    X: 100,
                    Y: 100,
                    Columns:
                    [
                        new SchemaColumnDto("c_contact_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                    ]),
                new SchemaTableDto(
                    Id: "t_contact_type",
                    Name: "ContactType",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: new TableCodeGenConfigDto(true, null, true),
                    Color: "blue",
                    Comment: "",
                    X: 400,
                    Y: 100,
                    Columns:
                    [
                        new SchemaColumnDto("c_type_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                    ]),
            ],
            Relations:
            [
                new SchemaRelationDto(
                    Id: "r_contact_type",
                    Name: "Contact -> ContactType",
                    SourceTableId: "t_contact",
                    SourceColumnId: "c_contact_id",
                    TargetTableId: "t_contact_type",
                    TargetColumnId: "c_type_id",
                    SourceColumnIds: null,
                    TargetColumnIds: null,
                    Cardinality: "1:N",
                    OnDelete: "CASCADE",
                    OnUpdate: "NO ACTION"),
            ]);

        var putRes = await client.PutAsJsonAsync($"/api/projects/{project.Id}/schema", schema);
        putRes.EnsureSuccessStatusCode();

        var applyRes = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/generate/apply",
            new CodeGenApplyRequest(RunEfMigration: false));
        Assert.Equal(HttpStatusCode.OK, applyRes.StatusCode);

        var apply = await applyRes.Content.ReadFromJsonAsync<CodeGenApplyResultDto>();
        Assert.NotNull(apply);
        Assert.True(apply!.Succeeded, string.Join("; ", apply.Steps.Select(s => $"{s.Kind}:{s.Target}:{s.Succeeded}:{s.Message}")));
        Assert.Equal(0, apply.SyncState.PendingRelations);
        Assert.Contains(apply.Steps, s => s.Kind == "relation" && s.Succeeded);
    }

    [Fact]
    public void FilterMmaSystemObjects_RemovesIdentityTablesAndAuditColumns()
    {
        var raw = new IntrospectionResult(
            Database: "AppDb",
            Engine: "mssql",
            Tables:
            [
                new IntrospectionTable(
                    "t_users", "AppUsers", "dbo", "slate", "", 0, 0,
                    [new IntrospectionColumn("u_id", "Id", "uniqueidentifier", true, false, true, false, "", "", "")],
                    []),
                new IntrospectionTable(
                    "t_order", "Orders", "dbo", "blue", "", 0, 0,
                    [
                        new IntrospectionColumn("o_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                        new IntrospectionColumn("o_total", "Total", "decimal(18,2)", false, false, false, false, "", "", ""),
                        new IntrospectionColumn("o_created", "CreatedDate", "datetime2", false, false, false, false, "", "", ""),
                        new IntrospectionColumn("o_deleted", "IsDeleted", "bit", false, false, false, false, "", "", ""),
                    ],
                    []),
            ],
            Relations: [],
            Warnings: []);

        var filtered = DatabaseIntrospectionService.FilterMmaSystemObjects(raw);

        var table = Assert.Single(filtered.Tables);
        Assert.Equal("Orders", table.Name);
        Assert.Equal(2, table.Columns.Count);
        Assert.DoesNotContain(table.Columns, c => c.Name is "CreatedDate" or "IsDeleted");
    }

    [Fact]
    public async Task PreviewAndApply_HonorsTableCodeGenOptions_ServiceMethodsAndApiToggle()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var createRes = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest("Acme.Studio", _workDir, "AutoMapper"));
        createRes.EnsureSuccessStatusCode();
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectSummaryDto>())!;

        var schema = new SchemaModelDto(
            Id: $"project-{project.Id}",
            Name: project.Name,
            Engine: "mssql",
            Description: "",
            UpdatedAt: DateTime.UtcNow.ToString("O"),
            Tables:
            [
                new SchemaTableDto(
                    Id: "t_ledger",
                    Name: "Ledger",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: new TableCodeGenConfigDto(false, null, false),
                    Color: "slate",
                    Comment: "",
                    X: 100,
                    Y: 100,
                    Columns:
                    [
                        new SchemaColumnDto("c_ledger_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                    ]),
                new SchemaTableDto(
                    Id: "t_invoice",
                    Name: "Invoice",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: new TableCodeGenConfigDto(
                        AddService: true,
                        ServiceMethods: new Dictionary<string, bool>
                        {
                            ["getAll"] = true,
                            ["select"] = false,
                            ["find"] = true,
                            ["add"] = true,
                            ["update"] = false,
                            ["delete"] = false,
                        },
                        AddApiController: true),
                    Color: "blue",
                    Comment: "",
                    X: 400,
                    Y: 100,
                    Columns:
                    [
                        new SchemaColumnDto("c_inv_id", "Id", "bigint", true, false, true, true, "", "", ""),
                    ]),
                new SchemaTableDto(
                    Id: "t_note",
                    Name: "AuditNote",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: new TableCodeGenConfigDto(true, null, false),
                    Color: "amber",
                    Comment: "",
                    X: 700,
                    Y: 100,
                    Columns:
                    [
                        new SchemaColumnDto("c_note_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                    ]),
            ],
            Relations: []);

        var putRes = await client.PutAsJsonAsync($"/api/projects/{project.Id}/schema", schema);
        putRes.EnsureSuccessStatusCode();

        // Preview reflects CodeGen flags
        var previewRes = await client.PostAsync($"/api/projects/{project.Id}/generate/preview", null);
        previewRes.EnsureSuccessStatusCode();
        var preview = (await previewRes.Content.ReadFromJsonAsync<CodeGenPreviewDto>())!;

        Assert.Contains(preview.EquivalentCommands, c => c.Contains("mma g e Ledger Guid") && c.Contains("--no-service"));
        Assert.Contains(preview.EquivalentCommands, c => c.Contains("mma g e Invoice long") && c.Contains("--methods getAll,find,add"));
        Assert.Contains(preview.EquivalentCommands, c => c.Contains("mma g e AuditNote Guid") && c.Contains("--no-api"));

        var invoicePreview = Assert.Single(preview.PendingEntities, e => e.EntityName == "Invoice");
        Assert.True(invoicePreview.HasService);
        Assert.True(invoicePreview.HasApi);
        Assert.Equal(["getAll", "find", "add"], invoicePreview.ServiceMethods);

        // Apply honors CodeGen flags on disk
        var applyRes = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/generate/apply",
            new CodeGenApplyRequest(RunEfMigration: false));
        applyRes.EnsureSuccessStatusCode();
        var apply = (await applyRes.Content.ReadFromJsonAsync<CodeGenApplyResultDto>())!;
        Assert.True(apply.Succeeded);

        var projectsPath = Path.Combine(project.Path, "Acme.Studio");
        Assert.False(File.Exists(Path.Combine(projectsPath, "Acme.Studio.Services", "LedgerService.cs")));
        Assert.False(File.Exists(Path.Combine(projectsPath, "Acme.Studio.AppApi", "Controllers", "v1", "LedgersController.cs")));

        var invoiceServicePath = Path.Combine(projectsPath, "Acme.Studio.Services", "InvoiceService.cs");
        var invoiceControllerPath = Path.Combine(projectsPath, "Acme.Studio.AppApi", "Controllers", "v1", "InvoicesController.cs");
        Assert.True(File.Exists(invoiceServicePath));
        Assert.True(File.Exists(invoiceControllerPath));

        var invoiceServiceText = File.ReadAllText(invoiceServicePath);
        Assert.Contains("All(QueryViewModel query)", invoiceServiceText);
        Assert.Contains("Find(long id)", invoiceServiceText);
        Assert.Contains("Add(InvoiceModifyModel model)", invoiceServiceText);
        Assert.DoesNotContain("Select(QueryViewModel query)", invoiceServiceText);
        Assert.DoesNotContain("Update(InvoiceModifyModel model)", invoiceServiceText);
        Assert.DoesNotContain("Delete(long id)", invoiceServiceText);

        var invoiceControllerText = File.ReadAllText(invoiceControllerPath);
        Assert.Contains("GetAll(", invoiceControllerText);
        Assert.Contains("GetOne(", invoiceControllerText);
        Assert.Contains("PostInvoice(", invoiceControllerText);
        Assert.DoesNotContain("PutInvoice(", invoiceControllerText);
        Assert.DoesNotContain("DeleteInvoice(", invoiceControllerText);

        Assert.True(File.Exists(Path.Combine(projectsPath, "Acme.Studio.Services", "AuditNoteService.cs")));
        Assert.False(File.Exists(Path.Combine(projectsPath, "Acme.Studio.AppApi", "Controllers", "v1", "AuditNotesController.cs")));
    }

    [Fact]
    public void ResolveMigrationPaths_SupportsBothFlatAndLegacyNestedLayouts()
    {
        // Flat .slnx layout
        var flatRoot = Path.Combine(_workDir, "FlatSolution");
        Directory.CreateDirectory(Path.Combine(flatRoot, "FlatSolution.EntityFramework"));
        Directory.CreateDirectory(Path.Combine(flatRoot, "FlatSolution.AppApi"));

        var (flatProjectsPath, flatEfPath, flatApiPath) = EfMigrationRunner.ResolveMigrationPaths(flatRoot, "FlatSolution");
        Assert.Equal(flatRoot, flatProjectsPath);
        Assert.Equal(Path.Combine(flatRoot, "FlatSolution.EntityFramework"), flatEfPath);
        Assert.Equal(Path.Combine(flatRoot, "FlatSolution.AppApi"), flatApiPath);

        // Legacy nested layout
        var nestedRoot = Path.Combine(_workDir, "NestedSolution");
        Directory.CreateDirectory(Path.Combine(nestedRoot, "NestedSolution", "NestedSolution.EntityFramework"));
        Directory.CreateDirectory(Path.Combine(nestedRoot, "NestedSolution", "NestedSolution.AppApi"));

        var (nestedProjectsPath, nestedEfPath, nestedApiPath) = EfMigrationRunner.ResolveMigrationPaths(nestedRoot, "NestedSolution");
        Assert.Equal(Path.Combine(nestedRoot, "NestedSolution"), nestedProjectsPath);
        Assert.Equal(Path.Combine(nestedRoot, "NestedSolution", "NestedSolution.EntityFramework"), nestedEfPath);
        Assert.Equal(Path.Combine(nestedRoot, "NestedSolution", "NestedSolution.AppApi"), nestedApiPath);
    }

    [Fact]
    public async Task AppliedEntity_CodeGenChanges_AreDetectedPreviewedAndRegenerated()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var createRes = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest("Acme.Studio", _workDir, "AutoMapper"));
        createRes.EnsureSuccessStatusCode();
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectSummaryDto>())!;

        SchemaModelDto BuildSchema(TableCodeGenConfigDto? codeGen) => new(
            Id: $"project-{project.Id}",
            Name: project.Name,
            Engine: "mssql",
            Description: "",
            UpdatedAt: DateTime.UtcNow.ToString("O"),
            Tables:
            [
                new SchemaTableDto(
                    Id: "t_widget",
                    Name: "Widget",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: codeGen,
                    Color: "blue",
                    Comment: "",
                    X: 100,
                    Y: 100,
                    Columns:
                    [
                        new SchemaColumnDto("c_widget_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                    ]),
            ],
            Relations: []);

        // 1. Initial apply with Service & API disabled
        var put1 = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/schema",
            BuildSchema(new TableCodeGenConfigDto(false, null, false)));
        put1.EnsureSuccessStatusCode();

        var apply1Res = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/generate/apply",
            new CodeGenApplyRequest(RunEfMigration: false));
        apply1Res.EnsureSuccessStatusCode();
        var apply1 = (await apply1Res.Content.ReadFromJsonAsync<CodeGenApplyResultDto>())!;
        Assert.True(apply1.Succeeded);
        Assert.Equal(0, apply1.SyncState.PendingCodeGenUpdates);

        var projectsPath = Path.Combine(project.Path, "Acme.Studio");
        var servicePath = Path.Combine(projectsPath, "Acme.Studio.Services", "WidgetService.cs");
        var controllerPath = Path.Combine(projectsPath, "Acme.Studio.AppApi", "Controllers", "v1", "WidgetsController.cs");
        Assert.False(File.Exists(servicePath));
        Assert.False(File.Exists(controllerPath));

        // 2. Enable Service (subset of methods) + API Controller on already-applied entity
        var put2 = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/schema",
            BuildSchema(new TableCodeGenConfigDto(
                AddService: true,
                ServiceMethods: new Dictionary<string, bool>
                {
                    ["getAll"] = true,
                    ["select"] = false,
                    ["find"] = true,
                    ["add"] = false,
                    ["update"] = false,
                    ["delete"] = false,
                },
                AddApiController: true)));
        put2.EnsureSuccessStatusCode();
        var save2 = (await put2.Content.ReadFromJsonAsync<SaveSchemaResponseDto>())!;
        Assert.Equal(1, save2.SyncState.PendingCodeGenUpdates);
        Assert.True(Assert.Single(save2.SyncState.Entities).PendingCodeGenUpdate);

        // Preview shows PendingCodeGenUpdates, not PendingEntities
        var previewRes = await client.PostAsync($"/api/projects/{project.Id}/generate/preview", null);
        previewRes.EnsureSuccessStatusCode();
        var preview = (await previewRes.Content.ReadFromJsonAsync<CodeGenPreviewDto>())!;
        Assert.Empty(preview.PendingEntities);
        var update = Assert.Single(preview.PendingCodeGenUpdates!);
        Assert.Equal("Widget", update.EntityName);
        Assert.True(update.HasService);
        Assert.True(update.HasApi);
        Assert.Equal(["getAll", "find"], update.ServiceMethods);

        // Apply regenerates Service + Controller and clears pending update
        var apply2Res = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/generate/apply",
            new CodeGenApplyRequest(RunEfMigration: false));
        apply2Res.EnsureSuccessStatusCode();
        var apply2 = (await apply2Res.Content.ReadFromJsonAsync<CodeGenApplyResultDto>())!;
        Assert.True(apply2.Succeeded);
        Assert.Equal(0, apply2.SyncState.PendingCodeGenUpdates);
        Assert.Contains(apply2.Steps, s => s.Kind == "codegen" && s.Target == "Widget" && s.Succeeded);

        Assert.True(File.Exists(servicePath));
        Assert.True(File.Exists(controllerPath));
        var serviceText = File.ReadAllText(servicePath);
        Assert.Contains("All(QueryViewModel query)", serviceText);
        Assert.Contains("Find(Guid id)", serviceText);
        Assert.DoesNotContain("Delete(Guid id)", serviceText);

        // 3. Disabling Service on applied entity is tracked & applied non-destructively
        var put3 = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/schema",
            BuildSchema(new TableCodeGenConfigDto(false, null, false)));
        put3.EnsureSuccessStatusCode();
        var save3 = (await put3.Content.ReadFromJsonAsync<SaveSchemaResponseDto>())!;
        Assert.Equal(1, save3.SyncState.PendingCodeGenUpdates);

        var apply3Res = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/generate/apply",
            new CodeGenApplyRequest(RunEfMigration: false));
        apply3Res.EnsureSuccessStatusCode();
        var apply3 = (await apply3Res.Content.ReadFromJsonAsync<CodeGenApplyResultDto>())!;
        Assert.True(apply3.Succeeded);
        Assert.Equal(0, apply3.SyncState.PendingCodeGenUpdates);
        Assert.True(File.Exists(servicePath));
        Assert.True(File.Exists(controllerPath));
    }

    [Fact]
    public async Task GetProjectSchema_HydratesNullCodeGenFromSqliteEntities()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var createRes = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest("Acme.Legacy", _workDir, "AutoMapper"));
        createRes.EnsureSuccessStatusCode();
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectSummaryDto>())!;

        var legacySchema = new SchemaModelDto(
            Id: $"project-{project.Id}",
            Name: project.Name,
            Engine: "mssql",
            Description: "",
            UpdatedAt: DateTime.UtcNow.ToString("O"),
            Tables:
            [
                new SchemaTableDto(
                    Id: "t_order",
                    Name: "Order",
                    Schema: "dbo",
                    StorageEngine: null,
                    Charset: null,
                    CodeGen: null,
                    Color: "blue",
                    Comment: "",
                    X: 80,
                    Y: 80,
                    Columns:
                    [
                        new SchemaColumnDto("c_order_id", "Id", "uniqueidentifier", true, false, true, false, "", "", ""),
                    ]),
            ],
            Relations: []);

        var putRes = await client.PutAsJsonAsync($"/api/projects/{project.Id}/schema", legacySchema);
        putRes.EnsureSuccessStatusCode();

        var getRes = await client.GetAsync($"/api/projects/{project.Id}/schema");
        getRes.EnsureSuccessStatusCode();
        var loaded = (await getRes.Content.ReadFromJsonAsync<ProjectSchemaResponseDto>())!;
        var table = Assert.Single(loaded.Schema.Tables);
        Assert.NotNull(table.CodeGen);
        Assert.True(table.CodeGen!.AddService);
        Assert.True(table.CodeGen.AddApiController);
        Assert.Equal(6, table.CodeGen.ServiceMethods?.Count);
        Assert.All(table.CodeGen.ServiceMethods!.Values, Assert.True);
    }
}
