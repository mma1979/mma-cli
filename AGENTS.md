# MMA CLI — Agent Operating Guide

This repository contains **MMA CLI** (`mma`), a `.NET 11` global tool, Roslyn-backed code generator, stdio MCP server (`mma mcp`), and local visual ERD Studio (`Mma.Cli.AppV4`, `Mma.Cli.Shared`, `Mma.Cli.Bff`, `Mma.Cli.Web`).

## Repository Layout

| Project | Role |
|---|---|
| `Mma.Cli.AppV4` | `.NET 11` Global Tool (`mma`) CLI entry point (`Program.cs`) and BFF launcher (`UiLauncher.cs`) |
| `Mma.Cli.Shared` | Codegen builders (`EntityBuilder`, `PropertiesBuilder`, `RelationsBuilder`), Roslyn AST editors (`Roslyn/*`), `--split-partial` (`*.g.cs`), `MmaMcpServer` (`mma mcp`), `ICodeGenFileWriter` (`Disk`/`DryRun`), `CliOutputContext` (`--json`), `SchemaValidator` (`.mma/schema.json`), templates (`AutoMapper` & `Mappster`), SQLite `CliDbContext` |
| `Mma.Cli.Bff` | Local ASP.NET Core Minimal API BFF, session-token auth (`LocalSessionAuthMiddleware`), SSRF policy (`DatabaseTargetPolicy`), multi-DB introspection, and Studio codegen orchestrator |
| `Mma.Cli.Web` | React 19 + TypeScript + Vite 8 + Tailwind 4 visual ERD Studio (builds into `../Mma.Cli.Bff/wwwroot`) |
| `Mma.Cli.Shared.Tests` | xUnit v3 unit & compatibility tests |
| `Mma.Cli.Bff.Tests` | xUnit v3 + `WebApplicationFactory<Program>` integration & security tests |

## Non-Negotiable Invariants

1. **Dual Mapper Parity:** Always keep both **AutoMapper** and **Mapster** codegen paths, templates, and tests in full lockstep.
2. **Clean `--json` Stdout Contract:** When `--json` is passed, never write unstructured prose to `stdout`—route all CLI messages through `Output.*` (which respects `CliOutputContext.IsJsonMode`) and emit a single `CliOutputEnvelope` JSON document.
3. **Non-Destructive `--dry-run`:** All file reads/writes in codegen builders MUST go through `ICodeGenFileWriter` (`FileWriter`), never direct `File.*` or `StreamWriter`, so `--dry-run` mutates zero files on disk.
4. **Local-First Security:** Never weaken `LocalSessionAuthMiddleware` (Origin/Host + `mma_ui_session` cookie) or `DatabaseTargetPolicy` (loopback/RFC1918/cloud-metadata SSRF blocking).
5. **Test Runner (`Microsoft.Testing.Platform`):** Run xUnit v3 suites directly via `dotnet exec`:
   ```powershell
   dotnet build Mma.Cli.sln --nologo
   dotnet exec Mma.Cli.Shared.Tests/bin/Debug/net11.0/Mma.Cli.Shared.Tests.dll
   dotnet exec Mma.Cli.Bff.Tests/bin/Debug/net11.0/Mma.Cli.Bff.Tests.dll
   ```
   For Web Studio changes, also run `npm run lint` (`tsc --noEmit`) and `npm run build` inside `Mma.Cli.Web/`.
