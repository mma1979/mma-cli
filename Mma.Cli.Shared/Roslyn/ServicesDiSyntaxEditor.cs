using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mma.Cli.Shared.Roslyn;

public static class ServicesDiSyntaxEditor
{
    public static string EnsureServiceRegistered(string sourceCode, string serviceTypeName)
    {
        var root = RoslynSyntaxHelpers.Parse(sourceCode);
        var method = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(m => m.Body is not null);

        if (method?.Body is null)
        {
            return sourceCode;
        }

        bool alreadyRegistered = method.Body.Statements.Any(s =>
        {
            var text = s.ToString();
            return text.Contains($"AddScoped<{serviceTypeName}>", StringComparison.Ordinal)
                   || text.Contains($"AddTransient<{serviceTypeName}>", StringComparison.Ordinal)
                   || text.Contains($"AddSingleton<{serviceTypeName}>", StringComparison.Ordinal);
        });

        if (alreadyRegistered)
        {
            return sourceCode;
        }

        var builderParam = method.ParameterList.Parameters.FirstOrDefault()?.Identifier.ValueText ?? "builder";
        var stmt = SyntaxFactory.ParseStatement(
            $"        {builderParam}.Services.AddScoped<{serviceTypeName}>();\n");

        var statements = method.Body.Statements;
        var lastAddScoped = statements
            .LastOrDefault(s => s.ToString().Contains("AddScoped<", StringComparison.Ordinal));

        BlockSyntax updatedBody;
        if (lastAddScoped is not null)
        {
            var idx = statements.IndexOf(lastAddScoped);
            updatedBody = method.Body.WithStatements(statements.Insert(idx + 1, stmt));
        }
        else
        {
            var returnStmt = statements.OfType<ReturnStatementSyntax>().LastOrDefault();
            if (returnStmt is not null)
            {
                var idx = statements.IndexOf(returnStmt);
                updatedBody = method.Body.WithStatements(statements.Insert(idx, stmt));
            }
            else
            {
                updatedBody = method.Body.AddStatements(stmt);
            }
        }

        root = root.ReplaceNode(method, method.WithBody(updatedBody));
        return root.ToFullString();
    }
}
