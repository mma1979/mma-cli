using Mma.Cli.AppV4;
using Mma.Cli.Shared.Builders;
using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;
using Mma.Cli.Shared.IO;
using Mma.Cli.Shared.Mcp;
using Mma.Cli.Shared.Reporting;
using Mma.Cli.Shared.Schema;
using Mma.Cli.Shared.Solutions;

using Sharprompt;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

public class Program
{
    private static readonly string Version = Assembly.GetEntryAssembly()!
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "Unknown";

    private static readonly CancellationTokenSource ShutdownCts = new();

    static async Task<int> Main(string[] args)
    {
        Console.CancelKeyPress += OnCancelKeyPress;

        var effectiveArgs = CliOutputContext.StripGlobalFlags(args, out var isJson, out var isDryRun);
        var commandLabel = effectiveArgs.Length > 0 ? string.Join(' ', effectiveArgs.Take(2)) : "interactive";
        using var jsonScope = isJson ? CliOutputContext.BeginJsonScope() : null;

        try
        {
            return effectiveArgs.Length > 0
                ? await HandleCommandLineAsync(effectiveArgs, isJson, isDryRun)
                : await HandleInteractiveModeAsync();
        }
        catch (OperationCanceledException) when (ShutdownCts.IsCancellationRequested)
        {
            return 0;
        }
        catch (MmaCliException ex)
        {
            if (isJson)
            {
                Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                    Ok: false,
                    Command: commandLabel,
                    DryRun: isDryRun,
                    SolutionPath: null,
                    Mapper: null,
                    Changes: [],
                    Warnings: CliOutputContext.GetWarnings(),
                    Error: new CliErrorRecord(ex.Code, ex.Message, CliOutputContext.ResolveErrorHint(ex.Code)))));
            }
            else
            {
                Output.Error($"[{ex.Code}] {ex.Message}");
            }
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            if (isJson)
            {
                Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                    Ok: false,
                    Command: commandLabel,
                    DryRun: isDryRun,
                    SolutionPath: null,
                    Mapper: null,
                    Changes: [],
                    Warnings: CliOutputContext.GetWarnings(),
                    Error: new CliErrorRecord("unhandled_error", ex.Message))));
            }
            else
            {
                Output.Error($"An error occurred: {ex.Message}");
            }
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
        }
    }

    private static void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        if (!ShutdownCts.IsCancellationRequested)
        {
            e.Cancel = true;
            ShutdownCts.Cancel();
        }
    }

    private static async Task<int> HandleCommandLineAsync(string[] args, bool isJson, bool isDryRun)
    {
        var command = args[0].ToLowerInvariant();

        return command switch
        {
            CommandsFlags.New or CommandsFlags.NewShortHand => await HandleNewCommandAsync(args, isJson, isDryRun),
            CommandsFlags.Generate or CommandsFlags.GenerateShortHand => HandleGenerateCommand(args, isJson, isDryRun),
            CommandsFlags.UI => await HandleUICommand(args),
            CommandsFlags.Import => HandleImportCommand(args, isJson),
            CommandsFlags.Schema => HandleSchemaCommand(args, isJson),
            CommandsFlags.Mcp => await HandleMcpCommandAsync(args),
            CommandsFlags.Help or CommandsFlags.HelpShortHand => HandleHelpCommand(isJson),
            CommandsFlags.Version or CommandsFlags.VersionShortHand => HandleVersionCommand(isJson),
            _ => HandleInvalidCommand(isJson)
        };
    }

    private static async Task<int> HandleNewCommandAsync(string[] args, bool isJson, bool isDryRun)
    {
        var builder = SolutionBuilder.New(args);
        if (!isDryRun)
        {
            var runner = new DotnetTemplateRunner();
            builder.CreateSolutionDirectory();
            await builder.ScaffoldFromTemplateAsync(runner, cancellationToken: ShutdownCts.Token);
            builder.CreateMmaFolder();
        }

        if (isJson)
        {
            Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                Ok: true,
                Command: "new",
                DryRun: isDryRun,
                SolutionPath: builder.SolutionPath,
                Mapper: builder.Mapper,
                Changes: [],
                Warnings: CliOutputContext.GetWarnings())));
        }
        else
        {
            Output.Success(isDryRun ? $"[dry-run] Would create solution '{builder.SolutionName}' ({builder.Mapper}) at '{builder.SolutionPath}'." : "Solution Created");
        }
        return 0;
    }

    private static int HandleGenerateCommand(string[] args, bool isJson, bool isDryRun)
    {
        if (args.Length < 2)
        {
            throw new MmaCliException("invalid_arguments", "Generate command requires a component type (entity|property|relation).", exitCode: 2);
        }

        var component = args[1].ToLowerInvariant();

        return component switch
        {
            ComponentFlags.Entity or ComponentFlags.EntityShortHand => HandleEntityGeneration(args, isJson, isDryRun),
            ComponentFlags.Property or ComponentFlags.PropertyShortHand => HandlePropertyGeneration(args, isJson, isDryRun),
            ComponentFlags.Relation or ComponentFlags.RelationShortHand => HandleRelationGeneration(args, isJson, isDryRun),
            _ => HandleInvalidComponent(isJson)
        };
    }

    private static int HandleEntityGeneration(string[] args, bool isJson, bool isDryRun)
    {
        ICodeGenFileWriter writer = isDryRun ? new DryRunCodeGenFileWriter() : new DiskCodeGenFileWriter();
        var builder = EntityBuilder.New(args)
            .WithFileWriter(writer)
            .GenerateModels()
            .GenerateValidator()
            .GenerateEntity()
            .GenerateEntityConfig()
            .DbContextMapping()
            .GenerateService()
            .GenerateController();

        EmitCodeGenResult("generate entity", isJson, isDryRun, builder.SolutionPath, builder.Mapper, writer.GetRecordedChanges(), "Entity files generated");
        return 0;
    }

    private static int HandlePropertyGeneration(string[] args, bool isJson, bool isDryRun)
    {
        ICodeGenFileWriter writer = isDryRun ? new DryRunCodeGenFileWriter() : new DiskCodeGenFileWriter();
        var builder = PropertiesBuilder.New(args, BuildHelper.DetectMapper())
            .WithFileWriter(writer)
            .UpdateEntityModels()
            .UpdateEntity()
            .UpdateEntityConfig();

        EmitCodeGenResult("generate property", isJson, isDryRun, builder.SolutionPath, builder.Mapper, writer.GetRecordedChanges(), "Property has been generated");
        return 0;
    }

    private static int HandleRelationGeneration(string[] args, bool isJson, bool isDryRun)
    {
        ICodeGenFileWriter writer = isDryRun ? new DryRunCodeGenFileWriter() : new DiskCodeGenFileWriter();
        var builder = RelationsBuilder.New(args)
            .WithFileWriter(writer)
            .UpdateParentDtos()
            .UpdateChildDtos()
            .UpdateParentEntity()
            .UpdateChildEntity()
            .UpdateParentEntityConfig();

        EmitCodeGenResult("generate relation", isJson, isDryRun, builder.SolutionPath, builder.Mapper, writer.GetRecordedChanges(), "Relation has been generated");
        return 0;
    }

    private static void EmitCodeGenResult(
        string command,
        bool isJson,
        bool isDryRun,
        string solutionPath,
        string mapper,
        IReadOnlyList<FileChangeRecord> changes,
        string successMessage)
    {
        if (isJson)
        {
            Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                Ok: true,
                Command: command,
                DryRun: isDryRun,
                SolutionPath: solutionPath,
                Mapper: mapper,
                Changes: changes,
                Warnings: CliOutputContext.GetWarnings())));
            return;
        }

        if (isDryRun)
        {
            Output.Success($"[dry-run] {changes.Count} file(s) would be affected:");
            foreach (var change in changes)
            {
                Output.Default($"  [{change.Action}] {change.Path}");
            }
            return;
        }

        Output.Success(successMessage);
    }

    private static int HandleImportCommand(string[] args, bool isJson)
    {
        var importer = ImportFactory.New(args).Import();
        if (isJson)
        {
            Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                Ok: true,
                Command: "import",
                DryRun: false,
                SolutionPath: importer.SolutionPath,
                Mapper: null,
                Changes: [],
                Warnings: CliOutputContext.GetWarnings())));
        }
        return 0;
    }

    private static int HandleSchemaCommand(string[] args, bool isJson)
    {
        if (args.Length < 2 || !string.Equals(args[1], "validate", StringComparison.OrdinalIgnoreCase))
        {
            throw new MmaCliException("invalid_arguments", "Usage: mma schema validate [--path <dir>] [--json]", exitCode: 2);
        }

        var targetDir = Directory.GetCurrentDirectory();
        for (int i = 2; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--path", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                targetDir = Path.GetFullPath(args[++i]);
            }
        }

        var schemaPath = Path.Combine(targetDir, ".mma", "schema.json");
        var result = SchemaValidator.ValidateFile(schemaPath);

        if (isJson)
        {
            Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                Ok: result.IsValid,
                Command: "schema validate",
                DryRun: false,
                SolutionPath: targetDir,
                Mapper: null,
                Changes: [],
                Warnings: result.Issues.Where(i => i.Severity == "warning").Select(i => $"[{i.Code}] {i.Path}: {i.Message}").ToArray(),
                Error: result.IsValid ? null : new CliErrorRecord("schema_validation_failed", $"Schema validation failed with {result.Issues.Count(i => i.Severity == "error")} error(s).", CliOutputContext.ResolveErrorHint("schema_validation_failed")),
                Data: result)));
            return result.IsValid ? 0 : 2;
        }

        if (result.IsValid)
        {
            Output.Success($"Schema valid ({result.TableCount} tables, {result.RelationCount} relations): {schemaPath}");
            foreach (var warning in result.Issues.Where(i => i.Severity == "warning"))
            {
                Output.Warning($"[{warning.Code}] {warning.Path}: {warning.Message}");
            }
            return 0;
        }

        Output.Error($"Schema validation failed for '{schemaPath}':");
        foreach (var issue in result.Issues)
        {
            if (issue.Severity == "warning") Output.Warning($"[{issue.Code}] {issue.Path}: {issue.Message}");
            else Output.Error($"[{issue.Code}] {issue.Path}: {issue.Message}");
        }
        return 2;
    }

    private static async Task<int> HandleMcpCommandAsync(string[] args)
    {
        string? targetDir = null;
        bool noLocalDb = false;

        for (int i = 1; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--path", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                targetDir = args[++i];
            }
            else if (string.Equals(args[i], "--no-local-db", StringComparison.OrdinalIgnoreCase))
            {
                noLocalDb = true;
            }
        }

        var server = new MmaMcpServer(targetDir, Version.Split('+')[0], noLocalDb);
        await server.RunAsync(Console.In, Console.Out, ShutdownCts.Token);
        return 0;
    }

    private static Task<int> HandleUICommand(string[] args) =>
        UiLauncher.RunAsync(args, ShutdownCts.Token);

    private static int HandleHelpCommand(bool isJson)
    {
        if (isJson)
        {
            var cleanVersion = Version.Split('+')[0];
            Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                Ok: true,
                Command: "help",
                DryRun: false,
                SolutionPath: null,
                Mapper: null,
                Changes: [],
                Warnings: [],
                Data: new
                {
                    version = cleanVersion,
                    commands = new[]
                    {
                        new { name = "new", aliases = new[] { "n" }, description = "Create a new .NET 11 solution", options = new[] { "--mapper", "--frontend", "--aspire", "--template-source", "--template-version" } },
                        new { name = "generate", aliases = new[] { "g" }, description = "Generate or update entities, properties, or relations", options = new[] { "--mapper", "--split-partial", "--no-service", "--no-api", "--methods", "--remove" } },
                        new { name = "schema", aliases = Array.Empty<string>(), description = "Validate .mma/schema.json", options = new[] { "validate", "--path" } },
                        new { name = "mcp", aliases = Array.Empty<string>(), description = "Start stdio MCP server for AI coding agents", options = new[] { "--path", "--no-local-db" } },
                        new { name = "ui", aliases = Array.Empty<string>(), description = "Launch MMA CLI Studio visual ERD designer", options = new[] { "--port", "--path", "--no-browser", "--no-local-db" } },
                        new { name = "import", aliases = Array.Empty<string>(), description = "Import an existing solution into MMA CLI Studio", options = new[] { "--port", "--token" } },
                        new { name = "version", aliases = new[] { "-v", "--version" }, description = "Print CLI version", options = Array.Empty<string>() },
                        new { name = "help", aliases = new[] { "h", "-h", "--help" }, description = "Show help", options = Array.Empty<string>() }
                    },
                    globalOptions = new[] { "--json", "--dry-run", "--help", "--version" }
                })));
            return 0;
        }

        BuildHelper.Help(Version);
        return 0;
    }

    private static int HandleVersionCommand(bool isJson)
    {
        var cleanVersion = Version.Split('+')[0];
        if (isJson)
        {
            Console.WriteLine(CliOutputContext.Serialize(new CliOutputEnvelope(
                Ok: true,
                Command: "version",
                DryRun: false,
                SolutionPath: null,
                Mapper: null,
                Changes: [],
                Warnings: [],
                Data: new { version = cleanVersion })));
            return 0;
        }

        Output.Success($"""
.___  ___. .___  ___.      ___      
|   \/   | |   \/   |     /   \     
|  \  /  | |  \  /  |    /  ^  \    
|  |\/|  | |  |\/|  |   /  /_\  \   
|  |  |  | |  |  |  |  /  _____  \  
|__|  |__| |__|  |__| /__/     \__\ 

   mma {cleanVersion}
""");
        return 0;
    }

    private static int HandleInvalidCommand(bool isJson)
    {
        if (isJson)
        {
            throw new MmaCliException("invalid_command", "Invalid command. Run `mma --help` for usage.", exitCode: 2);
        }
        Output.Error("Invalid Command");
        BuildHelper.Help(Version);
        return -1;
    }

    private static int HandleInvalidComponent(bool isJson)
    {
        if (isJson)
        {
            throw new MmaCliException("invalid_component", "Invalid component. Expected entity|property|relation.", exitCode: 2);
        }
        Output.Error("Invalid Component");
        BuildHelper.Help(Version);
        return -1;
    }

    private static async Task<int> HandleInteractiveModeAsync()
    {
        var command = Prompt.Select("Select your command",
            new[] { Commands.NEW, Commands.GENERATE, Commands.UI },
            defaultValue: Commands.NEW);

        return command switch
        {
            Commands.NEW => await HandleInteractiveNewAsync(),
            Commands.GENERATE => HandleInteractiveGenerate(),
            Commands.UI => await HandleUICommand(["ui"]),
            _ => HandleInvalidCommand(false)
        };
    }

    private static async Task<int> HandleInteractiveNewAsync()
    {
        var solutionName = Prompt.Input<string>("Enter Solution Name");
        var mapper = Prompt.Select("Select the Mapper",
            new[] { Mappers.AutoMapper, Mappers.Mapster },
            defaultValue: Mappers.AutoMapper);

        var runner = new DotnetTemplateRunner();
        var builder = SolutionBuilder.New(solutionName, mapper).CreateSolutionDirectory();
        await builder.ScaffoldFromTemplateAsync(runner, cancellationToken: ShutdownCts.Token);
        builder.CreateMmaFolder();

        Output.Success("Solution Created");
        return 0;
    }

    private static int HandleInteractiveGenerate()
    {
        var componentType = Prompt.Select("Select Component",
            new[] {
                InteractiveComponents.AddEntity, InteractiveComponents.RemoveEntity,
                InteractiveComponents.AddProperty, InteractiveComponents.RemoveProperty,
                InteractiveComponents.AddRelation, InteractiveComponents.RemoveRelation
            },
            defaultValue: InteractiveComponents.AddEntity);

        return componentType switch
        {
            InteractiveComponents.AddEntity => GenerateEntityInteractive(false),
            InteractiveComponents.RemoveEntity => GenerateEntityInteractive(true),
            InteractiveComponents.AddProperty => GeneratePropertyInteractive(false),
            InteractiveComponents.RemoveProperty => GeneratePropertyInteractive(true),
            InteractiveComponents.AddRelation => GenerateRelationInteractive(false),
            InteractiveComponents.RemoveRelation => GenerateRelationInteractive(true),
            _ => -1
        };
    }

    private static int GenerateEntityInteractive(bool performRemove)
    {
        var entityName = Prompt.Input<string>("Enter Entity Name");
        var pkType = Prompt.Select("Select PK type",
            new[] { PkTypes.GUID, PkTypes.INT, PkTypes.LONG, PkTypes.DECIMAL, PkTypes.FLOAT, PkTypes.STRING, PkTypes.BOOL, PkTypes.DATE_TIME },
            defaultValue: PkTypes.GUID);
        var generateApi = Prompt.Select("Generate API controller?", new[] { "Yes", "No" }, defaultValue: "Yes") == "Yes";

        var args = BuildEntityArgs(entityName, pkType, generateApi, performRemove);

        EntityBuilder.New(args)
            .GenerateModels()
            .GenerateValidator()
            .GenerateEntity()
            .GenerateEntityConfig()
            .DbContextMapping()
            .GenerateService()
            .GenerateController(generateApi);

        Output.Success("Entity files generated");
        LogEquivalentCommand("entity", entityName, pkType, generateApi, performRemove);
        return 0;
    }

    private static int GeneratePropertyInteractive(bool performRemove)
    {
        var entityName = Prompt.Input<string>("Enter Entity Name");
        var propertyName = Prompt.Input<string>("Enter Property Name");
        var pType = Prompt.Select("Select Property type",
            new[] { PkTypes.GUID, PkTypes.INT, PkTypes.LONG, PkTypes.DECIMAL, PkTypes.FLOAT, PkTypes.STRING, PkTypes.BOOL, PkTypes.DATE_TIME },
            defaultValue: PkTypes.GUID);
        var nullable = Prompt.Select("Is Nullable?", new[] { "Yes", "No" }, defaultValue: "Yes") == "Yes";

        var args = BuildPropertyArgs(entityName, propertyName, pType, nullable, performRemove);

        PropertiesBuilder.New(args, BuildHelper.DetectMapper())
            .UpdateEntityModels()
            .UpdateEntity()
            .UpdateEntityConfig();

        Output.Success("Property has been generated");
        LogEquivalentCommand("property", entityName, propertyName, pType, nullable, performRemove);
        return 0;
    }

    private static int GenerateRelationInteractive(bool performRemove)
    {
        var parentEntityName = Prompt.Input<string>("Enter Reference Entity Name");
        var childEntityName = Prompt.Input<string>("Enter Child Entity Name");
        var foreignKeyName = Prompt.Input<string>("Enter Foreign Key Name:");
        var fkType = Prompt.Select("Select Foreign Key data type",
            new[] { PkTypes.GUID, PkTypes.INT, PkTypes.LONG, PkTypes.DECIMAL, PkTypes.FLOAT, PkTypes.STRING, PkTypes.BOOL, PkTypes.DATE_TIME },
            defaultValue: PkTypes.GUID);

        var args = BuildRelationArgs(parentEntityName, childEntityName, foreignKeyName, fkType, performRemove);

        RelationsBuilder.New(args)
            .UpdateParentDtos()
            .UpdateChildDtos()
            .UpdateParentEntity()
            .UpdateChildEntity()
            .UpdateParentEntityConfig();

        Output.Success("Relation has been generated");
        LogEquivalentCommand("relation", parentEntityName, childEntityName, foreignKeyName, fkType, performRemove);
        return 0;
    }

    // Helper methods for building command arguments
    private static string[] BuildEntityArgs(string entityName, string pkType, bool generateApi, bool performRemove)
    {
        var args = new List<string> { "g", "e", entityName, pkType, Flags.MapperFlag, BuildHelper.DetectMapper() };
        if (!generateApi) args.Add("--no-api");
        if (performRemove) args.Add("--remove");
        return args.ToArray();
    }

    private static string[] BuildPropertyArgs(string entityName, string propertyName, string pType, bool nullable, bool performRemove)
    {
        var args = new List<string> { "g", "p", entityName, propertyName, pType, nullable.ToString().ToLower() };
        if (performRemove) args.Add("--remove");
        return args.ToArray();
    }

    private static string[] BuildRelationArgs(string parentEntity, string childEntity, string foreignKey, string fkType, bool performRemove)
    {
        var args = new List<string> { "g", "r", parentEntity, childEntity, foreignKey, fkType };
        if (performRemove) args.Add("--remove");
        return args.ToArray();
    }

    private static void LogEquivalentCommand(string type, params object[] parameters)
    {
        var commandParts = new List<string> { "mma", "g", type };
        commandParts.AddRange(parameters.Select(p => p.ToString() ?? string.Empty).Where(s => !string.IsNullOrEmpty(s)));
        Output.Warning($"Equivalent Command: {string.Join(" ", commandParts)}");
    }
}