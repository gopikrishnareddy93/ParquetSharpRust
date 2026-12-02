---
applyTo: "rust/**"
---

# Rust FFI & Native Engine Instructions (`rust/**`)

These instructions apply whenever inspecting or modifying the Rust native crate (`parquet_sharp_rust_ffi` in `rust/`).

## 1. Panic Safety & Error Handling Across `extern "C"`

- **Never unwind across `extern "C"` boundaries:** Every fallible `pub unsafe extern "C" fn` entrypoint in `rust/src/ffi.rs` must execute inside `boundary(error, || ...)`, which wraps the closure in `std::panic::catch_unwind(AssertUnwindSafe(...))`.
- **Use `crate::error::Error` (`rust/src/error.rs`):**
  - `Error::Argument(String)` -> status code `1` (mapped to managed `ArgumentException`)
  - `Error::State(String)` -> status code `2` (mapped to managed `InvalidOperationException`)
  - `Error::Parquet(ParquetError)` -> status code `3` (mapped to managed `ParquetException`)
  - Caught panic -> status code `4` (`"native writer panicked; the writer must be discarded"`, mapped to managed `ParquetException`)
- **Pointer & slice validation:**
  - Validate all raw pointer/length pairs with `slice(pointer, length)` and UTF-8 strings with `text(pointer, length)` before dereferencing. Zero-length slices must return `Ok(&[])` without dereferencing a potentially null pointer.
  - `#![forbid(unsafe_op_in_unsafe_fn)]` and `#![deny(clippy::undocumented_unsafe_blocks)]` are enforced at the crate root (`rust/src/lib.rs`). Keep `unsafe { ... }` blocks minimal and document every `unsafe` block and `unsafe impl` with a `// SAFETY:` comment explaining pointer lifetime/alignment invariants.
- **Resource & buffer ownership:**
  - All input pointers passed from C# are borrowed only for the duration of a single synchronous FFI call (including synchronous callbacks such as `WriteCallback` and `KeyRetrievalCallback`). Never store borrowed managed pointers inside long-lived Rust structs.
  - Zero sensitive key material (`key.fill(0)`) before returning from `ManagedKeyRetriever::retrieve_key`.
  - Error strings returned via `*mut *mut c_char` are allocated with `CString::into_raw()` and must be freed by C# via `psr_error_free`.
  - Reader output buffers returned via `write_output_buffer` (`Box::into_raw(boxed).cast::<u8>()`) must be freed by C# via `psr_reader_buffer_free`.
  - Writer handles (`*mut c_void` wrapping `Box<Mutex<ParquetFileWriter>>`) use `try_lock()` in `with_writer`, `with_writer_or_closed`, and `inspect_writer` to prevent re-entrancy or poisoned-lock UB, and are freed once by `psr_writer_free`.

## 2. ABI Synchronization & Codegen Pipeline

Whenever you add, remove, or modify any `#[repr(C)]` struct (`PsrType`, `PsrOptions`, `PsrColumn`, `PsrColumnOptions`, `PsrColumnEncoding`, `PsrSortingColumn`, `PsrColumnKey`, `PsrEncryptionOptions`, `PsrDecryptionOptions`), callback type, or `#[unsafe(no_mangle)] pub extern "C" fn` signature:

1. **Check `rust/cbindgen.toml`:** Ensure any new root types not transitively referenced by exported functions are listed in `[export].include` if needed.
2. **Regenerate bindings (do not hand-edit generated files):**
   - Windows: `.\build_windows.ps1 generate`
   - Linux/WSL: `bash ./build_unix.sh generate`
   - This updates both `rust/include/parquet_sharp_rust_ffi.h` (via `cbindgen` `0.29.4`) and `csharp/Interop/Generated/NativeMethods.cs` (via `ClangSharpPInvokeGenerator` `23.1.5`).
3. **Keep ABI version & layout tests in sync:**
   - If the binary contract changes, increment the ABI version in `rust/src/lib.rs` (`psr_abi_version()`), `rust/src/tests.rs`, and `csharp/Interop/NativeAbi.cs` (`ExpectedVersion`).
   - Update struct size and field offset assertions in both `rust/src/ffi.rs` (`mod tests`) and `csharp.test/Compatibility/TestNativeLayout.cs`.
4. **Verify static CRT and symbol dependencies:**
   - Windows native builds must use `--target x86_64-pc-windows-msvc` so `.cargo/config.toml` applies `+crt-static` (verified by `.\verify_native_dependencies.ps1`).
   - Linux native builds must only depend on standard glibc/system libraries allowed by `verify_linux_dependencies.sh`.

## 3. Fast Verification Loop for `rust/**`

- Run unit tests:
  ```powershell
  cargo test --manifest-path rust/Cargo.toml
  ```
- Run formatting and Clippy lints (with warnings as errors):
  ```powershell
  cargo fmt --manifest-path rust/Cargo.toml --check
  cargo clippy --locked --release --manifest-path rust/Cargo.toml --all-targets -- -D warnings
  ```
- Verify generated header and P/Invoke bindings match:
  ```powershell
  .\build_windows.ps1 verify
  ```
