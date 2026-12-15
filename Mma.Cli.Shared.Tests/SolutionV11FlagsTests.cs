using Mma.Cli.Shared.Builders;
using Mma.Cli.Shared.Solutions;
using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class SolutionV11FlagsTests : IDisposable
{
    private readonly string _tempRoot;

    public SolutionV11FlagsTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mma-v11-flags-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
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
    public async Task SolutionBuilder_ForwardsFrontendAndAspireFlagsToTemplateRunner()
    {
        var runner = new RecordingTemplateRunner();
        var builder = SolutionBuilder.New(["new", "Acme.Micro", "--mapper", "mapster", "--frontend", "none", "--aspire"])
            .CreateSolutionDirectory(_tempRoot);

        await builder.ScaffoldFromTemplateAsync(runner, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("none", builder.Frontend);
        Assert.True(builder.Aspire);
        Assert.NotNull(runner.CapturedTemplateArgs);
        Assert.Equal("none", runner.CapturedTemplateArgs!["frontend"]);
        Assert.Equal("true", runner.CapturedTemplateArgs["aspire"]);
    }

    private sealed class RecordingTemplateRunner : IDotnetTemplateRunner
    {
        public IReadOnlyDictionary<string, string>? CapturedTemplateArgs { get; private set; }

        public Task<bool> IsTemplateInstalledAsync(string shortName, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<string?> GetInstalledPackageVersionAsync(string packageId, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(SolutionTemplateCatalog.DefaultTemplateVersion);

        public Task<TemplateCommandResult> InstallPackageAsync(string packageId, string? version = null, string? nugetSource = null, bool force = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TemplateCommandResult(true, "", "", 0));

        public Task<TemplateCommandResult> InstantiateAsync(string shortName, string solutionName, string outputDirectory, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TemplateCommandResult(true, "", "", 0));

        public Task<TemplateCommandResult> InstantiateAsync(string shortName, string solutionName, string outputDirectory, IReadOnlyDictionary<string, string>? templateArgs, CancellationToken cancellationToken = default)
        {
            CapturedTemplateArgs = templateArgs;
            return Task.FromResult(new TemplateCommandResult(true, "", "", 0));
        }
    }
}
