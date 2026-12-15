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
    public async Task ToolsList_ExposesExactlyFourConsolidatedTools()
    {
        var server = new MmaMcpServer(_slnDir, "10.4.0");
        var resp = await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", TestContext.Current.CancellationToken);

        Assert.NotNull(resp);
        var tools = resp!["result"]!["tools"]!.AsArray();
        Assert.Equal(4, tools.Count);
        var names = tools.Select(t => t!["name"]!.GetValue<string>()).ToArray();
        Assert.Equal(["schema_inspect", "schema_diff_preview", "codegen_apply", "db_introspect"], names);
    }

    [Fact]
    public async Task SchemaInspect_DiffPreview_AndCodeGenApply_WorkEndToEndOverStdio()
    {
        var server = new MmaMcpServer(_slnDir, "10.4.0");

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

        // 3. Apply writes Order.g.cs + Order.cs
        var applyResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"codegen_apply","arguments":{"action":"add_entity","entityName":"Order","splitPartial":true}}}""",
            TestContext.Current.CancellationToken);
        Assert.False(applyResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.True(File.Exists(Path.Combine(_slnDir, "Acme.McpDemo.Core", "Database", "Tables", "Order.g.cs")));
        Assert.True(File.Exists(Path.Combine(_slnDir, "Acme.McpDemo.Core", "Database", "Tables", "Order.cs")));
    }

    [Fact]
    public async Task DbIntrospect_BlocksCloudMetadataIp_AndRespectsNoLocalDb()
    {
        var server = new MmaMcpServer(_slnDir, "10.4.0", noLocalDb: true);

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
    }
}
