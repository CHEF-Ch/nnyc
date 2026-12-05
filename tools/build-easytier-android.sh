#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 3 ]]; then
    echo "Usage: bash tools/build-easytier-android.sh <EasyTier-2.6.4-source> <Linux-NDK-r29> <output>" >&2
    exit 2
fi

source_dir=$(realpath "$1")
ndk=$(realpath "$2")
mkdir -p "$3"
output=$(realpath "$3")
cargo_target=$(realpath -m "${CARGO_TARGET_DIR:-$output/cargo-target}")
llvm="$ndk/toolchains/llvm/prebuilt/linux-x86_64/bin"
abi_output="$output/jniLibs/arm64-v8a"

test -f "$source_dir/Cargo.lock"
test -f "$source_dir/LICENSE"
grep -Eq 'Pkg.Revision[[:space:]]*=[[:space:]]*29\.0\.14206865$' "$ndk/source.properties"
export PROTOC="${PROTOC:-$(command -v protoc)}"
test -x "$PROTOC"
export ANDROID_NDK_HOME="$ndk"
export CC_aarch64_linux_android="$llvm/aarch64-linux-android24-clang"
export CXX_aarch64_linux_android="$llvm/aarch64-linux-android24-clang++"
export AR_aarch64_linux_android="$llvm/llvm-ar"
export CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER="$CC_aarch64_linux_android"
export CARGO_TARGET_DIR="$cargo_target"
export CARGO_PROFILE_DEV_DEBUG=0
export PATH="$llvm:$PATH"

# Keep the official source tree intact and apply the pinned Android credential-mode change to a build copy.
patch_file="$(dirname "$(realpath "${BASH_SOURCE[0]}")")/easytier-2.6.4-android-credentials.patch"
prepared_source=$(mktemp -d "${TMPDIR:-/tmp}/nnyc-easytier-source.XXXXXXXX")
trap 'rm -rf -- "$prepared_source"' EXIT
tar --exclude='./.git' --exclude='./target' -C "$source_dir" -cf - . | tar -C "$prepared_source" -xf -
git -C "$prepared_source" apply "$patch_file"

cd "$prepared_source"
cargo +1.95 build --locked --target aarch64-linux-android -p easytier-ffi
built="$cargo_target/aarch64-linux-android/debug"
cargo +1.95 rustc --locked --target aarch64-linux-android -p easytier-android-jni -- \
    -L "native=$built" -l dylib=easytier_ffi

mkdir -p "$abi_output" "$output/assets"
for library in libeasytier_ffi.so libeasytier_android_jni.so; do
    "$llvm/llvm-strip" --strip-debug -o "$abi_output/$library" "$built/$library"
    "$llvm/llvm-readelf" -h "$abi_output/$library" | grep -E 'Class:|Machine:'
done
"$llvm/llvm-readelf" -d "$abi_output/libeasytier_android_jni.so" | grep -F '[libeasytier_ffi.so]'
cp "$source_dir/LICENSE" "$output/assets/EasyTier-Native-LICENSE.txt"
sha256sum "$abi_output"/libeasytier_*.so
