using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Helpers;
using Mma.Cli.Shared.Templates;
using Mma.Cli.Shared.Templates.AutoMapper;
using Mma.Cli.Shared.Templates.Mappster;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace Mma.Cli.Shared.Builders
{
    public class EntityBuilder
    {
        public string SolutionPath { get; private set; } = "";
        public string SolutionName { get; private set; } = "";
        public string ProjectsPath { get; private set; } = "";
        public string ComponentType { get; private set; } = "";
        public string ComponentName { get; private set; } = "";
        public string PkType { get; private set; } = "";
        public string Mapper { get; private set; } = "";
        public EntityCodeGenOptions CodeGenOptions { get; private set; } = EntityCodeGenOptions.Default;

        public EntityBuilder()
        {
            SolutionPath = Directory.GetCurrentDirectory();
        }

        public EntityBuilder(string solutionPath)
        {
            SolutionPath = solutionPath;
        }

        public static EntityBuilder New(string mapper, string entityName, string pkTyep)
        {
            var builder = new EntityBuilder
            {
                ComponentType = "Entity",
                ComponentName = entityName,
                PkType = pkTyep,
                Mapper = mapper
            };

            (builder.SolutionName, builder.ProjectsPath) = BuildHelper.CheckSolutionPath(builder.SolutionPath);

            return builder;
        }

        public static EntityBuilder New(string[] args)
        {
            var builder = new EntityBuilder();
            return InitializeFromArgs(builder, args);
        }

        public static EntityBuilder New(string[] args, string solutionPath)
        {
            var builder = new EntityBuilder(solutionPath);
            return InitializeFromArgs(builder, args);
        }

        private static EntityBuilder InitializeFromArgs(EntityBuilder builder, string[] args)
        {
            var mapperFlagIndex = Array.IndexOf(args, Flags.MapperFlag);
            string mapper;
            if (mapperFlagIndex >= 0 && mapperFlagIndex + 1 < args.Length)
            {
                mapper = args[mapperFlagIndex + 1].ToLowerInvariant() switch
                {
                    "mapster" => Mappers.Mapster,
                    _ => Mappers.AutoMapper
                };
            }
            else
            {
                mapper = Directory.Exists(builder.SolutionPath)
                    ? BuildHelper.DetectMapper(builder.SolutionPath)
                    : Mappers.AutoMapper;
            }

            if (args.Length < 3)
            {
                throw new Mma.Cli.Shared.Exceptions.MmaCliException(
                    "invalid_arguments",
                    "Not enough arguments. Use `mma -h` to get help.",
                    exitCode: 2);
            }

            builder.ComponentType = args[1];
            builder.ComponentName = IdentifierValidator.EnsureValid(args[2], nameof(ComponentName));
            builder.PkType = args.Length > 3 && !args[3].StartsWith("--", StringComparison.Ordinal) ? args[3] : PkTypes.GUID;
            builder.Mapper = mapper;
            builder.CodeGenOptions = EntityCodeGenOptions.FromArgs(args);

            (builder.SolutionName, builder.ProjectsPath) = BuildHelper.CheckSolutionPath(builder.SolutionPath);

            return builder;
        }

        public EntityBuilder WithCodeGenOptions(EntityCodeGenOptions options)
        {
            CodeGenOptions = options ?? EntityCodeGenOptions.Default;
            return this;
        }


        public EntityBuilder GenerateModels()
        {
            var fileName = Mapper switch
            {
                Mappers.Mapster => $"{ComponentName}ModifyModel.g.cs",
                _ => $"{ComponentName}ModifyModel.cs"
            };
            var path = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Models", ComponentName, fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            using StreamWriter writer = new(path);
            writer.Write(
               (Mapper is Mappers.Mapster ? Templates.Mappster.ModifyModel.Template : Templates.AutoMapper.ModifyModel.Template)
                    .Replace("$SolutionName", SolutionName)
                    .Replace("$EntityName", ComponentName)
                    .Replace("$PK", PkType)
            );
            writer.Flush();
            writer.Close();

            void BuildReadModel()
            {
                var fileName = Mapper switch
                {
                    Mappers.Mapster => $"{ComponentName}ReadModel.g.cs",
                    _ => $"{ComponentName}ReadModel.cs"
                };
                var path = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Models", ComponentName, fileName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using StreamWriter writer = new(path);
                writer.Write(
                     (Mapper is Mappers.Mapster ? Templates.Mappster.ReadModel.Template : Templates.AutoMapper.ReadModel.Template)
                        .Replace("$SolutionName", SolutionName)
                        .Replace("$EntityName", ComponentName)
                        .Replace("$PK", PkType)
                );
                writer.Flush();
                writer.Close();
            }
            BuildReadModel();
            if (Mapper == Mappers.AutoMapper)
            {
                
                BuildAutoMapperProfile();
            }


            return this;
        }

        private void BuildAutoMapperProfile()
        {
            var path = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "MappingProfile.cs");
            List<string> ReadLines()
            {

                using StreamReader sr = new(path);
                var lines = new List<string>();
                while (true)
                {
                    var line = sr.ReadLine();
                    if (line is null) break;
                    lines.Add(line);
                }
                sr.Close();

                return lines;
            }

            void InsertAutoMapperConfig(List<string> ls)
            {
                var idx = ls.FindLastIndex(l => l.Contains("CreateMap<", StringComparison.Ordinal));
                if (idx < 0)
                {
                    idx = ls.FindIndex(l => l.Contains("// Example:", StringComparison.Ordinal));
                }
                if (idx < 0)
                {
                    var ctorIdx = ls.FindIndex(l => l.Contains("public MappingProfile()", StringComparison.Ordinal));
                    if (ctorIdx >= 0)
                    {
                        idx = ls.FindIndex(ctorIdx, l => l.Contains('{'));
                    }
                }
                if (idx < 0)
                {
                    idx = ls.FindLastIndex(l => l.TrimEnd().EndsWith(';'));
                }
                if (idx < 0)
                {
                    throw new InvalidOperationException($"Could not find insertion point in '{path}'.");
                }

                ls.Insert(idx + 1,
                    Templates.AutoMapper.Config.Template
                        .Replace("$EntityName", ComponentName));
            }

            void RewriteAutoMapperProfile(List<string> ls)
            {


                var content = string.Join('\n', ls);
                using StreamWriter sw = new(path);
                sw.Write(content);
                sw.Flush();
                sw.Close();
            }

            var lines = ReadLines();
            BuildHelper.EnsureUsingDirective(lines, $"using {SolutionName}.Core.Database.Tables;");
            InsertAutoMapperConfig(lines);
            RewriteAutoMapperProfile(lines);


        }

        public EntityBuilder GenerateValidator()
        {
            var path = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Validations", $"{ComponentName}Validator.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            using StreamWriter writer = new(path);
            writer.Write(
                Validator.Template
                    .Replace("$SolutionName", SolutionName)
                    .Replace("$EntityName", ComponentName)
            );
            writer.Flush();
            writer.Close();

            return this;
        }

        public EntityBuilder GenerateEntity()
        {
            var path = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{ComponentName}.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var template = Mapper switch
            {
                Mappers.Mapster => Templates.Mappster.Entity.Template,
                _ => Templates.AutoMapper.Entity.Template
            };

            using StreamWriter writer = new(path);
            writer.Write(
                template
                    .Replace("$SolutionName", SolutionName)
                    .Replace("$EntityName", ComponentName)
                    .Replace("$PK", PkType)
            );
            writer.Flush();
            writer.Close();

            return this;
        }

        public EntityBuilder GenerateEntityConfig()
        {

            var path = Path.Combine(ProjectsPath, $"{SolutionName}.EntityFramework", "EntityConfigurations", $"{ComponentName}Config.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var entitySetName = BuildHelper.GetSetName(ComponentName);

            using StreamWriter writer = new(path);
            writer.Write(
                (Mapper is Mappers.Mapster? MappsterEntityConfig.Template : EntityConfig.Template)
                    .Replace("$SolutionName", SolutionName)
                    .Replace("$EntityName", ComponentName)
                    .Replace("$EntitySetName", entitySetName)
            );
            writer.Flush();
            writer.Close();

            return this;
        }
               

        public EntityBuilder DbContextMapping()
        {
            var path = Path.Combine(ProjectsPath, $"{SolutionName}.EntityFramework", "ApplicationDbContext.cs");

            List<string> ReadLines()
            {

                using StreamReader sr = new(path);
                var lines = new List<string>();
                while (true)
                {
                    var line = sr.ReadLine();
                    if (line is null) break;
                    lines.Add(line);
                }
                sr.Close();

                return lines;
            }

            void InsertDbSetEntry(List<string> ls, string setName)
            {
                var idx = ls.FindLastIndex(l => l.Contains("public virtual DbSet<", StringComparison.Ordinal));
                if (idx < 0)
                {
                    idx = ls.FindIndex(l => l.Contains("// Add your domain DbSets here", StringComparison.Ordinal));
                }
                if (idx < 0)
                {
                    var onModelIdx = ls.FindIndex(l => l.Contains("OnModelCreating", StringComparison.Ordinal));
                    idx = onModelIdx > 0 ? onModelIdx - 1 : -1;
                }
                if (idx < 0)
                {
                    throw new InvalidOperationException($"Could not find DbSet insertion point in '{path}'.");
                }

                ls.Insert(idx + 1,
                    Templates.DbSetEntry.Template
                        .Replace("$EntityName", ComponentName)
                        .Replace("$EntitySetName", setName));
            }

            void InsertConfigEntry(List<string> ls)
            {
                var idx = ls.FindLastIndex(l => l.Contains("modelBuilder.ApplyConfiguration(new", StringComparison.Ordinal));
                if (idx < 0)
                {
                    idx = ls.FindIndex(l => l.Contains("// Apply your domain entity configurations here", StringComparison.Ordinal));
                }
                if (idx < 0)
                {
                    idx = ls.FindIndex(l => l.Contains("base.OnModelCreating(modelBuilder);", StringComparison.Ordinal));
                }
                if (idx < 0)
                {
                    throw new InvalidOperationException($"Could not find ApplyConfiguration insertion point in '{path}'.");
                }

                ls.Insert(idx + 1,
                    ConfigEntry.Template
                        .Replace("$EntityName", ComponentName));
            }

            void RewriteApplicationDbContext(List<string> ls)
            {
                var content = string.Join('\n', ls);
                using StreamWriter sw = new(path);
                sw.Write(content);
                sw.Flush();
                sw.Close();
            }

            var entitySetName = BuildHelper.GetSetName(ComponentName);
            var lines = ReadLines();
            BuildHelper.EnsureUsingDirective(lines, $"using {SolutionName}.Core.Database.Tables;");
            BuildHelper.EnsureUsingDirective(lines, $"using {SolutionName}.EntityFramework.EntityConfigurations;");
            InsertDbSetEntry(lines, entitySetName);
            InsertConfigEntry(lines);
            RewriteApplicationDbContext(lines);


            return this;
        }

        public EntityBuilder GenerateService() => GenerateService(CodeGenOptions.GenerateService);

        public EntityBuilder GenerateService(bool generate)
        {
            if (!generate) return this;

            var path = Path.Combine(ProjectsPath, $"{SolutionName}.Services", $"{ComponentName}Service.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var entitySetName = BuildHelper.GetSetName(ComponentName);
            var entityNameVar = $"{ComponentName[0].ToString().ToLower()}{ComponentName.AsSpan(1).ToString()}";

            var template = Mapper switch
            {
                Mappers.Mapster => Templates.Mappster.Service.Render(CodeGenOptions),
                _ => Templates.AutoMapper.Service.Render(CodeGenOptions)
            };

            using StreamWriter writer = new(path);
            writer.Write(
                template
                    .Replace("$SolutionName", SolutionName)
                    .Replace("$EntityName", ComponentName)
                    .Replace("$EntityVarName", entityNameVar)
                    .Replace("$EntitySetName", entitySetName)
                    .Replace("$PK", PkType)
            );
            writer.Flush();
            writer.Close();

            RegisterServiceInDi();

            return this;
        }

        private void RegisterServiceInDi()
        {
            var servicesDiPath = Path.Combine(ProjectsPath, $"{SolutionName}.Services", "ServicesDI.cs");
            if (!File.Exists(servicesDiPath))
            {
                return;
            }

            var serviceTypeName = $"{ComponentName}Service";
            var registrationLine = $"        builder.Services.AddScoped<{serviceTypeName}>();";
            var lines = File.ReadAllLines(servicesDiPath).ToList();

            if (lines.Any(l => l.Contains($"AddScoped<{serviceTypeName}>", StringComparison.Ordinal)
                || l.Contains($"AddTransient<{serviceTypeName}>", StringComparison.Ordinal)
                || l.Contains($"AddSingleton<{serviceTypeName}>", StringComparison.Ordinal)))
            {
                return;
            }

            var idx = lines.FindLastIndex(l => l.Contains("builder.Services.AddScoped<", StringComparison.Ordinal));
            if (idx < 0)
            {
                idx = lines.FindIndex(l => l.Contains("// Register your solution-specific services here", StringComparison.Ordinal));
            }
            if (idx < 0)
            {
                idx = lines.FindIndex(l => l.Contains("return builder;", StringComparison.Ordinal)) - 1;
            }
            if (idx < 0)
            {
                return;
            }

            lines.Insert(idx + 1, registrationLine);
            using StreamWriter sw = new(servicesDiPath);
            sw.Write(string.Join('\n', lines));
            sw.Flush();
            sw.Close();
        }

        public EntityBuilder GenerateController() => GenerateController(CodeGenOptions.EffectiveGenerateApiController);

        public EntityBuilder GenerateController(bool generate)
        {
            if (!generate || !CodeGenOptions.GenerateService) return this;

            var entitySetName = BuildHelper.GetSetName(ComponentName);
            var entityNameVar = $"{ComponentName[0].ToString().ToLower()}{ComponentName.AsSpan(1).ToString()}";

            var path = Path.Combine(ProjectsPath, $"{SolutionName}.AppApi", "Controllers", "v1", $"{entitySetName}Controller.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var template = Mapper is Mappers.Mapster
                ? MappsterController.Render(CodeGenOptions)
                : Controller.Render(CodeGenOptions);

            using StreamWriter writer = new(path);
            writer.Write(
               template
                    .Replace("$SolutionName", SolutionName)
                    .Replace("$EntityName", ComponentName)
                    .Replace("$EntityVarName", entityNameVar)
                    .Replace("$EntitySetName", entitySetName)
                    .Replace("$EntityResourceName", entitySetName.ToLowerInvariant())
                    .Replace("$PK", PkType)
            );
            writer.Flush();
            writer.Close();

            return this;
        }
    }
}
