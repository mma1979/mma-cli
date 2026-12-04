# Context — Official 10.0.0 GA Release Plan

- **Conversation ID**: `4772a319-6da4-408d-b886-c12dc0395362`
- **Output Version**: `v4`
- **Active Domain & Persona**: `software-architect`
- **Active Skills**: `dotnet-core-expert`, `csharp-developer`, `software-architecture`, `writing-plans`

## Verified Current State Across All 3 Repos
1. `d:\workspaces\my\my-packages`: `10.0.0-preview.5` (15 packages, no unit test project yet, no per-package `README.md`, no GitHub Actions workflow).
2. `d:\workspaces\my\mma-cli-templates`: `Directory.Build.props` at `10.0.0-preview.4`; template `.csproj` files at `Mma.*` `10.0.0-preview.5`; has `scripts/test-templates.ps1` and `.github/workflows/publish-templates.yml`; embedded `AGENTS.md`/`.agents/skills/` need updating to match `Mma.*` packages.
3. `d:\workspaces\my\mma-cli`: `Directory.Build.props` at `10.0.0-preview.1`, `Mma.Cli.AppV4.csproj` at `10.0.0-preview.5` with `<LangVersion>Preview</LangVersion>`, `SolutionTemplateCatalog.cs:7` hardcodes `DefaultTemplateVersion = "10.0.0-preview.4"`, `Mma.Cli.Web/package.json` at `0.0.0`; has `scripts/pack-tool.ps1` and xUnit v3 test suites (`Mma.Cli.Shared.Tests`, `Mma.Cli.Bff.Tests`).
