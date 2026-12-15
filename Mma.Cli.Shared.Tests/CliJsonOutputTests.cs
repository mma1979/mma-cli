using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;
using Mma.Cli.Shared.Reporting;
using System.Text.Json;
using Xunit;

namespace Mma.Cli.Shared.Tests;

public sealed class CliJsonOutputTests
{
    [Fact]
    public void StripGlobalFlags_ExtractsJsonAndDryRunFromAnyPosition()
    {
        var stripped = CliOutputContext.StripGlobalFlags(
            ["g", "e", "Order", "--dry-run", "--mapper", "mapster", "--json"],
            out var isJson,
            out var isDryRun);

        Assert.True(isJson);
        Assert.True(isDryRun);
        Assert.Equal(["g", "e", "Order", "--mapper", "mapster"], stripped);
    }

    [Fact]
    public void BeginJsonScope_SuppressesProseAndCapturesWarnings()
    {
        using (CliOutputContext.BeginJsonScope())
        {
            Assert.True(CliOutputContext.IsJsonMode);
            Output.Default("should not print");
            Output.Success("should not print");
            Output.Warning("watch out");

            var warnings = CliOutputContext.GetWarnings();
            Assert.Single(warnings);
            Assert.Equal("watch out", warnings[0]);
        }

        Assert.False(CliOutputContext.IsJsonMode);
    }

    [Fact]
    public void Serialize_ProducesValidCamelCaseEnvelope_WithErrorHint()
    {
        var ex = new MmaCliException("invalid_solution_path", "No .sln/.slnx found.", exitCode: 66);
        var envelope = new CliOutputEnvelope(
            Ok: false,
            Command: "g e",
            DryRun: true,
            SolutionPath: null,
            Mapper: null,
            Changes: [],
            Warnings: [],
            Error: new CliErrorRecord(ex.Code, ex.Message, CliOutputContext.ResolveErrorHint(ex.Code)));

        var json = CliOutputContext.Serialize(envelope);
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("dryRun").GetBoolean());
        Assert.Equal("invalid_solution_path", doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(".sln/.slnx", doc.RootElement.GetProperty("error").GetProperty("hint").GetString());
    }
}
