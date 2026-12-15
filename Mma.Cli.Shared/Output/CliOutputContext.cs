using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mma.Cli.Shared.Reporting;

public static class CliOutputContext
{
    private static readonly AsyncLocal<bool> JsonMode = new();
    private static readonly AsyncLocal<List<string>?> CapturedWarnings = new();

    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    public static bool IsJsonMode => JsonMode.Value;

    public static IDisposable BeginJsonScope()
    {
        var previousMode = JsonMode.Value;
        var previousWarnings = CapturedWarnings.Value;
        JsonMode.Value = true;
        CapturedWarnings.Value = [];
        return new ScopeReset(previousMode, previousWarnings);
    }

    public static void RecordWarning(string message)
    {
        if (JsonMode.Value && !string.IsNullOrWhiteSpace(message))
        {
            CapturedWarnings.Value?.Add(message);
        }
    }

    public static IReadOnlyList<string> GetWarnings() =>
        CapturedWarnings.Value is { Count: > 0 } list
            ? list.ToArray()
            : Array.Empty<string>();

    public static string Serialize(CliOutputEnvelope envelope) =>
        JsonSerializer.Serialize(envelope, SerializerOptions);

    public static string[] StripGlobalFlags(string[] args, out bool isJson, out bool isDryRun)
    {
        isJson = false;
        isDryRun = false;
        var filtered = new List<string>(args.Length);
        foreach (var arg in args)
        {
            if (string.Equals(arg, Consts.Flags.JsonFlag, StringComparison.OrdinalIgnoreCase))
            {
                isJson = true;
                continue;
            }

            if (string.Equals(arg, Consts.Flags.DryRunFlag, StringComparison.OrdinalIgnoreCase))
            {
                isDryRun = true;
                continue;
            }

            filtered.Add(arg);
        }

        return filtered.ToArray();
    }

    public static string? ResolveErrorHint(string code) => code switch
    {
        "invalid_solution_path" => "Run inside an MMA solution directory containing a .sln/.slnx file, or pass --path <dir>.",
        "missing_mma_project" => "Initialize the solution with `mma new` or open it once in `mma ui` to generate .mma metadata.",
        "invalid_arguments" => "Run `mma --help` to inspect required positional arguments and options.",
        "import_failed" => "Ensure MMA CLI Studio (`mma ui`) is running and pass `--token <token>` if session auth is enabled.",
        "schema_validation_failed" => "Fix the reported issues in `.mma/schema.json` and re-run `mma schema validate --json`.",
        _ => null,
    };

    private sealed class ScopeReset(bool previousMode, List<string>? previousWarnings) : IDisposable
    {
        public void Dispose()
        {
            JsonMode.Value = previousMode;
            CapturedWarnings.Value = previousWarnings;
        }
    }
}
