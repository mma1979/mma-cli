using Mma.Cli.Shared.Reporting;
using System.Text;

namespace Mma.Cli.Shared.IO;

public sealed class DryRunCodeGenFileWriter : ICodeGenFileWriter
{
    private readonly Dictionary<string, string> _virtualOverlay = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _initialSnapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _touchedOrder = [];

    public bool IsDryRun => true;

    public bool FileExists(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return _virtualOverlay.ContainsKey(fullPath) || File.Exists(fullPath);
    }

    public string ReadAllText(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return _virtualOverlay.TryGetValue(fullPath, out var content)
            ? content
            : File.ReadAllText(fullPath, Encoding.UTF8);
    }

    public string[] ReadAllLines(string path)
    {
        var text = ReadAllText(path);
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
    }

    public void WriteAllText(string path, string content)
    {
        var fullPath = Path.GetFullPath(path);
        if (!_initialSnapshots.ContainsKey(fullPath))
        {
            _initialSnapshots[fullPath] = File.Exists(fullPath)
                ? File.ReadAllText(fullPath, Encoding.UTF8)
                : null;
            _touchedOrder.Add(fullPath);
        }

        _virtualOverlay[fullPath] = content;
    }

    public IReadOnlyList<FileChangeRecord> GetRecordedChanges()
    {
        var results = new List<FileChangeRecord>(_touchedOrder.Count);
        foreach (var fullPath in _touchedOrder)
        {
            var before = _initialSnapshots[fullPath];
            var after = _virtualOverlay[fullPath];

            if (before is null)
            {
                results.Add(new FileChangeRecord(
                    fullPath,
                    "created",
                    UnifiedDiffFormatter.CreateDiff(fullPath, null, after)));
            }
            else if (string.Equals(before, after, StringComparison.Ordinal))
            {
                results.Add(new FileChangeRecord(fullPath, "unchanged"));
            }
            else
            {
                results.Add(new FileChangeRecord(
                    fullPath,
                    "modified",
                    UnifiedDiffFormatter.CreateDiff(fullPath, before, after)));
            }
        }

        return results;
    }
}
