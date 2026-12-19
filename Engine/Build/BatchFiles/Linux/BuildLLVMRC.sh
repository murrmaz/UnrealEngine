#!/bin/bash
# Builds llvm-rc, LLVM's Windows resource compiler, and puts it beside EpicClang, which doesn't include it.
# The result is part of this repository, so this is only needed when EpicClang's LLVM version changes:
# set LLVM_SHA256 to the checksum of the new release, run this script, and commit the files it lists.
#
# usage: Engine/Build/BatchFiles/Linux/BuildLLVMRC.sh      (after Setup.sh)
#
# It needs CMake and make. Set CMAKE to the path of a cmake program if it isn't on PATH.
# It builds with the engine's own Clang and Linux system files, so the program runs wherever the engine's other tools do and
# needs no LLVM packages. The same LLVM version and Clang always give the same file.

set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../../.."

# llvm-project-*.src.tar.xz, from https://github.com/llvm/llvm-project/releases
LLVM_VERSION=23.1.8
LLVM_SHA256=3c29e3e3f31b01df916fabbbf3590bb1901e6e88f96daa1891f9722a33916433

fail() { printf 'BuildLLVMRC ERROR: %s\n' "$@" >&2; exit 1; }

CLANG_DIR="$PWD/Engine/Binaries/Linux/EpicClang/${LLVM_VERSION%%.*}"
grep -qx "Version=$LLVM_VERSION" <(tr -d '\r' < "$CLANG_DIR/Build.version") \
	|| fail "EpicClang isn't version $LLVM_VERSION. Update LLVM_VERSION and LLVM_SHA256 in this script."

TOOLCHAIN=$(sed -n 's/.*"MainVersion" *: *"\([^"]*\)".*/\1/p' Engine/Config/Linux/Linux_SDK.json | head -n 1)
SYSROOT="$PWD/Engine/Extras/ThirdPartyNotUE/SDKs/HostLinux/Linux_x64/$TOOLCHAIN/x86_64-unknown-linux-gnu"
[ -x "$SYSROOT/bin/clang++" ] || fail "the engine's Linux toolchain is missing. Run Setup.sh first."
CMAKE="${CMAKE:-cmake}" # the engine's own copy only runs on Windows and Mac
for TOOL in "$CMAKE" make curl; do
	command -v "$TOOL" > /dev/null || fail "$TOOL is needed. Install it, then run this script again."
done

WORK_DIR="$PWD/Engine/Intermediate/BuildLLVMRC"
rm -rf "$WORK_DIR"
mkdir -p "$WORK_DIR/source"
trap 'rm -rf "$WORK_DIR"' EXIT

echo "Downloading LLVM $LLVM_VERSION (about 170 MB)..."
ARCHIVE="llvm-project-$LLVM_VERSION.src"
curl -fsSL --retry 3 -o "$WORK_DIR/llvm.tar.xz" "https://github.com/llvm/llvm-project/releases/download/llvmorg-$LLVM_VERSION/$ARCHIVE.tar.xz" \
	|| fail "couldn't download LLVM."
echo "$LLVM_SHA256  $WORK_DIR/llvm.tar.xz" | sha256sum --check --status || fail "the LLVM download doesn't have the expected checksum."
tar -xJf "$WORK_DIR/llvm.tar.xz" -C "$WORK_DIR/source" --strip-components=1 "$ARCHIVE"/{llvm,cmake,third-party,libc}

echo "Building llvm-rc..."
FLAGS="--target=x86_64-unknown-linux-gnu --sysroot=\"$SYSROOT\" -ffunction-sections -fdata-sections -ffile-prefix-map=\"$WORK_DIR\"=."
{
	"$CMAKE" -G "Unix Makefiles" -S "$WORK_DIR/source/llvm" -B "$WORK_DIR/build" -DCMAKE_BUILD_TYPE=Release \
		-DCMAKE_C_COMPILER="$SYSROOT/bin/clang" -DCMAKE_CXX_COMPILER="$SYSROOT/bin/clang++" \
		-DCMAKE_AR="$SYSROOT/bin/llvm-ar" -DCMAKE_RANLIB="$SYSROOT/bin/llvm-ranlib" \
		-DCMAKE_C_FLAGS="$FLAGS" -DCMAKE_CXX_FLAGS="$FLAGS -stdlib=libc++" \
		-DCMAKE_EXE_LINKER_FLAGS="-fuse-ld=lld -static-libstdc++ -static-libgcc -L\"$SYSROOT/lib64\" -lc++abi -lpthread -ldl -Wl,--gc-sections -Wl,-s" \
		-DLLVM_TARGETS_TO_BUILD=X86 -DLLVM_DEFAULT_TARGET_TRIPLE=x86_64-unknown-linux-gnu -DLLVM_APPEND_VC_REV=OFF \
		-DLLVM_ENABLE_ZLIB=OFF -DLLVM_ENABLE_ZSTD=OFF -DLLVM_ENABLE_LIBXML2=OFF -DLLVM_ENABLE_LIBEDIT=OFF -DLLVM_ENABLE_LIBPFM=OFF -DLLVM_ENABLE_FFI=OFF \
		-DLLVM_INCLUDE_TESTS=OFF -DLLVM_INCLUDE_BENCHMARKS=OFF -DLLVM_INCLUDE_EXAMPLES=OFF -DLLVM_INCLUDE_DOCS=OFF \
	&& make -C "$WORK_DIR/build" -j "$(nproc)" llvm-rc
} > "$WORK_DIR/build.log" 2>&1 || { tail -n 40 "$WORK_DIR/build.log" >&2; fail "the build failed."; }

RC="$CLANG_DIR/bin/x64/llvm-rc"
rm -f "$RC" # it may be a link
install -m 755 "$WORK_DIR/build/bin/llvm-rc" "$RC"
install -m 644 "$WORK_DIR/source/llvm/LICENSE.TXT" "$RC.LICENSE.txt"
echo "Built llvm-rc $LLVM_VERSION:"
sha256sum "$RC" "$RC.LICENSE.txt"
