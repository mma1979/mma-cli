using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Mma.Cli.Bff.Tests;

public sealed class McpEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public McpEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PostApiMcp_ToolsList_IncludesLiveDbIntrospect_AndBlocksSsrf()
    {
        using var listContent = new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""",
            Encoding.UTF8,
            "application/json");
        var listResp = await _client.PostAsync("/api/mcp", listContent, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        using var listDoc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var toolNames = listDoc.RootElement
            .GetProperty("result")
            .GetProperty("tools")
            .EnumerateArray()
            .Select(t => t.GetProperty("name").GetString())
            .ToArray();
        Assert.Contains("db_introspect", toolNames);
        Assert.Equal(4, toolNames.Length);

        using var ssrfContent = new StringContent(
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"db_introspect","arguments":{"provider":"mssql","host":"169.254.169.254","database":"master"}}}""",
            Encoding.UTF8,
            "application/json");
        var ssrfResp = await _client.PostAsync("/api/mcp", ssrfContent, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ssrfResp.StatusCode);

        using var ssrfDoc = JsonDocument.Parse(await ssrfResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(ssrfDoc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
    }
}
