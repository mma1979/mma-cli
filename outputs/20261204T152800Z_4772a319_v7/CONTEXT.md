# Context — Wave 3: `mma-cli` 10.0.0 GA Release

- **Conversation ID**: `4772a319-6da4-408d-b886-c12dc0395362`
- **Output Version**: `v7`
- **Active Domain & Persona**: `software-architect`
- **Active Skills**: `dotnet-core-expert`, `csharp-developer`, `software-architecture`, `writing-plans`

## Summary of Decisions & Fixes
- Unified all version fields across `mma-cli` (`Directory.Build.props`, `Mma.Cli.AppV4.csproj`, `Mma.Cli.Shared/Solutions/SolutionTemplateCatalog.cs`, `Mma.Cli.Web/package.json`) to `10.0.0` and switched `<LangVersion>` from `Preview` to `latest`.
- Updated `README.md` and `Mma.Cli.AppV4/docs/README.md` to official `v10.0.0` GA install commands (removed `--prerelease`).
- Added `global.json` opting into `Microsoft.Testing.Platform` and updated `scripts/pack-tool.ps1` to execute xUnit v3 test assemblies via `dotnet build` + `dotnet exec` for reliable execution on .NET 10 / .NET 11 SDKs.
