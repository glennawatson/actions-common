# actions-common

[![CodeQL](https://github.com/glennawatson/actions-common/actions/workflows/codeql.yml/badge.svg)](https://github.com/glennawatson/actions-common/actions/workflows/codeql.yml)
[![Build action apps](https://github.com/glennawatson/actions-common/actions/workflows/build-action-apps.yml/badge.svg)](https://github.com/glennawatson/actions-common/actions/workflows/build-action-apps.yml)
[![License: MIT](https://img.shields.io/github/license/glennawatson/actions-common)](LICENSE)
[![Last commit](https://img.shields.io/github/last-commit/glennawatson/actions-common)](https://github.com/glennawatson/actions-common/commits/main)
[![Renovate](https://img.shields.io/badge/renovate-enabled-brightgreen?logo=renovatebot)](.github/renovate.json)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)

Shared GitHub Actions workflows and composite actions for .NET repositories: build, test, analysis, packaging, signing and release.

Callers keep thin workflow files that pass inputs. All build, test and release logic lives here, so a fix lands once and reaches every repository through a Renovate pin update.

## Using a workflow

Call a reusable workflow and pin it to a full commit SHA. Renovate keeps the pin and the trailing comment current.

```yaml
jobs:
  build:
    uses: glennawatson/actions-common/.github/workflows/workflow-common-setup-and-build.yml@<commit-sha> # main
    with:
      solutionFile: MyProject.slnx
      dotnetVersions: |
        10.0.x
        11.0.x
```

Each workflow checks out this repository at `job.workflow_sha`, so its internal actions always run at the same commit as the workflow you pinned.

## Reusable workflows

| Workflow | What it does |
| --- | --- |
| [`workflow-common-setup-and-build.yml`](.github/workflows/workflow-common-setup-and-build.yml) | Builds, tests and collects coverage on Linux, plus Windows and macOS when the change needs them. |
| [`workflow-common-build-and-test.yml`](.github/workflows/workflow-common-build-and-test.yml) | Builds and tests on one runner the caller names, for matrix legs. |
| [`workflow-common-aot-smoke.yml`](.github/workflows/workflow-common-aot-smoke.yml) | Publishes Native AOT smoke apps per runtime and runs them. |
| [`workflow-common-device-tests.yml`](.github/workflows/workflow-common-device-tests.yml) | Runs device test projects. |
| [`workflow-common-codeql.yml`](.github/workflows/workflow-common-codeql.yml) | CodeQL advanced setup for C# (a solution or file-based apps), JavaScript and TypeScript, and GitHub Actions, with `security-extended` queries. |
| [`workflow-common-sonarcloud.yml`](.github/workflows/workflow-common-sonarcloud.yml) | Builds and tests inside a SonarCloud scan, including file-based apps. |
| [`workflow-common-scorecard.yml`](.github/workflows/workflow-common-scorecard.yml) | Runs OpenSSF Scorecard and uploads its results. |
| [`workflow-common-static-site.yml`](.github/workflows/workflow-common-static-site.yml) | Builds a static site with a .NET builder and optionally deploys it to Cloudflare Pages. |
| [`workflow-common-release.yml`](.github/workflows/workflow-common-release.yml) | Builds, signs and releases packages. |
| [`workflow-common-release-unsigned.yml`](.github/workflows/workflow-common-release-unsigned.yml) | Builds and releases packages without signing. |
| [`workflow-common-create-release.yml`](.github/workflows/workflow-common-create-release.yml) | Creates a GitHub release. |
| [`workflow-common-publish-github-packages.yml`](.github/workflows/workflow-common-publish-github-packages.yml) | Publishes packages to GitHub Packages. |
| [`workflow-common-publicapi-apple-baselines.yml`](.github/workflows/workflow-common-publicapi-apple-baselines.yml) | Regenerates PublicAPI baselines for Apple targets on macOS. |

## Composite actions

### Build and test

| Action | What it does |
| --- | --- |
| [`dotnet-environment`](.github/actions/dotnet-environment) | Sets up the .NET SDK, optional workloads and MinVer version stamping. |
| [`dotnet-build`](.github/actions/dotnet-build) | Restores, builds and optionally packs with the dotnet CLI. |
| [`dotnet-build-file-based-apps`](.github/actions/dotnet-build-file-based-apps) | Builds every C# file-based app that matches a set of globs. |
| [`dotnet-build-uno`](.github/actions/dotnet-build-uno) | Builds and packs Uno projects with MSBuild on Windows. |
| [`dotnet-test`](.github/actions/dotnet-test) | Runs tests on Microsoft.Testing.Platform with native coverage. |
| [`detect-changes`](.github/actions/detect-changes) | Reports changes to workflows, code and projects with Apple targets. |
| [`windows-app-runtime`](.github/actions/windows-app-runtime) | Installs the Windows App SDK runtime for WinUI test hosts. |
| [`aot-smoke-run`](.github/actions/aot-smoke-run) | Runs a Native AOT smoke executable and fails on a non-zero exit. |
| [`publicapi-regenerate`](.github/actions/publicapi-regenerate) | Regenerates PublicApiSharp baselines for every buildable target. |

### Analysis and coverage

| Action | What it does |
| --- | --- |
| [`sonarcloud`](.github/actions/sonarcloud) | Wraps a build and test run with SonarCloud analysis. |
| [`codecov-upload`](.github/actions/codecov-upload) | Uploads Cobertura reports with Codecov's checksum-verified CLI. |
| [`codeql-pack-version`](.github/actions/codeql-pack-version) | Sets a CodeQL pack's patch version from its commit count. |
| [`codeql-pack-publish`](.github/actions/codeql-pack-publish) | Publishes a CodeQL pack. |

### Benchmarks

| Action | What it does |
| --- | --- |
| [`dotnet-benchmarks`](.github/actions/dotnet-benchmarks) | Checks out a commit and runs BenchmarkDotNet projects. |
| [`benchmark-run`](.github/actions/benchmark-run) | Runs each BenchmarkDotNet project and exports its reports. |
| [`benchmark-validate`](.github/actions/benchmark-validate) | Fails when no report exists or a row measured as NA. |
| [`benchmark-compare`](.github/actions/benchmark-compare) | Compares two result sets by their confidence intervals. |
| [`benchmark-summary`](.github/actions/benchmark-summary) | Adds the reports to the run summary within its size limit. |

### Versioning and release

| Action | What it does |
| --- | --- |
| [`minver`](.github/actions/minver) | Stamps the version from the latest reachable tag with MinVer. |
| [`compute-version-and-tag`](.github/actions/compute-version-and-tag) | Bumps the latest release tag and pushes the new tag. |
| [`release-inputs-validate`](.github/actions/release-inputs-validate) | Rejects release inputs that cannot be combined. |
| [`release-tag-resolve`](.github/actions/release-tag-resolve) | Resolves the built commit and the release tag. |
| [`simplysign`](.github/actions/simplysign) | Signs executables, installers, NuGet packages and RPMs with a Certum cloud certificate. |
| [`github-release-create`](.github/actions/github-release-create) | Creates a GitHub release and attaches the signed files. |
| [`github-packages-push`](.github/actions/github-packages-push) | Pushes packages to the owner's GitHub Packages feed. |

### Installers and packages

| Action | Build | Verify |
| --- | --- | --- |
| Windows `.msi` | [`msi-build`](.github/actions/msi-build) | [`msi-verify`](.github/actions/msi-verify) |
| Windows `.msix` | [`msix-build`](.github/actions/msix-build) | [`msix-verify`](.github/actions/msix-verify) |
| macOS `.app` | [`macos-app-bundle`](.github/actions/macos-app-bundle) | |
| macOS `.dmg` | [`dmg-build`](.github/actions/dmg-build) | [`dmg-verify`](.github/actions/dmg-verify) |
| Linux `.deb` | [`deb-build`](.github/actions/deb-build) | [`deb-verify`](.github/actions/deb-verify) |
| Linux `.rpm` | [`rpm-build`](.github/actions/rpm-build) | [`rpm-verify`](.github/actions/rpm-verify) |
| Linux AppImage | [`appimage-build`](.github/actions/appimage-build) | [`appimage-verify`](.github/actions/appimage-verify) |
| Arch Linux AUR | [`aur-build`](.github/actions/aur-build) | |
| `.zip` | [`zip-build`](.github/actions/zip-build) | |

### Release train

The [release train](.github/workflows/release-train.yml) releases dependent repositories in order. Its actions are [`release-train-plan`](.github/actions/release-train-plan), [`release-train-release`](.github/actions/release-train-release), [`release-train-nuget-wait`](.github/actions/release-train-nuget-wait), [`release-train-update`](.github/actions/release-train-update), [`release-train-record`](.github/actions/release-train-record) and [`release-train-summary`](.github/actions/release-train-summary).

## How the actions are written

- Logic lives in C# [file-based apps](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps) beside each `action.yml`, run with `dotnet run --file`. Workflow YAML only passes inputs.
- Every third-party action is pinned to a full commit SHA.
- Secrets reach actions through environment variables, never command-line arguments.
- Everything runs on Linux, Windows and macOS runners unless an action says otherwise.

The [CodeQL model pack](codeql/actions-trusted-owners) tells CodeQL's unpinned-action query to trust `glennawatson` actions. Actions from other owners are still reported.

## Security

Report vulnerabilities privately. See [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE)
