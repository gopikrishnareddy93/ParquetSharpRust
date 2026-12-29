@{
    'win-x64' = @{ Target = 'x86_64-pc-windows-msvc'; Library = 'parquet_sharp_rust_ffi.dll' }
    'win-arm64' = @{ Target = 'aarch64-pc-windows-msvc'; Library = 'parquet_sharp_rust_ffi.dll' }
    'linux-x64' = @{ Target = 'x86_64-unknown-linux-gnu'; Library = 'libparquet_sharp_rust_ffi.so' }
    'linux-arm64' = @{ Target = 'aarch64-unknown-linux-gnu'; Library = 'libparquet_sharp_rust_ffi.so' }
    'linux-musl-x64' = @{ Target = 'x86_64-unknown-linux-musl'; Library = 'libparquet_sharp_rust_ffi.so' }
    'linux-musl-arm64' = @{ Target = 'aarch64-unknown-linux-musl'; Library = 'libparquet_sharp_rust_ffi.so' }
    'osx-arm64' = @{ Target = 'aarch64-apple-darwin'; Library = 'libparquet_sharp_rust_ffi.dylib' }
}
