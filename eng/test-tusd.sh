#!/usr/bin/env bash
# Run the shared upload tests against a private, disk-backed tusd instance.
set -euo pipefail
work=$(mktemp -d)
server=
cleanup() {
  if [[ -n "$server" ]]; then
    kill "$server" 2>/dev/null || true
    wait "$server" 2>/dev/null || true
  fi
  rm -r -- "$work"
}
trap cleanup EXIT

version=v2.10.4
if [[ -z "${TUSD_BIN:-}" ]]; then
  # SHA-256 digests of the official release archives.
  case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) target=darwin_arm64; sha=6d9ca29fee6a4280f628567e50efbb49a1c466cd7fa8fbd9dc4e7bd929fd9f5e ;;
    Darwin-x86_64) target=darwin_amd64; sha=518dce46d9953d9fd9a5d786567eaaadf13ff2f1f5ad20c1e48f7204adf3fd9e ;;
    Linux-x86_64) target=linux_amd64; sha=a55e2b9070eb360cbff39dd874090c56ba978126bff39e603e8604a9c916bff0 ;;
    Linux-aarch64) target=linux_arm64; sha=4e5858a58108190f898d926efb23b61e7ad077754e2d5bf97fa8f336cca76bd3 ;;
    *) echo "Set TUSD_BIN to a local tusd executable for this platform." >&2; exit 1 ;;
  esac
  ext=tar.gz
  if [[ "$target" == darwin_* ]]; then ext=zip; fi
  curl -fsSL --retry 3 --max-time 120 -o "$work/archive" \
    "https://github.com/tus/tusd/releases/download/$version/tusd_$target.$ext"
  TUSD_BIN="$work/tusd"
  if [[ "$ext" == zip ]]; then
    echo "$sha  $work/archive" | shasum -a 256 -c -
    unzip -p "$work/archive" "tusd_$target/tusd" > "$TUSD_BIN"
  else
    echo "$sha  $work/archive" | sha256sum -c -
    tar -xOzf "$work/archive" "tusd_$target/tusd" > "$TUSD_BIN"
  fi
  chmod +x "$TUSD_BIN"
fi

"$TUSD_BIN" -version
: > "$work/tusd.log"
"$TUSD_BIN" -host 127.0.0.1 -port 0 -upload-dir "$work/uploads" > "$work/tusd.log" 2>&1 &
server=$!
for attempt in {1..60}; do
  if ! kill -0 "$server" 2>/dev/null; then cat "$work/tusd.log" >&2; exit 1; fi
  endpoint=$(awk '/You can now upload files to:/ { print $NF; exit }' "$work/tusd.log")
  if [[ "$endpoint" == http://127.0.0.1:*/files/ ]] && curl -fsS --max-time 2 -X OPTIONS "$endpoint" >/dev/null; then
    break
  fi
  if [[ $attempt == 60 ]]; then tail -30 "$work/tusd.log" >&2; exit 1; fi
  sleep 0.25
done

echo "Testing uploads against tusd at $endpoint"
BIRDMESSENGER_TEST_ENDPOINT="$endpoint" dotnet test src/BirdMessenger.Test -c Release \
  -p:TestTfmsInParallel=false --filter 'Category=TusInterop' "$@" -- RunConfiguration.TreatNoTestsAsError=true
