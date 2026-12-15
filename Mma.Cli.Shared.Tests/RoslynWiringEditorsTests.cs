using Mma.Cli.Shared.Roslyn;
using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class RoslynWiringEditorsTests
{
    [Fact]
    public void DbContextSyntaxEditor_RegistersDbSetAndConfig_Idempotently_WithCustomComments()
    {
        var source = """
            namespace Acme.Orders.EntityFramework;

            /// <summary>Custom XML doc added by AI agent</summary>
            public class ApplicationDbContext
            {
                // Custom comment
                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    base.OnModelCreating(modelBuilder);
                }
            }
            """;

        var first = DbContextSyntaxEditor.EnsureEntityRegistered(source, "Acme.Orders", "Invoice", "Invoices");
        var second = DbContextSyntaxEditor.EnsureEntityRegistered(first, "Acme.Orders", "Invoice", "Invoices");

        Assert.False(RoslynSyntaxHelpers.HasSyntaxErrors(first));
        Assert.Contains("DbSet<Invoice> Invoices", first);
        Assert.Contains("modelBuilder.ApplyConfiguration(new InvoiceConfig());", first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void ServicesDiSyntaxEditor_RegistersServiceBeforeReturn_Idempotently()
    {
        var source = """
            namespace Acme.Orders.Services;

            public static class ServicesDI
            {
                public static WebApplicationBuilder AddSolutionServices(this WebApplicationBuilder builder)
                {
                    // Custom middleware or service comment
                    return builder;
                }
            }
            """;

        var first = ServicesDiSyntaxEditor.EnsureServiceRegistered(source, "InvoiceService");
        var second = ServicesDiSyntaxEditor.EnsureServiceRegistered(first, "InvoiceService");

        Assert.False(RoslynSyntaxHelpers.HasSyntaxErrors(first));
        Assert.Contains("builder.Services.AddScoped<InvoiceService>();", first);
        Assert.True(first.IndexOf("AddScoped<InvoiceService>", StringComparison.Ordinal) < first.IndexOf("return builder;", StringComparison.Ordinal));
        Assert.Equal(first, second);
    }

    [Fact]
    public void MappingSyntaxEditor_SupportsBothAutoMapperAndMapster_Idempotently()
    {
        var autoMapperSource = """
            namespace Acme.Orders.Core;

            public class MappingProfile : Profile
            {
                public MappingProfile()
                {
                    // Existing custom comment
                }
            }
            """;

        var am1 = MappingSyntaxEditor.EnsureAutoMapperMappings(autoMapperSource, "Acme.Orders", "Invoice");
        var am2 = MappingSyntaxEditor.EnsureAutoMapperMappings(am1, "Acme.Orders", "Invoice");
        Assert.False(RoslynSyntaxHelpers.HasSyntaxErrors(am1));
        Assert.Contains("CreateMap<Invoice, InvoiceModifyModel>()", am1);
        Assert.Contains("CreateMap<Invoice, InvoiceReadModel>()", am1);
        Assert.Equal(am1, am2);

        var mapsterSource = """
            namespace Acme.Orders.Core;

            public sealed class MapsterConfig : IRegister
            {
                public void Register(TypeAdapterConfig config)
                {
                    config.Default.PreserveReference(true);
                }
            }
            """;

        var ms1 = MappingSyntaxEditor.EnsureMapsterMappings(mapsterSource, "Acme.Orders", "Invoice");
        var ms2 = MappingSyntaxEditor.EnsureMapsterMappings(ms1, "Acme.Orders", "Invoice");
        Assert.False(RoslynSyntaxHelpers.HasSyntaxErrors(ms1));
        Assert.Contains("config.NewConfig<Invoice, InvoiceModifyModel>();", ms1);
        Assert.Contains("config.NewConfig<Invoice, InvoiceReadModel>();", ms1);
        Assert.Equal(ms1, ms2);
    }
}
