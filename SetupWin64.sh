#!/bin/bash
# Sets up this engine to build Windows (Win64, x64) targets on Linux. Run Setup.sh first. It is safe to run again.
#
# usage: ./SetupWin64.sh [--accept-license]
#   --accept-license   accept Microsoft's license terms without being asked, for unattended use
#
# 1. Links llvm-rc, LLVM's resource compiler, from your system into the engine's compiler folder, which doesn't include it.
# 2. Downloads the Windows SDK and the MSVC headers and libraries from Microsoft with xwin (https://github.com/Jake-Shadle/xwin).
#    They are Microsoft software under Microsoft's license terms, so they are not part of this repository.
#
# Everything is installed inside the engine folder. Set XWIN to the path of an xwin program to use that instead of downloading one.

set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

XWIN_VERSION=0.10.0
XWIN_SHA256=d870eb4b2f390878af6da1ccd3cf321d22fcb72720984853b4be732ae597fc88 # xwin-*-x86_64-unknown-linux-musl.tar.gz

SDK_CONFIG=Engine/Config/Windows/Windows_SDK.json
CLANG_ROOT=Engine/Binaries/Linux/EpicClang
SDK_DIR="$PWD/Engine/Extras/ThirdPartyNotUE/SDKs/HostLinux/Win64"
WORK_DIR="$PWD/Engine/Intermediate/SetupWin64"

fail() { printf 'SetupWin64 ERROR: '; printf '%s\n' "$@"; exit 1; } >&2

XWIN_ARGS=()
for ARG in "$@"; do
	case "$ARG" in
	--accept-license) XWIN_ARGS+=(--accept-license) ;;
	-h | --help) sed -n '2,/^$/s/^# \{0,1\}//p' "${BASH_SOURCE[0]}"; exit 0 ;;
	*) fail "unknown option $ARG (see --help)" ;;
	esac
done

[ "$(uname -s)-$(uname -m)" = Linux-x86_64 ] || fail "only x64 Linux hosts are supported."

rm -rf "$WORK_DIR"
mkdir -p "$WORK_DIR"

# However the script ends, stop a download that is still running and delete the temporary files
XWIN_PID=
cleanup() {
	if [ -n "$XWIN_PID" ]; then
		kill "$XWIN_PID" 2> /dev/null || true
		wait "$XWIN_PID" 2> /dev/null || true
	fi
	rm -rf "$WORK_DIR"
}
stopped() { trap '' INT TERM HUP; printf '\nStopped. Run this script again to finish the setup.\n' >&2; exit "$1"; }
trap cleanup EXIT
trap 'stopped 129' HUP
trap 'stopped 130' INT
trap 'stopped 143' TERM

# --- llvm-rc ---

# The engine only runs llvm-rc on scripts that are already preprocessed, so test exactly that
works() { (cd "$WORK_DIR" && echo '1 RCDATA { "test" }' > test.rc && "$1" /no-preprocess /fo test.res test.rc && [ -s test.res ]) > /dev/null 2>&1; }

shopt -s nullglob
CLANG_DIRS=("$CLANG_ROOT"/*/bin/x64)
[ ${#CLANG_DIRS[@]} -gt 0 ] || fail "there is no compiler in $CLANG_ROOT. Run Setup.sh first."

SYSTEM_RC=
for CLANG_DIR in "${CLANG_DIRS[@]}"; do
	RC="$PWD/$CLANG_DIR/llvm-rc"
	if works "$RC"; then
		echo "llvm-rc: already in $CLANG_DIR"
		continue
	fi
	if [ -z "$SYSTEM_RC" ]; then
		# Newest version first, then whatever is on PATH
		while IFS= read -r CANDIDATE; do
			if [ -n "$CANDIDATE" ] && works "$CANDIDATE"; then SYSTEM_RC="$CANDIDATE"; break; fi
		done < <(printf '%s\n' /usr/lib/llvm-*/bin/llvm-rc /usr/lib64/llvm*/bin/llvm-rc | sort -rV; command -v llvm-rc || true)
		[ -n "$SYSTEM_RC" ] || fail "no working llvm-rc was found. Install LLVM, then run this script again:" \
			"  Debian, Ubuntu:  sudo apt install llvm" "  Fedora:          sudo dnf install llvm" "  Arch:            sudo pacman -S llvm"
	fi
	if [ -e "$RC" ] && [ ! -L "$RC" ]; then fail "$RC exists but doesn't work. Move it away, then run this script again."; fi
	ln -sfn "$SYSTEM_RC" "$RC"
	echo "llvm-rc: linked $SYSTEM_RC into $CLANG_DIR"
done

# --- Windows SDK and MSVC ---

# The versions are the ones this engine asks for. xwin names the MSVC version as the Visual Studio component does, and the SDK version without its last part.
SDK_VERSION=$(sed -n 's/.*"MainVersion": *"\([0-9]*\.[0-9]*\.[0-9]*\)\.[0-9]*".*/\1/p' "$SDK_CONFIG" | head -n 1)
MSVC_VERSION=$(sed -n 's/.*"Microsoft\.VisualStudio\.Component\.VC\.\([0-9]*\.[0-9]*\.[0-9]*\.[0-9]*\)\.x86\.x64".*/\1/p' "$SDK_CONFIG" | head -n 1)
[ -n "$SDK_VERSION" ] && [ -n "$MSVC_VERSION" ] || fail "couldn't read the Windows SDK and MSVC versions from $SDK_CONFIG."

# Written last, so a download or copy that was interrupted is done again
MARKER="$SDK_DIR/.SetupWin64-$SDK_VERSION-$MSVC_VERSION"
if [ -f "$MARKER" ]; then
	echo "Windows SDK $SDK_VERSION and MSVC $MSVC_VERSION: already installed"
else
	if [ -z "${XWIN:-}" ]; then
		command -v curl > /dev/null || fail "curl is needed to download xwin. Install it, then run this script again."
		NAME="xwin-$XWIN_VERSION-x86_64-unknown-linux-musl"
		echo "Downloading xwin $XWIN_VERSION..."
		curl -fsSL --retry 3 -o "$WORK_DIR/xwin.tar.gz" "https://github.com/Jake-Shadle/xwin/releases/download/$XWIN_VERSION/$NAME.tar.gz" \
			|| fail "couldn't download xwin."
		echo "$XWIN_SHA256  $WORK_DIR/xwin.tar.gz" | sha256sum --check --status || fail "the xwin download doesn't have the expected checksum."
		tar -xzf "$WORK_DIR/xwin.tar.gz" -C "$WORK_DIR"
		XWIN="$WORK_DIR/$NAME/xwin"
	fi

	echo "Downloading Windows SDK $SDK_VERSION and MSVC $MSVC_VERSION from Microsoft (about 300 MB, 800 MB installed)..."
	# In the background, because bash only handles a signal during "wait", not while a command runs in the foreground. xwin still needs the terminal, to ask about the license.
	"$XWIN" ${XWIN_ARGS[@]+"${XWIN_ARGS[@]}"} --cache-dir "$WORK_DIR/cache" --manifest-version 18 --crt-version "$MSVC_VERSION" --sdk-version "$SDK_VERSION" \
		--include-atl --include-debug-runtime \
		splat --use-winsysroot-style --preserve-ms-arch-notation --include-debug-libs --disable-symlinks --output "$WORK_DIR/sdk" <&0 &
	XWIN_PID=$!
	wait "$XWIN_PID" || { XWIN_PID=; fail "xwin didn't finish, so the Windows SDK was not installed."; }
	XWIN_PID=

	mkdir -p "$SDK_DIR"
	cp -a "$WORK_DIR/sdk/." "$SDK_DIR/"
	touch "$MARKER"
	echo "Installed in $SDK_DIR"
fi

if [ -n "${UE_SDKS_ROOT:-}" ] && [ -d "$UE_SDKS_ROOT/HostLinux/Win64" ]; then
	echo "Note: UE_SDKS_ROOT is set, so builds use the SDK in $UE_SDKS_ROOT/HostLinux/Win64 instead."
fi

echo "Ready. To try it: Engine/Build/BatchFiles/Linux/Build.sh BlankProgram Win64 Development"
