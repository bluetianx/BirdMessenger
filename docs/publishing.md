# Publishing BirdMessenger

1. Update the package description, release notes and version references in the guides as needed. The release tag supplies the build and package version.
2. Run [Publish BirdMessenger to NuGet](https://github.com/bluetianx/BirdMessenger/actions/workflows/publish-nuget.yml) manually on `master` to rehearse. This tests the code, checks the packages and requests a short-lived key. It never pushes a package.
3. Publish a [GitHub Release](https://github.com/bluetianx/BirdMessenger/releases/new) from the tested commit. Use a new tag such as `v4.1.0-beta.2` with **Pre-release** selected, or `v4.1.0` for a stable release. Normal pushes, tags alone, draft releases and edits do not publish to NuGet.
4. Check all three jobs in Actions. The last job waits for NuGet indexing and compares the public package and symbols with the build. The tested files are available in the run's `nuget-packages` artifact for 14 days.

## Package checks

* The .NET SDK checks API compatibility with the stable `4.0.0` package and across supported target frameworks. Review `PackageValidationBaselineVersion` after each stable release. Investigate breaking changes before changing the baseline.
* The build rejects missing or malformed API documentation. For each framework, verify the XML documentation in the main package and the DLL's association with its portable PDB in the symbol package. Source Link and the embedded files must match the release commit.
* Manual runs use the project's numeric version with a `-ci.<run-id>` suffix. The same compatibility checks apply to rehearsals and releases.

## Troubleshooting

* The workflow builds a Release package with .NET 10 and runs the .NET 6 test assembly against the sample server. To reproduce locally, run `bash eng/build-release.sh 4.1.0-ci.1 "$(mktemp -d)"` on macOS or Linux with port 5094 free.
* The GitHub environment `nuget` contains the NuGet profile name in `NUGET_USER`. The [NuGet trusted publishing policy](https://www.nuget.org/account/trustedpublishing) must match `bluetianx/BirdMessenger`, `publish-nuget.yml` and `nuget`. Limit the scope to new versions of the exact package ID `BirdMessenger`. No long-lived API key is required.
* If NuGet has already accepted the package, rerun only the failed jobs to reuse the original artifacts. Check the existing package before retrying. A changed package requires a new version.
* Create the release in GitHub's UI or with an authenticated maintainer account. A release created by another workflow with the default `GITHUB_TOKEN` will not trigger this workflow.
