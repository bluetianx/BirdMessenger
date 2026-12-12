#!/usr/bin/env bash
# Run in a clean checkout. Keep test data and package caches out of the source tree.
set -euo pipefail
version=${1:?package version required}
out=${2:?absolute artifact path required}
[[ "$out" = /* ]] || exit 2
commit=$(git rev-parse HEAD)
tests=src/BirdMessenger.Test/BirdMessenger.Test.csproj
frameworks=$(dotnet msbuild "$tests" -nologo -getProperty:TargetFrameworks)
if [[ ";$frameworks;" != *";net11.0;"* ]]; then
  echo "Release checks require the .NET 11 SDK and net11.0 tests. Active SDK: $(dotnet --version)." >&2
  exit 2
fi
dotnet build BirdMessenger.slnx -c Release --artifacts-path "$out" \
  -p:ContinuousIntegrationBuild=true -p:Version="$version" "-warnaserror:CS8632;NETSDK1138"

# Run the test assemblies and the package consumer against an isolated sample server.
mkdir -p "$out/site"
(
  cd "$out/site"
  exec dotnet "$out/bin/testDotNetSite/release_net10.0/testDotNetSite.dll" --urls http://localhost:5094
) > "$out/site.log" 2>&1 &
site=$!
trap 'kill "$site" 2>/dev/null || true; wait "$site" 2>/dev/null || true' EXIT
for attempt in {1..60}; do
  if ! kill -0 "$site" 2>/dev/null; then tail -30 "$out/site.log"; exit 1; fi
  if grep -q 'Now listening on:' "$out/site.log" && curl -fsS -X OPTIONS http://localhost:5094/files >/dev/null; then
    break
  fi
  if [[ $attempt == 60 ]]; then tail -30 "$out/site.log"; exit 1; fi
  sleep 0.5
done
dotnet test "$tests" -c Release --no-build \
  --artifacts-path "$out" -p:TestTfmsInParallel=false -- RunConfiguration.TreatNoTestsAsError=true

packages="$out/package/release"
dotnet run --file eng/VerifyPackage.cs -- "$packages" "$version" "$commit"

# Both consumers must load the net10.0 binary from the locally built package.
export NUGET_PACKAGES="$out/consumer-cache"
for tfm in net10.0 net11.0; do
  consumer="$out/consumer-$tfm"
  dotnet new console -n Consumer -o "$consumer" -f "$tfm" --no-restore
  cp eng/PackageSmokeTest.cs "$consumer/Program.cs"
  (
    cd "$consumer"
    # The SDK may need to download targeting packs for an older runtime.
    # Restore the empty project before limiting the package source to the local build.
    dotnet restore
    dotnet add package BirdMessenger --source "$packages" --version "$version"
    for configuration in Debug Release; do
      dotnet run -c "$configuration" --no-restore -- "$tfm"
      cmp "$out/bin/BirdMessenger/release_net10.0/BirdMessenger.dll" "bin/$configuration/$tfm/BirdMessenger.dll"
      test ! -e "bin/$configuration/$tfm/BirdMessenger.pdb"
    done
  )
done
lower=$(printf '%s' "$version" | tr '[:upper:]' '[:lower:]')
cmp "$NUGET_PACKAGES/birdmessenger/$lower/lib/net10.0/BirdMessenger.xml" "$out/bin/BirdMessenger/release_net10.0/BirdMessenger.xml"
