#!/usr/bin/env bash
# Sets up a dedicated Wine prefix for Skua and runs it on Linux.
set -euo pipefail

usage() {
    cat <<'EOF'
Usage: ./skua-wine.sh setup [--msi FILE] [--flash FILE]
       ./skua-wine.sh manager
       ./skua-wine.sh client [Skua arguments...]

  setup            Create the prefix and install the .NET 10 Desktop Runtime.
                   Safe to run again.
    --msi FILE     Also install Skua from a release MSI (x64)
    --flash FILE   Also install Flash Player: a 64-bit ActiveX .ocx to
                   register, or an .exe installer to run
  manager          Start Skua Manager
  client           Start the Skua client directly

Environment:
  WINEPREFIX       Wine prefix (default: ~/.local/share/skua/prefix)
  SKUA_DIR         Directory containing Skua.exe (default: Build/x64 next to
                   this script, else the MSI install in the prefix)
EOF
}

die() { echo "error: $*" >&2; exit 1; }

need() {
    local tool
    for tool; do
        command -v "$tool" >/dev/null || die "$tool not found on PATH"
    done
}

export WINEPREFIX=${WINEPREFIX:-${XDG_DATA_HOME:-$HOME/.local/share}/skua/prefix}
repo=$(dirname "$(realpath "${BASH_SOURCE[0]}")")

setup() {
    local msi='' flash=''
    while (($#)); do
        [[ $# -ge 2 ]] || { usage >&2; exit 2; }
        case $1 in
            --msi) msi=$2 ;;
            --flash) flash=$2 ;;
            *) usage >&2; exit 2 ;;
        esac
        [[ -f $2 ]] || die "no such file: $2"
        shift 2
    done
    case ${flash,,} in
        '' | *.ocx | *.exe) ;;
        *) die "--flash expects an .ocx or .exe file" ;;
    esac

    need wine wineboot wineserver curl
    mkdir -p "$WINEPREFIX"
    wineboot -u

    if ! compgen -G "$WINEPREFIX/drive_c/Program Files/dotnet/shared/Microsoft.WindowsDesktop.App/10.*" >/dev/null; then
        # Not in winetricks yet.
        local runtime=$WINEPREFIX/drive_c/windowsdesktop-runtime.exe
        curl -fL --progress-bar -o "$runtime" https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe
        wine 'C:\windowsdesktop-runtime.exe' /install /quiet /norestart || die "could not install the .NET Desktop Runtime"
        rm "$runtime"
    fi

    if [[ -n $msi ]]; then
        wine msiexec /i "$(winepath -w "$msi")" /qn
    fi

    case ${flash,,} in
        *.ocx)
            local dir=$WINEPREFIX/drive_c/windows/system32/Macromed/Flash
            install -Dm644 -- "$flash" "$dir/Flash.ocx"
            wine regsvr32 /s 'C:\windows\system32\Macromed\Flash\Flash.ocx' ||
                die "could not register $flash (it must be the 64-bit ActiveX version)"
            ;;
        *.exe) wine "$flash" ;;
    esac

    wineserver -w
    echo "Prefix ready: $WINEPREFIX"
}

run() {
    local exe=$1 dir=${SKUA_DIR:-}
    shift
    need wine
    [[ -d $WINEPREFIX ]] || die "no prefix at $WINEPREFIX; run '$0 setup' first"
    if [[ -z $dir ]]; then
        local programs="$WINEPREFIX/drive_c/Program Files"
        # Releases before 1.3 install to "Skua AQW Bot".
        for dir in "$repo/Build/x64" "$programs/Skua" "$programs/Skua AQW Bot"; do
            [[ ! -f $dir/$exe ]] || break
        done
    fi
    [[ -f $dir/$exe ]] || die "$exe not found; build it with build-linux.sh, run setup --msi, or set SKUA_DIR"
    # Skua loads skua.swf relative to the working directory.
    cd "$dir"
    exec wine "$exe" "$@"
}

case ${1:-} in
    setup) shift; setup "$@" ;;
    manager) shift; run Skua.Manager.exe "$@" ;;
    client) shift; run Skua.exe "$@" ;;
    -h | --help) usage ;;
    *) usage >&2; exit 2 ;;
esac
