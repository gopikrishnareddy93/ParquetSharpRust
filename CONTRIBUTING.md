# Contributing to ParquetSharpRust

Thank you for your interest in contributing to **ParquetSharpRust**!

ParquetSharpRust pairs the official Rust Apache Parquet implementation (`parquet` crate) with a `ParquetSharp`-compatible C# API over a C ABI (`cbindgen` + `ClangSharpPInvokeGenerator`).

---

## Prerequisites

- **.NET SDK:** `11.0.101` or a newer patch in the same feature band (`global.json` uses `latestPatch`; also install `.NET 8.0` and `.NET 10.0` runtimes to run the full multi-target test suite).
- **Rust Toolchain:** `1.99.1` (pinned in `rust-toolchain.toml` with `rustfmt` and `clippy`).
- **cbindgen:** `0.29.4` (`cargo install cbindgen --version 0.29.4 --locked`).
- **Platform Toolchains:**
  - **Windows x64:** Visual Studio 2022 C++ Build Tools (`x86_64-pc-windows-msvc`).
  - **Linux x64:** GCC/Clang, `binutils` (`readelf`), and glibc development headers (`x86_64-unknown-linux-gnu`).

---

## Building and Testing

### Windows (`build_windows.ps1`)

```powershell
.\build_windows.ps1 generate   # Regenerate rust\include\parquet_sharp_rust_ffi.h and csharp\Interop\Generated\NativeMethods.cs
.\build_windows.ps1 verify     # Verify generated header and P/Invoke bindings match checked-in files
.\build_windows.ps1 build      # Build release Rust DLL, verify static CRT & PE hardening, and build ParquetSharpRust.sln
.\build_windows.ps1 test       # Run cargo test, xUnit tests (net8.0/net10.0/net11.0), and JIT + Native AOT smoke tests
```

### Linux / WSL (`build_unix.sh`)

```sh
bash ./build_unix.sh generate  # Regenerate C header and ClangSharp P/Invoke bindings
bash ./build_unix.sh verify    # Verify generated header and P/Invoke bindings match checked-in files
bash ./build_unix.sh build     # Build release Rust SO, verify glibc & full RELRO, and build ParquetSharpRust.sln
bash ./build_unix.sh test      # Run cargo test, xUnit tests (net8.0/net10.0/net11.0), and JIT + Native AOT smoke tests
```

### Full NuGet package

Automatic CI uses Linux x64 for native builds. To run Windows x64 and validate the full package, manually dispatch **Build and package** with `publish_release` off.

Stage each RID in [`native_targets.psd1`](native_targets.psd1) with `.\build_windows.ps1 stage` or `bash ./build_unix.sh stage` on the matching platform. For musl, stage in an Alpine environment. Collect the resulting `artifacts/native/` and `artifacts/symbols/` directories from all seven RIDs before running `.\build_package.ps1` and `.\test_package.ps1`. The package checks require real libraries for all RIDs; the smoke run uses the host RID.

### Fast Inner-Loop Commands

```powershell
# Rust unit tests, formatting, and lints
cargo test --manifest-path rust/Cargo.toml
cargo fmt --manifest-path rust/Cargo.toml --check
cargo clippy --locked --release --manifest-path rust/Cargo.toml --all-targets -- -D warnings

# Targeted C# xUnit test run (after building native library once)
dotnet test csharp.test/ParquetSharpRust.Test.csproj -f net8.0 --filter "FullyQualifiedName~TestNativeLayout"
```

Dependabot groups Arrow and Parquet minor/patch updates together. Update all related
exact Cargo pins and current-version documentation together; historical benchmark
results and release notes must retain the versions actually used. The existing Rust
test suite, run by the platform scripts' `test` actions and CI, checks these versions.

---

## Key Engineering Guidelines

1. **Never Hand-Edit Generated Bindings:**
   - `rust/include/parquet_sharp_rust_ffi.h` and `csharp/Interop/Generated/NativeMethods.cs` are generated files. Always run `.\build_windows.ps1 generate` or `bash ./build_unix.sh generate` and verify with `verify`.
2. **Synchronize ABI Changes:**
   - When modifying any `#[repr(C)]` struct or `extern "C"` entrypoint in `rust/src/`, regenerate bindings, bump the ABI version in `rust/src/lib.rs` (`psr_abi_version()`) and `csharp/Interop/NativeAbi.cs` (`ExpectedVersion`), and update layout assertions in `csharp.test/Compatibility/TestNativeLayout.cs` and `rust/src/ffi.rs`.
3. **FFI Safety & No Unwinding:**
   - Every `extern "C"` entrypoint in `rust/src/ffi.rs` must wrap fallible work in `boundary(error, || ...)` (`catch_unwind`), document every `unsafe` block with a `// SAFETY:` comment (`#![deny(clippy::undocumented_unsafe_blocks)]`), and never unwind across the C ABI boundary.
4. **C# Facade & Native AOT Standards:**
   - `csharp/ParquetSharpRust.csproj` builds with `Nullable` enabled, `ImplicitUsings` disabled, `IsTrimmable` enabled, `IsAotCompatible` enabled, and `TreatWarningsAsErrors` enabled across `net8.0`, `net10.0`, and `net11.0`.
   - Restore dependencies with `dotnet restore ParquetSharpRust.sln`.
5. **Documentation:**
   - Update `docs/api/` when public C# signatures change.

---

## Submitting Pull Requests

- Keep pull requests focused on a single concern.
- Ensure `verify`, `cargo fmt --check`, `cargo clippy`, and tests pass before requesting review.
- By contributing to this repository, you agree that your contributions will be licensed under the [Apache-2.0 License](LICENSE.txt).
