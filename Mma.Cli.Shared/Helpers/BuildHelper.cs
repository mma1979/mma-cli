using Mma.Cli.Shared.Consts;
using Mma.Cli.Shared.Exceptions;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace Mma.Cli.Shared.Helpers
{
    public static class BuildHelper
    {
        public static string DetectMapper() => DetectMapper(Directory.GetCurrentDirectory());

        public static string DetectMapper(string solutionPath)
        {
            if (string.IsNullOrWhiteSpace(solutionPath) || !Directory.Exists(solutionPath))
            {
                return Mappers.Mapster;
            }

            // O(1) fast path: check <SolutionName>.Core/MappingProfile.cs directly
            var slnFile = Directory.EnumerateFiles(solutionPath, "*.slnx", SearchOption.TopDirectoryOnly)
                .Concat(Directory.EnumerateFiles(solutionPath, "*.sln", SearchOption.TopDirectoryOnly))
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(slnFile))
            {
                var solutionName = Path.GetFileNameWithoutExtension(slnFile);
                var projectsPath = ResolveProjectsPath(solutionPath, solutionName);
                var directProfile = Path.Combine(projectsPath, $"{solutionName}.Core", "MappingProfile.cs");
                if (File.Exists(directProfile))
                {
                    return Mappers.AutoMapper;
                }

                var directMapster = Path.Combine(projectsPath, $"{solutionName}.Core", "MapsterConfig.cs");
                if (File.Exists(directMapster))
                {
                    return Mappers.Mapster;
                }
            }

            // Bounded fallback avoiding node_modules, .git, bin, and obj
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MaxRecursionDepth = 4
            };
            foreach (var file in Directory.EnumerateFiles(solutionPath, "MappingProfile.cs", options))
            {
                if (!file.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    return Mappers.AutoMapper;
                }
            }

            return Mappers.Mapster;
        }

        public static string GetExecutablePath()
        {
            string executablePath = Assembly.GetExecutingAssembly().Location;
            return Path.GetDirectoryName(executablePath)!;
        }

        public static string GetSetName(string componentName)
        {
            if (string.IsNullOrEmpty(componentName))
            {
                return componentName;
            }

            if (componentName.EndsWith("s", StringComparison.Ordinal))
            {
                return $"{componentName}es";
            }

            if (componentName.EndsWith("y", StringComparison.Ordinal)
                && componentName.Length >= 2
                && !"aeiouAEIOU".Contains(componentName[^2]))
            {
                return $"{componentName[..^1]}ies";
            }

            return $"{componentName}s";
        }

        public static void EnsureUsingDirective(List<string> lines, string usingDirective)
        {
            if (lines.Any(l => string.Equals(l.Trim(), usingDirective, StringComparison.Ordinal)))
            {
                return;
            }

            var lastUsingIdx = lines.FindLastIndex(l =>
            {
                var trimmed = l.TrimStart();
                return trimmed.StartsWith("using ", StringComparison.Ordinal)
                    && trimmed.EndsWith(';');
            });

            if (lastUsingIdx >= 0)
            {
                lines.Insert(lastUsingIdx + 1, usingDirective);
                return;
            }

            var namespaceIdx = lines.FindIndex(l => l.TrimStart().StartsWith("namespace ", StringComparison.Ordinal));
            if (namespaceIdx >= 0)
            {
                lines.Insert(namespaceIdx, string.Empty);
                lines.Insert(namespaceIdx, usingDirective);
                return;
            }

            lines.Insert(0, usingDirective);
        }

        public static int FindEntityConfigInsertionIndex(List<string> lines)
        {
            var anchorIdx = lines.FindIndex(l => l.Contains("builder.Property(e => e.DeletedDate)", StringComparison.Ordinal));
            if (anchorIdx < 0)
            {
                anchorIdx = lines.FindIndex(l => l.Contains("builder.HasIndex(e => e.IsDeleted);", StringComparison.Ordinal));
            }

            if (anchorIdx < 0)
            {
                throw new InvalidOperationException("Could not find entity configuration insertion point.");
            }

            for (var i = anchorIdx; i < lines.Count; i++)
            {
                if (lines[i].TrimEnd().EndsWith(';'))
                {
                    return i + 1;
                }
            }

            return anchorIdx + 1;
        }

        public static (string solutionName, string projectsPath) CheckSolutionPath(string solutionPath)
        {
            if (string.IsNullOrWhiteSpace(solutionPath) || !Directory.Exists(solutionPath))
            {
                throw new MmaCliException(
                    "invalid_solution_path",
                    $"The directory '{solutionPath}' does not exist.",
                    exitCode: 66);
            }

            var sln = Directory.GetFiles(solutionPath, "*.sln", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(solutionPath, "*.slnx", SearchOption.TopDirectoryOnly))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (sln.Length <= 0)
            {
                throw new MmaCliException(
                    "invalid_solution_path",
                    $"The directory '{solutionPath}' does not contain a .sln or .slnx solution file.",
                    exitCode: 66);
            }

            var solutionName = Path.GetFileNameWithoutExtension(sln[0]);
            var projectsPath = ResolveProjectsPath(solutionPath, solutionName);

            return (solutionName, projectsPath);
        }

        public static string ResolveProjectsPath(string solutionPath, string solutionName)
        {
            // New 11-project .slnx flat layout: <solutionPath>/<SolutionName>.Core
            if (Directory.Exists(Path.Combine(solutionPath, $"{solutionName}.Core"))
                || Directory.Exists(Path.Combine(solutionPath, $"{solutionName}.AppApi"))
                || Directory.Exists(Path.Combine(solutionPath, $"{solutionName}.EntityFramework")))
            {
                return solutionPath;
            }

            // Legacy nested layout: <solutionPath>/<SolutionName>/<SolutionName>.Core
            var nested = Path.Combine(solutionPath, solutionName);
            if (Directory.Exists(nested))
            {
                return nested;
            }

            return nested;
        }

        public static string ResolveModelFilePath(string projectsPath, string solutionName, string entityName, string modelSuffix)
        {
            var modelsRoot = Path.Combine(projectsPath, $"{solutionName}.Core", "Models");
            var candidates = new List<string>
            {
                Path.Combine(modelsRoot, entityName, $"{entityName}{modelSuffix}.cs"),
                Path.Combine(modelsRoot, entityName, $"{entityName}{modelSuffix}.g.cs"),
                Path.Combine(modelsRoot, $"{entityName}{modelSuffix}.cs"),
                Path.Combine(modelsRoot, $"{entityName}{modelSuffix}.g.cs"),
            };

            if (string.Equals(modelSuffix, "ModifyModel", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(Path.Combine(modelsRoot, entityName, $"{entityName}Dto.cs"));
                candidates.Add(Path.Combine(modelsRoot, $"{entityName}Dto.cs"));
            }

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return candidates[0];
        }

        public static string DetectModelParameterName(IEnumerable<string> lines, string signaturePrefix)
        {
            var signatureLine = lines.FirstOrDefault(l => l.Contains(signaturePrefix, StringComparison.Ordinal));
            if (signatureLine is null)
            {
                return "model";
            }

            var openParen = signatureLine.IndexOf('(');
            var closeParen = signatureLine.IndexOf(')', openParen + 1);
            if (openParen < 0 || closeParen <= openParen)
            {
                return "model";
            }

            var parameterList = signatureLine[(openParen + 1)..closeParen].Trim();
            var parts = parameterList.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? parts[^1].Trim() : "model";
        }
        public static void Help(string version)
        {

            Output.Warning($"""

.___  ___. .___  ___.      ___      
|   \/   | |   \/   |     /   \     
|  \  /  | |  \  /  |    /  ^  \    
|  |\/|  | |  |\/|  |   /  /_\  \   
|  |  |  | |  |  |  |  /  _____  \  
|__|  |__| |__|  |__| /__/     \__\ 


NAME:
   mma {version.Split('+')[0]}

USAGE:
   mma [global options] command [command options] [arguments...]

VERSION:
   {version.Split('+')[0]}

AUTHOR:
   Mohammed Abdelhay

COMMANDS:
   new, n       create a new solution in the current directory
   generate, g  create a new Component in the current solution
   ui           launch MMA CLI Studio visual schema designer (mma ui --help)
   help, h      Shows a list of commands or help for one command

COMMAND OPTIONS:
   new, n:
      SolutionName  Enter your solution name
      --mapper      Select the mapper package (allowed packages are Mapster | AutoMapper, default: AutoMapper)

   generate, g:
      entity, e     To indicate scaffolding of an entity, enter Entity name and Id type (default: Guid)
         property, p   To indicate scaffolding of a property, enter Entity name, Property name, Property datatype. To remove, add --remove flag
         relation, r   To indicate scaffolding of a relation, enter reference Entity name, child Entity name, ForeignKey datatype. To remove, add --remove flag
      --mapper      Select the mapper package (allowed packages are Mapster | AutoMapper, default: AutoMapper)
      --no-service  Skip generating the entity service and API controller
      --no-api      Skip generating the API controller
      --methods     Comma-separated CRUD methods to generate (getAll,select,find,add,update,delete | none)

EXAMPLES:
   Create Solution:
      mma new MySolutionName --mapper Mapster
      mma n MySolutionName --mapper AutoMapper

   Generate Entity:
      mma generate entity MyEntity long --mapper Mapster
      mma g e MyEntity long --mapper Mapster

   Generate Property:
      mma generate property MyEntity MyProperty long
      mma g p MyEntity MyProperty long --remove

   Generate Relation:
      mma generate relation MyParentEntity MyChildEntity ForeignKeyProperty
      mma g r MyParentEntity MyChildEntity ForeignKeyProperty --remove

GLOBAL OPTIONS:
   --help, -h     Show help
   --version, -v  Print the version

""");
        }
    }
}
