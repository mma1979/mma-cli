using Mma.Cli.Shared.Roslyn;
using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class RoslynEntityAndRelationEditorTests
{
    [Fact]
    public void EditEntityProperty_WorksEvenWithExtraCommentsAndGuardClauses_AndIsIdempotent()
    {
        var source = """
            namespace Acme.Orders.Core.Database.Tables;

            /// <summary>AI-authored documentation</summary>
            public partial class Order : BaseEntity<Guid>
            {
                private readonly OrderValidator _Validator;

                public Order() { }

                /// <summary>Constructor with 15 extra lines of comments and guards</summary>
                public Order(OrderModifyModel model)
                {
                    // Guard 1
                    ArgumentNullException.ThrowIfNull(model);
                    // Guard 2
                    // Guard 3
                    // Guard 4
                    // Guard 5
                    // Guard 6
                    // Guard 7
                    // Guard 8
                    // Guard 9
                    // Guard 10
                    // Guard 11
                    // Guard 12
                    _Validator = new OrderValidator();
                    _Validator.ValidateAndThrow(model);
                }

                public Order Update(OrderModifyModel model)
                {
                    ArgumentNullException.ThrowIfNull(model);
                    _Validator.ValidateAndThrow(model);
                    return this;
                }
            }
            """;

        var addedOnce = EntitySyntaxEditor.EditEntityProperty(
            source, "Order", "public string Code { get; private set; } = string.Empty;", "Code", updateCtorAndUpdateMethod: true, remove: false);
        var addedTwice = EntitySyntaxEditor.EditEntityProperty(
            addedOnce, "Order", "public string Code { get; private set; } = string.Empty;", "Code", updateCtorAndUpdateMethod: true, remove: false);

        Assert.False(RoslynSyntaxHelpers.HasSyntaxErrors(addedOnce));
        Assert.Contains("public string Code { get; private set; }", addedOnce);
        Assert.Contains("Code = model.Code;", addedOnce);
        Assert.Equal(addedOnce, addedTwice);

        var removed = EntitySyntaxEditor.EditEntityProperty(
            addedOnce, "Order", "public string Code { get; private set; } = string.Empty;", "Code", updateCtorAndUpdateMethod: true, remove: true);

        Assert.False(RoslynSyntaxHelpers.HasSyntaxErrors(removed));
        Assert.DoesNotContain("public string Code", removed);
        Assert.DoesNotContain("Code = model.Code;", removed);
    }
}
