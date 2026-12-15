using Mma.Cli.Shared.Builders;
using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;
using Mma.Cli.Shared.IO;
using Mma.Cli.Shared.Reporting;
using Mma.Cli.Shared.Schema;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mma.Cli.Shared.Mcp;

public sealed class MmaMcpServer
{
    private readonly string _defaultSolutionPath;
    private readonly string _serverVersion;
    private readonly bool _noLocalDb;
    private readonly Func<JsonElement, bool, CancellationToken, Task<object>>? _introspectHandler;

    public MmaMcpServer(
        string? defaultSolutionPath = null,
        string serverVersion = "11.0.0",
        bool noLocalDb = false,
        Func<JsonElement, bool, CancellationToken, Task<object>>? introspectHandler = null)
    {
        _defaultSolutionPath = string.IsNullOrWhiteSpace(defaultSolutionPath)
            ? Directory.GetCurrentDirectory()
            : Path.GetFullPath(defaultSolutionPath);
        _serverVersion = serverVersion;
        _noLocalDb = noLocalDb;
        _introspectHandler = introspectHandler;
    }

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken cancellationToken = default)
    {
        using var jsonScope = CliOutputContext.BeginJsonScope();

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await input.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var response = await HandleMessageAsync(line, cancellationToken);
            if (response is not null)
            {
                await output.WriteLineAsync(response.ToJsonString());
                await output.FlushAsync(cancellationToken);
            }
        }
    }

    public async Task<JsonObject?> HandleMessageAsync(string rawJson, CancellationToken cancellationToken = default)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            return CreateError(null, -32700, $"Parse error: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            JsonNode? id = root.TryGetProperty("id", out var idEl) ? JsonNode.Parse(idEl.GetRawText()) : null;
            var method = root.TryGetProperty("method", out var mEl) ? mEl.GetString() : null;

            if (string.IsNullOrWhiteSpace(method))
            {
                return id is null ? null : CreateError(id, -32600, "Invalid Request: missing method.");
            }

            // Notifications have no id and expect no response
            if (id is null && method.StartsWith("notifications/", StringComparison.Ordinal))
            {
                return null;
            }

            return method switch
            {
                "initialize" => CreateResult(id, new JsonObject
                {
                    ["protocolVersion"] = "2024-11-05",
                    ["capabilities"] = new JsonObject
                    {
                        ["tools"] = new JsonObject()
                    },
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = "mma-cli",
                        ["version"] = _serverVersion
                    }
                }),
                "ping" => CreateResult(id, new JsonObject()),
                "tools/list" => CreateResult(id, new JsonObject
                {
                    ["tools"] = BuildToolDefinitions()
                }),
                "tools/call" => await HandleToolCallAsync(id, root, cancellationToken),
                _ => CreateError(id, -32601, $"Method not found: {method}")
            };
        }
    }

    private async Task<JsonObject> HandleToolCallAsync(JsonNode? id, JsonElement root, CancellationToken cancellationToken)
    {
        if (!root.TryGetProperty("params", out var @params) ||
            !@params.TryGetProperty("name", out var nameEl) ||
            string.IsNullOrWhiteSpace(nameEl.GetString()))
        {
            return CreateError(id, -32602, "Invalid params: missing tool name.");
        }

        var toolName = nameEl.GetString()!;
        var args = @params.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind == JsonValueKind.Object
            ? argsEl
            : default;

        using var callJsonScope = CliOutputContext.BeginJsonScope();

        try
        {
            object payload = toolName switch
            {
                "schema_inspect" => ExecuteSchemaInspect(args),
                "schema_diff_preview" => ExecuteCodeGen(args, dryRun: true),
                "codegen_apply" => ExecuteCodeGen(args, dryRun: false),
                "db_introspect" => await ExecuteDbIntrospectAsync(args, cancellationToken),
                _ => throw new InvalidOperationException($"Unknown tool '{toolName}'.")
            };

            var text = JsonSerializer.Serialize(payload, CliOutputContext.SerializerOptions);
            return CreateResult(id, new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = text
                    }
                },
                ["isError"] = false
            });
        }
        catch (MmaCliException ex)
        {
            var errPayload = JsonSerializer.Serialize(
                new
                {
                    ok = false,
                    code = ex.Code,
                    error = ex.Message,
                    hint = CliOutputContext.ResolveErrorHint(ex.Code)
                },
                CliOutputContext.SerializerOptions);
            return CreateResult(id, new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = errPayload
                    }
                },
                ["isError"] = true
            });
        }
        catch (Exception ex)
        {
            var errPayload = JsonSerializer.Serialize(new { ok = false, error = ex.Message }, CliOutputContext.SerializerOptions);
            return CreateResult(id, new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = errPayload
                    }
                },
                ["isError"] = true
            });
        }
    }

    private object ExecuteSchemaInspect(JsonElement args)
    {
        var slnPath = ResolveSolutionPath(args);
        var mapper = Directory.Exists(slnPath) ? BuildHelper.DetectMapper(slnPath) : Mappers.AutoMapper;
        var schemaPath = Path.Combine(slnPath, ".mma", "schema.json");
        var validation = SchemaValidator.ValidateFile(schemaPath);

        return new
        {
            ok = validation.IsValid,
            solutionPath = slnPath,
            mapper,
            schemaPath,
            validation
        };
    }

    private CliOutputEnvelope ExecuteCodeGen(JsonElement args, bool dryRun)
    {
        var slnPath = ResolveSolutionPath(args);
        var action = GetRequiredString(args, "action").ToLowerInvariant();
        var splitPartial = GetOptionalBool(args, "splitPartial", false);
        ICodeGenFileWriter writer = dryRun ? new DryRunCodeGenFileWriter() : new DiskCodeGenFileWriter();
        var mapper = BuildHelper.DetectMapper(slnPath);

        switch (action)
        {
            case "add_entity":
                var entityName = GetRequiredString(args, "entityName");
                var pkType = GetOptionalString(args, "pkType") ?? PkTypes.GUID;
                var entityArgs = new List<string> { "g", "e", entityName, pkType, Flags.MapperFlag, mapper };
                if (splitPartial) entityArgs.Add(Flags.SplitPartialFlag);

                EntityBuilder.New(entityArgs.ToArray(), slnPath)
                    .WithFileWriter(writer)
                    .GenerateModels()
                    .GenerateValidator()
                    .GenerateEntity()
                    .GenerateEntityConfig()
                    .DbContextMapping()
                    .GenerateService()
                    .GenerateController();
                break;

            case "add_property":
                var propEntity = GetRequiredString(args, "entityName");
                var propName = GetRequiredString(args, "propertyName");
                var dataType = GetOptionalString(args, "dataType") ?? PkTypes.STRING;
                var isNullable = GetOptionalBool(args, "isNullable", false);

                PropertiesBuilder.New(["g", "p", propEntity, propName, dataType, isNullable.ToString().ToLowerInvariant()], mapper, slnPath)
                    .WithFileWriter(writer)
                    .UpdateEntityModels()
                    .UpdateEntity()
                    .UpdateEntityConfig();
                break;

            case "add_relation":
                var parent = GetRequiredString(args, "parentEntity");
                var child = GetRequiredString(args, "childEntity");
                var fk = GetRequiredString(args, "foreignKey");
                var fkType = GetOptionalString(args, "fkDataType") ?? PkTypes.GUID;

                RelationsBuilder.New(["g", "r", parent, child, fk, fkType], slnPath)
                    .WithFileWriter(writer)
                    .UpdateParentDtos()
                    .UpdateChildDtos()
                    .UpdateParentEntity()
                    .UpdateChildEntity()
                    .UpdateParentEntityConfig();
                break;

            default:
                throw new ArgumentException($"Unsupported action '{action}'. Expected add_entity | add_property | add_relation.");
        }

        return new CliOutputEnvelope(
            Ok: true,
            Command: $"mcp:{action}",
            DryRun: dryRun,
            SolutionPath: slnPath,
            Mapper: mapper,
            Changes: writer.GetRecordedChanges(),
            Warnings: CliOutputContext.GetWarnings());
    }

    private async Task<object> ExecuteDbIntrospectAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var host = GetRequiredString(args, "host");
        if (IsBlockedCloudMetadataHost(host))
        {
            throw new UnauthorizedAccessException($"Target host '{host}' is blocked by SSRF policy.");
        }

        if (_noLocalDb && IsLoopbackHost(host))
        {
            throw new UnauthorizedAccessException($"Loopback target '{host}' is disabled by --no-local-db.");
        }

        if (_introspectHandler is null)
        {
            throw new InvalidOperationException("Live database introspection requires an active BFF/provider handler. Launch `mma ui` or attach an introspection provider.");
        }

        return await _introspectHandler(args, _noLocalDb, cancellationToken);
    }

    private static bool IsBlockedCloudMetadataHost(string host)
    {
        var normalized = host.Trim().ToLowerInvariant();
        return normalized is "169.254.169.254" or "metadata.google.internal" or "metadata.azure.com" or "fd00:ec2::254";
    }

    private static bool IsLoopbackHost(string host)
    {
        var normalized = host.Trim().ToLowerInvariant();
        return normalized is "localhost" or "127.0.0.1" or "::1" or "." or "(local)";
    }

    private string ResolveSolutionPath(JsonElement args)
    {
        var explicitPath = GetOptionalString(args, "solutionPath");
        return string.IsNullOrWhiteSpace(explicitPath) ? _defaultSolutionPath : Path.GetFullPath(explicitPath);
    }

    private static string GetRequiredString(JsonElement args, string name)
    {
        var val = GetOptionalString(args, name);
        if (string.IsNullOrWhiteSpace(val))
        {
            throw new ArgumentException($"Missing required argument '{name}'.");
        }
        return val;
    }

    private static string? GetOptionalString(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object &&
        args.TryGetProperty(name, out var el) &&
        el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static bool GetOptionalBool(JsonElement args, string name, bool defaultValue) =>
        args.ValueKind == JsonValueKind.Object &&
        args.TryGetProperty(name, out var el) &&
        (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)
            ? el.GetBoolean()
            : defaultValue;

    private JsonArray BuildToolDefinitions()
    {
        var tools = new JsonArray
        {
            new JsonObject
            {
                ["name"] = "schema_inspect",
                ["description"] = "Inspect an MMA solution's .mma/schema.json, detect mapper (AutoMapper or Mapster), and return validation issues.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["solutionPath"] = new JsonObject { ["type"] = "string", ["description"] = "Absolute path to the MMA solution directory (defaults to server cwd)." }
                    }
                }
            },
            new JsonObject
            {
                ["name"] = "schema_diff_preview",
                ["description"] = "Preview deterministic code generation (add_entity, add_property, add_relation) with unified diffs without modifying any files on disk.",
                ["inputSchema"] = BuildCodeGenInputSchema()
            },
            new JsonObject
            {
                ["name"] = "codegen_apply",
                ["description"] = "Apply deterministic Roslyn-backed code generation (add_entity, add_property, add_relation) to an MMA solution.",
                ["inputSchema"] = BuildCodeGenInputSchema()
            }
        };

        if (_introspectHandler is not null)
        {
            tools.Add(new JsonObject
            {
                ["name"] = "db_introspect",
                ["description"] = "Perform read-only schema introspection against PostgreSQL, MySQL, or SQL Server guarded by SSRF policy.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["required"] = new JsonArray { "provider", "host", "database" },
                    ["properties"] = new JsonObject
                    {
                        ["provider"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray { "mssql", "postgresql", "mysql" } },
                        ["host"] = new JsonObject { ["type"] = "string" },
                        ["port"] = new JsonObject { ["type"] = "integer" },
                        ["database"] = new JsonObject { ["type"] = "string" },
                        ["username"] = new JsonObject { ["type"] = "string" },
                        ["password"] = new JsonObject { ["type"] = "string" },
                        ["excludeMmaSystemTables"] = new JsonObject { ["type"] = "boolean" }
                    }
                }
            });
        }

        return tools;
    }

    private static JsonObject BuildCodeGenInputSchema() => new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray { "action" },
        ["properties"] = new JsonObject
        {
            ["solutionPath"] = new JsonObject { ["type"] = "string" },
            ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray { "add_entity", "add_property", "add_relation" } },
            ["entityName"] = new JsonObject { ["type"] = "string" },
            ["pkType"] = new JsonObject { ["type"] = "string" },
            ["propertyName"] = new JsonObject { ["type"] = "string" },
            ["dataType"] = new JsonObject { ["type"] = "string" },
            ["isNullable"] = new JsonObject { ["type"] = "boolean" },
            ["parentEntity"] = new JsonObject { ["type"] = "string" },
            ["childEntity"] = new JsonObject { ["type"] = "string" },
            ["foreignKey"] = new JsonObject { ["type"] = "string" },
            ["fkDataType"] = new JsonObject { ["type"] = "string" },
            ["splitPartial"] = new JsonObject { ["type"] = "boolean", ["description"] = "When true, writes *.g.cs generated files and preserves user-owned *.cs stubs." }
        }
    };

    private static JsonObject CreateResult(JsonNode? id, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result
    };

    private static JsonObject CreateError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        }
    };
}
