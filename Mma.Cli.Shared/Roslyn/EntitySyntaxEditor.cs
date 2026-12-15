using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mma.Cli.Shared.Roslyn;

public static class EntitySyntaxEditor
{
    public static string EditModelProperty(
        string sourceCode,
        string propertyDeclaration,
        string propertyName,
        bool remove)
    {
        var root = RoslynSyntaxHelpers.Parse(sourceCode);
        var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (cls is null)
        {
            return sourceCode;
        }

        var existing = cls.Members
            .OfType<PropertyDeclarationSyntax>()
            .FirstOrDefault(p => string.Equals(p.Identifier.ValueText, propertyName, StringComparison.Ordinal));

        ClassDeclarationSyntax updatedClass;
        if (remove)
        {
            if (existing is null) return sourceCode;
            updatedClass = cls.RemoveNode(existing, SyntaxRemoveOptions.KeepNoTrivia)!;
        }
        else
        {
            if (existing is not null) return sourceCode;
            var member = SyntaxFactory.ParseMemberDeclaration($"        {propertyDeclaration.Trim()}\n")!;
            updatedClass = cls.AddMembers(member);
        }

        return root.ReplaceNode(cls, updatedClass).ToFullString();
    }

    public static string EditEntityProperty(
        string sourceCode,
        string entityName,
        string propertyDeclaration,
        string propertyName,
        bool updateCtorAndUpdateMethod,
        bool remove,
        string? assignmentRhsTemplate = null,
        string assignmentOperator = "=")
    {
        var root = RoslynSyntaxHelpers.Parse(sourceCode);
        var cls = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(c => string.Equals(c.Identifier.ValueText, entityName, StringComparison.Ordinal))
            ?? root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();

        if (cls is null)
        {
            return sourceCode;
        }

        var updatedClass = cls;

        // 1. Add or remove the property declaration
        var existingProp = updatedClass.Members
            .OfType<PropertyDeclarationSyntax>()
            .FirstOrDefault(p => string.Equals(p.Identifier.ValueText, propertyName, StringComparison.Ordinal));

        if (remove)
        {
            if (existingProp is not null)
            {
                updatedClass = updatedClass.RemoveNode(existingProp, SyntaxRemoveOptions.KeepNoTrivia)!;
            }
        }
        else if (existingProp is null)
        {
            var member = SyntaxFactory.ParseMemberDeclaration($"        {propertyDeclaration.Trim()}\n")!;
            var validatorField = updatedClass.Members
                .OfType<FieldDeclarationSyntax>()
                .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText.Contains("Validator", StringComparison.Ordinal)));

            if (validatorField is not null)
            {
                var idx = updatedClass.Members.IndexOf(validatorField);
                updatedClass = updatedClass.WithMembers(updatedClass.Members.Insert(idx, member));
            }
            else
            {
                var firstCtor = updatedClass.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault();
                if (firstCtor is not null)
                {
                    var idx = updatedClass.Members.IndexOf(firstCtor);
                    updatedClass = updatedClass.WithMembers(updatedClass.Members.Insert(idx, member));
                }
                else
                {
                    updatedClass = updatedClass.AddMembers(member);
                }
            }
        }

        if (updateCtorAndUpdateMethod)
        {
            // 2. Update constructor taking a single model parameter
            var ctor = updatedClass.Members
                .OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 1 && c.Body is not null);

            if (ctor?.Body is not null)
            {
                var paramName = ctor.ParameterList.Parameters[0].Identifier.ValueText;
                var updatedBody = EditAssignmentInBlock(ctor.Body, propertyName, paramName, remove, assignmentRhsTemplate, assignmentOperator);
                if (updatedBody != ctor.Body)
                {
                    updatedClass = updatedClass.ReplaceNode(ctor, ctor.WithBody(updatedBody));
                }
            }

            // 3. Update Update(...) method taking a single model parameter
            var updateMethod = updatedClass.Members
                .OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, "Update", StringComparison.Ordinal)
                                     && m.ParameterList.Parameters.Count == 1
                                     && m.Body is not null);

            if (updateMethod?.Body is not null)
            {
                var paramName = updateMethod.ParameterList.Parameters[0].Identifier.ValueText;
                var updatedBody = EditAssignmentInBlock(updateMethod.Body, propertyName, paramName, remove, assignmentRhsTemplate, assignmentOperator);
                if (updatedBody != updateMethod.Body)
                {
                    updatedClass = updatedClass.ReplaceNode(updateMethod, updateMethod.WithBody(updatedBody));
                }
            }
        }

        return root.ReplaceNode(cls, updatedClass).ToFullString();
    }

    private static BlockSyntax EditAssignmentInBlock(
        BlockSyntax body,
        string propertyName,
        string paramName,
        bool remove,
        string? assignmentRhsTemplate,
        string assignmentOperator)
    {
        var existingStmt = body.Statements
            .OfType<ExpressionStatementSyntax>()
            .FirstOrDefault(s =>
                s.Expression is AssignmentExpressionSyntax assign &&
                string.Equals(assign.Left.ToString().Trim(), propertyName, StringComparison.Ordinal));

        if (remove)
        {
            return existingStmt is null
                ? body
                : body.RemoveNode(existingStmt, SyntaxRemoveOptions.KeepNoTrivia)!;
        }

        if (existingStmt is not null)
        {
            return body;
        }

        var rhs = string.IsNullOrWhiteSpace(assignmentRhsTemplate)
            ? $"{paramName}.{propertyName}"
            : assignmentRhsTemplate.Replace("$param", paramName, StringComparison.Ordinal);

        var stmt = SyntaxFactory.ParseStatement($"            {propertyName} {assignmentOperator} {rhs};\n");

        // Insert right before ValidateAndThrow / return statement, else at end of block
        var anchor = body.Statements.FirstOrDefault(s =>
            s.ToString().Contains("ValidateAndThrow", StringComparison.Ordinal) ||
            s is ReturnStatementSyntax);

        if (anchor is not null)
        {
            var idx = body.Statements.IndexOf(anchor);
            return body.WithStatements(body.Statements.Insert(idx, stmt));
        }

        return body.AddStatements(stmt);
    }
}
