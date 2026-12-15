using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mma.Cli.Shared.Roslyn;

public static class RoslynSyntaxHelpers
{
    public static CompilationUnitSyntax Parse(string sourceCode) =>
        CSharpSyntaxTree.ParseText(sourceCode).GetCompilationUnitRoot();

    public static CompilationUnitSyntax EnsureUsing(CompilationUnitSyntax root, string namespaceName)
    {
        var normalized = namespaceName.Trim();
        if (normalized.StartsWith("using ", StringComparison.Ordinal))
        {
            normalized = normalized["using ".Length..].TrimEnd(';').Trim();
        }

        if (root.Usings.Any(u => string.Equals(u.Name?.ToString(), normalized, StringComparison.Ordinal)))
        {
            return root;
        }

        var usingDirective = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(normalized))
            .WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword).WithTrailingTrivia(SyntaxFactory.Space))
            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(SyntaxFactory.LineFeed));

        return root.AddUsings(usingDirective);
    }

    public static bool HasSyntaxErrors(string sourceCode) =>
        CSharpSyntaxTree.ParseText(sourceCode)
            .GetDiagnostics()
            .Any(d => d.Severity == DiagnosticSeverity.Error);
}
