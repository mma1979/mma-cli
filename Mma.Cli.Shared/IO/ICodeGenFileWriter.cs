using Mma.Cli.Shared.Reporting;

namespace Mma.Cli.Shared.IO;

public interface ICodeGenFileWriter
{
    bool IsDryRun { get; }
    bool FileExists(string path);
    string ReadAllText(string path);
    string[] ReadAllLines(string path);
    void WriteAllText(string path, string content);
    IReadOnlyList<FileChangeRecord> GetRecordedChanges();
}
