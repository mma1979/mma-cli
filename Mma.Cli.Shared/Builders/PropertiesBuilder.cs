using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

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
                var modelFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ModifyModel");

                var lines = File.ReadAllLines(modelFilePath).ToList();
                var index = Math.Max(0, lines.Count - 2);

                lines.Insert(index, property);

                using StreamWriter writer = new(modelFilePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }

            void UpdateReadModel()
            {

                var modelFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ReadModel");

                var lines = File.ReadAllLines(modelFilePath).ToList();
                var index = Math.Max(0, lines.Count - 2);

                lines.Insert(index, property);

                using StreamWriter writer = new(modelFilePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }

            void RemoveFromModifiyModel()
            {
                var modelFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ModifyModel");

                var lines = File.ReadAllLines(modelFilePath).ToList();
                var legacyProperty = BuildProperty(false, includeDefaultInitializer: false);
                var line = lines.FirstOrDefault(l => l.Contains(property))
                    ?? lines.FirstOrDefault(l => l.Contains(legacyProperty));
                var index = line is null ? -1 : lines.IndexOf(line);
                if (index < 0)
                {
                    return;
                }

                lines.RemoveAt(index);

                using StreamWriter writer = new(modelFilePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }

            void RemoveFromReadModel()
            {

                var readDtoFilePath = BuildHelper.ResolveModelFilePath(ProjectsPath, SolutionName, EntityName, "ReadModel");

                var lines = File.ReadAllLines(readDtoFilePath).ToList();
                var legacyProperty = BuildProperty(false, includeDefaultInitializer: false);
                var line = lines.FirstOrDefault(l => l.Contains(property))
                    ?? lines.FirstOrDefault(l => l.Contains(legacyProperty));
                var index = line is null ? -1 : lines.IndexOf(line);
                if (index < 0)
                {
                    return;
                }

                lines.RemoveAt(index);

                using StreamWriter writer = new(readDtoFilePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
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
            var filePath = Path.Combine(ProjectsPath, $"{SolutionName}.Core", "Database", "Tables", $"{EntityName}.cs");

            string BuildAssignation(IEnumerable<string> lines, string signaturePrefix)
            {
                var paramName = BuildHelper.DetectModelParameterName(lines, signaturePrefix);
                return $"{PropertyName} = {paramName}.{PropertyName};";
            }

            void UpdateProps()
            {
                var lines = File.ReadAllLines(filePath).ToList();
                var line = lines.First(l => l.Contains("_Validator;", StringComparison.Ordinal));
                var index = lines.IndexOf(line) - 1;

                lines.Insert(index, property);

                using StreamWriter writer = new(filePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }
            void UpdatePublicConstractor()
            {
                var lines = File.ReadAllLines(filePath).ToList();
                var signaturePrefix = $"public {EntityName}(";
                var line = lines.First(l => l.Contains(signaturePrefix));
                var index = lines.IndexOf(line) + 10;

                lines.Insert(index, BuildAssignation(lines, signaturePrefix));

                using StreamWriter writer = new(filePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }
            void UpdateFunction()
            {
                var lines = File.ReadAllLines(filePath).ToList();
                var signaturePrefix = $"public {EntityName} Update(";
                var line = lines.First(l => l.Contains(signaturePrefix));
                var index = lines.IndexOf(line) + 10;

                lines.Insert(index, BuildAssignation(lines, signaturePrefix));

                using StreamWriter writer = new(filePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }

            void RemoveProps()
            {
                var lines = File.ReadAllLines(filePath).ToList();
                var legacyProperty = BuildProperty(true, includeDefaultInitializer: false);
                var line = lines.FirstOrDefault(l => l.Contains(property))
                    ?? lines.FirstOrDefault(l => l.Contains(legacyProperty));
                if (line is null)
                {
                    return;
                }
                var index = lines.IndexOf(line);

                lines.RemoveAt(index);

                using StreamWriter writer = new(filePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }
            void RemovePublicConstractor()
            {
                var lines = File.ReadAllLines(filePath).ToList();
                var assignation = BuildAssignation(lines, $"public {EntityName}(");
                var line = lines.FirstOrDefault(l => l.Contains(assignation))
                    ?? lines.FirstOrDefault(l => l.Contains($"{PropertyName} = dto.{PropertyName};"));
                if (line is null)
                {
                    return;
                }

                var index = lines.IndexOf(line);
                lines.RemoveAt(index);

                using StreamWriter writer = new(filePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }
            void RemoveFunction()
            {
                var lines = File.ReadAllLines(filePath).ToList();
                var assignation = BuildAssignation(lines, $"public {EntityName} Update(");
                var line = lines.FirstOrDefault(l => l.Contains(assignation))
                    ?? lines.FirstOrDefault(l => l.Contains($"{PropertyName} = dto.{PropertyName};"));
                if (line is null)
                {
                    return;
                }

                var index = lines.IndexOf(line);
                lines.RemoveAt(index);

                using StreamWriter writer = new(filePath);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
            }

            if (RemoveFlag)
            {
                RemoveProps();
                RemovePublicConstractor();
                RemoveFunction();
            }
            else
            {
                UpdateProps();
                UpdatePublicConstractor();
                UpdateFunction();
            }

            return this;
        }

        public PropertiesBuilder UpdateEntityConfig()
        {

            var path = Path.Combine(ProjectsPath, $"{SolutionName}.EntityFramework", "EntityConfigurations", $"{EntityName}Config.cs");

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

                var lines = File.ReadAllLines(path).ToList();
                var index = BuildHelper.FindEntityConfigInsertionIndex(lines);

                lines.Insert(index, config);

                using StreamWriter writer = new(path);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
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

                var lines = File.ReadAllLines(path).ToList();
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

                using StreamWriter writer = new(path);
                writer.Write(string.Join('\n', lines));

                writer.Flush();
                writer.Close();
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
