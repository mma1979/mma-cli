using System.Text;

namespace Mma.Cli.Shared.IO;

public static class UnifiedDiffFormatter
{
    public static string CreateDiff(string path, string? before, string after)
    {
        var normalizedPath = path.Replace('\\', '/');
        var sb = new StringBuilder();

        if (before is null)
        {
            var afterLines = SplitLines(after);
            sb.AppendLine("--- /dev/null");
            sb.AppendLine($"+++ b/{normalizedPath}");
            sb.AppendLine($"@@ -0,0 +1,{afterLines.Length} @@");
            foreach (var line in afterLines)
            {
                sb.Append('+').AppendLine(line);
            }
            return sb.ToString();
        }

        var oldLines = SplitLines(before);
        var newLines = SplitLines(after);

        int prefix = 0;
        while (prefix < oldLines.Length && prefix < newLines.Length &&
               string.Equals(oldLines[prefix], newLines[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        int oldEnd = oldLines.Length - 1;
        int newEnd = newLines.Length - 1;
        while (oldEnd >= prefix && newEnd >= prefix &&
               string.Equals(oldLines[oldEnd], newLines[newEnd], StringComparison.Ordinal))
        {
            oldEnd--;
            newEnd--;
        }

        int contextStart = Math.Max(0, prefix - 2);
        int oldContextEnd = Math.Min(oldLines.Length - 1, oldEnd + 2);
        int newContextEnd = Math.Min(newLines.Length - 1, newEnd + 2);

        int oldCount = Math.Max(0, oldContextEnd - contextStart + 1);
        int newCount = Math.Max(0, newContextEnd - contextStart + 1);

        sb.AppendLine($"--- a/{normalizedPath}");
        sb.AppendLine($"+++ b/{normalizedPath}");
        sb.AppendLine($"@@ -{contextStart + 1},{oldCount} +{contextStart + 1},{newCount} @@");

        for (int i = contextStart; i < prefix; i++)
        {
            sb.Append(' ').AppendLine(oldLines[i]);
        }

        for (int i = prefix; i <= oldEnd; i++)
        {
            sb.Append('-').AppendLine(oldLines[i]);
        }

        for (int i = prefix; i <= newEnd; i++)
        {
            sb.Append('+').AppendLine(newLines[i]);
        }

        for (int i = oldEnd + 1; i <= oldContextEnd; i++)
        {
            sb.Append(' ').AppendLine(oldLines[i]);
        }

        return sb.ToString();
    }

    private static string[] SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
}
