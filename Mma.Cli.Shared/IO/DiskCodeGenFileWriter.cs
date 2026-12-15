using Mma.Cli.Shared.Reporting;
using System.Text;

namespace Mma.Cli.Shared.IO;

public sealed class DiskCodeGenFileWriter : ICodeGenFileWriter
{
    private readonly List<FileChangeRecord> _changes = [];

    public bool IsDryRun => false;

    public bool FileExists(string path) => File.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path, Encoding.UTF8);

    public string[] ReadAllLines(string path) => File.ReadAllLines(path, Encoding.UTF8);

    public void WriteAllText(string path, string content)
    {
        var fullPath = Path.GetFullPath(path);
        var existed = File.Exists(fullPath);
        var previous = existed ? File.ReadAllText(fullPath, Encoding.UTF8) : null;

        if (existed && string.Equals(previous, content, StringComparison.Ordinal))
        {
            RecordChange(fullPath, "unchanged");
            return;
        }

        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(fullPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        RecordChange(fullPath, existed ? "modified" : "created");
    }

    public IReadOnlyList<FileChangeRecord> GetRecordedChanges() => _changes.ToArray();

    private void RecordChange(string fullPath, string action)
    {
        var existingIdx = _changes.FindIndex(c => string.Equals(c.Path, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
        {
            var prior = _changes[existingIdx].Action;
            var mergedAction = prior == "created" ? "created" : action;
            _changes[existingIdx] = new FileChangeRecord(fullPath, mergedAction);
        }
        else
        {
            _changes.Add(new FileChangeRecord(fullPath, action));
        }
    }
}
