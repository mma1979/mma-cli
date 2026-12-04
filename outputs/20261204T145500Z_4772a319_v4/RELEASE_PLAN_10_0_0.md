# Official 10.0.0 GA Release Implementation Plan (`my-packages` → `mma-cli-templates` → `mma-cli`)

> **For agentic workers:** REQUIRED SUB-SKILL: Use `subagent-driven-development` (recommended) or native task-by-task execution. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship the coordinated official **10.0.0** General Availability (GA) release across all three repositories — `my-packages` (15 NuGet libraries), `mma-cli-templates` (2 `dotnet new` solution templates), and `mma-cli` (`mma` global tool + Web UI + BFF) — with zero preview suffixes, zero security audit warnings, updated embedded agent skills, automated CI/CD, and full end-to-end verification.

**Architecture:** Strict 3-wave dependency-ordered release pipeline (`Wave 1: my-packages 10.0.0` → NuGet.org indexing gate → `Wave 2: mma-cli-templates 10.0.0` → NuGet.org indexing gate → `Wave 3: mma-cli 10.0.0`). Each wave has hard pre-publish verification gates, tag-based CI publishing (`v10.0.0`), and smoke tests against the live NuGet.org feed before unlocking the next wave.

**Tech Stack:** .NET 10 (`net10.0`), C# 14 (`LangVersion=latest`), Central Package Management, EF Core 10, AutoMapper 17 / Mapster 10, NUnit 4 / xUnit v3, Vite/React (`Mma.Cli.Web`), PowerShell, GitHub Actions, NuGet.org.

---

## Release Pipeline Dependency Graph

```mermaid
flowchart LR
    W1["Wave 1: my-packages<br/>15 Mma.* packages -> 10.0.0"]
    G1{{"Gate 1:<br/>All 15 packages indexed<br/>on nuget.org"}}
    W2["Wave 2: mma-cli-templates<br/>AutoMapper & Mapster -> 10.0.0"]
    G2{{"Gate 2:<br/>Both template packages<br/>indexed on nuget.org"}}
    W3["Wave 3: mma-cli<br/>mma global tool + Web UI -> 10.0.0"]
    G3{{"Gate 3:<br/>Live E2E smoke test:<br/>dotnet tool install -g mma-cli --version 10.0.0"}}

    W1 --> G1 --> W2 --> G2 --> W3 --> G3
```

---

## Global Constraints

- **Target Version (all 3 repos):** `10.0.0` (remove all `<VersionSuffix>`, `preview.*`, and `<LangVersion>Preview</LangVersion>`).
- **Zero Pre-Release Dependencies:** No `10.0.0` GA package may reference a `-preview.*` or `-rc.*` NuGet package.
- **Security Hygiene:** Zero `NU1902`/`NU1903` high/critical vulnerability warnings (specifically resolve transitive `Microsoft.AspNetCore.WebUtilities 8.0.20` warning observed in template tests).
- **NuGet Package Quality:** Every published `.nupkg` must include `README.md`, MIT license metadata, symbols (`.snupkg` for libraries), repository URL, and zero forbidden `bin/`/`obj/`/`node_modules/` entries.
- **Publish Order Invariant:** Never tag/push Wave N+1 until Wave N is confirmed resolvable from `https://api.nuget.org/v3/index.json` (typical NuGet.org indexing lag: 2–10 minutes).

---

## Review Focus (Top 5 Failure Modes to Guard Against)

1. **NuGet.org Indexing Race Condition:** Pushing `mma-cli-templates` before all 15 `Mma.*` `10.0.0` packages are indexed causes `NU1101` in `publish-templates.yml`. *Pinned by Gate 1 & Gate 2 verification scripts.*
2. **Stale Embedded Skills / Docs in Templates:** `AGENTS.md` and `.agents/skills/*` inside both templates may still reference pre-refactor paths (`MySolutionName.Common/Helpers/*`, `ConfigureAuoMapper`, `Infrastrcture`) instead of `Mma.*` packages. *Pinned by Task 5.*
3. **Hardcoded Preview Version in CLI:** `Mma.Cli.Shared/SolutionTemplateCatalog.cs:7` currently hardcodes `DefaultTemplateVersion = "10.0.0-preview.4"` and `Directory.Build.props` has `10.0.0-preview.1`. *Pinned by Task 7.*
4. **CLI Entity/Code-Gen Compatibility with Refactored Templates:** `mma-cli` commands that add entities/services/controllers to a scaffolded solution must locate the thin `ApplicationDbContext`, `MappingProfile.cs` / `MapsterConfig.cs`, and `ServicesDI.cs` cleanly. *Pinned by Task 8.*
5. **Transitive Vulnerability (`NU1903`) on `Microsoft.AspNetCore.WebUtilities`:** Observed in `MySolutionName.Tests` during preview.5 verification; must be pinned/upgraded to `10.0.15` (or non-vulnerable transitive resolution) before GA. *Pinned by Task 2 & Task 4.*

---

## Wave 1 — `my-packages` (`d:\workspaces\my\my-packages`) → `10.0.0`

### Task 1: Add Unit Test Suite (`tests/Mma.Packages.Tests`)
**Files:**
- Create: `d:\workspaces\my\my-packages\tests\Mma.Packages.Tests\Mma.Packages.Tests.csproj`
- Create: `d:\workspaces\my\my-packages\tests\Mma.Packages.Tests\ObjectMapperTests.cs`
- Create: `d:\workspaces\my\my-packages\tests\Mma.Packages.Tests\ResultAndWildcardTests.cs`
- Create: `d:\workspaces\my\my-packages\tests\Mma.Packages.Tests\DbContextModelTests.cs`
- Modify: `d:\workspaces\my\my-packages\Mma.slnx` (add `/tests/` folder with `Mma.Packages.Tests`)

**Interfaces:**
- Verifies `IObjectMapper` (`AutoMapperObjectMapper` & `MapsterObjectMapper`), `AddMmaAutoMapper()`, `AddMmaMapster()`, `Result`/`Error`, `WildcardHelper`, and EF Core model building for both `ApplicationDbContext` and `AuthenticationDbContext` (including subclassing).

- [ ] **Step 1:** Create `Mma.Packages.Tests` (xUnit or NUnit, `IsPackable=false`) and register in `Mma.slnx`.
- [ ] **Step 2:** Write unit tests covering `AddMmaAutoMapper` + `AddMmaMapster` mapping `AppUser` → `AppUserReadModel`, `Result.Success`/`Failure`, `WildcardHelper` ACL matching, and in-memory SQLite `OnModelCreating` for subclassed `ApplicationDbContext` and `AuthenticationDbContext`.
- [ ] **Step 3:** Run `dotnet test d:\workspaces\my\my-packages\Mma.slnx -c Release --nologo` → Expected: 100% PASS, 0 errors.

### Task 2: Add Package READMEs, Audit Dependencies & Bump to `10.0.0`
**Files:**
- Create: `d:\workspaces\my\my-packages\README.md` (root overview + dependency diagram)
- Create: `d:\workspaces\my\my-packages\src\Mma.*\README.md` (15 concise per-package READMEs with install command & DI usage)
- Modify: `d:\workspaces\my\my-packages\Directory.Build.props` (remove `<VersionSuffix>preview.5</VersionSuffix>`, add `<PackageReadmeFile>README.md</PackageReadmeFile>` + `<None Include="README.md" Pack="true" PackagePath="\" />`, remove `NU1902;NU1903` from `<NoWarn>`)
- Modify: `d:\workspaces\my\my-packages\Directory.Packages.props` (verify zero vulnerable packages via `dotnet list package --vulnerable --include-transitive`)

- [ ] **Step 1:** Generate concise `README.md` for root and each of the 15 `src/Mma.*` packages.
- [ ] **Step 2:** Update `Directory.Build.props` to GA version `10.0.0` (no `VersionSuffix`), wire `PackageReadmeFile`, and re-enable NuGet audit warnings.
- [ ] **Step 3:** Run `dotnet list d:\workspaces\my\my-packages\Mma.slnx package --vulnerable --include-transitive` and resolve any reported advisories.
- [ ] **Step 4:** Run `dotnet build -c Release && dotnet test -c Release --no-build && dotnet pack -c Release --no-build` → Expected: 0 errors, 0 NuGet README warnings, 15 `Mma.*.10.0.0.nupkg` + 15 `.snupkg` in `artifacts/nupkg/`.

### Task 3: Add CI/CD Workflow & Publish Wave 1 (`v10.0.0`)
**Files:**
- Create: `d:\workspaces\my\my-packages\.github\workflows\publish-packages.yml` (modeled after `mma-cli-templates/.github/workflows/publish-templates.yml`: build + test + pack on PR/push, push `*.nupkg` & `*.snupkg` to nuget.org on `refs/tags/v*`)

- [ ] **Step 1:** Create `.github/workflows/publish-packages.yml` using `NUGET_API_KEY` secret and `--skip-duplicate`.
- [ ] **Step 2:** Commit, tag `v10.0.0`, and push to GitHub (or push `artifacts/nupkg/Mma.*.10.0.0.nupkg` directly).
- [ ] **Step 3 (Gate 1):** Verify all 15 `Mma.*` packages at `10.0.0` are live and indexed on `https://api.nuget.org/v3/index.json` before starting Wave 2.

---

## Wave 2 — `mma-cli-templates` (`d:\workspaces\my\mma-cli-templates`) → `10.0.0`

### Task 4: Bump Templates & Package References to `10.0.0` + Fix `NU1903`
**Files:**
- Modify: `d:\workspaces\my\mma-cli-templates\Directory.Build.props` (remove `<VersionSuffix>preview.4</VersionSuffix>` → version `10.0.0`)
- Modify: All 12 refactored `.csproj` files in `Mma.Cli.Solutions.AutoMapper` and `Mma.Cli.Solutions.Mapster` (`10.0.0-preview.5` → `10.0.0`)
- Modify: `MySolutionName.Tests.csproj` in both templates (resolve transitive `Microsoft.AspNetCore.WebUtilities 8.0.20` `NU1903` warning)

- [ ] **Step 1:** Remove `<VersionSuffix>` in `Directory.Build.props`.
- [ ] **Step 2:** Update all `Mma.*` `PackageReference` versions from `10.0.0-preview.5` to `10.0.0` in both templates.
- [ ] **Step 3:** Resolve `NU1903` in `MySolutionName.Tests.csproj` (verify with `dotnet list package --vulnerable --include-transitive`).

### Task 5: Update Embedded `AGENTS.md` and `.agents/skills/*` in Both Templates
**Files:**
- Modify: `content/AGENTS.md` and `content/.agents/skills/*/SKILL.md` in both `Mma.Cli.Solutions.AutoMapper` and `Mma.Cli.Solutions.Mapster`

- [ ] **Step 1:** Audit all 6 embedded skill files + `AGENTS.md` in both templates for stale references (`MySolutionName.Common/Helpers`, `ConfigureAuoMapper`, `Infrastrcture`, `ServicesDI.AddApplicationServices`) and update them to reflect the `Mma.*` `10.0.0` package architecture (`AddMmaAutoMapper` / `AddMmaMapster`, `AddSolutionServices`, inherited `ApplicationDbContext` / `AuthenticationDbContext`).
- [ ] **Step 2:** Update `scripts/test-templates.ps1` assertion checks (lines 120–125) to match the updated GA skill naming (`AddMmaAutoMapper` / `AddMmaMapster`) and ensure `test-templates.ps1` passes 100% cleanly against nuget.org!

### Task 6: Run Full Template Verification & Publish Wave 2 (`v10.0.0`)
- [ ] **Step 1:** Run `pwsh -NoProfile -File d:\workspaces\my\mma-cli-templates\scripts\test-templates.ps1 -PackageVersion 10.0.0` → Expected: packs both `10.0.0` templates, verifies zip hygiene, scaffolds `Acme.Orders` & `Acme.Billing` in isolated hive, verifies skills & zero leftover tokens, builds both generated solutions with 0 errors.
- [ ] **Step 2:** Commit, tag `v10.0.0`, and push to trigger `.github/workflows/publish-templates.yml`.
- [ ] **Step 3 (Gate 2):** Verify `Mma.Cli.Solutions.AutoMapper` `10.0.0` and `Mma.Cli.Solutions.Mapster` `10.0.0` are live and indexed on `https://api.nuget.org/v3/index.json` before starting Wave 3.

---

## Wave 3 — `mma-cli` (`d:\workspaces\my\mma-cli`) → `10.0.0`

### Task 7: Align CLI Versions & Default Template Version to `10.0.0`
**Files:**
- Modify: `d:\workspaces\my\mma-cli\Directory.Build.props` (`<Version>10.0.0</Version>`)
- Modify: `d:\workspaces\my\mma-cli\Mma.Cli.AppV4\Mma.Cli.AppV4.csproj` (`<Version>10.0.0</Version>`, `<PackageVersion>10.0.0</PackageVersion>`, `<LangVersion>latest</LangVersion>`)
- Modify: `d:\workspaces\my\mma-cli\Mma.Cli.Shared\SolutionTemplateCatalog.cs:7` (`DefaultTemplateVersion = "10.0.0"`)
- Modify: `d:\workspaces\my\mma-cli\Mma.Cli.Web\package.json` (`"version": "10.0.0"`)
- Modify: `d:\workspaces\my\mma-cli\README.md` & `d:\workspaces\my\mma-cli\Mma.Cli.AppV4\docs\README.md` (update install commands from `--prerelease` to `dotnet tool install -g mma-cli` / `10.0.0`)

- [ ] **Step 1:** Update all version fields across `Directory.Build.props`, `Mma.Cli.AppV4.csproj`, `SolutionTemplateCatalog.cs`, and `Mma.Cli.Web/package.json` to `10.0.0`.
- [ ] **Step 2:** Update unit tests in `Mma.Cli.Shared.Tests\SolutionTemplateCatalogTests.cs` if any assert on `DefaultTemplateVersion`.

### Task 8: Verify CLI Code Generators Against Refactored `10.0.0` Templates
**Files:**
- Test: `d:\workspaces\my\mma-cli\Mma.Cli.Shared.Tests\` & `d:\workspaces\my\mma-cli\Mma.Cli.Bff.Tests\`

- [ ] **Step 1:** Run `pwsh -NoProfile -File d:\workspaces\my\mma-cli\scripts\pack-tool.ps1 -Configuration Release` (builds React UI + BFF, runs `Mma.Cli.Shared.Tests` & `Mma.Cli.Bff.Tests`, packs `mma-cli.10.0.0.nupkg`).
- [ ] **Step 2:** Install packed tool locally (`dotnet tool install --tool-path <temp> --add-source Mma.Cli.AppV4/nupkg mma-cli --version 10.0.0`), scaffold one AutoMapper solution and one Mapster solution using live nuget.org `10.0.0` templates, run `mma` entity generation on both, and confirm `dotnet build` succeeds with 0 errors.

### Task 9: Publish Wave 3 (`v10.0.0`) & Final GA Smoke Test
- [ ] **Step 1:** Tag `v10.0.0` in `mma-cli` and push `mma-cli.10.0.0.nupkg` to NuGet.org.
- [ ] **Step 2 (Gate 3 — Live GA Smoke Test):** In a clean temp folder:
  - `dotnet tool install --tool-path <temp> mma-cli --version 10.0.0`
  - Scaffold a new solution with default settings (no `--prerelease`, no `--template-version`), verify `dotnet build` and `dotnet test` pass cleanly.
- [ ] **Step 3:** Create GitHub Releases for `v10.0.0` in all 3 repositories (`my-packages`, `mma-cli-templates`, `mma-cli`) with release notes summarizing the new modular package architecture.
