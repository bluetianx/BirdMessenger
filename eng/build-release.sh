#!/usr/bin/env bash
# Run in a clean checkout. Keep test data and package caches out of the source tree.
set -euo pipefail
version=${1:?package version required}
out=${2:?absolute artifact path required}
[[ "$out" = /* ]] || exit 2
commit=$(git rev-parse HEAD)
dotnet build BirdMessenger.slnx -c Release --artifacts-path "$out" \
  -p:ContinuousIntegrationBuild=true -p:Version="$version"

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
dotnet test src/BirdMessenger.Test/BirdMessenger.Test.csproj -c Release --no-build \
  --artifacts-path "$out" -p:TestTfmsInParallel=false -- RunConfiguration.TreatNoTestsAsError=true

packages="$out/package/release"
dotnet run --file eng/VerifyPackage.cs -- "$packages" "$version" "$commit"

# Exercise the package exactly as an SDK application would, without a ProjectReference.
export NUGET_PACKAGES="$out/consumer-cache"
dotnet new console -n Consumer -o "$out/consumer" -f net10.0 --no-restore
cp eng/PackageSmokeTest.cs "$out/consumer/Program.cs"
cd "$out/consumer"
dotnet add package BirdMessenger --source "$packages" --version "$version"
dotnet run --no-restore
test ! -e bin/Debug/net10.0/BirdMessenger.pdb
lower=$(printf '%s' "$version" | tr '[:upper:]' '[:lower:]')
cmp "$NUGET_PACKAGES/birdmessenger/$lower/lib/net10.0/BirdMessenger.xml" "$out/bin/BirdMessenger/release_net10.0/BirdMessenger.xml"
dotnet run -c Release --no-restore
test ! -e bin/Release/net10.0/BirdMessenger.pdb
