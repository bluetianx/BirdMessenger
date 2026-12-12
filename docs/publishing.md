# Publishing BirdMessenger

1. Update the package description, release notes and version references in the guides as needed. The release tag supplies the build and package version.
2. Run [Publish BirdMessenger to NuGet](https://github.com/bluetianx/BirdMessenger/actions/workflows/publish-nuget.yml) manually on `master` to rehearse. This tests the code, checks the packages and requests a short-lived key. It never pushes a package.
3. Publish a [GitHub Release](https://github.com/bluetianx/BirdMessenger/releases/new) from the tested commit. For the next stable release, use `v4.1.0` and leave **Pre-release** unchecked. Normal pushes, tags alone, draft releases and edits do not publish to NuGet.
4. Check all three jobs in Actions. The last job waits for NuGet indexing and compares the public package and symbols with the build. The tested files are available in the run's `nuget-packages` artifact for 14 days.

## Local verification and CI

Use the .NET 11 SDK for release checks. The same `dotnet` installation needs the .NET 6, 8, 10 and 11 runtimes and the ASP.NET Core 10 runtime for the sample server. Check `dotnet --version` and `dotnet --list-runtimes` if multiple SDK installations share a machine. Developers using the .NET 10 SDK can still build the solution and run the .NET 6, 8 and 10 tests locally.

With port 5094 free, run the same checks as [Test BirdMessenger](../.github/workflows/test.yml) from the repository root on macOS or Linux.

```sh
version=$(dotnet msbuild src/BirdMessenger/BirdMessenger.csproj -nologo -getProperty:Version)
bash eng/build-release.sh "$version" "$(mktemp -d)"
```

The test workflow runs on pull requests and pushes to `master` with read-only repository access. It checks the local package without contacting the NuGet publishing service.

* The release build treats missing nullable annotation contexts (`CS8632`) and unsupported executable targets (`NETSDK1138`) as errors. The benchmark project targets .NET 10.
* Each .NET 6, 8, 10 and 11 test run uses the sample server. The suite generates its own upload data and checks the contents after resuming.
* Separate .NET 10 and 11 apps restore their framework packs, then install BirdMessenger from the local build into an isolated cache. Both Debug and Release runs check the active runtime, compare the loaded library with the `net10.0` build, upload a file, cancel a download, reject a stale ETag, resume from disk and compare the bytes.

## Package checks

* The .NET SDK checks API compatibility with the stable `4.0.0` package and across supported target frameworks. Review `PackageValidationBaselineVersion` after each stable release. Investigate breaking changes before changing the baseline.
* The build rejects missing or malformed API documentation. For each framework, verify the XML documentation in the main package and the DLL's association with its portable PDB in the symbol package. Source Link and the embedded files must match the release commit.
* Manual runs use the project's numeric version with a `-ci.<run-id>` suffix. The same compatibility checks apply to rehearsals and releases.

## Troubleshooting

* The GitHub environment `nuget` contains the NuGet profile name in `NUGET_USER`. The [NuGet trusted publishing policy](https://www.nuget.org/account/trustedpublishing) must match `bluetianx/BirdMessenger`, `publish-nuget.yml` and `nuget`. Limit the scope to new versions of the exact package ID `BirdMessenger`. No long-lived API key is required.
* If NuGet has already accepted the package, rerun only the failed jobs to reuse the original artifacts. Check the existing package before retrying. A changed package requires a new version.
* Create the release in GitHub's UI or with an authenticated maintainer account. A release created by another workflow with the default `GITHUB_TOKEN` will not trigger this workflow.
