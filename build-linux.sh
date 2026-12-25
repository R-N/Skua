#!/usr/bin/env bash
# Cross-builds Skua on Linux into Build/<platform>, with the same layout as the
# Windows Release build. The result is a Windows application: run it with
# skua-wine.sh.
set -euo pipefail

usage() {
    cat <<'EOF'
Usage: ./build-linux.sh [x64|x86] [--swf PATH]

  x64|x86      Target platform (default: x64)
  --swf PATH   Compiled skua.swf to copy into Skua.AS3/skua/bin first.
               Needed once: the file is not in the repository. Take it from a
               Skua release or build Skua.AS3 yourself.
EOF
}

platform=x64
swf=
while (($#)); do
    case $1 in
        x64 | x86) platform=$1 ;;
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

command -v dotnet >/dev/null || { echo "error: .NET SDK (10.0 or later) not found on PATH" >&2; exit 1; }

swf_target=Skua.AS3/skua/bin/skua.swf
if [[ -n $swf ]]; then
    install -Dm644 -- "$swf" "$swf_target"
fi
[[ -f $swf_target ]] || { echo "error: $swf_target is missing; pass --swf PATH (see --help)" >&2; exit 1; }

out=Build/$platform
rm -rf "$out"

# The projects copy their Release output to Build/<platform> themselves.
for project in Skua.App.WPF Skua.Manager; do
    # The RID is what makes the SDK emit a Windows .exe launcher.
    dotnet build "$project/$project.csproj" -c Release -p:Platform="$platform" \
        -r "win-$platform" --self-contained false -v minimal -p:WarningLevel=0
done

echo "Built $out"
