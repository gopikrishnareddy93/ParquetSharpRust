#!/usr/bin/env bash
set -euo pipefail

root_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$root_dir"

action="${1:-build}"
case "$action" in
    generate|verify|build|test|stage|pack) ;;
    *)
        printf 'Usage: %s [generate|verify|build|test|stage|pack]\n' "$0" >&2
        exit 2
        ;;
esac

cbindgen_version="0.29.4"
header_relative="rust/include/parquet_sharp_rust_ffi.h"
bindings_relative="csharp/Interop/Generated/NativeMethods.cs"
generation_dir="$root_dir/csharp/Interop/Generation"

export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$HOME/.cargo/bin:$PATH"
if [[ -x "$HOME/.dotnet/dotnet" ]]; then
    export DOTNET_ROOT="$HOME/.dotnet"
fi
target_arguments=()
native_directory="$root_dir/rust/target/release"
if [[ "$(uname -s)" == "Linux" ]]; then
    if [[ "$(uname -m)" != "x86_64" ]]; then
        printf 'Linux builds currently support x64 only.\n' >&2
        exit 1
    fi
    target_arguments=(--target x86_64-unknown-linux-gnu)
    native_directory="$root_dir/rust/target/x86_64-unknown-linux-gnu/release"
elif [[ "$action" == "stage" || "$action" == "pack" ]]; then
    printf 'Release packaging supports Linux x64 and Windows x64 only.\n' >&2
    exit 1
fi

if ! command -v dotnet >/dev/null 2>&1; then
    printf 'dotnet was not found; install a .NET SDK compatible with global.json.\n' >&2
    exit 1
fi
cbindgen_path="$HOME/.cargo/bin/cbindgen"
if [[ ! -x "$cbindgen_path" ]] && command -v cbindgen >/dev/null 2>&1; then
    cbindgen_path="$(command -v cbindgen)"
fi
if [[ ! -x "$cbindgen_path" ]] || [[ "$("$cbindgen_path" --version)" != "cbindgen $cbindgen_version" ]]; then
    cargo install cbindgen --version "$cbindgen_version" --locked
fi
if [[ ! -x "$HOME/.cargo/bin/cbindgen" ]]; then
    printf 'Pinned cbindgen was installed but not found in %s/.cargo/bin.\n' "$HOME" >&2
    exit 1
fi
cbindgen_path="$HOME/.cargo/bin/cbindgen"

dotnet tool restore

temporary_dir="$(mktemp -d)"
trap 'rm -rf "$temporary_dir"' EXIT
generated_header="$temporary_dir/parquet_sharp_rust_ffi.h"
generated_bindings="$temporary_dir/NativeMethods.cs"

(
    cd "$root_dir/rust"
    "$cbindgen_path" --config cbindgen.toml --crate parquet_sharp_rust_ffi --output "$generated_header"
)

temporary_response="$generation_dir/generate.verify.rsp"
sed -e "2c\\$generated_header" -e "10c\\$generated_bindings" \
    "$generation_dir/generate.rsp" > "$temporary_response"
trap 'rm -rf "$temporary_dir"; rm -f "$temporary_response"' EXIT

include_arguments=()
compiler=""
if command -v clang >/dev/null 2>&1; then
    compiler="$(command -v clang)"
elif command -v cc >/dev/null 2>&1; then
    compiler="$(command -v cc)"
fi
if [[ -n "$compiler" ]]; then
    while IFS= read -r include_directory; do
        [[ -d "$include_directory" ]] || continue
        include_arguments+=("-I" "$include_directory")
    done < <(
        printf '' | "$compiler" -E -x c - -v 2>&1 |
            awk '/search starts here:/{inside=1; next} /End of search list/{inside=0} inside {gsub(/^[[:space:]]+/, ""); sub(/[[:space:]]+\(framework directory\)$/, ""); print}'
    )
fi

(
    cd "$generation_dir"
    dotnet tool run ClangSharpPInvokeGenerator -- "@$temporary_response" "${include_arguments[@]}"
)

sed -i \
    -e 's/\[DllImport("parquet_sharp_rust_ffi", CallingConvention = CallingConvention\.Cdecl, ExactSpelling = true)\]/[LibraryImport("parquet_sharp_rust_ffi")]\n        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]/g' \
    -e 's/public static extern /public static partial /g' \
    "$generated_bindings"

if [[ "$action" == "generate" ]]; then
    cp "$generated_header" "$root_dir/$header_relative"
    cp "$generated_bindings" "$root_dir/$bindings_relative"
    exit 0
fi

if ! cmp -s "$generated_header" "$root_dir/$header_relative"; then
    printf 'Generated native header is stale; run bash ./build_unix.sh generate.\n' >&2
    exit 1
fi
if ! cmp -s "$generated_bindings" "$root_dir/$bindings_relative"; then
    printf 'Generated managed bindings are stale; run bash ./build_unix.sh generate.\n' >&2
    exit 1
fi

case "$action" in
    verify)
        printf 'Generated native header and managed bindings are current.\n'
        ;;
    build)
        cargo build --locked --release "${target_arguments[@]}" --manifest-path rust/Cargo.toml
        if [[ "$(uname -s)" == "Linux" ]]; then
            bash ./verify_linux_dependencies.sh "$native_directory/libparquet_sharp_rust_ffi.so"
        fi
        dotnet build ParquetSharpRust.sln --configuration Release
        ;;
    test)
        cargo test --locked "${target_arguments[@]}" --manifest-path rust/Cargo.toml
        cargo build --locked --release "${target_arguments[@]}" --manifest-path rust/Cargo.toml
        if [[ "$(uname -s)" == "Linux" ]]; then
            bash ./verify_linux_dependencies.sh "$native_directory/libparquet_sharp_rust_ffi.so"
        fi
        dotnet test csharp.test/ParquetSharpRust.Test.csproj --configuration Release
        for framework in net8.0 net10.0 net11.0; do
            dotnet run --project csharp.smoketest/ParquetSharpRust.SmokeTest.csproj --configuration Release --framework "$framework"
        done
        if [[ "$(uname -s)" == "Linux" ]]; then
            dotnet publish csharp.smoketest/ParquetSharpRust.SmokeTest.csproj --configuration Release --framework net8.0 -r linux-x64 -p:PublishAot=true -p:RestorePackagesWithLockFile=false
            "$root_dir/csharp.smoketest/bin/Release/net8.0/linux-x64/publish/ParquetSharpRust.SmokeTest"
        fi
        ;;
    stage|pack)
        cargo build --locked --release "${target_arguments[@]}" --manifest-path rust/Cargo.toml
        bash ./verify_linux_dependencies.sh "$native_directory/libparquet_sharp_rust_ffi.so"
        destination="$root_dir/artifacts/native/linux-x64/native"
        mkdir -p "$destination"
        cp "$native_directory/libparquet_sharp_rust_ffi.so" "$destination/"
        if [[ "$action" == "pack" ]]; then
            pwsh -NoProfile -File "$root_dir/build_package.ps1"
        fi
        ;;
esac
