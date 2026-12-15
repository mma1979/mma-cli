using Mma.Cli.Shared.Mcp;
using System.Text.Json;
using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class MmaMcpServerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _slnDir;

    public MmaMcpServerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mma-mcp-tests-{Guid.NewGuid():N}");
        _slnDir = Path.Combine(_tempRoot, "Acme.McpDemo");
        Directory.CreateDirectory(Path.Combine(_slnDir, "Acme.McpDemo.Core"));
        Directory.CreateDirectory(Path.Combine(_slnDir, "Acme.McpDemo.EntityFramework"));
        Directory.CreateDirectory(Path.Combine(_slnDir, "Acme.McpDemo.Services"));
        Directory.CreateDirectory(Path.Combine(_slnDir, "Acme.McpDemo.AppApi", "Controllers", "v1"));
        Directory.CreateDirectory(Path.Combine(_slnDir, ".mma"));

        File.WriteAllText(Path.Combine(_slnDir, "Acme.McpDemo.slnx"), "<Solution />");
        File.WriteAllText(Path.Combine(_slnDir, "Acme.McpDemo.Core", "MapsterConfig.cs"),
            "namespace Acme.McpDemo.Core; public sealed class MapsterConfig : IRegister { public void Register(TypeAdapterConfig config) {} }");
        File.WriteAllText(Path.Combine(_slnDir, "Acme.McpDemo.EntityFramework", "ApplicationDbContext.cs"),
            "namespace Acme.McpDemo.EntityFramework; public class ApplicationDbContext { protected override void OnModelCreating(ModelBuilder modelBuilder) { base.OnModelCreating(modelBuilder); } }");
        File.WriteAllText(Path.Combine(_slnDir, "Acme.McpDemo.Services", "ServicesDI.cs"),
            "namespace Acme.McpDemo.Services; public static class ServicesDI { public static WebApplicationBuilder AddSolutionServices(this WebApplicationBuilder builder) { return builder; } }");
        File.WriteAllText(Path.Combine(_slnDir, ".mma", "schema.json"),
            """{"id":"s1","name":"Acme.McpDemo","engine":"mssql","description":"","updatedAt":"2026-12-15T00:00:00Z","tables":[],"relations":[]}""");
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

    [Fact]
    public async Task ToolsList_OmitsDbIntrospectWithoutHandler_AndIncludesItWithHandler()
    {
        var serverWithoutHandler = new MmaMcpServer(_slnDir, "11.0.0");
        var resp3 = await serverWithoutHandler.HandleMessageAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", TestContext.Current.CancellationToken);

        Assert.NotNull(resp3);
        var tools3 = resp3!["result"]!["tools"]!.AsArray();
        Assert.Equal(3, tools3.Count);
        Assert.Equal(["schema_inspect", "schema_diff_preview", "codegen_apply"], tools3.Select(t => t!["name"]!.GetValue<string>()).ToArray());

        var serverWithHandler = new MmaMcpServer(_slnDir, "11.0.0", introspectHandler: (_, _, _) => Task.FromResult<object>(new { ok = true }));
        var resp4 = await serverWithHandler.HandleMessageAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", TestContext.Current.CancellationToken);

        Assert.NotNull(resp4);
        var tools4 = resp4!["result"]!["tools"]!.AsArray();
        Assert.Equal(4, tools4.Count);
        Assert.Equal(["schema_inspect", "schema_diff_preview", "codegen_apply", "db_introspect"], tools4.Select(t => t!["name"]!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task SchemaInspect_DiffPreview_AndCodeGenApply_WorkEndToEndOverStdio()
    {
        var server = new MmaMcpServer(_slnDir, "11.0.0");

        // 1. Inspect
        var inspectResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"schema_inspect","arguments":{}}}""",
            TestContext.Current.CancellationToken);
        Assert.False(inspectResp!["result"]!["isError"]!.GetValue<bool>());

        // 2. Dry-run preview must NOT write Order.g.cs
        var previewResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"schema_diff_preview","arguments":{"action":"add_entity","entityName":"Order","splitPartial":true}}}""",
            TestContext.Current.CancellationToken);
        Assert.False(previewResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.False(File.Exists(Path.Combine(_slnDir, "Acme.McpDemo.Core", "Database", "Tables", "Order.g.cs")));

        // 3. Apply writes Order.g.cs + Order.cs and Customer.g.cs + Customer.cs
        var applyResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"codegen_apply","arguments":{"action":"add_entity","entityName":"Order","splitPartial":true}}}""",
            TestContext.Current.CancellationToken);
        Assert.False(applyResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.True(File.Exists(Path.Combine(_slnDir, "Acme.McpDemo.Core", "Database", "Tables", "Order.g.cs")));
        Assert.True(File.Exists(Path.Combine(_slnDir, "Acme.McpDemo.Core", "Database", "Tables", "Order.cs")));

        var applyCustomer = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"codegen_apply","arguments":{"action":"add_entity","entityName":"Customer","splitPartial":true}}}""",
            TestContext.Current.CancellationToken);
        Assert.False(applyCustomer!["result"]!["isError"]!.GetValue<bool>());

        // 4. Add relation in --split-partial mode updates CustomerConfig.g.cs without throwing
        var relResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"codegen_apply","arguments":{"action":"add_relation","parentEntity":"Customer","childEntity":"Order","foreignKey":"CustomerId","fkDataType":"Guid"}}}""",
            TestContext.Current.CancellationToken);
        Assert.False(relResp!["result"]!["isError"]!.GetValue<bool>());
        var customerConfigG = File.ReadAllText(Path.Combine(_slnDir, "Acme.McpDemo.EntityFramework", "EntityConfigurations", "CustomerConfig.g.cs"));
        Assert.Contains("HasForeignKey(e => e.CustomerId)", customerConfigG);
    }

    [Fact]
    public async Task CodeGenApply_PreservesMmaCliExceptionCodeAndRecoveryHint()
    {
        var emptyDir = Path.Combine(_tempRoot, "not-a-solution");
        Directory.CreateDirectory(emptyDir);
        var server = new MmaMcpServer(emptyDir, "11.0.0");

        var resp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"codegen_apply","arguments":{"action":"add_entity","entityName":"Order"}}}""",
            TestContext.Current.CancellationToken);

        Assert.True(resp!["result"]!["isError"]!.GetValue<bool>());
        var text = resp["result"]!["content"]![0]!["text"]!.GetValue<string>();
        using var errDoc = JsonDocument.Parse(text);
        Assert.Equal("invalid_solution_path", errDoc.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(errDoc.RootElement.GetProperty("hint").GetString()));
    }

    [Fact]
    public async Task DbIntrospect_BlocksCloudMetadataIp_AndRespectsNoLocalDb()
    {
        var server = new MmaMcpServer(_slnDir, "11.0.0", noLocalDb: true);

        var metadataResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"db_introspect","arguments":{"provider":"mssql","host":"169.254.169.254","database":"master"}}}""",
            TestContext.Current.CancellationToken);
        Assert.True(metadataResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("SSRF", metadataResp["result"]!["content"]![0]!["text"]!.GetValue<string>());

        var loopbackResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"db_introspect","arguments":{"provider":"postgresql","host":"127.0.0.1","database":"postgres"}}}""",
            TestContext.Current.CancellationToken);
        Assert.True(loopbackResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("--no-local-db", loopbackResp["result"]!["content"]![0]!["text"]!.GetValue<string>());

        var mappedMetadataResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"db_introspect","arguments":{"provider":"postgresql","host":"::ffff:169.254.169.254","database":"postgres"}}}""",
            TestContext.Current.CancellationToken);
        Assert.True(mappedMetadataResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("SSRF", mappedMetadataResp["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task ResourcesListAndRead_ExposeSchemaAndConventions()
    {
        var server = new MmaMcpServer(_slnDir, "11.0.0");

        var listResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":8,"method":"resources/list"}""",
            TestContext.Current.CancellationToken);
        var resources = listResp!["result"]!["resources"]!.AsArray();
        Assert.Equal(2, resources.Count);
        Assert.Equal(["mma://schema", "mma://conventions"], resources.Select(r => r!["uri"]!.GetValue<string>()).ToArray());

        var readResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":9,"method":"resources/read","params":{"uri":"mma://conventions"}}""",
            TestContext.Current.CancellationToken);
        var contentText = readResp!["result"]!["contents"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("Mapster", contentText);
        Assert.Contains("*.g.cs", contentText);
    }
}
