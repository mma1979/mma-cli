using Mma.Cli.Shared.Builders;
using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Helpers;

using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class V10CodeGenCompatibilityTests : IDisposable
{
    private readonly string _tempRoot;

    public V10CodeGenCompatibilityTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mma-v10-compat-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Ignore temp cleanup races on Windows.
        }
    }

    private string CreateV10ThinSolution(string solutionName)
    {
        var slnDir = Path.Combine(_tempRoot, solutionName);
        Directory.CreateDirectory(slnDir);
        File.WriteAllText(Path.Combine(slnDir, $"{solutionName}.slnx"), "<Solution />");

        var coreDir = Path.Combine(slnDir, $"{solutionName}.Core");
        var efDir = Path.Combine(slnDir, $"{solutionName}.EntityFramework");
        var servicesDir = Path.Combine(slnDir, $"{solutionName}.Services");
        var apiDir = Path.Combine(slnDir, $"{solutionName}.AppApi");
        Directory.CreateDirectory(coreDir);
        Directory.CreateDirectory(efDir);
        Directory.CreateDirectory(servicesDir);
        Directory.CreateDirectory(apiDir);

        File.WriteAllText(Path.Combine(coreDir, "MappingProfile.cs"), $$"""
            namespace {{solutionName}}.Core;

            public class MappingProfile : Profile
            {
                public MappingProfile()
                {
                    // Example: CreateMap<MyEntity, MyEntityReadModel>();
                }
            }
            """);

        File.WriteAllText(Path.Combine(efDir, "ApplicationDbContext.cs"), $$"""
            namespace {{solutionName}}.EntityFramework;

            public class ApplicationDbContext : Mma.EntityFramework.ApplicationDbContext
            {
                public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

                // Add your domain DbSets here

                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    base.OnModelCreating(modelBuilder);
                    // Apply your domain entity configurations here
                }
            }
            """);

        File.WriteAllText(Path.Combine(servicesDir, "ServicesDI.cs"), $$"""
            namespace {{solutionName}}.Services;

            public static class ServicesDI
            {
                public static WebApplicationBuilder AddSolutionServices(this WebApplicationBuilder builder)
                {
                    return builder;
                }
            }
            """);

        return slnDir;
    }

    [Fact]
    public void EntityBuilder_Succeeds_On_Fresh_V10_Thin_Template_And_Emits_Mma_Namespaces()
    {
        var slnDir = CreateV10ThinSolution("Acme.Orders");

        var builder = EntityBuilder.New(["g", "e", "Invoice", "Guid"], slnDir);
        builder
            .GenerateModels()
            .GenerateValidator()
            .GenerateEntity()
            .GenerateEntityConfig()
            .DbContextMapping()
            .GenerateService()
            .GenerateController();

        var dbContext = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.EntityFramework", "ApplicationDbContext.cs"));
        Assert.Contains("using Acme.Orders.Core.Database.Tables;", dbContext);
        Assert.Contains("using Acme.Orders.EntityFramework.EntityConfigurations;", dbContext);
        Assert.Contains("DbSet<Invoice>", dbContext);
        Assert.Contains("ApplyConfiguration(new InvoiceConfig())", dbContext);

        var mappingProfile = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.Core", "MappingProfile.cs"));
        Assert.Contains("using Acme.Orders.Core.Database.Tables;", mappingProfile);
        Assert.Contains("CreateMap<Invoice", mappingProfile);

        var service = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.Services", "InvoiceService.cs"));
        Assert.Contains("using Mma.Caching;", service);
        Assert.Contains("using ApplicationDbContext = Acme.Orders.EntityFramework.ApplicationDbContext;", service);
        Assert.DoesNotContain(".Services.Chache", service);

        var servicesDi = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.Services", "ServicesDI.cs"));
        Assert.Contains("builder.Services.AddScoped<InvoiceService>();", servicesDi);

        var controller = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.AppApi", "Controllers", "v1", "InvoicesController.cs"));
        Assert.Contains("using Mma.AspNetCore.Controllers.v1;", controller);
        Assert.Contains("using Mma.AspNetCore.Infrastructure.Attributes;", controller);
        Assert.Contains("(User.FindFirstValue(\"Id\") ?? string.Empty).ToGuid()", controller);
        Assert.DoesNotContain(".Infrastrcture.", controller);
    }

    [Fact]
    public void PropertiesAndRelations_InsertAfterDeletedDateColumnType_AndAvoidNullableWarnings()
    {
        var slnDir = CreateV10ThinSolution("Acme.Orders");
        EntityBuilder.New(["g", "e", "Country", "Guid"], slnDir)
            .GenerateModels().GenerateValidator().GenerateEntity().GenerateEntityConfig().DbContextMapping();
        EntityBuilder.New(["g", "e", "Client", "Guid"], slnDir)
            .GenerateModels().GenerateValidator().GenerateEntity().GenerateEntityConfig().DbContextMapping();

        PropertiesBuilder.New(["g", "p", "Country", "Name", "string", "false"], Mappers.AutoMapper, slnDir)
            .UpdateEntityModels().UpdateEntity().UpdateEntityConfig();
        PropertiesBuilder.New(["g", "p", "Client", "ExternalRef", "Guid", "true"], Mappers.AutoMapper, slnDir)
            .UpdateEntityModels().UpdateEntity().UpdateEntityConfig();
        RelationsBuilder.New(["g", "r", "Country", "Client", "CountryId", "Guid"], slnDir)
            .UpdateParentDtos().UpdateChildDtos().UpdateParentEntity().UpdateChildEntity().UpdateParentEntityConfig();

        var countryEntity = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.Core", "Database", "Tables", "Country.cs"));
        Assert.Contains("CountryValidator? _Validator;", countryEntity);
        Assert.Contains("public string Name {get; private set;} = string.Empty;", countryEntity);

        var countryConfig = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.EntityFramework", "EntityConfigurations", "CountryConfig.cs"));
        var deletedDateIdx = countryConfig.IndexOf("builder.Property(e => e.DeletedDate)", StringComparison.Ordinal);
        var hasColumnTypeIdx = countryConfig.IndexOf(".HasColumnType(\"datetime\");", deletedDateIdx, StringComparison.Ordinal);
        var nameConfigIdx = countryConfig.IndexOf("builder.Property(e => e.Name).HasMaxLength(255);", StringComparison.Ordinal);
        var relConfigIdx = countryConfig.IndexOf("builder.HasMany(e => e.Clients)", StringComparison.Ordinal);
        Assert.True(deletedDateIdx >= 0 && hasColumnTypeIdx > deletedDateIdx);
        Assert.True(nameConfigIdx > hasColumnTypeIdx, "Property config must be inserted after DeletedDate .HasColumnType(\"datetime\");");
        Assert.True(relConfigIdx > hasColumnTypeIdx, "Relation config must be inserted after DeletedDate .HasColumnType(\"datetime\");");

        var clientConfig = File.ReadAllText(Path.Combine(slnDir, "Acme.Orders.EntityFramework", "EntityConfigurations", "ClientConfig.cs"));
        Assert.DoesNotContain("ExternalRef", clientConfig);
    }

    [Theory]
    [InlineData("Country", "Countries")]
    [InlineData("ApiKey", "ApiKeys")]
    [InlineData("AoiKey", "AoiKeys")]
    [InlineData("Status", "Statuses")]
    [InlineData("Client", "Clients")]
    public void BuildHelper_GetSetName_HandlesConsonantAndVowelY(string singular, string expectedPlural)
    {
        Assert.Equal(expectedPlural, BuildHelper.GetSetName(singular));
    }

    [Fact]
    public void PropertiesBuilder_Remove_Int_Property_Does_Not_Delete_First_Line_Of_EntityConfig()
    {
        var slnDir = CreateV10ThinSolution("Acme.Orders");
        EntityBuilder.New(["g", "e", "Invoice", "Guid"], slnDir)
            .GenerateModels()
            .GenerateValidator()
            .GenerateEntity()
            .GenerateEntityConfig();

        PropertiesBuilder.New(["g", "p", "Invoice", "Quantity", "int", "false"], Mappers.AutoMapper, slnDir)
            .UpdateEntity()
            .UpdateEntityConfig();

        PropertiesBuilder.New(["g", "p", "Invoice", "Quantity", "int", "false", Flags.RemoveFlag], Mappers.AutoMapper, slnDir)
            .UpdateEntity()
            .UpdateEntityConfig();

        var configLines = File.ReadAllLines(Path.Combine(slnDir, "Acme.Orders.EntityFramework", "EntityConfigurations", "InvoiceConfig.cs"));
        Assert.StartsWith("using ", configLines[0]);
    }

    [Theory]
    [InlineData("Invoice", true)]
    [InlineData("_Order2", true)]
    [InlineData("../Evil", false)]
    [InlineData("--force", false)]
    [InlineData("123Bad", false)]
    [InlineData("Has Space", false)]
    [InlineData("", false)]
    public void IdentifierValidator_Validates_Identifiers(string input, bool expected)
    {
        Assert.Equal(expected, IdentifierValidator.IsValid(input));
    }

    [Fact]
    public void EntityCodeGenOptions_All_Enables_All_Six_Service_Methods()
    {
        var opts = EntityCodeGenOptions.FromServiceMethodsCsv(true, true, "all");

        Assert.True(opts.GetAll);
        Assert.True(opts.Select);
        Assert.True(opts.Find);
        Assert.True(opts.Add);
        Assert.True(opts.Update);
        Assert.True(opts.Delete);
    }
}
