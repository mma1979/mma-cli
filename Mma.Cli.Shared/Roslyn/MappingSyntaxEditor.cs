using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mma.Cli.Shared.Roslyn;

public static class MappingSyntaxEditor
{
    public static string EnsureAutoMapperMappings(string sourceCode, string solutionName, string entityName)
    {
        var root = RoslynSyntaxHelpers.Parse(sourceCode);
        root = RoslynSyntaxHelpers.EnsureUsing(root, $"{solutionName}.Core.Database.Tables");

        var ctor = root.DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .FirstOrDefault(c => c.Body is not null);

        if (ctor?.Body is null)
        {
            return sourceCode;
        }

        bool hasModify = ctor.Body.Statements.Any(s =>
            s.ToString().Contains($"CreateMap<{entityName}, {entityName}ModifyModel>", StringComparison.Ordinal));
        bool hasRead = ctor.Body.Statements.Any(s =>
            s.ToString().Contains($"CreateMap<{entityName}, {entityName}ReadModel>", StringComparison.Ordinal));

        if (hasModify && hasRead)
        {
            return root.ToFullString();
        }

        var toAdd = new List<StatementSyntax>();
        if (!hasModify)
        {
            toAdd.Add(SyntaxFactory.ParseStatement(
                $"            CreateMap<{entityName}, {entityName}ModifyModel>().ReverseMap();\n"));
        }
        if (!hasRead)
        {
            toAdd.Add(SyntaxFactory.ParseStatement(
                $"            CreateMap<{entityName}, {entityName}ReadModel>().ReverseMap();\n"));
        }

        var updatedBody = ctor.Body.AddStatements(toAdd.ToArray());
        root = root.ReplaceNode(ctor, ctor.WithBody(updatedBody));
        return root.ToFullString();
    }

    public static string EnsureMapsterMappings(string sourceCode, string solutionName, string entityName)
    {
        var root = RoslynSyntaxHelpers.Parse(sourceCode);
        root = RoslynSyntaxHelpers.EnsureUsing(root, $"{solutionName}.Core.Database.Tables");

        var registerMethod = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, "Register", StringComparison.Ordinal) && m.Body is not null);

        if (registerMethod?.Body is null)
        {
            return sourceCode;
        }

        var configParam = registerMethod.ParameterList.Parameters.FirstOrDefault()?.Identifier.ValueText ?? "config";
        bool hasModify = registerMethod.Body.Statements.Any(s =>
            s.ToString().Contains($"NewConfig<{entityName}, {entityName}ModifyModel>", StringComparison.Ordinal));
        bool hasRead = registerMethod.Body.Statements.Any(s =>
            s.ToString().Contains($"NewConfig<{entityName}, {entityName}ReadModel>", StringComparison.Ordinal));

        if (hasModify && hasRead)
        {
            return root.ToFullString();
        }

        var toAdd = new List<StatementSyntax>();
        if (!hasModify)
        {
            toAdd.Add(SyntaxFactory.ParseStatement(
                $"        {configParam}.NewConfig<{entityName}, {entityName}ModifyModel>();\n"));
        }
        if (!hasRead)
        {
            toAdd.Add(SyntaxFactory.ParseStatement(
                $"        {configParam}.NewConfig<{entityName}, {entityName}ReadModel>();\n"));
        }

        var updatedBody = registerMethod.Body.AddStatements(toAdd.ToArray());
        root = root.ReplaceNode(registerMethod, registerMethod.WithBody(updatedBody));
        return root.ToFullString();
    }
}
