# Version 10 Ecosystem Review & Prioritized Enhancement Report

**Scope:** `my-packages` (`v10.0.0`), `mma-cli-templates` (`v10.0.0`), and `mma-cli` (`v10.0.1`)
**Review Date (UTC):** 2026-12-08
**Active Persona & Skills:** `software-architect` | `dotnet-core-expert`, `csharp-developer`, `security-auditor`
**Mode:** Read-Only Architectural, Code Quality, Security, .NET 10/C# 14 Modernization, Test & Documentation Audit

> **Epistemic Status:** All findings and `path:line` citations are **verified facts** observed directly in the workspace files and verification command outputs. All proposed fixes, phasing, and trade-offs are **recommendations**.

---

## 1. Executive Summary & Ecosystem Architecture

The Version 10 migration achieved a strong structural milestone: extracting shared infrastructure into 15 modular `Mma.*` NuGet packages (`my-packages` `10.0.0`), slimming down the `dotnet new` solution templates (`mma-cli-templates` `10.0.0`) with near-perfect AutoMapper/Mapster parity, and modernizing `mma-cli` (`10.0.1`) to a .NET 10 + React 19 / Vite 8 + cookie-authenticated local BFF ("MMA CLI Studio").

However, our cross-repo audit uncovered **10 Critical** and **17 High** issues — most notably a **broken end-to-end codegen contract** between `mma-cli` and `mma-cli-templates` `10.0.0`, **broken runtime migrations & production SPA hosting** in both templates, and **severe security/correctness defects** in legacy `my-packages` utilities (`EncryptionHelper`, `AttachmentsService`, `AccountService.VerifyToken`, `DatabaseMigrationsMiddleware`, `LocalizationService`).

```mermaid
flowchart TD
    subgraph W1["my-packages (v10.0.0 — 15 NuGet Packages)"]
        Common["Mma.Common"]
        Core["Mma.Core"]
        Map["Mma.Mapping.AutoMapper / Mapster"]
        EF["Mma.EntityFramework"]
        Leaf["Caching / Email / RestClient / Sms / Stripe / ML / Minio / Blazor"]
        Svc["Mma.Services"]
        Asp["Mma.AspNetCore"]
        Common --> Core --> EF --> Svc --> Asp
        Core --> Map
        Common --> Leaf --> Svc
    end

    subgraph W2["mma-cli-templates (v10.0.0 — 2 Templates)"]
        T1["Mma.Cli.Solutions.AutoMapper (11 projects)"]
        T2["Mma.Cli.Solutions.Mapster (11 projects)"]
    end

    subgraph W3["mma-cli (v10.0.1 — Tool + BFF + Web)"]
        App["Mma.Cli.AppV4 (mma tool)"]
        Shared["Mma.Cli.Shared (Codegen & Catalog)"]
        Bff["Mma.Cli.Bff (Local API + DB Introspection)"]
        Web["Mma.Cli.Web (React 19 / Vite 8 Studio)"]
        App --> Shared
        App --> Bff
        Bff --> Shared
        Web --> Bff
    end

    W1 -. "NuGet 10.0.0" .-> W2
    Shared -. "BROKEN: legacy DbContext/namespace assumptions" .-> W2
```

### Severity Distribution (Verified Findings)

| Repository | Critical | High | Medium | Low | Total |
|---|---:|---:|---:|---:|---:|
| `my-packages` (`10.0.0`) | 5 | 10 | 6 | 2 | 23 |
| `mma-cli-templates` (`10.0.0`) | 3 | 4 | 4 | 1 | 12 |
| `mma-cli` (`10.0.1`) | 2 | 7 | 7 | 1 | 17 |
| **Total** | **10** | **21** | **17** | **4** | **52** |

---

## 2. Top Cross-Repo Blockers (Fix First — `v10.0.2` Hotfix Wave)

1. **`mma-cli` Codegen Crashes & Emits Uncompilable Code on Fresh `v10.0.0` Solutions** (`mma-cli` C1 & C2): `EntityBuilder.DbContextMapping()` throws `InvalidOperationException` on v10's thin `ApplicationDbContext.cs`, and generated templates still emit pre-v10 namespaces (`$SolutionName.Services.Chache`, `$SolutionName.AppApi.Infrastrcture.Attributes`, etc.) instead of `Mma.*` `10.0.0`.
2. **Templates Fail at Runtime for Migrations & Production SPA Hosting** (`mma-cli-templates` C1 & C2): `AppApi/Program.cs` calls `ApplyMigrationsAsync()` without referencing `*DbMigrations` or configuring `MigrationsAssembly`/`MigrationsHistoryTable`; `AdminApp` & `ClientApp` lack a `/api` reverse proxy (YARP), have broken `PublishRunWebpack` (`dist/` vs `../wwwroot`), and `AdminApp/Dockerfile` lacks Node.js.
3. **Critical Security & Data-Integrity Defects in `my-packages`** (`my-packages` C1–C5): `EncryptionHelper` (PBKDF1/SHA-1, static IV, `FileSystemWatcher` leak), `AttachmentsService` (path traversal + `[DisableRequestSizeLimit]`), `AccountService.VerifyToken` (JWE refresh flow completely broken), `DatabaseMigrationsMiddleware` (runs `EnsureCreatedAsync` + `MigrateAsync` on every HTTP request), and `LocalizationService` (concurrent `DbContext` `Task.WhenAll` crash).

---

## 3. Detailed Review: `my-packages` (`v10.0.0`)

### 3.1 Critical Findings

| ID | Tags | Evidence | Issue | Recommended Enhancement & Trade-off |
|---|---|---|---|---|
| **P-C1** | `[Security][Perf]` | `src/Mma.Common/Helpers/EncryptionHelper.cs:8-29,40-50,89-105,115-140,221-261`; `src/Mma.EntityFramework/Infrastructure/ValueConverters/SecureDataConverter.cs:7-8` | Uses obsolete `PasswordDeriveBytes` (PBKDF1/SHA-1, 100 iterations), 1–3 byte salt, static IV in unauthenticated AES-CBC, partial `CryptoStream.Read`, unsalted `EncryptMD5`, and constructs `ConfigurationBuilder(..., reloadOnChange: true)` on **every** encrypt/decrypt call (leaks OS `FileSystemWatcher` handles). | Replace with `AesGcm` (random 96-bit nonce) + `Rfc2898DeriveBytes.Pbkdf2` (SHA-256) or `IDataProtector`, injected via `IOptions<EncryptionOptions>`. Deprecate `EncryptMD5`/`EncryptMe`/`DecryptMe`. *Trade-off:* Prefix new ciphertexts (`v2:`) to preserve backward decryption of legacy rows. |
| **P-C2** | `[Security]` | `src/Mma.Storage.Minio/AttachmentsService.cs:28-33,58-64,77-84`; `src/Mma.AspNetCore/Controllers/v1/AttachmentController.cs:24-57,73-84` | `CKUpload`, `Upload`, and `SaveBase64` combine unsanitized `file.FileName` into filesystem paths (arbitrary file write / path traversal). No extension allowlist or size limit (`[DisableRequestSizeLimit]` DoS vector). `GetFiles` lacks path canonicalization. | Generate `Guid.CreateVersion7()` filenames, enforce extension/MIME allowlists and `[RequestSizeLimit]`, verify `Path.GetFullPath(target).StartsWith(fullRoot + Path.DirectorySeparatorChar)` on upload & download, and stream via `PhysicalFile(...)`. |
| **P-C3** | `[Bug][Security]` | `src/Mma.Services/Account/AccountService.cs:309-429,440-467`; `src/Mma.Services/Account/JweTokenGenerator.cs:10-52` | JWE refresh flow is broken by 3 compounding bugs: (1) validates expired access token with `ValidateLifetime = true`; (2) checks outer JWE header `alg == HS256` (outer `alg` is `A256KW`); (3) stores `token.ToUniqueNumericValue()` in `AppRefreshToken.JwtId` but compares against `jti` GUID claim. | Switch to `JsonWebTokenHandler.ValidateTokenAsync` with cloned `TokenValidationParameters { ValidateLifetime = false }`, store actual `jti` GUID in `JwtId`, verify inner JWS algorithm, and add atomic refresh-token rotation + reuse detection. |
| **P-C4** | `[Bug][Perf]` | `src/Mma.AspNetCore/Infrastructure/Middlewares/DatabaseMigrationsMiddleware.cs:25-26,37-38` | Runs `EnsureCreatedAsync()` + `MigrateAsync()` on **every** HTTP request (severe latency/locks, and `EnsureCreatedAsync` breaks EF migrations by bypassing `__EFMigrationsHistory`). | Remove or `[Obsolete(error: true)]` this middleware; standardize on `WebApplicationExtensions.ApplyMigrationsAsync()` at startup or CI migration bundles. |
| **P-C5** | `[Bug]` | `src/Mma.Services/Settings/LocalizationService.cs:87-91,119-123` | `TranslateAsync(string[])` and `TranslateDictAsync(string[])` run `Task.WhenAll` over a single `ApplicationDbContext` instance — throws `InvalidOperationException` whenever `keys.Length >= 2`. | Replace with a single batched `AsNoTracking().Where(e => keys.Contains(e.Key) && ...).ToListAsync()` query. |

### 3.2 High Findings

| ID | Tags | Evidence | Issue | Recommended Enhancement |
|---|---|---|---|---|
| **P-H1** | `[Bug][Perf][Security]` | `src/Mma.RestClient/RestHelper.cs:9-10,21-34,70,84,135-147`; `AppSettingsHelper.cs:10,30-42,48-77`; `src/Mma.Sms/WhatsAppService.cs:12` | Undisposed `new RestClient()` per call (socket exhaustion), sync-over-async `Task.FromResult`, singleton mutable `BaseUrl`/`Token` race across requests; `AppSettingsHelper` has null `RestHelper`, swapped args, `.Result` blocking, and `reloadOnChange` leak. | Refactor around `IHttpClientFactory` with immutable per-request options and true async `SendAsync`. Fix `AppSettingsHelper` DI and parameter order. |
| **P-H2** | `[Perf][Bug]` | `src/Mma.Email/SmtpService.cs:12-36,50-55`; `ResendService.cs:20-39` | `SmtpService.Dispose()` calls `GC.Collect()` (stop-the-world pauses on every scope); `isHtml` parameter ignored in both services; retries duplicate recipients on mutated `IFluentEmail`; `ResendClient.Create` allocated per send. | Remove `GC.Collect()` and `IDisposable`; use `IFluentEmailFactory`, pass `isHtml` to `.Body(body, isHtml)`, and inject `IResend` via `IHttpClientFactory`. |
| **P-H3** | `[Bug][Arch]` | `src/Mma.Caching/MemoryCacheService.cs:33-39,54-75`; `RedisCacheService.cs:22-115` | `MemoryCacheService.Set` ignores `TimeSpan expiration`; `Clear(pattern)` throws `NotImplementedException`; `MemoryChacheExtensions` (typo) calls `BuildServiceProvider()`; `RedisCacheService.Clear` connects with `AllowAdmin=true` + `FlushDatabase()` per call. | Honor `expiration`; fix DI without `BuildServiceProvider()`; inject shared `IConnectionMultiplexer`; add async `ICacheService` API or adopt .NET 10 `HybridCache`. |
| **P-H4** | `[Security]` | `src/Mma.AspNetCore/Controllers/v1/Settings/SysSettingsController.cs:20-28` | `GetValue/{key}` reads arbitrary keys from root `IConfiguration` without allowlisting (potential secret disclosure). | Restrict to `SysSettings` DB table or a dedicated `PublicSettings` section with explicit key allowlist. |
| **P-H5** | `[Bug][Security]` | `src/Mma.AspNetCore/Infrastructure/Middlewares/RequestSanitizationMiddleware.cs:14-20,37-52` | Replaces `'` with `''` in raw JSON (corrupts valid payloads/passwords), disposes `originalBodyStream`, leaks `MemoryStream`, and relies on bypassable `<script>` string replace. | Remove middleware; rely on parameterized EF/Dapper queries and contextual output encoding / `HtmlSanitizer`. |
| **P-H6** | `[Bug]` | `src/Mma.EntityFramework/Extensions/DataExtensions.cs:5-20` | `using var connection = (SqlConnection)context.Database.GetDbConnection()` disposes EF Core's owned connection; `parameter = null` throws `NullReferenceException`; `null` properties not mapped to `DBNull.Value`. | Never dispose `GetDbConnection()`; close only if opened here; guard `parameter` and map `null` to `DBNull.Value`. |
| **P-H7** | `[Security]` | `src/Mma.Payments.Stripe/StripePaymentService.cs:16,26-41,176-201,226,295-355` | Accepts raw card PAN/CVC server-side (PCI-DSS SAQ-D; deprecated `Sources` API), mutates static `StripeConfiguration.ApiKey`, leaks `ConfigurationBuilder`, hardcodes `Limit = 3`. | Accept client-tokenized `paymentMethodId` via `PaymentIntents`, inject `IStripeClient` via `IOptions<StripeOptions>`, and make all methods async with `CancellationToken`. |
| **P-H8** | `[Bug][Arch]` | `src/Mma.Storage.Minio/MinioService.cs:8-33,52-76`; `Mma.Storage.Minio.csproj:10-11` | `.Wait()` in constructor (deadlock/startup crash), undisposed `MinioClient`, unused EF DbContext fields pulling `Mma.EntityFramework` dependency, unvalidated `UploadProfileImage`. | Register singleton `IMinioClient` via `AddMinio`, move bucket init to lazy/hosted service, drop `Mma.EntityFramework` dependency, validate uploads. |
| **P-H9** | `[Bug][Security]` | `src/Mma.Services/Account/AccountService.cs:55,60,95-96,116,128,203-210,561,582-583` | Fire-and-forget `_ = emailService.Send(...)` inside disposed `IServiceScope`; `Register` bypasses ASP.NET Identity `PasswordValidators`; `ResetPassword` double-hashes; `Login`/`ForgetPassword` enable user enumeration (`USER_NOT_EXIST` vs `PASSWORD_INVALID`). | Implement `IPasswordHasher<AppUser>` so `UserManager` enforces password policies; await or enqueue emails via Hangfire/Channel; return generic auth errors. |
| **P-H10** | `[Arch][Quality]` | `Directory.Build.props:6,17,21`; `src/Mma.Core/Mma.Core.csproj:113` | Global `<NoWarn>` suppresses all `CS86*` nullable warnings, `CS0618` obsolete warnings, and `CS1998`; `Mma.Core` disables nullable entirely. | Remove `CS86*`/`CS0618` from `NoWarn` package-by-package and enable `<AnalysisLevel>latest-recommended</AnalysisLevel>`. |

### 3.3 Medium & Low Findings (`my-packages`)

- **P-M1 `[Arch][Bug]`:** `Mma.Blazor/Helpers/Translator.cs:29-41,188-204` calls `BuildServiceProvider()` at startup, captures null `HttpContext`, blocks with `.Result`, and doesn't escape query params.
- **P-M2 `[Arch]`:** Hardcoded `SqlConnection` in `JwtAuthenticationMiddleware.cs:27-28,117-125` breaks non-SQL Server providers; `ServicesDI.AddMmaApplicationServices` (`ServicesDI.cs:8,22-23`) hardcodes Redis/Resend/WhatsApp without provider options.
- **P-M3 `[Bug]`:** `SoftDeleteInterceptor.cs:27-32,54-58` silently un-deletes any modified soft-deleted entity and has sync/async parity drift (`ModifiedDate` omitted in sync `SavingChanges`).
- **P-M4 `[Tests]`:** Only 5 of 15 packages are referenced by `Mma.Packages.Tests` (9 tests total). Security-critical paths (`PermissionService`, `PermissionMiddleware`, `AccountService`, `JwtAuthenticationMiddleware`, `EncryptionHelper`, `AttachmentsService`, `Caching`) have zero test coverage.
- **P-M5 `[.NET10]`:** Modernization opportunities: replace `Ulid.NewUlid().ToGuid()` (`GuidV7ValueGenerator.cs:7`) with built-in .NET 10 `Guid.CreateVersion7()`; migrate `Newtonsoft.Json` → `System.Text.Json`; adopt `TimeProvider`; adopt `Microsoft.AspNetCore.OpenApi` + `Scalar.AspNetCore`; fix `AppSettings` typos (`Enviroment`, `Orgins`); remove/implement `SmsService.cs:10` (`NotImplementedException`).
- **P-M6 `[Security][CI]`:** `.github/workflows/publish-packages.yml:44,54` passes `-p:PackageVersion` only to `pack --no-build` (assembly version stays `10.0.0`); missing `environment:` approval gate, SHA-pinned actions, `dotnet list package --vulnerable` gate, SourceLink, and `<GenerateDocumentationFile>true</GenerateDocumentationFile>`; `Mma.Configuration` is still pinned to `9.0.3`.
- **P-L1 `[Docs]`:** All 15 `src/Mma.*/README.md` files are identical 11-line placeholders without DI examples or `appsettings.json` schemas; missing `CHANGELOG.md` and `SECURITY.md`.
- **P-L2 `[Hygiene]`:** `MapsterServiceCollectionExtensions.cs:15` mutates `TypeAdapterConfig.GlobalSettings`; `ServiceCollectionExtensions.cs:1-18` is completely commented out; `NotificationSender.cs:24,41,58` passes `ex.Message` as Serilog template.

---

## 4. Detailed Review: `mma-cli-templates` (`v10.0.0`)

*(Note: AutoMapper and Mapster templates have 128 files each with only 11 intentional mapper-specific differences — zero drift. Shared issues below apply to **both** templates.)*

### 4.1 Critical Findings

| ID | Tags | Evidence | Issue | Recommended Enhancement & Trade-off |
|---|---|---|---|---|
| **T-C1** | `[Bug][Arch]` | `AppApi/Program.cs:22-38,62`; `AppApi.csproj:19-22`; `*DbMigrations/*DbContextFactory.cs:16-17` | `AppApi` calls `await app.ApplyMigrationsAsync()` with bare `UseSqlServer(cs)` and no `ProjectReference` to `ApplicationDbMigrations`/`AuthenticationDbMigrations`, nor `MigrationsAssembly(...)` / `MigrationsHistoryTable(..., "ef")`. Runtime migrations silently no-op or collide with CLI-applied migrations. | Reference both migration projects in `AppApi.csproj` (and `AppApi/Dockerfile`) and configure `MigrationsAssembly` + `MigrationsHistoryTable(..., "ef")` in `AppApi/Program.cs` (or remove runtime `ApplyMigrationsAsync()` in favor of CI migration bundles). |
| **T-C2** | `[Bug][Arch]` | `AdminApp/Program.cs:11-26`; `ClientApp/Program.cs:11-29`; `*/ClientApp/vite.config.ts:11`; `AdminApp.csproj:41-52`; `ClientApp.csproj:34-45`; `AdminApp/Dockerfile:12-24`; `docker-compose.yml:59` | Neither SPA host proxies `/api/*` in production (`MapFallbackToFile("index.html")` intercepts API calls; `AppSettings__APIEndPoint` is ignored). Vite builds to `../wwwroot`, but `PublishRunWebpack` runs `AfterTargets="ComputeFilesToPublish"` copying non-existent `dist/**` and leaking `package.json`. `AdminApp/Dockerfile` lacks Node.js, failing `dotnet publish`. | Add `Yarp.ReverseProxy` mapping `/api/{**catch-all}` to `AppSettings:APIEndPoint`; run Vite build `BeforeTargets="ComputeFilesToPublish"` (remove `dist/**` + `package.json` copy); use multi-stage `node:22-alpine` Dockerfiles for both SPAs. |
| **T-C3** | `[Security]` | `AppApi/appsettings.json:26,50-51`; `AdminApp.csproj:7`; `ClientApp.csproj:7`; `*/vite.config.ts:15-17`; `Tests/appsettings.json:61-62` | Hardcoded `EncryptionSecret` and static JWT keys shared across all generated solutions; static `<UserSecretsId>` GUIDs cause cross-project collisions; `vite.config.ts` inlines `process.env.GEMINI_API_KEY` into client JS bundles; partial Stripe test keys in `Tests/appsettings.json`. | Use `template.json` `"generator": "guid"` for `UserSecretsId` and dev-only placeholder/env-var secrets; remove `GEMINI_API_KEY` `define` block and unused AI Studio packages (`@google/genai`, `express`, `dotenv`, `tsx`) from `package.json`. |

### 4.2 High Findings

| ID | Tags | Evidence | Issue | Recommended Enhancement |
|---|---|---|---|---|
| **T-H1** | `[Bug]` | `ApplicationDbMigrations/ApplicationDbContextFactory.cs:13` | Reads `ConnectionStrings__AuthenticationConnection` instead of `ConnectionStrings__DefaultConnection`. | Change to `ConnectionStrings__DefaultConnection`. |
| **T-H2** | `[Tests][Bug]` | `scripts/test-templates.ps1:146-154`; `Tests/StartupBuilder.cs:30`; `StripePaymentServiceTests.cs:32-70`; `EmailServiceTests.cs:25-30`; `AccountControllerTests.cs:22-45`; `Tests.csproj:3-7` | CI never runs `dotnet test`; `StartupBuilder` registers `AuthenticationDbContext` with no provider; `StripePaymentServiceTests` hits live Stripe with expired card & NUnit-4-broken `Assert.Equals(false, false)`; `AccountControllerTests.Login_Returns_Token` missing `[Test]`; `Tests.csproj` lacks `<Nullable>enable</Nullable>`. | Tag live tests `[Explicit]`/`[Category("Integration")]`, fix `Assert.That` and `StartupBuilder`, add mapper validation unit tests, and run `dotnet test --no-build --filter "Category!=Integration"` in `test-templates.ps1`. |
| **T-H3** | `[Bug][Hygiene]` | `AppApi/appsettings.Satging.json`; `Tests/appsettings.json:19,25,50,54,57`; `AppApi/appsettings.json:32,55-56,75,95`; `AppApi/Properties/serviceDependencies*.json` | Misspelled `appsettings.Satging.json`; unreplaced `"SolutionName"` literals; leaked org strings (`NHC_App_Db`, `NHC_SMTP_Pass_123!`, `goldenia-app`); PascalCase MinIO `"BucketName": "MySolutionName"` (violates S3 lowercase DNS naming); hardcoded `"D:\\logs"`. | Rename to `appsettings.Staging.json`, delete Azure `ServiceDependencies/` files, scrub org strings, use `solutionname` for MinIO bucket and relative `logs` path, and expand `test-templates.ps1` leftover-token regex. |
| **T-H4** | `[Docs][Skills]` | `.agents/skills/mma-add-entity/SKILL.md:59,67` (55,63 Mapster); `mma-acl-permissions/SKILL.md:29,50,54,57`; `mma-frontend-apps/SKILL.md:37,50` | Embedded agent skills still cite pre-NuGet local paths (`MySolutionName.Services/Account/PermissionService.cs`, `MySolutionName.Common/Helpers/WildcardHelper.cs`, `AppApi.Services.Translator`), claim `IMapper` is in `Services/GlobalUsings.cs`, and say Vite outputs to `dist/`. | Update all 6 embedded `SKILL.md` files to reflect `Mma.*` `10.0.0` namespaces, `IObjectMapper`, and `../wwwroot`. |

### 4.3 Medium & Low Findings (`mma-cli-templates`)

- **T-M1 `[.NET10][CI]`:** `AdminApp.csproj:17` pins `Microsoft.AspNetCore.SpaProxy` to `9.0.0` and references unused `Microsoft.AspNetCore.OpenApi`; migration libraries reference `Microsoft.VisualStudio.Azure.Containers.Tools.Targets`; `.github/workflows/publish-templates.yml:28-31` installs unused .NET 9 SDK.
- **T-M2 `[Security][CI]`:** Template `.csproj:21` `<Content Exclude>` omits `node_modules` and `dist`; pre-built minified bundle is committed in `ClientApp/wwwroot/assets/*`; `ClientApp/Dockerfile:11-14` installs non-LTS Node 25 via `curl | bash`; `docker-compose.yml` lacks `admin-app`, `healthcheck`s, and pinned image tags.
- **T-M3 `[Bug]`:** Empty duplicate migration `20261126173640_InitialAuthenticationDb.cs`; both Vite dev servers bind `--port=3000` and proxy to `https://localhost:44388` instead of `5001`; `AllowedOrigins` misses SPA dev ports; inconsistent `UseHttpsRedirection()` between `AdminApp` and `ClientApp`.
- **T-M4 `[Security]`:** Frontend `api.ts:2,34` stores JWT in `localStorage` (document XSS risk or move to `HttpOnly` BFF cookie).
- **T-L1 `[Docs][Hygiene]`:** `content/README.md` is an unedited Azure DevOps ChakraCore TODO; stray `Screenshot 2023-12-07 132201.png` at repo root; generic `"name": "react-example"` in `package.json`; UTF-8 mojibake (`â€”`) in `vite.config.ts:25`.

---

## 5. Detailed Review: `mma-cli` (`v10.0.1`)

### 5.1 Critical Findings

| ID | Tags | Evidence | Issue | Recommended Enhancement & Trade-off |
|---|---|---|---|---|
| **C-C1** | `[Bug][Arch]` | `Mma.Cli.Shared/Builders/EntityBuilder.cs:173,283,293` vs `mma-cli-templates/.../ApplicationDbContext.cs:1-18` & `MappingProfile.cs:1-13` | `DbContextMapping()` calls `ls.Last(l => l.Contains("public virtual DbSet<"))` and `ls.Last(l => l.Contains("modelBuilder.ApplyConfiguration(new"))` — **neither exists** in v10's thin `ApplicationDbContext.cs`, crashing `mma g e` with `InvalidOperationException`. `BuildAutoMapperProfile()` anchors on `EndsWith(";")`, which breaks if the example comment is removed. | Anchor on v10 comment markers (`// Add your domain DbSets here`, `// Apply your domain entity configurations here`) with fallback to existing `DbSet<`/`ApplyConfiguration(` lines — or adopt Roslyn `CSharpSyntaxRewriter`. *Trade-off:* Marker + fallback is fast/lightweight; Roslyn eliminates all text-splicing fragility. |
| **C-C2** | `[Bug][Arch]` | `Mma.Cli.Shared/Templates/{AutoMapper,Mappster}/{Service,Controller,EntityConfig,Entity,ModifyModel}.cs` | Generated C# files emit pre-v10 namespaces (`$SolutionName.Services.Chache`, `$SolutionName.AppApi.Infrastrcture.Attributes`, `$SolutionName.Common.Extensions`, `$SolutionName.Core.Database.Identity`, `Newtonsoft.Json`) that do not exist in `mma-cli-templates` `10.0.0` / `my-packages` `10.0.0`, causing immediate `dotnet build` failures. | Update all codegen templates to emit `Mma.*` `10.0.0` namespaces and `System.Text.Json`; add an automated E2E build test scaffolding a real v10 template + running `mma g e/p/r` + `dotnet build`. |

### 5.2 High Findings

| ID | Tags | Evidence | Issue | Recommended Enhancement |
|---|---|---|---|---|
| **C-H1** | `[Bug]` | `Mma.Cli.Shared/Builders/PropertiesBuilder.cs:328,346-359` | On `--remove` for `int`/`long`/`bool`/`float`, `config` is `""`, so `lines.First(l => l.Contains(""))` deletes line 0 (`using Microsoft.EntityFrameworkCore;`). Also emits `.HasDefaultValue("newid()")` instead of `.HasDefaultValueSql("newid()")` for `Guid`. | Guard `string.IsNullOrEmpty(config)` and use `FirstOrDefault`; fix `HasDefaultValueSql` or rely on `Guid.CreateVersion7()`. |
| **C-H2** | `[Bug]` | `Mma.Cli.AppV4/UiLauncher.cs:51,83-90`; `Mma.Cli.Bff/Security/LocalSessionAuthMiddleware.cs:47-55` | `mma ui --no-browser` enables `MMA_UI_TOKEN` auth but never prints the tokenized `launchUrl` — locking the user out with `401 Unauthorized`. | Print the tokenized `launchUrl` to stdout when `!options.OpenBrowser` (with a note not to share terminal logs). |
| **C-H3** | `[Bug][Arch]` | `Mma.Cli.Shared/Builders/ImportFactory.cs:22,64-77` vs `Mma.Cli.Bff/Projects/ProjectEndpoints.cs:53` | `mma import` posts `ProjectDumpModel` via `RestSharp` to hardcoded `127.0.0.1:5080` with no session cookie and wrong payload shape (rejected by `UnmappedMemberHandling.Disallow`). | Remove obsolete `mma import` (use `mma ui --path <dir>`) and drop `RestSharp`, or import directly into `CliDbContext`. |
| **C-H4** | `[Security]` | `Mma.Cli.Bff/Security/LocalSessionAuthMiddleware.cs:21-25` | Standalone BFF mode (`MMA_UI_TOKEN` unset) returns early before `ValidateOriginAndHost`, exposing `/api/fs/*`, `/api/projects`, and `/api/projects/{id}/generate/apply` (`dotnet ef`) to DNS-rebinding/CSRF. | Move `ValidateOriginAndHost` above the `!RequiresSessionAuth` early return so loopback `Host`/`Origin` checks always run. |
| **C-H5** | `[Security]` | `Mma.Cli.Bff/CodeGen/MmaCodeGenOrchestrator.cs:335-339`; `EfMigrationRunner.cs:76`; `EntityBuilder.cs:85,109,217`; `PropertiesBuilder.cs:50-51`; `RelationsBuilder.cs:45-47` | Unvalidated `MigrationName` passed to `dotnet ef` (argument injection via leading `-`/`--`); unvalidated `EntityName`/`PropertyName`/`ForeignKey` passed to `Path.Combine` and source splicing (path traversal / code injection). | Enforce a shared `[GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]` `IdentifierValidator` across CLI builders, BFF orchestrator, and `EfMigrationRunner`. |
| **C-H6** | `[Security][CI]` | Repo root (no `.github/workflows/`); `scripts/build-ui.ps1:35`; `scripts/pack-tool.ps1:14,20,30`; `.gitignore:40` | Zero CI/CD workflows; scripts explicitly disable NuGet auditing (`-p:NuGetAudit=false`); `.gitignore` ignores `global.json` (risking MTP runner drift). | Add `.github/workflows/ci.yml` (Node + .NET build/test/audit on Windows & Linux), remove `-p:NuGetAudit=false`, and track `global.json`. |
| **C-H7** | `[Tests]` | `Mma.Cli.Shared.Tests/SolutionAndEntityBuilderTests.cs:315-384`; `Mma.Cli.Web/package.json:6-12` | `FakeTemplateRunner` fabricates pre-v10 `.sln` layouts (masking C-C1 & C-C2); `Mma.Cli.Web` has no test runner or ESLint; `Mma.Cli.AppV4` has zero tests; `dotnet test` via MTP apphost failed with handshake exit code `-1073741502` in this shell (passed via `dotnet exec`), and builds emit many `CS8618`/`xUnit1051` warnings. | Mirror real v10 `.slnx` templates in tests, add Roslyn/build compilation test, add Vitest + ESLint to `Mma.Cli.Web`, clean `CS8618`/`xUnit1051` warnings, and investigate MTP apphost handshake behavior. |

### 5.3 Medium & Low Findings (`mma-cli`)

- **C-M1 `[Bug]`:** Hardcoded `+ 10` line offsets in `PropertiesBuilder.cs:215,230` and `RelationsBuilder.cs:257,271,377,392` break on any constructor formatting change.
- **C-M2 `[Bug][Docs]`:** CLI arg count mismatches vs `README.md`/`mma -h` (`PropertiesBuilder` & `RelationsBuilder` require 6 args despite docs showing 5); `EntityBuilder` lacks `args.Length < 3` guard; `Program.LogEquivalentCommand` (`Program.cs:354-359`) ignores `type` and prints raw booleans.
- **C-M3 `[Bug]`:** `Mma.Cli.Web/src/config/featureFlags.ts:18` defaults to `['mssql']` only, hiding PostgreSQL & MySQL despite `README.md` advertising all three.
- **C-M4 `[Perf][Bug]`:** `ProjectService.cs:36,239` calls recursive `Directory.GetFiles(..., AllDirectories)` (crawling `node_modules`/`.git`) on every `GET /api/projects`; `PendingCount` (`ProjectService.cs:252`) omits unapplied `Relations`.
- **C-M5 `[Bug]`:** Generated `Service.cs` uses `_logger.LogError(ex.Message, ex)` (wrong overload), `GetHashCode()` cache keys (0% hit rate), unvalidated `System.Linq.Dynamic.Core` strings, and conflicting `record.Delete()` + `EntityState.Deleted`.
- **C-M6 `[Bug]`:** `UiLauncher.WaitForHealthAsync` (`UiLauncher.cs:60-81`) waits full 15s even if BFF exits immediately; `EntityCodeGenOptions.FromServiceMethodsCsv` (`:135`) `"all"` only enables `GetAll`.
- **C-M7 `[Arch]`:** Missing CPM (`Directory.Packages.props`); `Mma.Cli.Shared` references `Microsoft.AspNetCore.Mvc.NewtonsoftJson` & `RestSharp`; `Mma.Cli.Web/package.json` puts Vite/Tailwind plugins in `dependencies` and commits both `package-lock.json` and `bun.lock`.
- **C-L1 `[Hygiene][Docs]`:** Legacy `commands.json` referencing deleted `Mma.Cli.UI\after-build.bat`; orphaned `Mma.Cli.UI/obj/` and empty `Mma.Cli.Tests/`; global-namespace files in `Mma.Cli.Bff/DatabaseIntrospection/`; stale `"https://localhost:44361"` and `"5.0.0"` in `Bff/Program.cs`; naming typos (`ProjectDumber`, `ChiledEntity`, `Mappster`); inconsistent `-1` exit codes; README version `10.0.0` vs `10.0.1` and missing v10 flags.

---

## 6. Recommended Phased Enhancement Roadmap

```mermaid
flowchart LR
    P1["Phase 1: v10.0.2 Hotfix<br/>Fix Critical Bugs & Security<br/>(All 3 Repos)"]
    P2["Phase 2: v10.1.0 Hardening<br/>CI/CD, Tests, YARP/Docker,<br/>Nullable & Auth Polish"]
    P3["Phase 3: v10.2.0 Modernization<br/>.NET 10 Native APIs, HybridCache,<br/>Roslyn Codegen, Docs"]

    P1 --> P2 --> P3
```

1. **Phase 1 — `v10.0.2` Critical Hotfix (Highest ROI):**
   - `my-packages`: Fix P-C1 (`EncryptionHelper` + `SecureDataConverter`), P-C2 (`AttachmentsService` path traversal + upload limits), P-C3 (`AccountService.VerifyToken` JWE refresh), P-C4 (remove `DatabaseMigrationsMiddleware`), P-C5 (`LocalizationService` batched query), P-H4 (`SysSettingsController` allowlist), P-H2 (`GC.Collect()` removal).
   - `mma-cli-templates`: Fix T-C1 (migration assembly wiring), T-C2 (YARP `/api` proxy + Vite publish target + `AdminApp/Dockerfile`), T-C3 (secret hygiene + remove `GEMINI_API_KEY`), T-H1 (`DefaultConnection` env var), T-H3 (`appsettings.Staging.json` + token/org scrub).
   - `mma-cli`: Fix C-C1 & C-C2 (v10 `ApplicationDbContext` markers + `Mma.*` `10.0.0` generated namespaces), C-H1 (`PropertiesBuilder` remove/Guid fix), C-H2 (`--no-browser` URL output), C-H4 (standalone BFF origin guard), C-H5 (`IdentifierValidator`).
2. **Phase 2 — `v10.1.0` Reliability, Security & CI/CD:**
   - Add GitHub Actions CI to `mma-cli`; enable `dotnet test` + `dotnet list package --vulnerable` across all 3 repos; add real v10 E2E scaffold → `mma g e/p/r` → `dotnet build` integration test; expand `Mma.Packages.Tests` to cover security/auth/ACL/EF/caching packages; fix `RestHelper`/`MemoryCacheService`/`SoftDeleteInterceptor`/`MinioService`/`StripePaymentService`; reconcile embedded template `.agents/skills/*`.
3. **Phase 3 — `v10.2.0` .NET 10 / C# 14 Modernization & DX:**
   - Replace `Ulid` with `Guid.CreateVersion7()`, migrate `Newtonsoft.Json` → `System.Text.Json`, adopt `TimeProvider` and `HybridCache`, incrementally burn down `Directory.Build.props` `<NoWarn>`, consider Roslyn `CSharpSyntaxRewriter` for `mma-cli` builders, add XML docs + rich NuGet READMEs, and clean legacy directories/typos.

---

## 7. Verification Evidence

| Check | Command | Outcome |
|---|---|---|
| `my-packages` tests | `Push-Location d:\workspaces\my\my-packages; dotnet test Mma.slnx -c Release --nologo --verbosity minimal` | **PASS** — 9/9 passed (3s) |
| `my-packages` NuGet audit | `dotnet list d:\workspaces\my\my-packages\Mma.slnx package --vulnerable --include-transitive` | **PASS** — 0 vulnerable packages across all 16 projects |
| `mma-cli` NuGet audit | `dotnet list d:\workspaces\my\mma-cli\Mma.Cli.sln package --vulnerable --include-transitive` | **PASS** — 0 vulnerable packages across all 5 projects |
| `mma-cli` tests (`dotnet test`) | `dotnet test d:\workspaces\my\mma-cli\Mma.Cli.sln -c Release --nologo --verbosity minimal` | **WARN/FAIL** — Build succeeded (with `CS8618`/`xUnit1051` warnings), MTP handshake failed with exit code `-1073741502` |
| `mma-cli` Shared tests (`dotnet exec`) | `dotnet exec d:\workspaces\my\mma-cli\Mma.Cli.Shared.Tests\bin\Release\net10.0\Mma.Cli.Shared.Tests.dll` | **PASS** — 25/25 passed (2.985s) |
| `mma-cli` BFF tests (`dotnet exec`) | `dotnet exec d:\workspaces\my\mma-cli\Mma.Cli.Bff.Tests\bin\Release\net10.0\Mma.Cli.Bff.Tests.dll` | **PASS** — 100/100 passed (5.232s) |
