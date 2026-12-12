#!/usr/bin/env bash
# NuGet adds its signature to the .nupkg. Compare the payload, not the container.
set -euo pipefail
version=${1:?package version required}
folder=${2:?path to the built packages required}
base="$folder/BirdMessenger.$version"
lower=$(printf '%s' "$version" | tr '[:upper:]' '[:lower:]')
work=$(mktemp -d)
deadline=$((SECONDS + 3600))
download() {
  until curl -fsSL --max-time 45 "$1" -o "$2"; do
    if (( SECONDS >= deadline )); then echo "NuGet indexing timed out: $1"; exit 1; fi
    sleep 30
  done
}
download "https://api.nuget.org/v3-flatcontainer/birdmessenger/$lower/birdmessenger.$lower.nupkg" "$work/public.nupkg"
download "https://www.nuget.org/api/v2/symbolpackage/BirdMessenger/$version" "$work/public.snupkg"
unzip -q "$base.nupkg" -d "$work/expected"
unzip -q "$work/public.nupkg" -d "$work/actual"
diff -qr -x .signature.p7s "$work/expected" "$work/actual"
cmp "$base.snupkg" "$work/public.snupkg"
echo "Verified the public BirdMessenger $version package and symbols."
