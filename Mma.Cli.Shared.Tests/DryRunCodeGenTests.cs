using Mma.Cli.Shared.Builders;
using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.IO;
using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class DryRunCodeGenTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _solutionDir;

    public DryRunCodeGenTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mma-dryrun-tests-{Guid.NewGuid():N}");
        _solutionDir = Path.Combine(_tempRoot, "Acme.DryRun");

        Directory.CreateDirectory(Path.Combine(_solutionDir, "Acme.DryRun.Core"));
        Directory.CreateDirectory(Path.Combine(_solutionDir, "Acme.DryRun.EntityFramework"));
        Directory.CreateDirectory(Path.Combine(_solutionDir, "Acme.DryRun.Services"));
        Directory.CreateDirectory(Path.Combine(_solutionDir, "Acme.DryRun.AppApi", "Controllers", "v1"));

        File.WriteAllText(Path.Combine(_solutionDir, "Acme.DryRun.slnx"), "<Solution />");
        File.WriteAllText(Path.Combine(_solutionDir, "Acme.DryRun.Core", "MapsterConfig.cs"), "public sealed class MapsterConfig {}");
        File.WriteAllText(Path.Combine(_solutionDir, "Acme.DryRun.EntityFramework", "ApplicationDbContext.cs"), """
            namespace Acme.DryRun.EntityFramework;
            public class ApplicationDbContext
            {
                // Add your domain DbSets here
                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    // Apply your domain entity configurations here
                    base.OnModelCreating(modelBuilder);
                }
            }
            """);
        File.WriteAllText(Path.Combine(_solutionDir, "Acme.DryRun.Services", "ServicesDI.cs"), """
            namespace Acme.DryRun.Services;
            public static class ServicesDI
            {
                public static WebApplicationBuilder AddSolutionServices(this WebApplicationBuilder builder)
                {
                    // Register your solution-specific services here
                    return builder;
                }
            }
            """);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public void EntityBuilder_DryRun_MutatesZeroFilesOnDisk_AndRecordsUnifiedDiffs()
    {
        var filesBefore = Directory.GetFiles(_solutionDir, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var dbContextBefore = File.ReadAllText(Path.Combine(_solutionDir, "Acme.DryRun.EntityFramework", "ApplicationDbContext.cs"));

        var dryRunWriter = new DryRunCodeGenFileWriter();
        EntityBuilder.New(["g", "e", "Order", "Guid", "--mapper", "mapster"], _solutionDir)
            .WithFileWriter(dryRunWriter)
            .GenerateModels()
            .GenerateValidator()
            .GenerateEntity()
            .GenerateEntityConfig()
            .DbContextMapping()
            .GenerateService()
            .GenerateController();

        var filesAfter = Directory.GetFiles(_solutionDir, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var dbContextAfter = File.ReadAllText(Path.Combine(_solutionDir, "Acme.DryRun.EntityFramework", "ApplicationDbContext.cs"));

        Assert.Equal(filesBefore, filesAfter);
        Assert.Equal(dbContextBefore, dbContextAfter);

        var changes = dryRunWriter.GetRecordedChanges();
        Assert.True(changes.Count >= 7);
        Assert.Contains(changes, c => c.Action == "created" && c.Path.EndsWith("Order.cs", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(c.UnifiedDiff));
        Assert.Contains(changes, c => c.Action == "modified" && c.Path.EndsWith("ApplicationDbContext.cs", StringComparison.OrdinalIgnoreCase) && c.UnifiedDiff!.Contains("DbSet<Order>"));
        Assert.Contains(changes, c => c.Action == "modified" && c.Path.EndsWith("ServicesDI.cs", StringComparison.OrdinalIgnoreCase) && c.UnifiedDiff!.Contains("AddScoped<OrderService>"));
    }
}
