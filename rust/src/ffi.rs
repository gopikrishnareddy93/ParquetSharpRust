use std::ffi::{CString, c_char, c_void};
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::Mutex;

use crate::error::{Error, Result};
use crate::parquet_file_writer::{
    CallbackSink, ColumnDefinition, ParquetFileWriter, WriteCallback,
};
use crate::parquet_reader;
use crate::schema::PsrType;
use crate::writer_properties::{ColumnEncoding, ColumnOptions, PsrOptions, WriterAdvancedOptions};
use parquet::encryption::decrypt::{FileDecryptionProperties, KeyRetriever};
use parquet::encryption::encrypt::FileEncryptionProperties;
use parquet::errors::ParquetError;
use parquet::file::metadata::SortingColumn;
use std::sync::Arc;

#[repr(C)]
pub struct PsrColumn {
    pub name: *const u8,
    pub name_length: usize,
    pub nullable: u8,
    pub field_id: i32,
    pub data_type: PsrType,
    /// Optional recursive schema JSON, supplied only on the first column.
    pub schema_json: *const u8,
    pub schema_json_length: usize,
}

#[repr(C)]
pub struct PsrColumnOptions {
    pub path: *const u8,
    pub path_length: usize,
    /// u32::MAX inherits the global codec.
    pub compression: u32,
    /// i32::MIN inherits the global level.
    pub compression_level: i32,
    /// 0 inherits, 1 disables, 2 enables.
    pub dictionary: u8,
    /// 0 inherits, 1 disables, 2 enables.
    pub statistics: u8,
    /// 0 inherits, 1 disables, 2 enables.
    pub write_page_index: u8,
    /// 0 inherits, 1 disables, 2 enables.
    pub bloom_filter: u8,
    /// <= 0.0 inherits the global FPP.
    pub bloom_filter_fpp: f64,
    /// 0 inherits the global NDV.
    pub bloom_filter_ndv: u64,
}

#[repr(C)]
pub struct PsrColumnEncoding {
    pub path: *const u8,
    pub path_length: usize,
    pub encoding: u32,
}

#[repr(C)]
pub struct PsrSortingColumn {
    pub column_index: i32,
    pub descending: u8,
    pub nulls_first: u8,
}

#[repr(C)]
pub struct PsrEncryptionOptions {
    pub footer_key: *const u8,
    pub footer_key_length: usize,
    pub aad_prefix: *const u8,
    pub aad_prefix_length: usize,
    pub plaintext_footer: u8,
    pub store_aad_prefix: u8,
    pub footer_key_metadata: *const u8,
    pub footer_key_metadata_length: usize,
    pub columns: *const PsrColumnKey,
    pub column_count: usize,
}

#[repr(C)]
pub struct PsrColumnKey {
    pub path: *const u8,
    pub path_length: usize,
    pub key: *const u8,
    pub key_length: usize,
    pub metadata: *const u8,
    pub metadata_length: usize,
}

/// Invoked only during the synchronous reader call. Copy a 16/32-byte key into
/// the provided buffer and return zero, or return nonzero on failure.
pub type KeyRetrievalCallback = Option<
    unsafe extern "C" fn(
        context: *mut c_void,
        metadata: *const u8,
        metadata_length: usize,
        key: *mut u8,
        key_capacity: usize,
        key_length: *mut usize,
    ) -> i32,
>;

/// Invoked by native reader handle when backed by a managed seekable stream or RandomAccessFile.
pub type ReadAtCallback = Option<
    unsafe extern "C" fn(
        context: *mut c_void,
        position: u64,
        buffer: *mut u8,
        length: usize,
        bytes_read: *mut usize,
    ) -> i32,
>;

#[repr(C)]
pub struct PsrDecryptionOptions {
    pub footer_key: *const u8,
    pub footer_key_length: usize,
    pub aad_prefix: *const u8,
    pub aad_prefix_length: usize,
    pub columns: *const PsrColumnKey,
    pub column_count: usize,
    pub key_retriever: KeyRetrievalCallback,
    pub key_retriever_context: *mut c_void,
    pub check_footer_integrity: u8,
}

struct ManagedKeyRetriever {
    callback: KeyRetrievalCallback,
    context: usize,
}

impl KeyRetriever for ManagedKeyRetriever {
    fn retrieve_key(&self, metadata: &[u8]) -> parquet::errors::Result<Vec<u8>> {
        let mut key = [0u8; 32];
        let mut length = 0usize;
        let callback = self
            .callback
            .ok_or_else(|| ParquetError::General("Missing key retriever".into()))?;
        // The managed callback and context are rooted until this synchronous reader call returns.
        let status = unsafe {
            callback(
                self.context as *mut c_void,
                metadata.as_ptr(),
                metadata.len(),
                key.as_mut_ptr(),
                key.len(),
                &mut length,
            )
        };
        let result = if status != 0 {
            Err(ParquetError::General("Managed key retrieval failed".into()))
        } else if length != 16 && length != 32 {
            Err(ParquetError::General(
                "Retrieved keys must contain 16 or 32 bytes".into(),
            ))
        } else {
            Ok(key[..length].to_vec())
        };
        key.fill(0);
        result
    }
}

// All pointer inputs are borrowed for one synchronous call. Handles and errors must
// be released exactly once by their owning managed wrappers.
unsafe fn slice<'a, T>(pointer: *const T, length: usize) -> Result<&'a [T]> {
    if length == 0 {
        return Ok(&[]);
    }
    if pointer.is_null()
        || !(pointer as usize).is_multiple_of(align_of::<T>())
        || length > isize::MAX as usize / size_of::<T>()
    {
        return Err(Error::Argument("invalid pointer/length pair".into()));
    }
    Ok(unsafe { std::slice::from_raw_parts(pointer, length) })
}

unsafe fn text(pointer: *const u8, length: usize) -> Result<String> {
    std::str::from_utf8(unsafe { slice(pointer, length)? })
        .map(str::to_owned)
        .map_err(|_| Error::Argument("text is not valid UTF-8".into()))
}

unsafe fn boundary(error: *mut *mut c_char, operation: impl FnOnce() -> Result<()>) -> i32 {
    if error.is_null() {
        return 1;
    }
    unsafe {
        *error = std::ptr::null_mut();
    }
    let (status, message) = match catch_unwind(AssertUnwindSafe(operation)) {
        Ok(Ok(())) => return 0,
        Ok(Err(error)) => {
            let status = match error {
                Error::Argument(_) => 1,
                Error::State(_) => 2,
                Error::Parquet(_) => 3,
            };
            (status, error.to_string())
        }
        Err(_) => (
            4,
            "native writer panicked; the writer must be discarded".into(),
        ),
    };
    let message = CString::new(message.replace('\0', "\\0")).expect("NULs were escaped");
    unsafe {
        *error = message.into_raw();
    }
    status
}

unsafe fn with_writer<T>(
    handle: *mut c_void,
    operation: impl FnOnce(&mut ParquetFileWriter) -> Result<T>,
) -> Result<T> {
    if handle.is_null() {
        return Err(Error::Argument("writer handle is null".into()));
    }
    let mutex = unsafe { &*handle.cast::<Mutex<ParquetFileWriter>>() };
    let mut writer = mutex
        .try_lock()
        .map_err(|_| Error::State("writer is busy or poisoned".into()))?;
    writer.apply(operation)
}

unsafe fn with_writer_or_closed<T>(
    handle: *mut c_void,
    operation: impl FnOnce(&mut ParquetFileWriter) -> Result<T>,
) -> Result<T> {
    if handle.is_null() {
        return Err(Error::Argument("writer handle is null".into()));
    }
    let mutex = unsafe { &*handle.cast::<Mutex<ParquetFileWriter>>() };
    let mut writer = mutex
        .try_lock()
        .map_err(|_| Error::State("writer is busy or poisoned".into()))?;
    writer.apply_or_closed(operation)
}

unsafe fn inspect_writer<T>(
    handle: *mut c_void,
    operation: impl FnOnce(&ParquetFileWriter) -> Result<T>,
) -> Result<T> {
    if handle.is_null() {
        return Err(Error::Argument("writer handle is null".into()));
    }
    let mutex = unsafe { &*handle.cast::<Mutex<ParquetFileWriter>>() };
    let writer = mutex
        .try_lock()
        .map_err(|_| Error::State("writer is busy or poisoned".into()))?;
    writer.inspect(operation)
}

unsafe fn write_output_buffer(
    result: *mut *mut u8,
    result_length: *mut usize,
    operation: impl FnOnce() -> Result<Vec<u8>>,
) -> Result<()> {
    if result.is_null() || result_length.is_null() {
        return Err(Error::Argument(
            "output buffer pointers must not be null".into(),
        ));
    }
    unsafe {
        *result = std::ptr::null_mut();
        *result_length = 0;
    }
    let boxed = operation()?.into_boxed_slice();
    unsafe {
        *result_length = boxed.len();
        *result = Box::into_raw(boxed).cast::<u8>();
    }
    Ok(())
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_create(
    columns: *const PsrColumn,
    count: usize,
    options: *const PsrOptions,
    created_by: *const u8,
    created_by_length: usize,
    context: *mut c_void,
    callback: WriteCallback,
    handle: *mut *mut c_void,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_writer_create_with_column_options(
            columns,
            count,
            options,
            created_by,
            created_by_length,
            std::ptr::null(),
            0,
            context,
            callback,
            handle,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_create_with_column_options(
    columns: *const PsrColumn,
    count: usize,
    options: *const PsrOptions,
    created_by: *const u8,
    created_by_length: usize,
    column_options: *const PsrColumnOptions,
    column_options_count: usize,
    context: *mut c_void,
    callback: WriteCallback,
    handle: *mut *mut c_void,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_writer_create_with_encoding_options(
            columns,
            count,
            options,
            created_by,
            created_by_length,
            column_options,
            column_options_count,
            0,
            std::ptr::null(),
            0,
            context,
            callback,
            handle,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_create_with_encoding_options(
    columns: *const PsrColumn,
    count: usize,
    options: *const PsrOptions,
    created_by: *const u8,
    created_by_length: usize,
    column_options: *const PsrColumnOptions,
    column_options_count: usize,
    default_encoding: u32,
    column_encodings: *const PsrColumnEncoding,
    column_encoding_count: usize,
    context: *mut c_void,
    callback: WriteCallback,
    handle: *mut *mut c_void,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_writer_create_with_advanced_options(
            columns,
            count,
            options,
            created_by,
            created_by_length,
            column_options,
            column_options_count,
            default_encoding,
            column_encodings,
            column_encoding_count,
            0,
            std::ptr::null(),
            0,
            context,
            callback,
            handle,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_create_with_advanced_options(
    columns: *const PsrColumn,
    count: usize,
    options: *const PsrOptions,
    created_by: *const u8,
    created_by_length: usize,
    column_options: *const PsrColumnOptions,
    column_options_count: usize,
    default_encoding: u32,
    column_encodings: *const PsrColumnEncoding,
    column_encoding_count: usize,
    write_page_index: u8,
    sorting_columns: *const PsrSortingColumn,
    sorting_column_count: usize,
    context: *mut c_void,
    callback: WriteCallback,
    handle: *mut *mut c_void,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_writer_create_with_encryption_options(
            columns,
            count,
            options,
            created_by,
            created_by_length,
            column_options,
            column_options_count,
            default_encoding,
            column_encodings,
            column_encoding_count,
            write_page_index,
            sorting_columns,
            sorting_column_count,
            std::ptr::null(),
            context,
            callback,
            handle,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_create_with_encryption_options(
    columns: *const PsrColumn,
    count: usize,
    options: *const PsrOptions,
    created_by: *const u8,
    created_by_length: usize,
    column_options: *const PsrColumnOptions,
    column_options_count: usize,
    default_encoding: u32,
    column_encodings: *const PsrColumnEncoding,
    column_encoding_count: usize,
    write_page_index: u8,
    sorting_columns: *const PsrSortingColumn,
    sorting_column_count: usize,
    encryption_options: *const PsrEncryptionOptions,
    context: *mut c_void,
    callback: WriteCallback,
    handle: *mut *mut c_void,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if handle.is_null() {
                return Err(Error::Argument("output handle is null".into()));
            }
            *handle = std::ptr::null_mut();
            let callback =
                callback.ok_or_else(|| Error::Argument("write callback is null".into()))?;
            let mut definitions = Vec::new();
            let mut schema_json = None;
            for (index, column) in slice(columns, count)?.iter().enumerate() {
                if !column.schema_json.is_null() || column.schema_json_length != 0 {
                    if index != 0 || column.schema_json.is_null() || column.schema_json_length == 0
                    {
                        return Err(Error::Argument(
                            "schema JSON must be a nonempty pointer/length pair on the first column only".into(),
                        ));
                    }
                    schema_json =
                        Some(slice(column.schema_json, column.schema_json_length)?.to_vec());
                }
                if column.nullable > 1 {
                    return Err(Error::Argument("nullable flag must be 0 or 1".into()));
                }
                definitions.push(ColumnDefinition {
                    name: text(column.name, column.name_length)?,
                    nullable: column.nullable != 0,
                    field_id: column.field_id,
                    data_type: column.data_type,
                });
            }
            let options = *slice(options, 1)?
                .first()
                .ok_or_else(|| Error::Argument("missing options".into()))?;
            let mut overrides = Vec::new();
            for column in slice(column_options, column_options_count)? {
                if column.dictionary > 2
                    || column.statistics > 2
                    || column.write_page_index > 2
                    || column.bloom_filter > 2
                {
                    return Err(Error::Argument("invalid column option flag".into()));
                }
                if !column.bloom_filter_fpp.is_finite()
                    || column.bloom_filter_fpp >= 1.0
                    || column.bloom_filter_fpp < 0.0
                {
                    return Err(Error::Argument(
                        "Bloom filter FPP must be strictly between 0.0 and 1.0".into(),
                    ));
                }
                let path = text(column.path, column.path_length)?;
                if path.contains('\0') {
                    return Err(Error::Argument("column path contains NUL".into()));
                }
                overrides.push(ColumnOptions {
                    path,
                    encoding: None,
                    compression: (column.compression != u32::MAX).then_some(column.compression),
                    compression_level: (column.compression_level != i32::MIN)
                        .then_some(column.compression_level),
                    dictionary: (column.dictionary != 0).then_some(column.dictionary == 2),
                    statistics: (column.statistics != 0).then_some(column.statistics == 2),
                    page_index: (column.write_page_index != 0)
                        .then_some(column.write_page_index == 2),
                    bloom_filter: (column.bloom_filter != 0).then_some(column.bloom_filter == 2),
                    bloom_filter_fpp: (column.bloom_filter_fpp > 0.0)
                        .then_some(column.bloom_filter_fpp),
                    bloom_filter_ndv: (column.bloom_filter_ndv > 0)
                        .then_some(column.bloom_filter_ndv),
                });
            }
            let mut encodings = Vec::new();
            for column in slice(column_encodings, column_encoding_count)? {
                let path = text(column.path, column.path_length)?;
                if path.contains('\0') {
                    return Err(Error::Argument("column path contains NUL".into()));
                }
                encodings.push(ColumnEncoding {
                    path,
                    encoding: column.encoding,
                });
            }
            if write_page_index > 1 {
                return Err(Error::Argument("page-index flag must be 0 or 1".into()));
            }
            let mut sorting = Vec::new();
            for column in slice(sorting_columns, sorting_column_count)? {
                if column.descending > 1 || column.nulls_first > 1 {
                    return Err(Error::Argument("invalid sorting-column flag".into()));
                }
                sorting.push(SortingColumn {
                    column_idx: column.column_index,
                    descending: column.descending != 0,
                    nulls_first: column.nulls_first != 0,
                });
            }
            let encryption = if !encryption_options.is_null() {
                let options = &slice(encryption_options, 1)?[0];
                if options.plaintext_footer > 1 || options.store_aad_prefix > 1 {
                    return Err(Error::Argument("invalid encryption option flag".into()));
                }
                let key = slice(options.footer_key, options.footer_key_length)?;
                if key.is_empty() {
                    return Err(Error::Argument(
                        "encryption footer key must not be empty".into(),
                    ));
                }
                if key.len() != 16 && key.len() != 32 {
                    return Err(Error::Argument(
                        "AES-GCM footer keys must contain 16 or 32 bytes".into(),
                    ));
                }
                let aad_prefix = slice(options.aad_prefix, options.aad_prefix_length)?;
                let mut builder = FileEncryptionProperties::builder(key.to_vec())
                    .with_plaintext_footer(options.plaintext_footer != 0)
                    .with_aad_prefix_storage(options.store_aad_prefix != 0);
                if !aad_prefix.is_empty() {
                    builder = builder.with_aad_prefix(aad_prefix.to_vec());
                }
                let metadata = slice(
                    options.footer_key_metadata,
                    options.footer_key_metadata_length,
                )?;
                if !metadata.is_empty() {
                    builder = builder.with_footer_key_metadata(metadata.to_vec());
                }
                let mut paths = std::collections::HashSet::new();
                for column in slice(options.columns, options.column_count)? {
                    let path = text(column.path, column.path_length)?;
                    if path.is_empty() || !paths.insert(path.clone()) {
                        return Err(Error::Argument(
                            "empty or duplicate encryption column path".into(),
                        ));
                    }
                    let key = slice(column.key, column.key_length)?;
                    validate_column_key(key)?;
                    builder = builder.with_column_key_and_metadata(
                        &path,
                        key.to_vec(),
                        slice(column.metadata, column.metadata_length)?.to_vec(),
                    );
                }
                Some(builder.build()?)
            } else {
                None
            };
            let writer = ParquetFileWriter::with_advanced_options_and_encryption(
                CallbackSink {
                    context: context as usize,
                    callback,
                    enabled: true,
                },
                definitions,
                options,
                text(created_by, created_by_length)?,
                overrides,
                WriterAdvancedOptions {
                    default_encoding,
                    column_encodings: encodings,
                    write_page_index: write_page_index != 0,
                    sorting_columns: sorting,
                    schema_json,
                },
                encryption,
            )?;
            *handle = Box::into_raw(Box::new(Mutex::new(writer))).cast();
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_write_arrow_column(
    handle: *mut c_void,
    generation: u64,
    first_column_index: u32,
    c_array: *mut c_void,
    c_schema: *mut c_void,
    out_leaf_count: *mut u32,
    out_bytes_written: *mut u64,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: All raw pointers (`handle`, `c_array`, `c_schema`, `out_leaf_count`, `out_bytes_written`, `error`)
    // are checked for null before dereferencing and move/zero semantics follow the Arrow C Data Interface contract.
    unsafe {
        boundary(error, || {
            let ffi_array = if c_array.is_null() {
                None
            } else {
                // SAFETY: c_array points to a caller-initialized FFI_ArrowArray; moving it and
                // zeroing the caller struct transfers C Data Interface ownership to Rust.
                let arr = std::ptr::read(c_array.cast::<arrow_array::ffi::FFI_ArrowArray>());
                std::ptr::write_bytes(
                    c_array.cast::<u8>(),
                    0,
                    std::mem::size_of::<arrow_array::ffi::FFI_ArrowArray>(),
                );
                Some(arr)
            };
            let ffi_schema = if c_schema.is_null() {
                None
            } else {
                // SAFETY: c_schema points to a caller-initialized FFI_ArrowSchema; moving it and
                // zeroing the caller struct transfers C Data Interface ownership to Rust.
                let sch = std::ptr::read(c_schema.cast::<arrow_schema::ffi::FFI_ArrowSchema>());
                std::ptr::write_bytes(
                    c_schema.cast::<u8>(),
                    0,
                    std::mem::size_of::<arrow_schema::ffi::FFI_ArrowSchema>(),
                );
                Some(sch)
            };
            let Some(ffi_array) = ffi_array else {
                return Err(Error::Argument("Arrow C array pointer is null".into()));
            };
            let Some(ffi_schema) = ffi_schema else {
                return Err(Error::Argument("Arrow C schema pointer is null".into()));
            };
            if out_leaf_count.is_null() || out_bytes_written.is_null() {
                return Err(Error::Argument(
                    "Arrow column output pointers must not be null".into(),
                ));
            }
            *out_leaf_count = 0;
            *out_bytes_written = 0;
            let field = arrow_schema::Field::try_from(&ffi_schema)
                .map_err(|err| Error::Argument(err.to_string()))?;
            let array_data = arrow_array::ffi::from_ffi(ffi_array, &ffi_schema)
                .map_err(|err| Error::Argument(err.to_string()))?;
            let array = arrow_array::make_array(array_data);
            let (leaf_count, bytes_written) = with_writer(handle, |writer| {
                writer.write_arrow_column(generation, first_column_index as usize, &field, &array)
            })?;
            *out_leaf_count = leaf_count;
            *out_bytes_written = bytes_written;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_arrow_release(c_array: *mut c_void, c_schema: *mut c_void) {
    if !c_array.is_null() {
        // SAFETY: c_array points to a caller-owned FFI_ArrowArray struct; reading and zeroing
        // drops it in Rust, which invokes its release callback if still non-null.
        let arr = unsafe {
            let arr = std::ptr::read(c_array.cast::<arrow_array::ffi::FFI_ArrowArray>());
            std::ptr::write_bytes(
                c_array.cast::<u8>(),
                0,
                std::mem::size_of::<arrow_array::ffi::FFI_ArrowArray>(),
            );
            arr
        };
        drop(arr);
    }
    if !c_schema.is_null() {
        // SAFETY: c_schema points to a caller-owned FFI_ArrowSchema struct; reading and zeroing
        // drops it in Rust, which invokes its release callback if still non-null.
        let sch = unsafe {
            let sch = std::ptr::read(c_schema.cast::<arrow_schema::ffi::FFI_ArrowSchema>());
            std::ptr::write_bytes(
                c_schema.cast::<u8>(),
                0,
                std::mem::size_of::<arrow_schema::ffi::FFI_ArrowSchema>(),
            );
            sch
        };
        drop(sch);
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_read_arrow_batch(
    reader: *mut c_void,
    row_group_index: usize,
    row_offset: usize,
    max_rows: usize,
    leaf_indices: *const usize,
    leaf_count: usize,
    c_target_schema: *mut c_void,
    out_array: *mut c_void,
    out_schema: *mut c_void,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: All raw pointers (`reader`, `leaf_indices`, `c_target_schema`, `out_array`, `out_schema`, `error`)
    // are validated for null/length before dereferencing, and Arrow C Data Interface structs are moved/written safely.
    unsafe {
        boundary(error, || {
            let owned_target_schema = if c_target_schema.is_null() {
                None
            } else {
                // SAFETY: c_target_schema points to a caller-initialized FFI_ArrowSchema; moving it
                // and zeroing the caller struct ensures its release callback runs on drop.
                let sch =
                    std::ptr::read(c_target_schema.cast::<arrow_schema::ffi::FFI_ArrowSchema>());
                std::ptr::write_bytes(
                    c_target_schema.cast::<u8>(),
                    0,
                    std::mem::size_of::<arrow_schema::ffi::FFI_ArrowSchema>(),
                );
                Some(sch)
            };
            if out_array.is_null() || out_schema.is_null() {
                return Err(Error::Argument(
                    "Arrow C Data Interface output pointers must not be null".into(),
                ));
            }
            // SAFETY: out_array and out_schema point to caller-allocated FFI_ArrowArray and FFI_ArrowSchema buffers.
            std::ptr::write_bytes(
                out_array.cast::<u8>(),
                0,
                std::mem::size_of::<arrow_array::ffi::FFI_ArrowArray>(),
            );
            std::ptr::write_bytes(
                out_schema.cast::<u8>(),
                0,
                std::mem::size_of::<arrow_schema::ffi::FFI_ArrowSchema>(),
            );
            let leaves = slice(leaf_indices, leaf_count)?;
            let target_schema = match &owned_target_schema {
                None => None,
                Some(ffi_schema) => Some(
                    arrow_schema::Schema::try_from(ffi_schema)
                        .map_err(|err| Error::Argument(err.to_string()))?,
                ),
            };
            drop(owned_target_schema);
            let (ffi_array, ffi_schema) = inspect_reader(reader, |state| {
                state.read_arrow_batch(row_group_index, row_offset, max_rows, leaves, target_schema)
            })?;
            // SAFETY: writing the moved FFI structs into caller-provided buffers transfers ownership to C#.
            std::ptr::write(
                out_array.cast::<arrow_array::ffi::FFI_ArrowArray>(),
                ffi_array,
            );
            std::ptr::write(
                out_schema.cast::<arrow_schema::ffi::FFI_ArrowSchema>(),
                ffi_schema,
            );
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_append_row_group(
    handle: *mut c_void,
    generation: *mut u64,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if generation.is_null() {
                return Err(Error::Argument("generation output is null".into()));
            }
            *generation = with_writer(handle, ParquetFileWriter::append_row_group)?;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_next_column(
    handle: *mut c_void,
    generation: u64,
    index: *mut u32,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if index.is_null() {
                return Err(Error::Argument("column index output is null".into()));
            }
            *index = with_writer(handle, |writer| writer.next_column(generation))?;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_open_column(
    handle: *mut c_void,
    generation: u64,
    index: u32,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            with_writer(handle, |writer| writer.open_column(generation, index))
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_row_group_metrics(
    handle: *mut c_void,
    generation: u64,
    buffered: u8,
    bytes_written: *mut u64,
    compressed_bytes: *mut u64,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if bytes_written.is_null() || compressed_bytes.is_null() {
                return Err(Error::Argument(
                    "metrics output pointers must not be null".into(),
                ));
            }
            if buffered > 1 {
                return Err(Error::Argument("buffered flag must be 0 or 1".into()));
            }
            let (written, compressed) = inspect_writer(handle, |writer| {
                writer.row_group_metrics(generation, buffered != 0)
            })?;
            *bytes_written = written;
            *compressed_bytes = compressed;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_live_metrics(
    handle: *mut c_void,
    in_progress_rows: *mut u64,
    estimated_in_progress_bytes: *mut u64,
    estimated_memory_bytes: *mut u64,
    total_rows_written: *mut u64,
    row_groups_flushed: *mut u64,
    total_uncompressed_bytes: *mut u64,
    total_compressed_bytes: *mut u64,
    peak_estimated_memory_bytes: *mut u64,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if in_progress_rows.is_null()
                || estimated_in_progress_bytes.is_null()
                || estimated_memory_bytes.is_null()
                || total_rows_written.is_null()
                || row_groups_flushed.is_null()
                || total_uncompressed_bytes.is_null()
                || total_compressed_bytes.is_null()
                || peak_estimated_memory_bytes.is_null()
            {
                return Err(Error::Argument(
                    "live metrics output pointers must not be null".into(),
                ));
            }
            let metrics = inspect_writer(handle, |writer| writer.live_metrics())?;
            *in_progress_rows = metrics.in_progress_rows;
            *estimated_in_progress_bytes = metrics.estimated_in_progress_bytes;
            *estimated_memory_bytes = metrics.estimated_memory_bytes;
            *total_rows_written = metrics.total_rows_written;
            *row_groups_flushed = metrics.row_groups_flushed;
            *total_uncompressed_bytes = metrics.total_uncompressed_bytes;
            *total_compressed_bytes = metrics.total_compressed_bytes;
            *peak_estimated_memory_bytes = metrics.peak_estimated_memory_bytes;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_row_group_live_metrics(
    handle: *mut c_void,
    generation: u64,
    in_progress_rows: *mut u64,
    estimated_in_progress_bytes: *mut u64,
    estimated_memory_bytes: *mut u64,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if in_progress_rows.is_null()
                || estimated_in_progress_bytes.is_null()
                || estimated_memory_bytes.is_null()
            {
                return Err(Error::Argument(
                    "row group live metrics output pointers must not be null".into(),
                ));
            }
            let (rows, bytes, memory) =
                inspect_writer(handle, |writer| writer.row_group_live_metrics(generation))?;
            *in_progress_rows = rows;
            *estimated_in_progress_bytes = bytes;
            *estimated_memory_bytes = memory;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_close_column(
    handle: *mut c_void,
    generation: u64,
    index: u32,
    bytes_written: *mut u64,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if bytes_written.is_null() {
                return Err(Error::Argument("bytes-written output is null".into()));
            }
            *bytes_written = with_writer(handle, |writer| writer.close_column(generation, index))?;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_close_row_group(
    handle: *mut c_void,
    generation: u64,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            with_writer(handle, |writer| writer.close_row_group(generation))
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_write_batch(
    handle: *mut c_void,
    generation: u64,
    index: u32,
    bytes: *const u8,
    byte_count: usize,
    count: usize,
    levels: *const i16,
    level_count: usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            let bytes = slice(bytes, byte_count)?;
            let levels = slice(levels, level_count)?;
            with_writer(handle, |writer| {
                writer.write_encoded(generation, index, bytes, count, levels)
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_write_batch_levels(
    handle: *mut c_void,
    generation: u64,
    index: u32,
    bytes: *const u8,
    byte_count: usize,
    count: usize,
    definitions: *const i16,
    repetitions: *const i16,
    level_count: usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            let bytes = slice(bytes, byte_count)?;
            let definitions = slice(definitions, level_count)?;
            let repetitions = slice(repetitions, level_count)?;
            with_writer(handle, |writer| {
                writer.write_encoded_levels(
                    generation,
                    index,
                    bytes,
                    count,
                    definitions,
                    repetitions,
                )
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_metadata(
    handle: *mut c_void,
    key: *const u8,
    key_length: usize,
    value: *const u8,
    value_length: usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            let key = text(key, key_length)?;
            let value = text(value, value_length)?;
            with_writer(handle, |writer| writer.metadata(key, value))
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_close(handle: *mut c_void, error: *mut *mut c_char) -> i32 {
    unsafe { boundary(error, || with_writer(handle, ParquetFileWriter::close)) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_close_with_metadata(
    handle: *mut c_void,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                with_writer_or_closed(handle, ParquetFileWriter::close_with_metadata)
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_free(handle: *mut c_void) {
    // Dropping an unfinished writer never finishes a file or invokes a managed callback.
    if !handle.is_null() {
        drop(unsafe { Box::from_raw(handle.cast::<Mutex<ParquetFileWriter>>()) });
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_error_free(error: *mut c_char) {
    if !error.is_null() {
        drop(unsafe { CString::from_raw(error) });
    }
}

unsafe fn inspect_reader<T>(
    handle: *mut c_void,
    action: impl FnOnce(&parquet_reader::ParquetFileReaderState) -> Result<T>,
) -> Result<T> {
    if handle.is_null() {
        return Err(Error::Argument("reader handle is null".into()));
    }
    let state = unsafe { &*handle.cast::<parquet_reader::ParquetFileReaderState>() };
    action(state)
}

unsafe fn create_reader_handle(
    source: parquet_reader::ReaderSource,
    decryption: *const PsrDecryptionOptions,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
) -> Result<()> {
    if out_reader.is_null() {
        return Err(Error::Argument(
            "reader handle output pointer is null".into(),
        ));
    }
    unsafe {
        *out_reader = std::ptr::null_mut();
    }
    let decryption_props = unsafe { decryption_properties(decryption)? };
    unsafe {
        write_output_buffer(out_metadata_ptr, out_metadata_len, || {
            let (state, metadata_bytes) =
                parquet_reader::ParquetFileReaderState::from_source(source, decryption_props)?;
            *out_reader = Box::into_raw(Box::new(state)).cast::<c_void>();
            Ok(metadata_bytes)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_create_from_path(
    path: *const u8,
    path_length: usize,
    decryption: *const PsrDecryptionOptions,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if !out_reader.is_null() {
                *out_reader = std::ptr::null_mut();
            }
            if !out_metadata_ptr.is_null() {
                *out_metadata_ptr = std::ptr::null_mut();
            }
            if !out_metadata_len.is_null() {
                *out_metadata_len = 0;
            }
            let path_str = text(path, path_length)?;
            let source =
                parquet_reader::ReaderSource::File(parquet_reader::FileSource::open(&path_str)?);
            create_reader_handle(
                source,
                decryption,
                out_reader,
                out_metadata_ptr,
                out_metadata_len,
            )
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_create_from_bytes(
    data: *const u8,
    data_length: usize,
    decryption: *const PsrDecryptionOptions,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if !out_reader.is_null() {
                *out_reader = std::ptr::null_mut();
            }
            if !out_metadata_ptr.is_null() {
                *out_metadata_ptr = std::ptr::null_mut();
            }
            if !out_metadata_len.is_null() {
                *out_metadata_len = 0;
            }
            let data = slice(data, data_length)?;
            parquet_reader::validate_input(data)?;
            let source = parquet_reader::ReaderSource::Bytes(parquet_reader::BytesSource(
                bytes::Bytes::copy_from_slice(data),
            ));
            create_reader_handle(
                source,
                decryption,
                out_reader,
                out_metadata_ptr,
                out_metadata_len,
            )
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_create_from_callbacks(
    context: *mut c_void,
    read_at: ReadAtCallback,
    file_length: u64,
    decryption: *const PsrDecryptionOptions,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if !out_reader.is_null() {
                *out_reader = std::ptr::null_mut();
            }
            if !out_metadata_ptr.is_null() {
                *out_metadata_ptr = std::ptr::null_mut();
            }
            if !out_metadata_len.is_null() {
                *out_metadata_len = 0;
            }
            let Some(callback) = read_at else {
                return Err(Error::Argument("read_at callback is null".into()));
            };
            let source = parquet_reader::ReaderSource::Callback(
                parquet_reader::CallbackSource::new(context, callback, file_length),
            );
            create_reader_handle(
                source,
                decryption,
                out_reader,
                out_metadata_ptr,
                out_metadata_len,
            )
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_free(reader: *mut c_void) {
    if !reader.is_null() {
        drop(unsafe { Box::from_raw(reader.cast::<parquet_reader::ParquetFileReaderState>()) });
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_set_verify_checksums(
    reader: *mut c_void,
    verify_checksums: u8,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if verify_checksums > 1 {
                return Err(Error::Argument(
                    "verify_checksums flag must be 0 or 1".into(),
                ));
            }
            inspect_reader(reader, |state| {
                state.set_verify_checksums(verify_checksums != 0);
                Ok(())
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_footer_size(reader: *const c_void) -> u32 {
    if reader.is_null() {
        return 0;
    }
    let state = unsafe { &*reader.cast::<parquet_reader::ParquetFileReaderState>() };
    state.footer_size
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_handle_column_json(
    reader: *mut c_void,
    row_group_index: usize,
    column_index: usize,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                inspect_reader(reader, |state| {
                    state.column_json(row_group_index, column_index)
                })
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_handle_variant(
    reader: *mut c_void,
    row_group_index: usize,
    column_path: *const u8,
    column_path_length: usize,
    mode: i32,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                let path_slice = if column_path_length == 0 {
                    &[][..]
                } else {
                    slice(column_path, column_path_length)?
                };
                inspect_reader(reader, |state| {
                    state.read_variant(row_group_index, path_slice, mode)
                })
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_handle_bloom_filter(
    reader: *mut c_void,
    row_group_index: usize,
    column_index: usize,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                inspect_reader(reader, |state| {
                    state.bloom_filter_bytes(row_group_index, column_index)
                })
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_metadata_json(
    data: *const u8,
    data_length: usize,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_reader_metadata_json_with_decryption(
            data,
            data_length,
            std::ptr::null(),
            result,
            result_length,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_metadata_json_with_decryption(
    data: *const u8,
    data_length: usize,
    decryption_options: *const PsrDecryptionOptions,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                let data = slice(data, data_length)?;
                parquet_reader::validate_input(data)?;
                let decryption = decryption_properties(decryption_options)?;
                parquet_reader::metadata_json(data, decryption)
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_column_json(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    column_index: u32,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_reader_column_json_with_decryption(
            data,
            data_length,
            row_group_index,
            column_index,
            std::ptr::null(),
            result,
            result_length,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_column_json_with_decryption(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    column_index: u32,
    decryption_options: *const PsrDecryptionOptions,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_reader_column_json_with_options(
            data,
            data_length,
            row_group_index,
            column_index,
            decryption_options,
            0,
            result,
            result_length,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_column_json_with_options(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    column_index: u32,
    decryption_options: *const PsrDecryptionOptions,
    verify_checksums: u8,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                if verify_checksums > 1 {
                    return Err(Error::Argument(
                        "verify_checksums flag must be 0 or 1".into(),
                    ));
                }
                let data = slice(data, data_length)?;
                parquet_reader::validate_input(data)?;
                let decryption = decryption_properties(decryption_options)?;
                parquet_reader::column_json_with_options(
                    data,
                    row_group_index as usize,
                    column_index as usize,
                    decryption,
                    verify_checksums != 0,
                )
            })
        })
    }
}

unsafe fn decryption_properties(
    options: *const PsrDecryptionOptions,
) -> Result<Option<Arc<FileDecryptionProperties>>> {
    if options.is_null() {
        return Ok(None);
    }
    let options = unsafe { &slice(options, 1)?[0] };
    let key = unsafe { slice(options.footer_key, options.footer_key_length)? };
    if options.check_footer_integrity > 1 {
        return Err(Error::Argument("invalid footer integrity flag".into()));
    }
    let aad_prefix = unsafe { slice(options.aad_prefix, options.aad_prefix_length)? };
    let columns = unsafe { slice(options.columns, options.column_count)? };
    if let Some(callback) = options.key_retriever {
        if !key.is_empty() || !columns.is_empty() {
            return Err(Error::Argument(
                "key retrievers cannot be combined with explicit keys".into(),
            ));
        }
        let mut builder =
            FileDecryptionProperties::with_key_retriever(Arc::new(ManagedKeyRetriever {
                callback: Some(callback),
                context: options.key_retriever_context as usize,
            }));
        if !aad_prefix.is_empty() {
            builder = builder.with_aad_prefix(aad_prefix.to_vec());
        }
        if options.check_footer_integrity == 0 {
            builder = builder.disable_footer_signature_verification();
        }
        return Ok(Some(builder.build()?));
    }
    validate_column_key(key)?;
    let mut builder = FileDecryptionProperties::builder(key.to_vec());
    if !aad_prefix.is_empty() {
        builder = builder.with_aad_prefix(aad_prefix.to_vec());
    }
    let mut paths = std::collections::HashSet::new();
    for column in columns {
        let path = unsafe { text(column.path, column.path_length)? };
        if path.is_empty() || !paths.insert(path.clone()) {
            return Err(Error::Argument(
                "empty or duplicate decryption column path".into(),
            ));
        }
        let key = unsafe { slice(column.key, column.key_length)? };
        validate_column_key(key)?;
        builder = builder.with_column_key(&path, key.to_vec());
    }
    if options.check_footer_integrity == 0 {
        builder = builder.disable_footer_signature_verification();
    }
    Ok(Some(builder.build()?))
}

fn validate_column_key(key: &[u8]) -> Result<()> {
    if key.len() != 16 && key.len() != 32 {
        return Err(Error::Argument(
            "AES-GCM keys must contain 16 or 32 bytes".into(),
        ));
    }
    Ok(())
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_write_variant(
    handle: *mut c_void,
    generation: u64,
    bytes: *const u8,
    byte_count: usize,
    columns_written: *mut u32,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if columns_written.is_null() {
                return Err(Error::Argument(
                    "columns-written output pointer is null".into(),
                ));
            }
            *columns_written = 0;
            let bytes = slice(bytes, byte_count)?;
            *columns_written =
                with_writer(handle, |writer| writer.write_variant(generation, bytes))?;
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_variant(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    first_column_index: u32,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_reader_variant_with_decryption(
            data,
            data_length,
            row_group_index,
            first_column_index,
            std::ptr::null(),
            result,
            result_length,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_variant_with_decryption(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    first_column_index: u32,
    decryption_options: *const PsrDecryptionOptions,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_reader_variant_with_options(
            data,
            data_length,
            row_group_index,
            first_column_index,
            decryption_options,
            0,
            result,
            result_length,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_variant_with_options(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    first_column_index: u32,
    decryption_options: *const PsrDecryptionOptions,
    verify_checksums: u8,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                if verify_checksums > 1 {
                    return Err(Error::Argument(
                        "verify_checksums flag must be 0 or 1".into(),
                    ));
                }
                let data = slice(data, data_length)?;
                let decryption = decryption_properties(decryption_options)?;
                crate::variant::read_variant_with_options(
                    data,
                    row_group_index as usize,
                    first_column_index as usize,
                    decryption,
                    verify_checksums != 0,
                )
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_variant_from_json(
    json: *const u8,
    json_length: usize,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                let json = slice(json, json_length)?;
                crate::variant::variant_from_json(json)
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_variant_to_json(
    metadata: *const u8,
    metadata_length: usize,
    value: *const u8,
    value_length: usize,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                let metadata = slice(metadata, metadata_length)?;
                let value = slice(value, value_length)?;
                crate::variant::variant_to_json(metadata, value)
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_variant_validate(
    metadata: *const u8,
    metadata_length: usize,
    value: *const u8,
    value_length: usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            let metadata = slice(metadata, metadata_length)?;
            let value = slice(value, value_length)?;
            crate::variant::variant_validate(metadata, value)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_bloom_filter(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    column_index: u32,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        psr_reader_bloom_filter_with_decryption(
            data,
            data_length,
            row_group_index,
            column_index,
            std::ptr::null(),
            result,
            result_length,
            error,
        )
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_bloom_filter_with_decryption(
    data: *const u8,
    data_length: usize,
    row_group_index: u32,
    column_index: u32,
    decryption_options: *const PsrDecryptionOptions,
    result: *mut *mut u8,
    result_length: *mut usize,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            write_output_buffer(result, result_length, || {
                let data = slice(data, data_length)?;
                let decryption = decryption_properties(decryption_options)?;
                parquet_reader::bloom_filter_bytes(
                    data,
                    row_group_index as usize,
                    column_index as usize,
                    decryption,
                )
            })
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_bloom_filter_hash(
    value: *const u8,
    value_length: usize,
    hash: *mut u64,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if hash.is_null() {
                return Err(Error::Argument("hash output pointer is null".into()));
            }
            *hash = 0;
            let value = slice(value, value_length)?;
            *hash = parquet_reader::bloom_filter_hash(value);
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_bloom_filter_find_hash(
    bitset: *const u8,
    bitset_length: usize,
    hash: u64,
    found: *mut u8,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if found.is_null() {
                return Err(Error::Argument("found output pointer is null".into()));
            }
            *found = 0;
            let bitset = slice(bitset, bitset_length)?;
            *found = u8::from(parquet_reader::bloom_filter_find_hash(bitset, hash)?);
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_bloom_filter_check(
    bitset: *const u8,
    bitset_length: usize,
    value: *const u8,
    value_length: usize,
    found: *mut u8,
    error: *mut *mut c_char,
) -> i32 {
    unsafe {
        boundary(error, || {
            if found.is_null() {
                return Err(Error::Argument("found output pointer is null".into()));
            }
            *found = 0;
            let bitset = slice(bitset, bitset_length)?;
            let value = slice(value, value_length)?;
            *found = u8::from(parquet_reader::bloom_filter_check(bitset, value)?);
            Ok(())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_buffer_free(data: *mut u8, data_length: usize) {
    if !data.is_null() {
        let slice = std::ptr::slice_from_raw_parts_mut(data, data_length);
        drop(unsafe { Box::from_raw(slice) });
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn advanced_encryption_abi_layouts_match_managed_layouts() {
        assert_eq!(size_of::<PsrColumnKey>(), 48);
        assert_eq!(size_of::<PsrEncryptionOptions>(), 72);
        assert_eq!(std::mem::offset_of!(PsrEncryptionOptions, columns), 56);
        assert_eq!(size_of::<PsrDecryptionOptions>(), 72);
        assert_eq!(
            std::mem::offset_of!(PsrDecryptionOptions, check_footer_integrity),
            64
        );
    }

    #[test]
    fn decryption_options_validate_keys_flags_and_column_pointers() {
        let key = [1u8; 32];
        let mut options = PsrDecryptionOptions {
            footer_key: key.as_ptr(),
            footer_key_length: key.len(),
            aad_prefix: std::ptr::null(),
            aad_prefix_length: 0,
            columns: std::ptr::null(),
            column_count: 0,
            key_retriever: None,
            key_retriever_context: std::ptr::null_mut(),
            check_footer_integrity: 1,
        };
        unsafe {
            assert!(decryption_properties(std::ptr::null()).unwrap().is_none());
            assert!(decryption_properties(&options).unwrap().is_some());
            options.check_footer_integrity = 2;
            assert!(decryption_properties(&options).is_err());
            options.check_footer_integrity = 1;
            options.footer_key_length = 15;
            assert!(decryption_properties(&options).is_err());
            options.footer_key_length = key.len();
            options.column_count = 1;
            assert!(decryption_properties(&options).is_err());
            let mut column = PsrColumnKey {
                path: b"id".as_ptr(),
                path_length: 2,
                key: key.as_ptr(),
                key_length: key.len(),
                metadata: std::ptr::null(),
                metadata_length: 0,
            };
            options.columns = &column;
            assert!(decryption_properties(&options).is_ok());
            column.key_length = 24;
            assert!(decryption_properties(&options).is_err());
            column.key_length = key.len();
            column.path = b"\xffx".as_ptr();
            assert!(decryption_properties(&options).is_err());
            column.path = b"id".as_ptr();
            let columns = [
                column,
                PsrColumnKey {
                    path: b"id".as_ptr(),
                    path_length: 2,
                    key: key.as_ptr(),
                    key_length: key.len(),
                    metadata: std::ptr::null(),
                    metadata_length: 0,
                },
            ];
            options.columns = columns.as_ptr();
            options.column_count = columns.len();
            assert!(decryption_properties(&options).is_err());
        }
    }

    #[test]
    fn key_retriever_validates_callback_status_and_lengths() {
        unsafe extern "C" fn callback(
            context: *mut c_void,
            _: *const u8,
            _: usize,
            output: *mut u8,
            capacity: usize,
            length: *mut usize,
        ) -> i32 {
            let requested = context as usize;
            unsafe {
                *length = requested;
                std::ptr::write_bytes(output, 7, capacity);
            }
            if requested == 1 { -1 } else { 0 }
        }
        let mut retriever = ManagedKeyRetriever {
            callback: Some(callback),
            context: 16,
        };
        assert_eq!(retriever.retrieve_key(b"metadata").unwrap(), vec![7; 16]);
        retriever.context = 32;
        assert_eq!(retriever.retrieve_key(b"metadata").unwrap(), vec![7; 32]);
        for length in [0, 1, 24, 33, usize::MAX] {
            retriever.context = length;
            assert!(retriever.retrieve_key(b"metadata").is_err());
        }
    }

    unsafe extern "C" fn discard(_: *mut c_void, _: *const u8, _: usize) -> i32 {
        0
    }

    #[test]
    fn schema_json_validates_pointer_pairs_placement_and_content() {
        let column = || PsrColumn {
            name: b"id".as_ptr(),
            name_length: 2,
            nullable: 0,
            field_id: -1,
            data_type: PsrType {
                physical: 1,
                ..Default::default()
            },
            schema_json: std::ptr::null(),
            schema_json_length: 0,
        };
        let create = |columns: &[PsrColumn]| unsafe {
            let mut handle = std::ptr::null_mut();
            let mut error = std::ptr::null_mut();
            let status = psr_writer_create(
                columns.as_ptr(),
                columns.len(),
                &PsrOptions::default(),
                b"test".as_ptr(),
                4,
                std::ptr::null_mut(),
                Some(discard),
                &mut handle,
                &mut error,
            );
            if status == 0 {
                assert!(!handle.is_null());
                assert!(error.is_null());
                psr_writer_free(handle);
            } else {
                assert!(handle.is_null());
                assert!(!error.is_null());
                psr_error_free(error);
            }
            status
        };
        assert_eq!(create(&[column()]), 0);
        let mut columns = [column(), column()];
        columns[0].schema_json_length = 1;
        assert_eq!(create(&columns), 1);
        columns[0].schema_json = b"{}".as_ptr();
        columns[0].schema_json_length = 0;
        assert_eq!(create(&columns), 1);
        columns[0].schema_json_length = 2;
        assert_eq!(create(&columns), 1);
        columns[0] = column();
        columns[1].schema_json = b"{}".as_ptr();
        columns[1].schema_json_length = 2;
        assert_eq!(create(&columns), 1);
        columns[1] = column();
        columns[0].schema_json = b"\xff".as_ptr();
        columns[0].schema_json_length = 1;
        assert_eq!(create(&columns), 1);
    }

    #[test]
    fn column_options_validate_flags_codecs_paths_and_pointer_counts() {
        unsafe {
            let column = PsrColumn {
                name: b"id".as_ptr(),
                name_length: 2,
                nullable: 0,
                field_id: -1,
                data_type: PsrType {
                    physical: 1,
                    ..Default::default()
                },
                schema_json: std::ptr::null(),
                schema_json_length: 0,
            };
            let options = PsrOptions::default();
            let mut override_options = PsrColumnOptions {
                path: b"id".as_ptr(),
                path_length: 2,
                compression: u32::MAX,
                compression_level: i32::MIN,
                dictionary: 0,
                statistics: 0,
                write_page_index: 0,
                bloom_filter: 0,
                bloom_filter_fpp: 0.0,
                bloom_filter_ndv: 0,
            };
            let create = |pointer, count| {
                let mut handle = std::ptr::dangling_mut::<c_void>();
                let mut error = std::ptr::null_mut();
                let status = psr_writer_create_with_column_options(
                    &column,
                    1,
                    &options,
                    b"test".as_ptr(),
                    4,
                    pointer,
                    count,
                    std::ptr::null_mut(),
                    Some(discard),
                    &mut handle,
                    &mut error,
                );
                if status == 0 {
                    assert!(!handle.is_null());
                    assert!(error.is_null());
                    psr_writer_free(handle);
                } else {
                    assert!(handle.is_null());
                    assert!(!error.is_null());
                    psr_error_free(error);
                }
                status
            };
            assert_eq!(create(std::ptr::null(), 0), 0);
            assert_eq!(create(&override_options, 1), 0);
            assert_eq!(create(std::ptr::null(), 1), 1);
            assert_eq!(create(&override_options, usize::MAX), 1);
            let unaligned = (&override_options as *const PsrColumnOptions)
                .cast::<u8>()
                .add(1)
                .cast();
            assert_eq!(create(unaligned, 1), 1);
            override_options.dictionary = 3;
            assert_eq!(create(&override_options, 1), 1);
            override_options.dictionary = 0;
            override_options.statistics = 3;
            assert_eq!(create(&override_options, 1), 1);
            override_options.statistics = 0;
            override_options.write_page_index = 3;
            assert_eq!(create(&override_options, 1), 1);
            override_options.write_page_index = 0;
            override_options.path = std::ptr::null();
            assert_eq!(create(&override_options, 1), 1);
            override_options.path = b"\xffx".as_ptr();
            assert_eq!(create(&override_options, 1), 1);
            override_options.path = c"a".as_ptr().cast();
            assert_eq!(create(&override_options, 1), 1);
            override_options.path = b"id".as_ptr();
            override_options.compression = 99;
            assert_ne!(create(&override_options, 1), 0);
            override_options.compression = 3;
            override_options.compression_level = 12;
            assert_ne!(create(&override_options, 1), 0);
            override_options.compression = 4;
            override_options.compression_level = 0;
            assert_ne!(create(&override_options, 1), 0);
            override_options.compression = 5;
            override_options.compression_level = 1;
            assert_ne!(create(&override_options, 1), 0);
            override_options.compression = 1;
            override_options.compression_level = 5;
            assert_ne!(create(&override_options, 1), 0);
        }
    }

    #[test]
    fn encoding_options_reject_invalid_values_and_accept_supported_fallbacks() {
        unsafe {
            let column = PsrColumn {
                name: b"id".as_ptr(),
                name_length: 2,
                nullable: 0,
                field_id: -1,
                data_type: PsrType {
                    physical: 1,
                    ..Default::default()
                },
                schema_json: std::ptr::null(),
                schema_json_length: 0,
            };
            let mut override_encoding = PsrColumnEncoding {
                path: b"id".as_ptr(),
                path_length: 2,
                encoding: 5,
            };
            let create = |default_encoding, encoding_pointer, encoding_count| {
                let mut handle = std::ptr::dangling_mut::<c_void>();
                let mut error = std::ptr::null_mut();
                let status = psr_writer_create_with_encoding_options(
                    &column,
                    1,
                    &PsrOptions::default(),
                    b"test".as_ptr(),
                    4,
                    std::ptr::null(),
                    0,
                    default_encoding,
                    encoding_pointer,
                    encoding_count,
                    std::ptr::null_mut(),
                    Some(discard),
                    &mut handle,
                    &mut error,
                );
                if status == 0 {
                    assert!(!handle.is_null());
                    assert!(error.is_null());
                    psr_writer_free(handle);
                } else {
                    assert!(handle.is_null());
                    assert!(!error.is_null());
                    psr_error_free(error);
                }
                status
            };
            assert_eq!(create(0, &override_encoding, 1), 0);
            override_encoding.encoding = 8;
            assert_eq!(create(0, &override_encoding, 1), 1);
            override_encoding.encoding = 5;
            override_encoding.path = b"i\0d".as_ptr();
            assert_eq!(create(0, &override_encoding, 1), 1);
            override_encoding.path = b"id".as_ptr();
            assert_eq!(create(0, std::ptr::null(), 1), 1);
            assert_eq!(create(0, &override_encoding, usize::MAX), 1);
            let unaligned = (&override_encoding as *const PsrColumnEncoding)
                .cast::<u8>()
                .add(1)
                .cast();
            assert_eq!(create(0, unaligned, 1), 1);
            assert_eq!(create(999, std::ptr::null(), 0), 1);
        }
    }

    #[test]
    fn rejects_invalid_abi_arguments_and_returns_owned_error() {
        unsafe {
            let mut handle = std::ptr::null_mut();
            let mut error = std::ptr::null_mut();
            let status = psr_writer_create(
                std::ptr::null(),
                0,
                std::ptr::null(),
                std::ptr::null(),
                0,
                std::ptr::null_mut(),
                None,
                &mut handle,
                &mut error,
            );
            assert_eq!(status, 1);
            assert!(handle.is_null());
            assert!(!error.is_null());
            assert!(
                std::ffi::CStr::from_ptr(error)
                    .to_str()
                    .unwrap()
                    .contains("callback")
            );
            psr_error_free(error);

            let status = psr_writer_write_batch(
                std::ptr::null_mut(),
                0,
                0,
                std::ptr::null(),
                1,
                1,
                std::ptr::null(),
                0,
                &mut error,
            );
            assert_eq!(status, 1);
            assert!(
                std::ffi::CStr::from_ptr(error)
                    .to_str()
                    .unwrap()
                    .contains("pointer/length")
            );
            psr_error_free(error);
        }
    }

    #[test]
    fn panic_is_contained_and_mutex_is_poisoned() {
        unsafe {
            let mutex = Mutex::new(0);
            let mut error = std::ptr::null_mut();
            let status = boundary(&mut error, || {
                let _guard = mutex.lock().unwrap();
                panic!("injected panic");
            });
            assert_eq!(status, 4);
            assert!(mutex.is_poisoned());
            assert!(!error.is_null());
            psr_error_free(error);
        }
    }
}
