---
applyTo: "csharp/**"
---

# C# Managed Facade & Interop Instructions (`csharp/**`)

These instructions apply whenever inspecting or modifying the managed C# library (`csharp/ParquetSharpRust.csproj` and `csharp/**/*.cs`).

## 1. ParquetSharp Drop-In API Compatibility

- **Public surface & idioms:** Maintain source and behavioral compatibility with `ParquetSharp` conventions across `ParquetFileReader`, `ParquetFileWriter`, `RowGroupReader`, `RowGroupWriter`, `ColumnReader`, `ColumnWriter`, `LogicalColumnReader<TElement>`, `LogicalColumnWriter<TElement>`, `Schema`, `IO`, `Encryption`, `Arrow`, and `RowOriented`.
- **`Close()` vs. `Dispose()` semantics:**
  - `Close()` must deterministically flush/finalize writers and surface any native or I/O errors to the caller.
  - `Dispose()` must be idempotent and safe to call multiple times after `Close()` or after an exception.
  - Metadata snapshots (`SchemaDescriptor`, finalized `FileMetaData` / `RowGroupMetaData` / `ColumnChunkMetaData`) must remain inspectable after writer/reader disposal where supported.
- **Unsupported or unimplemented members:** Follow established conventions—throw `NotSupportedException` for unsupported format/engine options (e.g., `ParquetDataPageVersion.V1`, `Bz2`/`Lzo`/`Lz4Hadoop`, `AesGcmCtrV1`) and `NotImplementedException` for explicit unimplemented placeholders tested in `csharp.test/TestUnimplementedApiPlaceholders.cs`.

## 2. Native Interop, Pinning & Handle Lifetime (`csharp/Interop/**`)

- **Never hand-edit `csharp/Interop/Generated/NativeMethods.cs`:** This file is generated from `rust/include/parquet_sharp_rust_ffi.h` using `ClangSharpPInvokeGenerator` (`csharp/Interop/Generation/generate.rsp`). Run `.\build_windows.ps1 generate` or `bash ./build_unix.sh generate` when FFI signatures change.
- **ABI handshake:** Call `NativeAbi.Verify()` (`csharp/Interop/NativeAbi.cs`) before invoking native operations so ABI mismatches between managed assemblies and `parquet_sharp_rust_ffi` fail fast with a clear `InvalidOperationException`.
- **`SafeHandle` & callback lifetime:**
  - Wrap native writer and reader pointers in `WriterHandle` and `ReaderHandle` (`SafeHandle`), bracket active FFI calls with `DangerousAddRef`/`DangerousRelease` (`ParquetFileWriter.Enter`/`Exit`), and ensure `GC.KeepAlive` roots managed callback owners (`NativeManagedOutputStream`, `NativeRandomAccessSource`, `EncryptionInterop`, key retriever contexts) for the full duration of native calls and handle release (`ReleaseHandle`).
  - Release all `GCHandle` pins in `finally` blocks.
  - Always check native status codes via `NativeException.Check(status, error, ...)` so native error strings are converted to the appropriate managed exception (`1` -> `ArgumentException`, `2` -> `InvalidOperationException`, `_` -> `ParquetException`) and freed via `Methods.psr_error_free(error)` in a `finally` block.
  - Free native reader buffers via `Methods.psr_reader_buffer_free(ptr, length)` in a `finally` block after copying or parsing.

## 3. Project Settings & Multi-Targeting

- **Multi-targeting:** `csharp/ParquetSharpRust.csproj` targets `net8.0;net10.0;net11.0` with `LangVersion` `latest` (C# 14), `IsTrimmable` `true`, and `IsAotCompatible` `true`. Avoid APIs unavailable on `net8.0` unless guarded by target-framework preprocessor symbols.
- **Compiler settings:**
  - `Nullable` is `enable` — maintain accurate nullable reference type annotations without introducing warnings.
  - `ImplicitUsings` is `disable` — include explicit `using` directives at the top of every `.cs` file.
  - `TreatWarningsAsErrors` is `true` — all builds must complete with zero warnings across all three target frameworks.
  - `RestorePackagesWithLockFile` is `true` (`Directory.Build.props`) — do not add NuGet dependencies without updating `packages.lock.json`.

## 4. Documentation & Verification

- **API documentation (`docs/api/*.md`):** When adding or changing public types, methods, properties, or constructors in `csharp/`, update the corresponding documentation file under `docs/api/` (unless working on a scoped task/issue that explicitly defers `docs/**` updates to a consolidation issue).
- **Fast targeted test command:**
  ```powershell
  dotnet test csharp.test/ParquetSharpRust.Test.csproj -f net8.0 --no-build --filter "FullyQualifiedName~..."
  ```
- **Multi-target build check:**
  ```powershell
  dotnet build ParquetSharpRust.sln -c Release --no-restore
  ```
