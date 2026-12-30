# actions-common

[![CI](https://github.com/glennawatson/actions-common/actions/workflows/ci.yml/badge.svg)](https://github.com/glennawatson/actions-common/actions/workflows/ci.yml)
[![CodeQL](https://img.shields.io/badge/CodeQL-C%23%20%7C%20Actions-2088FF?logo=github)](https://github.com/glennawatson/actions-common/security/code-scanning)
[![License: MIT](https://img.shields.io/github/license/glennawatson/actions-common)](LICENSE.md)
[![Last commit](https://img.shields.io/github/last-commit/glennawatson/actions-common)](https://github.com/glennawatson/actions-common/commits/main)
[![Renovate](https://img.shields.io/badge/renovate-enabled-brightgreen?logo=renovatebot)](.github/renovate.json)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)

Shared GitHub Actions workflows and composite actions for .NET repositories: build, test, analysis, packaging, signing and release.

## Using a workflow

```yaml
jobs:
  build:
    permissions:
      contents: read
      actions: write
      pull-requests: write
    uses: glennawatson/actions-common/.github/workflows/workflow-common-setup-and-build.yml@<commit-sha> # main
    with:
      solutionFile: MyProject.slnx
    secrets:
      CODECOV_TOKEN: ${{ secrets.CODECOV_TOKEN }}
      SONAR_TOKEN: ${{ secrets.SONAR_TOKEN }}
      SNYK_TOKEN: ${{ secrets.SNYK_TOKEN }}
      SNYK_ORG_ID: ${{ secrets.SNYK_ORG_ID }}
```

Pin a full commit SHA. Renovate updates the pin. Each input has a `description` in its workflow file.

## Reusable workflows

| Workflow | What it does |
| --- | --- |
| [`workflow-common-setup-and-build.yml`](.github/workflows/workflow-common-setup-and-build.yml) | Builds and tests on Linux and Windows, plus macOS for Apple targets, project and package names, or native inputs. Runs SonarCloud and Snyk when their tokens are passed. |
| [`workflow-common-build-and-test.yml`](.github/workflows/workflow-common-build-and-test.yml) | Builds and tests on one runner the caller names. |
| [`workflow-common-codeql.yml`](.github/workflows/workflow-common-codeql.yml) | Scans C# and GitHub Actions with CodeQL. Set `analyzeJavaScript: true` to include JavaScript and TypeScript. |
| [`workflow-common-snyk.yml`](.github/workflows/workflow-common-snyk.yml) | Runs the Snyk scans. |
| [`workflow-common-scorecard.yml`](.github/workflows/workflow-common-scorecard.yml) | Runs OpenSSF Scorecard. |
| [`workflow-common-release.yml`](.github/workflows/workflow-common-release.yml) | Builds, signs and releases packages. |
| [`workflow-common-create-release.yml`](.github/workflows/workflow-common-create-release.yml) | Creates a GitHub release. |

## macOS builds

When a change needs macOS, the setup and build workflow queues the build up to four times in the same run. It tries again immediately only if GitHub could not assign a runner. Once checkout starts, a failure stops the retries. Cancelling the workflow stops them too.

The **macOS result** check fails if no runner starts or the job that ran fails. Coverage waits for this check whenever macOS is required. Simulator tests run separately.

## Device tests

Set `iosTestProject` and `tvosTestProject` to launcher paths for iPhone and Apple TV tests. Both can use the same project. Only the launcher needs the workload and receives `AppleDeviceTarget`. For watchOS, set `watchosTestScheme` to a shared Xcode test scheme available at the checkout root. The Apple Watch job uses xcodebuild.

The workflow matches the platform in the project name, package ID or SDK targets. For example, `Player.Apple.tvOS.Tests.csproj` selects Apple TV. Shared `Player.Apple` changes select all configured simulators. The jobs use the shared macOS runner and Xcode settings.

Set `androidTestProject` in the shared setup and build workflow to the path of an instrumentation project from the checkout root. Set `androidTestFramework` to override `net11.0-android`. The emulator job exposes that framework as the MSBuild property `AndroidDeviceTarget` so projects can keep plain .NET targets for desktop builds.

With tests enabled, an Android project name, package ID, target framework or runtime in an affected project selects a Linux emulator job. Android dependencies alone do not select it. Leaving the project path empty disables the job.

## Analysis

### CodeQL

The default `csharpBuildMode: none` scans C# source across the checkout without compiling the solution. CodeQL can restore dependencies to resolve types. The workflow honours `dotnetVersions` and `installWorkloads` and skips version stamping.

Set `csharpBuildMode: manual` to trace the build of `solutionFile` under `srcFolder` when you need source generator output or code specific to a target framework. The build uses `configuration`, which defaults to `Release`.

For file-based apps, set `csharpFileBasedApps` to the paths or globs to build, one per line. This always traces the selected apps because source scanning skips hidden directories such as `.github`.

### SonarCloud and Snyk

- SonarCloud and Snyk run on `analysisRunner`, default `windows-latest`. They never run on macOS.
- SonarCloud runs when `SONAR_TOKEN` is passed and imports the merged coverage from the test runs. Use the `sonar*` inputs to change the project key, organisation, exclusions and ignored rules.
- Snyk runs when `SNYK_TOKEN` and `SNYK_ORG_ID` are passed. Findings are advisory and fork pull requests are skipped. Configure it with Actions variables: `SNYK_PROJECT_FILE`, `SNYK_TARGET_FRAMEWORK`, `SNYK_CODE_ENABLED`, `SNYK_SECRETS_ENABLED`, `SNYK_IAC_PATH`, `SNYK_CONTAINER_DOCKERFILE`, `SNYK_CONTAINER_CONTEXT` and `SNYK_API`.
- Only default branch runs publish to Snyk, so each repository keeps one set of projects. Pull requests are scanned and commented on, but never published. Those runs build the solution first and publish one dependency project per project file, holding the packages of every target framework. It is sent with the request the Snyk CLI uses, which is not part of Snyk's documented API.

## Composite actions

### Build and test

| Action | What it does |
| --- | --- |
| [`ci-result`](.github/actions/ci-result) | Checks the results of the jobs in `needs` for pull requests and the merge queue. Set `fail-on-skipped` to `true` when every job must run. |
| [`dotnet-environment`](.github/actions/dotnet-environment) | Sets up the .NET SDK, workloads and the version. |
| [`dotnet-build`](.github/actions/dotnet-build) | Restores, builds and optionally packs. |
| [`dotnet-build-file-based-apps`](.github/actions/dotnet-build-file-based-apps) | Builds the C# apps selected by the globs. Set `max-parallel` above 1 for independent apps. The default is 1. Builds that share a SonarScanner directory always run one at a time. |
| [`dotnet-test`](.github/actions/dotnet-test) | Runs tests on Microsoft.Testing.Platform with coverage. |
| [`android-emulator-test`](.github/actions/android-emulator-test) | Runs a test project on an Android emulator. Linux x64 only. |
| [`apple-simulator-test`](.github/actions/apple-simulator-test) | Runs a test project on an iOS or tvOS simulator. macOS only. |
| [`detect-changes`](.github/actions/detect-changes) | Reports code, workflow, macOS and Android changes, and picks the analysis runner. |

### Analysis and coverage

| Action | What it does |
| --- | --- |
| [`sonarcloud`](.github/actions/sonarcloud) | Begins and ends a SonarCloud scan. |
| [`codecov-upload`](.github/actions/codecov-upload) | Uploads Cobertura reports to Codecov. |
| [`setup-snyk`](.github/actions/setup-snyk) | Installs the Snyk CLI. |
| [`scan-snyk`](.github/actions/scan-snyk) | Runs one Snyk scan. |
| [`resolve-nuget-assets`](.github/actions/resolve-nuget-assets) | Restores the projects Snyk Open Source reads. |
| [`snyk-pr-comment`](.github/actions/snyk-pr-comment) | Posts the Snyk summary on a pull request. |

### Versioning and release

| Action | What it does |
| --- | --- |
| [`minver`](.github/actions/minver) | Sets the version from the latest tag. |
| [`compute-version-and-tag`](.github/actions/compute-version-and-tag) | Bumps the latest release tag and pushes the new tag. |
| [`release-inputs-validate`](.github/actions/release-inputs-validate) | Rejects release inputs that cannot be combined. |
| [`release-tag-resolve`](.github/actions/release-tag-resolve) | Resolves the built commit and the release tag. |
| [`simplysign`](.github/actions/simplysign) | Signs files with a Certum cloud certificate using the latest stable SafeSign. |
| [`github-release-create`](.github/actions/github-release-create) | Creates a GitHub release and attaches the signed files. |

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

## Security

Report vulnerabilities privately. See [SECURITY.md](SECURITY.md).

## License

The repository is [MIT licensed](LICENSE.md). See [third-party licenses](THIRDPARTY_LICENSE.md) for OpenMcdf.
