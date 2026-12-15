using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;
using Mma.Cli.Shared.IO;
using Mma.Cli.Shared.Roslyn;

namespace Mma.Cli.Shared.Builders
{
    public class RelationsBuilder
    {
        public string SolutionPath { get; private set; } = "";
        public string SolutionName { get; private set; } = "";
        public string ProjectsPath { get; private set; } = "";
        public string Mapper { get; private set; } = "";

        public string ParentEntity { get; set; } = "";
        public string ChiledEntity { get; set; } = "";
        public string ForeignKey { get; set; } = "";
        public string ForeignDataType { get; set; } = "";
        public bool RemoveFlag { get; set; }
        public ICodeGenFileWriter FileWriter { get; private set; } = new DiskCodeGenFileWriter();

        public RelationsBuilder WithFileWriter(ICodeGenFileWriter writer)
        {
            FileWriter = writer ?? new DiskCodeGenFileWriter();
            return this;
        }

        public RelationsBuilder() => SolutionPath = Directory.GetCurrentDirectory();

        public RelationsBuilder(string solutionPath)
        {
            SolutionPath = solutionPath;
        }

        public static RelationsBuilder New(string[] args)
        {
            if (args.Length < 6)
            {
                throw new MmaCliException(
                    "invalid_arguments",
                    "Not enough arguments. Use `mma -h` to get help.",
                    exitCode: 2);
            }

            var builder = new RelationsBuilder
            {
                ParentEntity = IdentifierValidator.EnsureValid(args[2], nameof(ParentEntity)),
                ChiledEntity = IdentifierValidator.EnsureValid(args[3], nameof(ChiledEntity)),
                ForeignKey = IdentifierValidator.EnsureValid(args[4], nameof(ForeignKey)),
                ForeignDataType = args[5],
                RemoveFlag = args.Contains(Flags.RemoveFlag)
            };

            (builder.SolutionName, builder.ProjectsPath) = BuildHelper.CheckSolutionPath(builder.SolutionPath);
            builder.Mapper = BuildHelper.DetectMapper(builder.SolutionPath);

            return builder;

        }

        public static RelationsBuilder New(string[] args, string solutionPath)
        {
            if (args.Length < 6)
            {
                throw new MmaCliException(
                    "invalid_arguments",
                    "Not enough arguments. Use `mma -h` to get help.",
                    exitCode: 2);
            }

            var builder = new RelationsBuilder(solutionPath)
            {
                ParentEntity = IdentifierValidator.EnsureValid(args[2], nameof(ParentEntity)),
                ChiledEntity = IdentifierValidator.EnsureValid(args[3], nameof(ChiledEntity)),
                ForeignKey = IdentifierValidator.EnsureValid(args[4], nameof(ForeignKey)),
                ForeignDataType = args[5],
                RemoveFlag = args.Contains(Flags.RemoveFlag)
            };

            (builder.SolutionName, builder.ProjectsPath) = BuildHelper.CheckSolutionPath(builder.SolutionPath);
            builder.Mapper = BuildHelper.DetectMapper(builder.SolutionPath);

            return builder;

        }

        public RelationsBuilder UpdateParentDtos()
        {

            var navigation = BuildProperty(false, true, $"List<{ChiledEntity}>", BuildHelper.GetSetName(ChiledEntity));

            void UpdateModifiyDto()
            {
                var dtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, ParentEntity, "ModifyModel", FileWriter);

                var lines = FileWriter.ReadAllLines(dtoFilePath).ToList();
                var index = Math.Max(0, lines.Count - 2);

                lines.Insert(index, navigation);

                FileWriter.WriteAllText(dtoFilePath, string.Join('\n', lines));
            }

            void RemoveFromModifiyDto()
            {
                var dtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, ParentEntity, "ModifyModel", FileWriter);

                var lines = FileWriter.ReadAllLines(dtoFilePath).ToList();
                var navigation_line = lines.FirstOrDefault(l => l.Contains(navigation));
                var navigation_index = navigation_line is null ? -1 : lines.IndexOf(navigation_line);
                if (navigation_index < 0)
                {
                    return;
                }

                lines.RemoveAt(navigation_index);

                FileWriter.WriteAllText(dtoFilePath, string.Join('\n', lines));
            }

            if (RemoveFlag)
            {
                RemoveFromModifiyDto();
            }
            else
            {
                UpdateModifiyDto();
            }
            return this;
        }
        public RelationsBuilder UpdateChildDtos()
        {
            var navigation = BuildProperty(false, true, ParentEntity, ParentEntity);

            var foreignKey = BuildProperty(false, false, ForeignDataType, ForeignKey);

            void UpdateModifiyDto()
            {
                var dtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, ChiledEntity, "ModifyModel", FileWriter);

                var lines = FileWriter.ReadAllLines(dtoFilePath).ToList();
                var index = Math.Max(0, lines.Count - 2);

                lines.Insert(index, navigation);
                lines.Insert(index, foreignKey);

                FileWriter.WriteAllText(dtoFilePath, string.Join('\n', lines));
            }
            void UpdateReadDto()
            {

                var readDtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, ChiledEntity, "ReadModel", FileWriter);

                var lines = FileWriter.ReadAllLines(readDtoFilePath).ToList();
                var index = Math.Max(0, lines.Count - 2);

                lines.Insert(index, foreignKey);

                FileWriter.WriteAllText(readDtoFilePath, string.Join('\n', lines));
            }

            void RemoveFromModifiyDto()
            {
                var dtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, ChiledEntity, "ModifyModel", FileWriter);

                var lines = FileWriter.ReadAllLines(dtoFilePath).ToList();
                var line = lines.FirstOrDefault(l => l.Contains(foreignKey));
                var index = line is null ? -1 : lines.IndexOf(line);
                if (index < 0)
                {
                    return;
                }

                lines.RemoveRange(index, Math.Min(2, lines.Count - index));

                FileWriter.WriteAllText(dtoFilePath, string.Join('\n', lines));
            }
            void RemoveFromReadDto()
            {

                var readDtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, ChiledEntity, "ReadModel", FileWriter);

                var lines = FileWriter.ReadAllLines(readDtoFilePath).ToList();
                var line = lines.FirstOrDefault(l => l.Contains(foreignKey));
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
                RemoveFromModifiyDto();
                RemoveFromReadDto();
            }
            else
            {
                UpdateModifiyDto();
                UpdateReadDto();
            }
            return this;
        }

        public RelationsBuilder UpdateParentEntity()
        {
            var children = BuildHelper.GetSetName(ChiledEntity);
            var navigation = BuildProperty(false, true, $"ICollection<{ChiledEntity}>", children);

            var generatedPath = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{ParentEntity}.g.cs");
            var legacyPath = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{ParentEntity}.cs");
            var filePath = FileWriter.FileExists(generatedPath) ? generatedPath : legacyPath;

            var updated = EntitySyntaxEditor.EditEntityProperty(
                FileWriter.ReadAllText(filePath),
                ParentEntity,
                navigation,
                children,
                updateCtorAndUpdateMethod: true,
                remove: RemoveFlag,
                assignmentRhsTemplate: $"new List<{ChiledEntity}>()",
                assignmentOperator: "??=");
            FileWriter.WriteAllText(filePath, updated);

            return this;
        }

        public RelationsBuilder UpdateChildEntity()
        {
            var navigation = BuildProperty(true, true, ParentEntity, ParentEntity);
            var foreignKey = BuildProperty(true, false, ForeignDataType, ForeignKey);

            var generatedPath = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{ChiledEntity}.g.cs");
            var legacyPath = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{ChiledEntity}.cs");
            var filePath = FileWriter.FileExists(generatedPath) ? generatedPath : legacyPath;

            var source = FileWriter.ReadAllText(filePath);
            source = EntitySyntaxEditor.EditEntityProperty(
                source,
                ChiledEntity,
                foreignKey,
                ForeignKey,
                updateCtorAndUpdateMethod: true,
                remove: RemoveFlag);
            source = EntitySyntaxEditor.EditEntityProperty(
                source,
                ChiledEntity,
                navigation,
                ParentEntity,
                updateCtorAndUpdateMethod: false,
                remove: RemoveFlag);
            FileWriter.WriteAllText(filePath, source);

            return this;
        }

        public RelationsBuilder UpdateParentEntityConfig()
        {
            var configDir = Path.Combine(ProjectsPath, $"{SolutionName}.EntityFramework", "EntityConfigurations");
            var generatedConfigPath = Path.Combine(configDir, $"{ParentEntity}Config.g.cs");
            var path = FileWriter.FileExists(generatedConfigPath)
                ? generatedConfigPath
                : Path.Combine(configDir, $"{ParentEntity}Config.cs");

            var config = $"builder.HasMany(e => e.{BuildHelper.GetSetName(ChiledEntity)}).WithOne(e => e.{ParentEntity}).HasForeignKey(e => e.{ForeignKey}).OnDelete(DeleteBehavior.Cascade);";

            void UpdateConfig()
            {
                var lines = FileWriter.ReadAllLines(path).ToList();
                var index = BuildHelper.FindEntityConfigInsertionIndex(lines);

                lines.Insert(index, config);

                FileWriter.WriteAllText(path, string.Join('\n', lines));
            }

            void RemoveConfig()
            {
                var lines = FileWriter.ReadAllLines(path).ToList();

                var line = lines.FirstOrDefault(l => l.Contains(config));
                if (line is null)
                {
                    return;
                }

                var index = lines.IndexOf(line);
                lines.RemoveAt(index);

                FileWriter.WriteAllText(path, string.Join('\n', lines));
            }

            if (RemoveFlag)
                RemoveConfig();
            else
                UpdateConfig();
            return this;
        }



        private string BuildProperty(bool isPrivateSet, bool isVirtual, string type, string name)
        {
            var modifier = isPrivateSet ? "private " : "";
            var virtualized = isVirtual ? "virtual " : "";

            return $"public {virtualized} {type}? {name} {{get; {modifier}set;}}";
        }


    }
}
