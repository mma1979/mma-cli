using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;
using Mma.Cli.Shared.IO;
using Mma.Cli.Shared.Roslyn;

namespace Mma.Cli.Shared.Builders
{
    public class PropertiesBuilder
    {
        public string SolutionPath { get; private set; }
        public string SolutionName { get; private set; } = string.Empty;
        public string ProjectsPath { get; private set; } = string.Empty;
        public string Mapper { get; private set; } = string.Empty;

        public string EntityName { get; set; } = string.Empty;
        public string PropertyName { get; set; } = string.Empty;
        public string DataType { get; set; } = string.Empty;
        public bool Nullable { get; set; }
        public bool RemoveFlag { get; set; }
        public ICodeGenFileWriter FileWriter { get; private set; } = new DiskCodeGenFileWriter();

        public PropertiesBuilder WithFileWriter(ICodeGenFileWriter writer)
        {
            FileWriter = writer ?? new DiskCodeGenFileWriter();
            return this;
        }

        public PropertiesBuilder()
        {
            SolutionPath = Directory.GetCurrentDirectory();
        }

        public PropertiesBuilder(string solutionPath)
        {
            SolutionPath = solutionPath;
        }

        public static PropertiesBuilder New(string[] args, string mapper)
        {

            if (args.Length < 6)
            {
                throw new MmaCliException(
                    "invalid_arguments",
                    "Not enough arguments. Use `mma -h` to get help.",
                    exitCode: 2);
            }

            var builder = new PropertiesBuilder
            {
                Mapper = mapper,
                EntityName = IdentifierValidator.EnsureValid(args[2], nameof(EntityName)),
                PropertyName = IdentifierValidator.EnsureValid(args[3], nameof(PropertyName)),
                DataType = args[4],
                Nullable = args[5].ToLower() == "true",
                RemoveFlag = args.Contains(Flags.RemoveFlag),
            };

            (builder.SolutionName, builder.ProjectsPath) = BuildHelper.CheckSolutionPath(builder.SolutionPath);


            return builder;
        }

        public static PropertiesBuilder New(string[] args, string mapper, string solutionPath)
        {

            if (args.Length < 6)
            {
                throw new MmaCliException(
                    "invalid_arguments",
                    "Not enough arguments. Use `mma -h` to get help.",
                    exitCode: 2);
            }

            var builder = new PropertiesBuilder(solutionPath)
            {
                Mapper = mapper,
                EntityName = IdentifierValidator.EnsureValid(args[2], nameof(EntityName)),
                PropertyName = IdentifierValidator.EnsureValid(args[3], nameof(PropertyName)),
                DataType = args[4],
                Nullable = args[5].ToLower() == "true",
                RemoveFlag = args.Contains(Flags.RemoveFlag),
            };

            (builder.SolutionName, builder.ProjectsPath) = BuildHelper.CheckSolutionPath(builder.SolutionPath);


            return builder;
        }

        public PropertiesBuilder UpdateEntityModels()
        {
            var property = BuildProperty(false);

            void UpdateModifyModel()
            {
                var modelFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ModifyModel", FileWriter);

                var lines = FileWriter.ReadAllLines(modelFilePath).ToList();
                var index = Math.Max(0, lines.Count - 2);

                lines.Insert(index, property);

                FileWriter.WriteAllText(modelFilePath, string.Join('\n', lines));
            }

            void UpdateReadModel()
            {

                var modelFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ReadModel", FileWriter);

                var lines = FileWriter.ReadAllLines(modelFilePath).ToList();
                var index = Math.Max(0, lines.Count - 2);

                lines.Insert(index, property);

                FileWriter.WriteAllText(modelFilePath, string.Join('\n', lines));
            }

            void RemoveFromModifiyModel()
            {
                var modelFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ModifyModel", FileWriter);

                var lines = FileWriter.ReadAllLines(modelFilePath).ToList();
                var legacyProperty = BuildProperty(false, includeDefaultInitializer: false);
                var line = lines.FirstOrDefault(l => l.Contains(property))
                    ?? lines.FirstOrDefault(l => l.Contains(legacyProperty));
                var index = line is null ? -1 : lines.IndexOf(line);
                if (index < 0)
                {
                    return;
                }

                lines.RemoveAt(index);

                FileWriter.WriteAllText(modelFilePath, string.Join('\n', lines));
            }

            void RemoveFromReadModel()
            {

                var readDtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ReadModel", FileWriter);

                var lines = FileWriter.ReadAllLines(readDtoFilePath).ToList();
                var legacyProperty = BuildProperty(false, includeDefaultInitializer: false);
                var line = lines.FirstOrDefault(l => l.Contains(property))
                    ?? lines.FirstOrDefault(l => l.Contains(legacyProperty));
                var index = line is null ? -1 : lines.IndexOf(line);
                if (index < 0)
                {
                    return;
                }

                lines.RemoveAt(index);

                FileWriter.WriteAllText(readDtoFilePath, string.Join('\n', lines));
            }

            if (RemoveFlag)
            {
                RemoveFromModifiyModel();
                RemoveFromReadModel();
            }
            else
            {
                UpdateModifyModel();
                UpdateReadModel();
            }


            return this;
        }

        public PropertiesBuilder UpdateEntity()
        {
            var property = BuildProperty(true);
            var generatedPath = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{EntityName}.g.cs");
            var legacyPath = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{EntityName}.cs");
            var filePath = FileWriter.FileExists(generatedPath) ? generatedPath : legacyPath;

            var updated = EntitySyntaxEditor.EditEntityProperty(
                FileWriter.ReadAllText(filePath),
                EntityName,
                property,
                PropertyName,
                updateCtorAndUpdateMethod: true,
                remove: RemoveFlag);
            FileWriter.WriteAllText(filePath, updated);

            return this;
        }

        public PropertiesBuilder UpdateEntityConfig()
        {
            var generatedPath = Path.Combine(ProjectsPath, $"{SolutionName}.EntityFramework", "EntityConfigurations", $"{EntityName}Config.g.cs");
            var legacyPath = Path.Combine(ProjectsPath, $"{SolutionName}.EntityFramework", "EntityConfigurations", $"{EntityName}Config.cs");
            var path = FileWriter.FileExists(generatedPath) ? generatedPath : legacyPath;

            void UpdateConfig()
            {
                var config = DataType switch
                {
                    PkTypes.STRING => $"builder.Property(e => e.{PropertyName}).HasMaxLength(255);",
                    PkTypes.DECIMAL => $"builder.Property(e => e.{PropertyName}).HasColumnType(\"decimal(9,3)\");",
                    PkTypes.DATE_TIME => $"builder.Property(e => e.{PropertyName}).HasColumnType(\"datetime\");",
                    PkTypes.GUID when !Nullable => $"builder.Property(e => e.{PropertyName}).HasDefaultValueSql(\"newid()\");",
                    _ => ""
                };

                if (string.IsNullOrWhiteSpace(config))
                {
                    return;
                }

                var lines = FileWriter.ReadAllLines(path).ToList();
                var index = BuildHelper.FindEntityConfigInsertionIndex(lines);

                lines.Insert(index, config);

                FileWriter.WriteAllText(path, string.Join('\n', lines));
            }

            void RemoveConfig()
            {
                var config = DataType switch
                {
                    PkTypes.STRING => $"builder.Property(e => e.{PropertyName}).HasMaxLength(255);",
                    PkTypes.DECIMAL => $"builder.Property(e => e.{PropertyName}).HasColumnType(\"decimal(9,3)\");",
                    PkTypes.DATE_TIME => $"builder.Property(e => e.{PropertyName}).HasColumnType(\"datetime\");",
                    PkTypes.GUID => $"builder.Property(e => e.{PropertyName}).HasDefaultValueSql(\"newid()\");",
                    _ => ""
                };

                if (string.IsNullOrWhiteSpace(config))
                {
                    return;
                }

                var lines = FileWriter.ReadAllLines(path).ToList();
                var index = lines.FindIndex(l => l.Contains(config, StringComparison.Ordinal));
                if (index < 0 && DataType == PkTypes.GUID)
                {
                    var legacyConfig = $"builder.Property(e => e.{PropertyName}).HasDefaultValue(\"newid()\");";
                    index = lines.FindIndex(l => l.Contains(legacyConfig, StringComparison.Ordinal));
                }

                if (index < 0)
                {
                    return;
                }

                lines.RemoveAt(index);

                FileWriter.WriteAllText(path, string.Join('\n', lines));
            }

            if (RemoveFlag)
                RemoveConfig();
            else
                UpdateConfig();

            return this;
        }


        private string BuildProperty(bool isPrivateSet, bool includeDefaultInitializer = true)
        {
            var modifier = isPrivateSet ? "private " : "";
            string nullable = Nullable ? "?" : "";
            var initializer = includeDefaultInitializer
                && !Nullable
                && string.Equals(DataType, PkTypes.STRING, StringComparison.OrdinalIgnoreCase)
                ? " = string.Empty;"
                : "";

            return $"public {DataType}{nullable} {PropertyName} {{get; {modifier}set;}}{initializer}";
        }


    }
}
