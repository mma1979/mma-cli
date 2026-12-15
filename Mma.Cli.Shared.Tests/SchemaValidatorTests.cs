using Mma.Cli.Shared.Schema;
using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class SchemaValidatorTests
{
    private static SchemaColumnDto Col(string id, string name, bool isPk = false) =>
        new(id, name, "string", isPk, false, false, false, "", "", "");

    [Fact]
    public void Validate_ValidSchema_ReturnsIsValidTrue()
    {
        var schema = new SchemaModelDto(
            "s1", "Acme", "mssql", "", "2026-12-15T00:00:00Z",
            [
                new SchemaTableDto("t1", "Order", "dbo", null, null, null, "#fff", "", 0, 0, [Col("c1", "Id", true), Col("c2", "Code")]),
                new SchemaTableDto("t2", "OrderItem", "dbo", null, null, null, "#fff", "", 0, 0, [Col("c3", "Id", true), Col("c4", "OrderId")])
            ],
            [
                new SchemaRelationDto("r1", "FK_OrderItem_Order", "t1", "c1", "t2", "c4", null, null, "1:N", "RESTRICT", "CASCADE")
            ]);

        var result = SchemaValidator.Validate(schema);

        Assert.True(result.IsValid);
        Assert.Equal(2, result.TableCount);
        Assert.Equal(1, result.RelationCount);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Validate_DetectsDuplicatesInvalidIdentifiersAndDanglingRelations()
    {
        var schema = new SchemaModelDto(
            "s1", "Broken", "mssql", "", "2026-12-15T00:00:00Z",
            [
                new SchemaTableDto("t1", "Order", "dbo", null, null, null, "#fff", "", 0, 0, [Col("c1", "Code"), Col("c2", "Code")]),
                new SchemaTableDto("t2", "Order", "dbo", null, null, null, "#fff", "", 0, 0, [Col("c3", "123Invalid", true)])
            ],
            [
                new SchemaRelationDto("r1", "FK_Broken", "t1", "missing_col", "missing_table", "c9", null, null, "1:N", "RESTRICT", "CASCADE")
            ]);

        var result = SchemaValidator.Validate(schema);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, i => i.Code == "duplicate_table_name");
        Assert.Contains(result.Issues, i => i.Code == "duplicate_column_name");
        Assert.Contains(result.Issues, i => i.Code == "invalid_column_identifier");
        Assert.Contains(result.Issues, i => i.Code == "dangling_source_column");
        Assert.Contains(result.Issues, i => i.Code == "dangling_target_table");
        Assert.Contains(result.Issues, i => i.Code == "missing_primary_key" && i.Severity == "warning");
    }
}
