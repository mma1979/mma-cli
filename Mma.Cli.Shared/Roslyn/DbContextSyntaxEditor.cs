using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mma.Cli.Shared.Roslyn;

public static class DbContextSyntaxEditor
{
    public static string EnsureEntityRegistered(
        string sourceCode,
        string solutionName,
        string entityName,
        string entitySetName)
    {
        var root = RoslynSyntaxHelpers.Parse(sourceCode);
        root = RoslynSyntaxHelpers.EnsureUsing(root, $"{solutionName}.Core.Database.Tables");
        root = RoslynSyntaxHelpers.EnsureUsing(root, $"{solutionName}.EntityFramework.EntityConfigurations");

        var dbContextClass = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(c => c.Identifier.ValueText.Contains("DbContext", StringComparison.Ordinal))
            ?? root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();

        if (dbContextClass is null)
        {
            return sourceCode;
        }

        var updatedClass = dbContextClass;

        // 1. Ensure DbSet<EntityName> property exists (idempotent)
        bool hasDbSet = updatedClass.Members
            .OfType<PropertyDeclarationSyntax>()
            .Any(p => p.Type.ToString().Contains($"DbSet<{entityName}>", StringComparison.Ordinal));

        if (!hasDbSet)
        {
            var dbSetProp = SyntaxFactory.ParseMemberDeclaration(
                $"        public virtual DbSet<{entityName}> {entitySetName} {{ get; set; }}\n")!;

            var lastDbSet = updatedClass.Members
                .OfType<PropertyDeclarationSyntax>()
                .LastOrDefault(p => p.Type.ToString().Contains("DbSet<", StringComparison.Ordinal));

            if (lastDbSet is not null)
            {
                var idx = updatedClass.Members.IndexOf(lastDbSet);
                updatedClass = updatedClass.WithMembers(updatedClass.Members.Insert(idx + 1, dbSetProp));
            }
            else
            {
                var onModelCreating = updatedClass.Members
                    .OfType<MethodDeclarationSyntax>()
                    .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, "OnModelCreating", StringComparison.Ordinal));
                if (onModelCreating is not null)
                {
                    var idx = updatedClass.Members.IndexOf(onModelCreating);
                    updatedClass = updatedClass.WithMembers(updatedClass.Members.Insert(idx, dbSetProp));
                }
                else
                {
                    updatedClass = updatedClass.AddMembers(dbSetProp);
                }
            }
        }

        // 2. Ensure modelBuilder.ApplyConfiguration(new EntityNameConfig()); in OnModelCreating (idempotent)
        var method = updatedClass.Members
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, "OnModelCreating", StringComparison.Ordinal));

        if (method?.Body is not null)
        {
            var configType = $"{entityName}Config";
            bool hasApply = method.Body.Statements
                .Any(s => s.ToString().Contains($"ApplyConfiguration(new {configType}", StringComparison.Ordinal));

            if (!hasApply)
            {
                var modelBuilderParam = method.ParameterList.Parameters.FirstOrDefault()?.Identifier.ValueText ?? "modelBuilder";
                var stmt = SyntaxFactory.ParseStatement(
                    $"            {modelBuilderParam}.ApplyConfiguration(new {configType}());\n");

                var statements = method.Body.Statements;
                var lastApply = statements
                    .LastOrDefault(s => s.ToString().Contains("ApplyConfiguration(new ", StringComparison.Ordinal));

                BlockSyntax updatedBody;
                if (lastApply is not null)
                {
                    var idx = statements.IndexOf(lastApply);
                    updatedBody = method.Body.WithStatements(statements.Insert(idx + 1, stmt));
                }
                else
                {
                    var baseCall = statements
                        .FirstOrDefault(s => s.ToString().Contains("base.OnModelCreating", StringComparison.Ordinal));
                    if (baseCall is not null)
                    {
                        var idx = statements.IndexOf(baseCall);
                        updatedBody = method.Body.WithStatements(statements.Insert(idx + 1, stmt));
                    }
                    else
                    {
                        updatedBody = method.Body.AddStatements(stmt);
                    }
                }

                updatedClass = updatedClass.ReplaceNode(method, method.WithBody(updatedBody));
            }
        }

        root = root.ReplaceNode(dbContextClass, updatedClass);
        return root.ToFullString();
    }
}
