# GitHub Copilot Instructions for ParquetSharpRust

`ParquetSharpRust` brings the official Apache Parquet Rust engine (`parquet` crate `60.3.0`) to .NET behind a `ParquetSharp`-compatible C# API over a versioned C ABI (`cbindgen` + `ClangSharpPInvokeGenerator`).

## Repository Architecture

- **`rust/src/lib.rs` & `rust/src/ffi.rs`:** Native `cdylib` (`parquet_sharp_rust_ffi`), `#![forbid(unsafe_op_in_unsafe_fn)]`, `#![deny(clippy::undocumented_unsafe_blocks)]`, global `TrackingAllocator` (`psr_memory_*`), `psr_abi_version()` (`parquet_sharp_rust_abi_version` handshake), `#[repr(C)]` FFI structs, and `extern "C"` entrypoints (`psr_*`).
- **`rust/include/parquet_sharp_rust_ffi.h`:** Committed C ABI header generated from `rust/` via `cbindgen` (`0.29.4`, `rust/cbindgen.toml`).
- **`csharp/Interop/Generated/NativeMethods.cs` & `csharp/Interop/NativeAbi.cs`:** Auto-generated `ClangSharpPInvokeGenerator` (`23.1.5`, `csharp/Interop/Generation/generate.rsp` with `library-import` and `[SuppressGCTransition]`) `[LibraryImport]` P/Invoke declarations and managed ABI version check (`NativeAbi.Verify()`).
- **`csharp/`:** Managed `ParquetSharp`-compatible facade (`ParquetFileReader`, `ParquetFileWriter`, `ParquetInspector`, `ParquetTuningAdvisor`, `ParquetJsonSerializerContext`, `Telemetry`, `Arrow`, `RowOriented`, `Encryption`, `IO`, `Schema`, `Interop`). Multi-targets `net8.0;net10.0;net11.0` with `LangVersion` `latest`, `IsTrimmable`, and `IsAotCompatible`.
- **`skills/parquetsharprust/SKILL.md` & `llms.txt`:** Embedded AI agent skill and root documentation index packed inside the NuGet package.
- **`csharp.test/`:** xUnit test suite (`Compatibility/TestNativeLayout.cs`, `Compatibility/AssemblyIdentityTests.cs`, and feature tests).
- **`csharp.smoketest/`:** Standalone smoke test runner across `net8.0`, `net10.0`, and `net11.0`.
- **`csharp.benchmark/`:** BenchmarkDotNet suites (`RustWriterTuning.cs`, workload benchmarks).

## Toolchain & Build Environment

- **.NET SDK (`global.json`):** `11.0.101` (`latestPatch` roll-forward); targets `net8.0;net10.0;net11.0`.
- **MSBuild (`Directory.Build.props`):** NuGet lockfiles are not used; `ContinuousIntegrationBuild` is enabled when `CI=true`.
- **Rust (`rust-toolchain.toml`):** Pinned channel `1.99.1` (`minimal` profile, target `x86_64-pc-windows-msvc` / `x86_64-unknown-linux-gnu`; Rust 2024 edition / `1.91.1`+ baseline).

## Exact Build & Test Commands

- **Windows native + managed build:** `.\build_windows.ps1` (actions: `generate`, `verify`, `build`, `test`, `stage`, `pack`)
- **Unix native + managed build:** `./build_unix.sh` (actions: `generate`, `verify`, `build`, `test`, `stage`, `pack`)
- **Fast Rust-only test loop:**
  ```powershell
  cargo test --manifest-path rust/Cargo.toml
  ```
- **Fast C# targeted test loop:**
  ```powershell
  dotnet test csharp.test/ParquetSharpRust.Test.csproj -f net8.0 --no-build --filter "FullyQualifiedName~..."
  ```
- **Package & smoke test verification:**
  Stage native libraries and symbols for all RIDs in `native_targets.psd1`: `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64`, and `osx-arm64`. The single `.nupkg` bundles `runtimes/<rid>/native/`; the `.snupkg` is managed-only, and native symbols are distributed as `ParquetSharpRust-native-symbols-<version>.zip`.
  ```powershell
  .\build_package.ps1
  .\test_package.ps1
  ```

## Key Engineering Rules

Preserve existing managed signatures alongside [cooperative `CancellationToken` overloads](../docs/api/README.md#cooperative-cancellation). Report cancellation as `OperationCanceledException` with the supplied token. Canceled reads are retryable, but discard a writer and partial output if a write or flush is interrupted. Token support does not make synchronous I/O asynchronous.

1. **Do Not Hand-Edit Generated Bindings:** Never manually edit `rust/include/parquet_sharp_rust_ffi.h` or `csharp/Interop/Generated/NativeMethods.cs`. Run `.\build_windows.ps1 generate` or `./build_unix.sh generate` to refresh them, and `verify` to check for drift.
2. **No Unwinding Across FFI:** Every `extern "C"` function in `rust/src/ffi.rs` must prevent panics from unwinding across the FFI boundary by using `boundary(error, || ...)` (`catch_unwind`) and reporting errors via `crate::error::Error` status codes (`1` = `Argument`, `2` = `State`, `3` = `Parquet`, `4` = panic) and heap-allocated C strings freed by `psr_error_free`.
3. **Keep FFI ABI & Layout Tests Synchronized:** When modifying `#[repr(C)]` structs or `extern "C"` functions, keep `rust/include/parquet_sharp_rust_ffi.h`, `csharp/Interop/Generated/NativeMethods.cs`, `csharp/Interop/NativeAbi.cs`, `rust/src/lib.rs` (`psr_abi_version`), and `csharp.test/Compatibility/TestNativeLayout.cs` in sync.
4. **Preserve C# Facade Standards:** Maintain `ParquetSharp` API idioms (`Dispose`/`Close` semantics, `SafeHandle` / `WriterHandle` ownership, `Nullable` enabled, `ImplicitUsings` disabled, `TreatWarningsAsErrors` enabled across `net8.0;net10.0;net11.0`). See `.github/instructions/rust-ffi.instructions.md` and `.github/instructions/csharp-facade.instructions.md` for path-scoped guidance.
