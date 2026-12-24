---
paths:
  - "build.cs"
  - ".github/workflows/**"
  - "resources/nuget/**"
  - "src/**/*.csproj"
  - "**/Directory.Packages.props"
  - "**/Directory.Build.props"
---

# Packaging and release rules

## Versioning and publishing

- Versions come from **MinVer** (git tags) — never hand-edit a version in a csproj or props
  file. A release = create a git tag + GitHub Release; `publish.yaml` then runs
  `dotnet make publish` with a NuGet API key from OIDC login.
- The `Publish-NuGet` task in `build.cs` is guarded with
  `WithCriteria(BuildSystem.IsRunningOnGitHubActions)` — it cannot and should not run
  locally. Local `dotnet make` stops at Package (nupkgs land in `./.artifacts/`).
- Only `src/**` projects are packed; examples and tests never ship.

## Project/package configuration

- **Central package management**: `ManagePackageVersionsCentrally` is on. Add or bump
  versions in the `Directory.Packages.props` of the right tree (`src/`, `tests/`,
  `examples/`); `PackageReference` items carry no `Version=`.
- **Public API baseline**: each library project (Core, Encrypt, Decrypt) carries
  Microsoft.CodeAnalysis.PublicApiAnalyzers (build-time only, `PrivateAssets=all`) with `PublicAPI.Shipped.txt` (released surface) and
  `PublicAPI.Unshipped.txt` (surface added since the last release). Warnings are errors, so a
  new public member fails the build as RS0016 until it is listed. To add the entries, run
  `dotnet format analyzers <csproj> --diagnostics RS0016`, which writes them into Unshipped.
  Removing or changing a Shipped line fails as RS0017 or RS0016; that is a breaking change of a
  released API, so do not suppress it. At release, Unshipped moves to Shipped, except `*REMOVED*` lines: each is dropped together with the old Shipped line it names (see the release skill).
  To make a deliberate removal or signature change, keep the Shipped line exactly as it is and
  record the old line in `PublicAPI.Unshipped.txt` with a `*REMOVED*` prefix (a changed signature
  also gets its new line as a normal entry). Never edit a Shipped line to get the build green;
  Shipped changes only at release. Verified in Core: a removed member with its `*REMOVED*` entry
  no longer fails as RS0017.
- `src/Directory.Build.props` defines the shared shipping config: C# 14, nullable, embedded
  debug symbols + SourceLink, strong-name signing with `resources/serilog-sinks-file-encrypt.snk`,
  Roslynator analyzers, NuGet metadata (logo, readme, MIT license). Changes there affect
  every shipped package — treat edits as release-engineering changes.
- Each package embeds its readme from `resources/nuget/<PackageId>.md` — update the matching
  file whenever public API or usage changes.
- `global.json` pins the SDK (10.0.100, rollForward latestFeature); CI installs 10.0.x only. Changing target frameworks is a policy decision (LTS-only) — raise it, don't do it.

## CI expectations

- `ci.yaml` = `dotnet tool restore` + `dotnet make` (default target: Package, which chains
  Lint → Build → Test) + Codecov upload. Anything that fails `dotnet make` locally fails CI.
- `codeql-analysis.yaml` does a raw `dotnet build` — it does not use the Cake script.
- Warnings are errors in both `build.cs` (TreatAllWarningsAs Error) and the props — do not
  suppress warnings to get green; fix them or discuss.
