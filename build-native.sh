#!/usr/bin/env bash
# Builds the experimental native Linux client into Build/linux-x64.
# It runs the game in Ruffle inside a Chromium-based browser: no Wine, no Flash Player.
set -euo pipefail

ruffle_date=2026-12-25
ruffle_sha256=a3b8157b37494cfb0c1b6120901b99ccd35656f6628d8edd73b87367af52eebe

usage() {
    cat <<'EOF'
Usage: ./build-native.sh [--swf PATH]

  --swf PATH   Compiled skua.swf to copy into Skua.AS3/skua/bin first.
               Needed once: the file is not in the repository. Take it from a
               Skua release or build Skua.AS3 yourself.
EOF
}

swf=
while (($#)); do
    case $1 in
        --swf)
            [[ $# -ge 2 ]] || { usage >&2; exit 2; }
            swf=$(realpath -- "$2")
            shift
            ;;
        -h | --help) usage; exit 0 ;;
        *) usage >&2; exit 2 ;;
    esac
    shift
done

cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")"

for tool in dotnet curl unzip sha256sum; do
    command -v "$tool" >/dev/null || { echo "error: $tool not found on PATH" >&2; exit 1; }
done

swf_target=Skua.AS3/skua/bin/skua.swf
if [[ -n $swf && ! $swf -ef $swf_target ]]; then
    install -Dm644 -- "$swf" "$swf_target"
fi
[[ -f $swf_target ]] || { echo "error: $swf_target is missing; pass --swf PATH (see --help)" >&2; exit 1; }

out=Build/linux-x64
ruffle_zip=Build/ruffle-$ruffle_date.zip
mkdir -p Build
if ! sha256sum --status -c - <<<"$ruffle_sha256  $ruffle_zip" 2>/dev/null; then
    curl -fL --progress-bar -o "$ruffle_zip" \
        "https://github.com/ruffle-rs/ruffle/releases/download/nightly-$ruffle_date/ruffle-nightly-${ruffle_date//-/_}-web-selfhosted.zip"
    sha256sum --quiet -c - <<<"$ruffle_sha256  $ruffle_zip"
fi

rm -rf "$out"
dotnet publish Skua.App.Linux/Skua.App.Linux.csproj -c Release -r linux-x64 --self-contained true \
    -o "$out" -v minimal -p:WarningLevel=0
unzip -q "$ruffle_zip" -d "$out/www/ruffle"

echo "Built $out. Start it with $out/Skua"
