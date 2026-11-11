#![forbid(unsafe_op_in_unsafe_fn)]

mod column_writer;
mod error;
mod ffi;
mod parquet_file_writer;
mod parquet_reader;
mod schema;
mod variant;
mod writer_properties;

#[cfg(test)]
mod tests;

#[unsafe(no_mangle)]
pub extern "C" fn psr_abi_version() -> u32 {
    6
}
