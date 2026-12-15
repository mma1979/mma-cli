using Mma.Cli.Shared.Helpers;
using System.Text.Json;

namespace Mma.Cli.Shared.Schema;

public sealed record SchemaValidationIssue(
    string Severity, // "error" | "warning"
    string Code,
    string Path,
    string Message);

public sealed record SchemaValidationResult(
    bool IsValid,
    int TableCount,
    int RelationCount,
    IReadOnlyList<SchemaValidationIssue> Issues);

public static class SchemaValidator
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static SchemaValidationResult ValidateFile(string schemaFilePath)
    {
        if (!File.Exists(schemaFilePath))
        {
            return new SchemaValidationResult(
                false,
                0,
                0,
                [new SchemaValidationIssue("error", "schema_not_found", schemaFilePath, $"Schema file not found at '{schemaFilePath}'.")]);
        }

        try
        {
            var json = File.ReadAllText(schemaFilePath);
            var model = JsonSerializer.Deserialize<SchemaModelDto>(json, JsonOptions);
            if (model is null)
            {
                return new SchemaValidationResult(
                    false,
                    0,
                    0,
                    [new SchemaValidationIssue("error", "schema_empty", schemaFilePath, "Schema JSON deserialized to null.")]);
            }

            return Validate(model);
        }
        catch (JsonException ex)
        {
            return new SchemaValidationResult(
                false,
                0,
                0,
                [new SchemaValidationIssue("error", "schema_invalid_json", schemaFilePath, $"Invalid JSON syntax: {ex.Message}")]);
        }
    }

    public static SchemaValidationResult Validate(SchemaModelDto schema)
    {
        var issues = new List<SchemaValidationIssue>();
        var tables = schema.Tables ?? [];
        var relations = schema.Relations ?? [];

        var tableById = new Dictionary<string, SchemaTableDto>(StringComparer.Ordinal);
        var seenTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < tables.Count; i++)
        {
            var table = tables[i];
            var tablePath = $"tables[{i}]";

            if (string.IsNullOrWhiteSpace(table.Id))
            {
                issues.Add(new SchemaValidationIssue("error", "missing_table_id", $"{tablePath}.id", "Table is missing an id."));
            }
            else if (!tableById.TryAdd(table.Id, table))
            {
                issues.Add(new SchemaValidationIssue("error", "duplicate_table_id", $"{tablePath}.id", $"Duplicate table id '{table.Id}'."));
            }

            if (string.IsNullOrWhiteSpace(table.Name))
            {
                issues.Add(new SchemaValidationIssue("error", "missing_table_name", $"{tablePath}.name", "Table is missing a name."));
            }
            else
            {
                if (!seenTableNames.Add(table.Name))
                {
                    issues.Add(new SchemaValidationIssue("error", "duplicate_table_name", $"{tablePath}.name", $"Duplicate table name '{table.Name}'."));
                }

                if (!IsValidIdentifier(table.Name))
                {
                    issues.Add(new SchemaValidationIssue("error", "invalid_table_identifier", $"{tablePath}.name", $"Table name '{table.Name}' is not a valid C# identifier."));
                }
            }

            var columns = table.Columns ?? [];
            var seenColumnNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasPrimaryKey = false;

            for (int c = 0; c < columns.Count; c++)
            {
                var col = columns[c];
                var colPath = $"{tablePath}.columns[{c}]";

                if (col.IsPrimaryKey)
                {
                    hasPrimaryKey = true;
                }

                if (string.IsNullOrWhiteSpace(col.Name))
                {
                    issues.Add(new SchemaValidationIssue("error", "missing_column_name", $"{colPath}.name", $"Column in table '{table.Name}' is missing a name."));
                }
                else
                {
                    if (!seenColumnNames.Add(col.Name))
                    {
                        issues.Add(new SchemaValidationIssue("error", "duplicate_column_name", $"{colPath}.name", $"Duplicate column '{col.Name}' in table '{table.Name}'."));
                    }

                    if (!IsValidIdentifier(col.Name))
                    {
                        issues.Add(new SchemaValidationIssue("error", "invalid_column_identifier", $"{colPath}.name", $"Column '{col.Name}' in table '{table.Name}' is not a valid C# identifier."));
                    }
                }
            }

            if (columns.Count > 0 && !hasPrimaryKey)
            {
                issues.Add(new SchemaValidationIssue("warning", "missing_primary_key", tablePath, $"Table '{table.Name}' does not define a primary key column."));
            }
        }

        for (int r = 0; r < relations.Count; r++)
        {
            var rel = relations[r];
            var relPath = $"relations[{r}]";

            if (!tableById.TryGetValue(rel.SourceTableId ?? string.Empty, out var sourceTable))
            {
                issues.Add(new SchemaValidationIssue("error", "dangling_source_table", $"{relPath}.sourceTableId", $"Relation '{rel.Name}' references unknown source table id '{rel.SourceTableId}'."));
            }
            else if (!string.IsNullOrWhiteSpace(rel.SourceColumnId) &&
                     !(sourceTable.Columns ?? []).Any(c => string.Equals(c.Id, rel.SourceColumnId, StringComparison.Ordinal)))
            {
                issues.Add(new SchemaValidationIssue("error", "dangling_source_column", $"{relPath}.sourceColumnId", $"Relation '{rel.Name}' references unknown source column id '{rel.SourceColumnId}' in table '{sourceTable.Name}'."));
            }

            if (!tableById.TryGetValue(rel.TargetTableId ?? string.Empty, out var targetTable))
            {
                issues.Add(new SchemaValidationIssue("error", "dangling_target_table", $"{relPath}.targetTableId", $"Relation '{rel.Name}' references unknown target table id '{rel.TargetTableId}'."));
            }
            else if (!string.IsNullOrWhiteSpace(rel.TargetColumnId) &&
                     !(targetTable.Columns ?? []).Any(c => string.Equals(c.Id, rel.TargetColumnId, StringComparison.Ordinal)))
            {
                issues.Add(new SchemaValidationIssue("error", "dangling_target_column", $"{relPath}.targetColumnId", $"Relation '{rel.Name}' references unknown target column id '{rel.TargetColumnId}' in table '{targetTable.Name}'."));
            }
        }

        bool isValid = !issues.Any(i => string.Equals(i.Severity, "error", StringComparison.Ordinal));
        return new SchemaValidationResult(isValid, tables.Count, relations.Count, issues);
    }

    private static bool IsValidIdentifier(string name)
    {
        try
        {
            IdentifierValidator.EnsureValid(name, "identifier");
            return true;
        }
        catch
        {
            return false;
        }
    }
}
