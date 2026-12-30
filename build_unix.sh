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
target="$(rustc -vV | awk '/^host:/ {print $2}')"
case "$target" in
    x86_64-unknown-linux-gnu) rid=linux-x64 ;;
    aarch64-unknown-linux-gnu) rid=linux-arm64 ;;
    x86_64-unknown-linux-musl) rid=linux-musl-x64 ;;
    aarch64-unknown-linux-musl) rid=linux-musl-arm64 ;;
    aarch64-apple-darwin) rid=osx-arm64 ;;
    *) echo "Unsupported Rust host: $target" >&2; exit 1 ;;
esac
target_arguments=(--target "$target")
native_directory="$root_dir/rust/target/$target/release"

if [[ "$action" == stage || "$action" == pack ]]; then
    cargo build --locked --release "${target_arguments[@]}" --manifest-path rust/Cargo.toml
    destination="$root_dir/artifacts/native/$rid/native"
    symbols="$root_dir/artifacts/symbols/$rid"
    mkdir -p "$destination" "$symbols"
    if [[ "$rid" == osx-arm64 ]]; then
        library=libparquet_sharp_rust_ffi.dylib
        # Packed debug info runs dsymutil during linking, before Cargo removes object files.
        dsym="$native_directory/$library.dSYM"
        if [[ ! -d "$dsym" ]]; then dsym="$native_directory/deps/$library.dSYM"; fi
        dwarf="Contents/Resources/DWARF/$library"
        if [[ ! -f "$dsym/$dwarf" || ! -s "$dsym/$dwarf" ]]; then
            echo "Missing or empty macOS debug symbols: $dsym/$dwarf" >&2
            exit 1
        fi
        # Cargo can expose the bundle through a symlink into deps.
        staged_dsym="$symbols/$library.dSYM"
        if [[ -L "$staged_dsym" ]]; then rm -- "$staged_dsym"; fi
        cp -RL "$dsym" "$symbols/"
        strip -S -x -o "$destination/$library" "$native_directory/$library"
        codesign --force --sign - "$destination/$library"
        uuid="$(dwarfdump --uuid "$destination/$library" | awk '/arm64/ {print $2}')"
        dsym_uuid="$(dwarfdump --uuid "$staged_dsym/$dwarf" | awk '/arm64/ {print $2}')"
        if [[ -z "$uuid" || "$uuid" != "$dsym_uuid" ]]; then
            echo "Missing or mismatched arm64 dSYM UUID for $library" >&2
            exit 1
        fi
    else
        library=libparquet_sharp_rust_ffi.so
        objcopy --only-keep-debug "$native_directory/$library" "$symbols/$library.debug"
        objcopy --strip-unneeded "$native_directory/$library" "$destination/$library"
        objcopy --add-gnu-debuglink="$symbols/$library.debug" "$destination/$library"
        readelf -SW "$symbols/$library.debug" | grep -F '.debug_line '
        readelf --string-dump=.gnu_debuglink "$destination/$library" | grep -F "$library.debug"
        bash ./verify_linux_dependencies.sh "$destination/$library" "$rid"
    fi
    if [[ "$action" == pack ]]; then
        pwsh -NoProfile -File "$root_dir/build_package.ps1"
    fi
    exit 0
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
            bash ./verify_linux_dependencies.sh "$native_directory/libparquet_sharp_rust_ffi.so" "$rid"
        fi
        dotnet build ParquetSharpRust.sln --configuration Release
        ;;
    test)
        cargo test --locked "${target_arguments[@]}" --manifest-path rust/Cargo.toml
        cargo build --locked --release "${target_arguments[@]}" --manifest-path rust/Cargo.toml
        if [[ "$(uname -s)" == "Linux" ]]; then
            bash ./verify_linux_dependencies.sh "$native_directory/libparquet_sharp_rust_ffi.so" "$rid"
        fi
        dotnet test csharp.test/ParquetSharpRust.Test.csproj --configuration Release
        for framework in net8.0 net10.0 net11.0; do
            dotnet run --project csharp.smoketest/ParquetSharpRust.SmokeTest.csproj --configuration Release --framework "$framework"
        done
        if [[ "$(uname -s)" == "Linux" ]]; then
            dotnet publish csharp.smoketest/ParquetSharpRust.SmokeTest.csproj --configuration Release --framework net8.0 -r "$rid" -p:PublishAot=true
            "$root_dir/csharp.smoketest/bin/Release/net8.0/$rid/publish/ParquetSharpRust.SmokeTest"
        fi
        ;;
esac
