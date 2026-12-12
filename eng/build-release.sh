#!/usr/bin/env bash
# Run in a clean checkout. Keep test data and package caches out of the source tree.
set -euo pipefail
version=${1:?package version required}
out=${2:?absolute artifact path required}
[[ "$out" = /* ]] || exit 2
commit=$(git rev-parse HEAD)
dotnet build BirdMessenger.slnx -c Release --artifacts-path "$out" \
  -p:ContinuousIntegrationBuild=true -p:Version="$version"

# Integration tests talk to the example server and exercise a multi-chunk upload.
tests="$out/bin/BirdMessenger.Test/release"
mkdir -p "$out/site" "$tests/TestFile"
head -c 2097189 /dev/urandom > "$tests/TestFile/test1"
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
dotnet vstest "$tests/BirdMessenger.Test.dll"

packages="$out/package/release"
dotnet run --file eng/VerifyPackage.cs -- "$packages" "$version" "$commit"

# Exercise the package exactly as an SDK application would, without a ProjectReference.
export NUGET_PACKAGES="$out/consumer-cache"
dotnet new console -n Consumer -o "$out/consumer" -f net10.0 --no-restore
cd "$out/consumer"
dotnet add package BirdMessenger --source "$packages" --version "$version"
echo 'Console.WriteLine(typeof(BirdMessenger.TusClient).Assembly.FullName);' > Program.cs
dotnet run --no-restore
test ! -e bin/Debug/net10.0/BirdMessenger.pdb
lower=$(printf '%s' "$version" | tr '[:upper:]' '[:lower:]')
cmp "$NUGET_PACKAGES/birdmessenger/$lower/lib/net10.0/BirdMessenger.xml" "$out/bin/BirdMessenger/release_net10.0/BirdMessenger.xml"
dotnet build -c Release --no-restore
test ! -e bin/Release/net10.0/BirdMessenger.pdb
