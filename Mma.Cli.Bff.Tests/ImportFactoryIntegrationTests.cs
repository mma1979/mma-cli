using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

using Mma.Cli.Shared.Builders;
using Mma.Cli.Shared.Exceptions;

using Xunit;

namespace Mma.Cli.Bff.Tests;

public sealed class ImportFactoryIntegrationTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _dataDir;
    private readonly string _solutionDir;

    public ImportFactoryIntegrationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mma-import-tests-{Guid.NewGuid():N}");
        _dataDir = Path.Combine(_tempRoot, "data");
        _solutionDir = Path.Combine(_tempRoot, "Acme.ImportDemo");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(Path.Combine(_solutionDir, "Acme.ImportDemo.Core"));
        File.WriteAllText(Path.Combine(_solutionDir, "Acme.ImportDemo.slnx"), "<Solution />");
        File.WriteAllText(Path.Combine(_solutionDir, "Acme.ImportDemo.Core", "MapsterConfig.cs"), "public sealed class MapsterConfig {}");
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

    private WebApplicationFactory<Program> CreateFactory(string? token)
    {
        var config = new Dictionary<string, string?>
        {
            ["MMA_CLI_DATA_DIR"] = _dataDir,
            ["MMA_CLI_MODE"] = "local",
        };
        if (token is not null)
        {
            config["MMA_UI_TOKEN"] = token;
        }

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(config));
        });
    }

    [Fact]
    public async Task Import_WithValidSessionToken_ExchangesCookie_AndImportsProject()
    {
        const string token = "phase0-import-secret-token";
        using var factory = CreateFactory(token);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost:5080")
        });

        var importer = ImportFactory.New(["import", _solutionDir, "--port", "5080", "--token", token]);
        await importer.ImportAsync(client, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Import_WithoutToken_WhenSessionAuthEnabled_ThrowsImportFailed()
    {
        using var factory = CreateFactory("phase0-import-secret-token");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost:5080")
        });

        var previousEnv = Environment.GetEnvironmentVariable("MMA_UI_TOKEN");
        Environment.SetEnvironmentVariable("MMA_UI_TOKEN", null);
        try
        {
            var importer = ImportFactory.New(["import", _solutionDir]);
            var ex = await Assert.ThrowsAsync<MmaCliException>(() => importer.ImportAsync(client, TestContext.Current.CancellationToken));
            Assert.Equal("import_failed", ex.Code);
            Assert.Equal(1, ex.ExitCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MMA_UI_TOKEN", previousEnv);
        }
    }
}
