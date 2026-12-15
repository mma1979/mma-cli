namespace Mma.Cli.Shared.Reporting;

public sealed record CliOutputEnvelope(
    bool Ok,
    string Command,
    bool DryRun,
    string? SolutionPath,
    string? Mapper,
    IReadOnlyList<FileChangeRecord> Changes,
    IReadOnlyList<string> Warnings,
    CliErrorRecord? Error = null,
    object? Data = null);

public sealed record FileChangeRecord(
    string Path,
    string Action,
    string? UnifiedDiff = null);

public sealed record CliErrorRecord(
    string Code,
    string Message,
    string? Hint = null);
