using System.Text.Json;
using Mma.Cli.Shared.Mcp;

namespace Mma.Cli.Bff.Mcp;

public static class McpEndpoints
{
    public static void MapMcpEndpoints(this WebApplication app)
    {
        app.MapPost("/api/mcp", async (
            HttpContext context,
            IDatabaseTargetPolicy targetPolicy,
            IDatabaseIntrospectionService introspectionService,
            IConfiguration config) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var rawJson = await reader.ReadToEndAsync(context.RequestAborted);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return Results.BadRequest(new { error = "Empty JSON-RPC payload." });
            }

            var initialPath = config["MMA_INITIAL_PATH"] ?? Environment.GetEnvironmentVariable("MMA_INITIAL_PATH");
            var noLocalDb = config.GetValue<bool>("Introspection:NoLocalDb");
            var origin = context.Request.Headers.Origin.ToString();
            var requestHost = context.Request.Host.Host;

            var server = new MmaMcpServer(
                defaultSolutionPath: initialPath,
                serverVersion: "11.1.0",
                noLocalDb: noLocalDb,
                introspectHandler: async (args, _, ct) =>
                {
                    var engine = args.GetProperty("provider").GetString() ?? string.Empty;
                    var host = args.GetProperty("host").GetString() ?? string.Empty;
                    var database = args.GetProperty("database").GetString() ?? string.Empty;
                    var port = args.TryGetProperty("port", out var pEl) && pEl.ValueKind == JsonValueKind.Number
                        ? pEl.GetInt32()
                        : engine switch
                        {
                            "postgresql" => 5432,
                            "mysql" => 3306,
                            _ => 1433
                        };
                    var username = args.TryGetProperty("username", out var uEl) && uEl.ValueKind == JsonValueKind.String
                        ? uEl.GetString() ?? string.Empty
                        : string.Empty;
                    var password = args.TryGetProperty("password", out var pwEl) && pwEl.ValueKind == JsonValueKind.String
                        ? pwEl.GetString()
                        : null;
                    var excludeMma = args.TryGetProperty("excludeMmaSystemTables", out var exEl) &&
                        (exEl.ValueKind == JsonValueKind.True || exEl.ValueKind == JsonValueKind.False) &&
                        exEl.GetBoolean();

                    var validatedTarget = await targetPolicy.ValidateAndResolveAsync(host, port, origin, requestHost, ct);
                    var request = new IntrospectionRequest
                    {
                        Engine = engine,
                        Host = host,
                        Port = port,
                        Database = database,
                        Username = username,
                        Password = password,
                        Ssl = true,
                        ExcludeMmaSystemTables = excludeMma
                    };

                    return await introspectionService.IntrospectAsync(request, validatedTarget, ct);
                });

            var response = await server.HandleMessageAsync(rawJson, context.RequestAborted);
            if (response is null)
            {
                return Results.NoContent();
            }

            return Results.Content(response.ToJsonString(), "application/json");
        });
    }
}
