using System.Text.RegularExpressions;

namespace Mma.Cli.Shared.Helpers;

public static partial class IdentifierValidator
{
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidIdentifierRegex();

    public static bool IsValid(string? value)
        => !string.IsNullOrWhiteSpace(value) && ValidIdentifierRegex().IsMatch(value);

    public static string EnsureValid(string? value, string paramName)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException(
                $"'{value}' is not a valid C# identifier for {paramName}. Allowed pattern: ^[A-Za-z_][A-Za-z0-9_]*$.",
                paramName);
        }

        return value!;
    }
}
