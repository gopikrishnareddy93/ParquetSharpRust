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
    context: *mut c_void,
}

// SAFETY: `ManagedKeyRetriever` holds an opaque FFI context pointer backed by a thread-safe
// managed key-retriever callback rooted for the reader/decryption operation's lifetime.
unsafe impl Send for ManagedKeyRetriever {}
// SAFETY: `ManagedKeyRetriever::retrieve_key` only passes `self.context` to the thread-safe
// managed callback.
unsafe impl Sync for ManagedKeyRetriever {}

impl KeyRetriever for ManagedKeyRetriever {
    fn retrieve_key(&self, metadata: &[u8]) -> parquet::errors::Result<Vec<u8>> {
        let mut key = [0u8; 32];
        let mut length = 0usize;
        let callback = self
            .callback
            .ok_or_else(|| ParquetError::General("Missing key retriever".into()))?;
        // SAFETY: `callback` is a validated `extern "C"` function pointer and `self.context` is
        // rooted by the caller for the duration of the synchronous reader FFI call. `metadata`
        // is a valid slice, `key` is a 32-byte writable stack buffer, and `length` is a valid
        // writable `usize` output pointer.
        let status = unsafe {
            callback(
                self.context,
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
    // SAFETY: `length > 0`, `pointer` is non-null and properly aligned for `T`, the total byte size
    // `length * size_of::<T>()` does not exceed `isize::MAX`, and the caller guarantees that `pointer`
    // references `length` initialized elements of `T` valid for the synchronous FFI call lifetime `'a`.
    Ok(unsafe { std::slice::from_raw_parts(pointer, length) })
}

unsafe fn text(pointer: *const u8, length: usize) -> Result<String> {
    // SAFETY: `slice` validates nullity, alignment, and byte-length bounds before constructing
    // the borrowed `&[u8]` slice for the duration of this synchronous FFI call.
    std::str::from_utf8(unsafe { slice(pointer, length)? })
        .map(str::to_owned)
        .map_err(|_| Error::Argument("text is not valid UTF-8".into()))
}

unsafe fn boundary(error: *mut *mut c_char, operation: impl FnOnce() -> Result<()>) -> i32 {
    // SAFETY: The error pointer is from the caller; a null flag does not borrow storage.
    unsafe { cancellation_boundary(error, std::ptr::null(), operation) }
}

unsafe fn cancellation_boundary(
    error: *mut *mut c_char,
    cancellation_flag: *const u8,
    operation: impl FnOnce() -> Result<()>,
) -> i32 {
    if error.is_null() {
        return 1;
    }
    // SAFETY: `error` was checked to be non-null above and is a valid writable output pointer
    // provided by the FFI caller to receive a nullable C string pointer.
    unsafe {
        *error = std::ptr::null_mut();
    }
    // SAFETY: A non-null flag is caller-owned atomic storage valid for this synchronous call.
    let outcome = catch_unwind(AssertUnwindSafe(|| unsafe {
        crate::cancellation::scoped(cancellation_flag, operation)
    }));
    let (status, message) = match outcome {
        Ok(Ok(())) => return 0,
        Ok(Err(error)) => {
            let status = match error {
                Error::Argument(_) => 1,
                Error::State(_) => 2,
                Error::Parquet(_) => 3,
                Error::Canceled => return 5,
            };
            (status, error.to_string())
        }
        Err(_) => (
            4,
            "native writer panicked; the writer must be discarded".into(),
        ),
    };
    let message = CString::new(message.replace('\0', "\\0")).expect("NULs were escaped");
    // SAFETY: `error` is non-null and writable; ownership of the heap-allocated `CString` is
    // transferred to the caller, which must release it exactly once via `psr_error_free`.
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
    // SAFETY: `handle` is non-null and was allocated by `Box::into_raw(Box::new(Mutex::new(writer)))`
    // in `psr_writer_create_with_encryption_options`; `try_lock` prevents concurrent or re-entrant
    // mutable aliasing before `psr_writer_free` consumes the handle.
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
    // SAFETY: `handle` is non-null and points to a live `Mutex<ParquetFileWriter>` created by
    // `psr_writer_create_with_encryption_options`, with exclusive access enforced via `try_lock`.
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
    // SAFETY: `handle` is non-null and points to a live `Mutex<ParquetFileWriter>` created by
    // `psr_writer_create_with_encryption_options`, with synchronized access enforced via `try_lock`.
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
    // SAFETY: Both `result` and `result_length` were verified non-null above and point to
    // caller-owned output variables initialized to empty before executing `operation`.
    unsafe {
        *result = std::ptr::null_mut();
        *result_length = 0;
    }
    let boxed = operation()?.into_boxed_slice();
    // SAFETY: `result` and `result_length` are non-null writable output pointers; ownership of
    // `boxed` (`Box<[u8]>`) is transferred to the caller and freed via `psr_reader_buffer_free`.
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
    // SAFETY: Delegates directly to `psr_writer_create_with_column_options` with empty optional
    // column-options slice (`null`, `0`), which validates all caller-supplied pointers inside `boundary`.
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
    // SAFETY: Delegates directly to `psr_writer_create_with_encoding_options` with default encoding
    // and an empty column-encodings slice (`null`, `0`), which validates all pointers inside `boundary`.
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
    // SAFETY: Delegates directly to `psr_writer_create_with_advanced_options` with page index disabled
    // and an empty sorting-columns slice (`null`, `0`), which validates all pointers inside `boundary`.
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
    // SAFETY: Delegates directly to `psr_writer_create_with_encryption_options` with null encryption
    // options, which validates all pointers inside `boundary`.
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
    // SAFETY: `boundary` validates `error` for nullity and catches any panic. Inside the closure,
    // `handle` is checked for null before writing, and all input pointers (`columns`, `options`,
    // `created_by`, `column_options`, `column_encodings`, `sorting_columns`, `encryption_options`)
    // are validated for nullity, alignment, and length via `slice` and `text` before dereferencing.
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
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: All raw pointers (`handle`, `c_array`, `c_schema`, `out_leaf_count`, `out_bytes_written`, `error`)
    // are checked for null before dereferencing and move/zero semantics follow the Arrow C Data Interface contract.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: All raw pointers (`reader`, `leaf_indices`, `c_target_schema`, `out_array`, `out_schema`, `error`)
    // are validated for null/length before dereferencing, and Arrow C Data Interface structs are moved/written safely.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
    // SAFETY: `boundary` checks `error`, `generation` is checked for null before writing, and
    // `with_writer` validates `handle` and acquires exclusive access via `try_lock`.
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
    // SAFETY: `boundary` checks `error`, `index` is checked for null before writing, and
    // `with_writer` validates `handle` and acquires exclusive access via `try_lock`.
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
    // SAFETY: `boundary` checks `error`, and `with_writer` validates `handle` and acquires
    // exclusive access via `try_lock`.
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
    // SAFETY: `boundary` checks `error`, `bytes_written` and `compressed_bytes` are checked for
    // null before writing, and `inspect_writer` validates `handle` and locks the writer mutex.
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
    // SAFETY: `boundary` checks `error`, all eight metric output pointers are verified non-null
    // before dereferencing, and `inspect_writer` validates `handle` and locks the writer mutex.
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
    // SAFETY: `boundary` checks `error`, all three metric output pointers are verified non-null
    // before dereferencing, and `inspect_writer` validates `handle` and locks the writer mutex.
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
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, `bytes_written` is verified non-null before writing,
    // and `with_writer` validates `handle` and acquires exclusive access via `try_lock`.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, and `with_writer` validates `handle` and acquires
    // exclusive access via `try_lock`.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, `slice` validates `bytes` and `levels` for nullity,
    // alignment (`i16`), and length bounds, and `with_writer` validates `handle`.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, `slice` validates `bytes`, `definitions`, and `repetitions`
    // for nullity, alignment (`i16`), and length bounds, and `with_writer` validates `handle`.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
    // SAFETY: `boundary` checks `error`, `text` validates `key` and `value` slices and UTF-8
    // encoding, and `with_writer` validates `handle`.
    unsafe {
        boundary(error, || {
            let key = text(key, key_length)?;
            let value = text(value, value_length)?;
            with_writer(handle, |writer| writer.metadata(key, value))
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_close(
    handle: *mut c_void,
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, and `with_writer` validates `handle` and locks the writer.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
            with_writer(handle, ParquetFileWriter::close)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_writer_close_with_metadata(
    handle: *mut c_void,
    result: *mut *mut u8,
    result_length: *mut usize,
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and `result_length`,
    // and `with_writer_or_closed` validates `handle` and locks the writer mutex.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
        // SAFETY: `handle` is non-null and was allocated by `Box::into_raw(Box::new(Mutex::new(writer)))`
        // in `psr_writer_create_with_encryption_options`; the owning `WriterHandle` releases it once.
        drop(unsafe { Box::from_raw(handle.cast::<Mutex<ParquetFileWriter>>()) });
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_error_free(error: *mut c_char) {
    if !error.is_null() {
        // SAFETY: `error` is non-null and was allocated by `CString::into_raw` inside `boundary`;
        // the caller transfers ownership back to release the error string once.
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
    // SAFETY: `handle` is non-null and points to a live `ParquetFileReaderState` created by
    // `create_reader_handle` (`Box::into_raw`), valid until released by `psr_reader_free`.
    let state = unsafe { &*handle.cast::<parquet_reader::ParquetFileReaderState>() };
    action(state)
}

unsafe fn create_reader_handle(
    source: parquet_reader::ReaderSource,
    decryption: *const PsrDecryptionOptions,
    thrift_container_size_limit: u32,
    thrift_string_size_limit: u32,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
) -> Result<()> {
    if out_reader.is_null() {
        return Err(Error::Argument(
            "reader handle output pointer is null".into(),
        ));
    }
    // SAFETY: `out_reader` was verified non-null above and is initialized to null before
    // parsing metadata or allocating the reader handle.
    unsafe {
        *out_reader = std::ptr::null_mut();
    }
    // SAFETY: `decryption_properties` validates `decryption` and all nested key/column slices.
    let decryption_props = unsafe { decryption_properties(decryption)? };
    // SAFETY: `write_output_buffer` validates `out_metadata_ptr` and `out_metadata_len`, and
    // `*out_reader` is verified non-null and written only after `from_source` succeeds.
    unsafe {
        write_output_buffer(out_metadata_ptr, out_metadata_len, || {
            let (state, metadata_bytes) =
                if thrift_container_size_limit == 0 && thrift_string_size_limit == 0 {
                    parquet_reader::ParquetFileReaderState::from_source(source, decryption_props)?
                } else {
                    parquet_reader::ParquetFileReaderState::from_source_with_limits(
                        source,
                        decryption_props,
                        thrift_container_size_limit,
                        thrift_string_size_limit,
                    )?
                };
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
    thrift_container_size_limit: u32,
    thrift_string_size_limit: u32,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, nullable output pointers are guarded with `is_null()`
    // before zeroing, `text` validates `path`/`path_length`, and `create_reader_handle` validates
    // `decryption` and all output pointers.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
                thrift_container_size_limit,
                thrift_string_size_limit,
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
    thrift_container_size_limit: u32,
    thrift_string_size_limit: u32,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, output pointers are guarded with `is_null()`, `slice`
    // validates `data`/`data_length`, and `create_reader_handle` validates `decryption` and outputs.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
                thrift_container_size_limit,
                thrift_string_size_limit,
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
    thrift_container_size_limit: u32,
    thrift_string_size_limit: u32,
    out_reader: *mut *mut c_void,
    out_metadata_ptr: *mut *mut u8,
    out_metadata_len: *mut usize,
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, output pointers are guarded with `is_null()`, `read_at`
    // is verified non-null, and `create_reader_handle` validates `decryption` and output pointers.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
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
                thrift_container_size_limit,
                thrift_string_size_limit,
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
        // SAFETY: `reader` is non-null and was allocated by `Box::into_raw(Box::new(state))` in
        // `create_reader_handle`; the owning managed reader handle releases it once.
        drop(unsafe { Box::from_raw(reader.cast::<parquet_reader::ParquetFileReaderState>()) });
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn psr_reader_set_verify_checksums(
    reader: *mut c_void,
    verify_checksums: u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, and `inspect_reader` validates `reader` for nullity
    // before updating the atomic `verify_checksums` flag on `ParquetFileReaderState`.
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
    // SAFETY: `reader` is non-null and points to a valid `ParquetFileReaderState` whose
    // `footer_size` field is immutable after creation.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, and `inspect_reader` validates `reader`.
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
pub unsafe extern "C" fn psr_reader_handle_column_binary(
    reader: *mut c_void,
    row_group_index: usize,
    column_index: usize,
    result: *mut *mut u8,
    result_length: *mut usize,
    cancellation_flag: *const u8,
    error: *mut *mut c_char,
) -> i32 {
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, and `inspect_reader` validates `reader`.
    unsafe {
        cancellation_boundary(error, cancellation_flag, || {
            write_output_buffer(result, result_length, || {
                inspect_reader(reader, |state| {
                    state.column_binary(row_group_index, column_index)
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, `slice` validates `column_path` when non-empty, and `inspect_reader`
    // validates `reader`.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, and `inspect_reader` validates `reader`.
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
    // SAFETY: Delegates directly to `psr_reader_metadata_json_with_decryption` with null
    // decryption options, which validates all pointers inside `boundary`.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, `slice` validates `data`/`data_length`, and `decryption_properties`
    // validates `decryption_options`.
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
    // SAFETY: Delegates directly to `psr_reader_column_json_with_decryption` with null
    // decryption options, which validates all pointers inside `boundary`.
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
    // SAFETY: Delegates directly to `psr_reader_column_json_with_options` with `verify_checksums = 0`,
    // which validates all pointers inside `boundary`.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, `slice` validates `data`/`data_length`, and `decryption_properties`
    // validates `decryption_options`.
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
    // SAFETY: `options` is non-null; `slice` verifies `PsrDecryptionOptions` alignment and bounds.
    let options = unsafe { &slice(options, 1)?[0] };
    // SAFETY: `slice` validates `footer_key` and `footer_key_length` (allowing null when length is 0).
    let key = unsafe { slice(options.footer_key, options.footer_key_length)? };
    if options.check_footer_integrity > 1 {
        return Err(Error::Argument("invalid footer integrity flag".into()));
    }
    // SAFETY: `slice` validates `aad_prefix` and `aad_prefix_length` (allowing null when length is 0).
    let aad_prefix = unsafe { slice(options.aad_prefix, options.aad_prefix_length)? };
    // SAFETY: `slice` validates `columns` and `column_count` for `PsrColumnKey` alignment and bounds.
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
                context: options.key_retriever_context,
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
        // SAFETY: `text` validates `column.path` and `column.path_length` via `slice` and UTF-8 check.
        let path = unsafe { text(column.path, column.path_length)? };
        if path.is_empty() || !paths.insert(path.clone()) {
            return Err(Error::Argument(
                "empty or duplicate decryption column path".into(),
            ));
        }
        // SAFETY: `slice` validates `column.key` and `column.key_length` before reading key bytes.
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
    // SAFETY: `boundary` checks `error`, `columns_written` is verified non-null before writing,
    // `slice` validates `bytes`/`byte_count`, and `with_writer` validates `handle`.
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
    // SAFETY: Delegates directly to `psr_reader_variant_with_decryption` with null decryption
    // options, which validates all pointers inside `boundary`.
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
    // SAFETY: Delegates directly to `psr_reader_variant_with_options` with `verify_checksums = 0`,
    // which validates all pointers inside `boundary`.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, `slice` validates `data`/`data_length`, and `decryption_properties`
    // validates `decryption_options`.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, and `slice` validates `json`/`json_length`.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, and `slice` validates `metadata` and `value` pointer/length pairs.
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
    // SAFETY: `boundary` checks `error`, and `slice` validates `metadata` and `value`
    // pointer/length pairs.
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
    // SAFETY: Delegates directly to `psr_reader_bloom_filter_with_decryption` with null
    // decryption options, which validates all pointers inside `boundary`.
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
    // SAFETY: `boundary` checks `error`, `write_output_buffer` validates `result` and
    // `result_length`, `slice` validates `data`/`data_length`, and `decryption_properties`
    // validates `decryption_options`.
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
    // SAFETY: `boundary` checks `error`, `hash` is verified non-null before writing, and
    // `slice` validates `value`/`value_length`.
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
    // SAFETY: `boundary` checks `error`, `found` is verified non-null before writing, and
    // `slice` validates `bitset`/`bitset_length`.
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
    // SAFETY: `boundary` checks `error`, `found` is verified non-null before writing, and
    // `slice` validates `bitset` and `value` pointer/length pairs.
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
        // SAFETY: `data` is non-null and was allocated with `data_length` bytes via
        // `Box::into_raw(boxed).cast::<u8>()` in `write_output_buffer`; the caller releases it once.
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
        // SAFETY: `options`, `key`, and `column` are valid stack-allocated values that outlive each
        // `decryption_properties` call, and invalid pointer/length cases are rejected before dereference.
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
            options.columns = &column;
            assert!(decryption_properties(&options).is_err());
            column.key_length = key.len();
            column.path = b"\xffx".as_ptr();
            options.columns = &column;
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
            let requested = context.addr();
            // SAFETY: `ManagedKeyRetriever::retrieve_key` passes a valid writable `length` pointer
            // and a writable 32-byte `output` buffer of length `capacity`.
            unsafe {
                *length = requested;
                std::ptr::write_bytes(output, 7, capacity);
            }
            if requested == 1 { -1 } else { 0 }
        }
        let mut retriever = ManagedKeyRetriever {
            callback: Some(callback),
            context: std::ptr::without_provenance_mut(16),
        };
        assert_eq!(retriever.retrieve_key(b"metadata").unwrap(), vec![7; 16]);
        retriever.context = std::ptr::without_provenance_mut(32);
        assert_eq!(retriever.retrieve_key(b"metadata").unwrap(), vec![7; 32]);
        for length in [0, 1, 24, 33, usize::MAX] {
            retriever.context = std::ptr::without_provenance_mut(length);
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
        // SAFETY: `columns` is a valid slice and `handle`/`error` are local stack pointers whose
        // returned allocations are released via `psr_writer_free` and `psr_error_free`.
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
        // SAFETY: All stack-allocated inputs outlive each `psr_writer_create_with_column_options` call,
        // and any allocated writer handle or error string is immediately freed.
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
                .wrapping_add(1)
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
        // SAFETY: All stack-allocated inputs outlive each `psr_writer_create_with_encoding_options` call,
        // and any allocated writer handle or error string is immediately freed.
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
                .wrapping_add(1)
                .cast();
            assert_eq!(create(0, unaligned, 1), 1);
            assert_eq!(create(999, std::ptr::null(), 0), 1);
        }
    }

    #[test]
    fn rejects_invalid_abi_arguments_and_returns_owned_error() {
        // SAFETY: Output pointers `handle` and `error` reference valid stack variables, and returned
        // error strings are inspected as valid C strings and freed once via `psr_error_free`.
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
                std::ptr::null(),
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
        // SAFETY: `error` points to a valid local `*mut c_char` and is freed with `psr_error_free`.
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
            let msg = std::ffi::CStr::from_ptr(error).to_str().unwrap();
            assert!(msg.contains("panicked"));
            psr_error_free(error);
        }
    }

    #[test]
    fn slice_text_and_boundary_helpers_validate_edge_cases_and_escape_embedded_nuls() {
        // SAFETY: Tests `slice`, `text`, `boundary`, and free helpers with null, zero-length,
        // unaligned, and valid stack pointers, freeing any returned allocations.
        unsafe {
            // Null error output pointer returns 1 immediately without dereferencing.
            assert_eq!(boundary(std::ptr::null_mut(), || Ok(())), 1);

            // Free helpers are no-ops on null pointers.
            psr_writer_free(std::ptr::null_mut());
            psr_reader_free(std::ptr::null_mut());
            psr_error_free(std::ptr::null_mut());
            psr_reader_buffer_free(std::ptr::null_mut(), 0);
            psr_reader_buffer_free(std::ptr::null_mut(), 64);
            assert_eq!(psr_reader_footer_size(std::ptr::null()), 0);

            // Zero-length slices accept null or unaligned pointers without dereferencing.
            assert!(slice::<u8>(std::ptr::null(), 0).unwrap().is_empty());
            assert!(slice::<u64>(std::ptr::null(), 0).unwrap().is_empty());
            assert!(
                slice::<u64>(std::ptr::dangling::<u8>().cast::<u64>(), 0)
                    .unwrap()
                    .is_empty()
            );
            assert_eq!(text(std::ptr::null(), 0).unwrap(), "");

            // Non-zero length with null, unaligned, or overflowing length is rejected.
            assert!(slice::<u8>(std::ptr::null(), 1).is_err());
            assert!(slice::<u32>(std::ptr::null(), 1).is_err());
            let aligned_u32 = [1u32, 2u32];
            let unaligned_u32 = (aligned_u32.as_ptr().cast::<u8>())
                .wrapping_add(1)
                .cast::<u32>();
            assert!(slice::<u32>(unaligned_u32, 1).is_err());
            assert!(slice::<u32>(aligned_u32.as_ptr(), usize::MAX).is_err());

            // Invalid UTF-8 is rejected deterministically.
            let bad_utf8 = [0xFFu8, 0xFEu8];
            assert!(text(bad_utf8.as_ptr(), bad_utf8.len()).is_err());

            // Embedded NULs in error messages are escaped so CString::new never panics.
            let mut error = std::ptr::null_mut();
            let status = boundary(&mut error, || Err(Error::Argument("bad\0arg".into())));
            assert_eq!(status, 1);
            assert!(!error.is_null());
            assert_eq!(
                std::ffi::CStr::from_ptr(error).to_str().unwrap(),
                "bad\\0arg"
            );
            psr_error_free(error);
        }
    }

    #[test]
    fn writer_ffi_adversarial_pointers_indices_levels_and_double_close_are_rejected_without_leaks()
    {
        unsafe extern "C" fn vec_sink(context: *mut c_void, data: *const u8, length: usize) -> i32 {
            // SAFETY: `context` points to a local `Vec<u8>` buffer alive for the writer's lifetime,
            // and `data`/`length` form a valid non-empty byte slice in `CallbackSink::write`.
            unsafe {
                let buf = &mut *context.cast::<Vec<u8>>();
                let bytes = std::slice::from_raw_parts(data, length);
                buf.extend_from_slice(bytes);
            }
            0
        }

        // SAFETY: Exercises `psr_writer_*` entrypoints with valid and adversarial arguments, freeing
        // every returned error string, output buffer, and writer handle before checking memory baseline.
        unsafe {
            let assert_err = |status: i32, expected: i32, error: &mut *mut c_char| {
                assert_eq!(status, expected);
                assert!(!(*error).is_null());
                psr_error_free(*error);
                *error = std::ptr::null_mut();
            };

            let mut baseline_thread_bytes = 0;
            for pass in 0..2 {
                if pass == 1 {
                    baseline_thread_bytes = crate::thread_allocated_bytes();
                }
                let mut sink_buf: Vec<u8> = Vec::new();
                let columns = [
                    PsrColumn {
                        name: b"id".as_ptr(),
                        name_length: 2,
                        nullable: 1,
                        field_id: -1,
                        data_type: PsrType {
                            physical: 1, // INT32
                            ..Default::default()
                        },
                        schema_json: std::ptr::null(),
                        schema_json_length: 0,
                    },
                    PsrColumn {
                        name: b"flag".as_ptr(),
                        name_length: 4,
                        nullable: 0,
                        field_id: -1,
                        data_type: PsrType {
                            physical: 0, // BOOLEAN
                            ..Default::default()
                        },
                        schema_json: std::ptr::null(),
                        schema_json_length: 0,
                    },
                ];
                let options = PsrOptions {
                    compression: 0, // UNCOMPRESSED (Miri-compatible pure Rust)
                    ..Default::default()
                };

                let mut handle: *mut c_void = std::ptr::null_mut();
                let mut error: *mut c_char = std::ptr::null_mut();

                // Null output handle pointer.
                let s = psr_writer_create(
                    columns.as_ptr(),
                    columns.len(),
                    &options,
                    b"test".as_ptr(),
                    4,
                    (&mut sink_buf as *mut Vec<u8>).cast(),
                    Some(vec_sink),
                    std::ptr::null_mut(),
                    &mut error,
                );
                assert_err(s, 1, &mut error);

                // Invalid nullable flag (> 1), invalid page_index flag (> 1), invalid sorting column flags.
                let bad_col = PsrColumn {
                    name: b"id".as_ptr(),
                    name_length: 2,
                    nullable: 2,
                    field_id: -1,
                    data_type: PsrType {
                        physical: 1,
                        ..Default::default()
                    },
                    schema_json: std::ptr::null(),
                    schema_json_length: 0,
                };
                let s = psr_writer_create(
                    &bad_col,
                    1,
                    &options,
                    b"test".as_ptr(),
                    4,
                    (&mut sink_buf as *mut Vec<u8>).cast(),
                    Some(vec_sink),
                    &mut handle,
                    &mut error,
                );
                assert_err(s, 1, &mut error);

                let bad_sort = PsrSortingColumn {
                    column_index: 0,
                    descending: 2,
                    nulls_first: 0,
                };
                let s = psr_writer_create_with_advanced_options(
                    columns.as_ptr(),
                    columns.len(),
                    &options,
                    b"test".as_ptr(),
                    4,
                    std::ptr::null(),
                    0,
                    0,
                    std::ptr::null(),
                    0,
                    2, // invalid write_page_index > 1
                    &bad_sort,
                    1,
                    (&mut sink_buf as *mut Vec<u8>).cast(),
                    Some(vec_sink),
                    &mut handle,
                    &mut error,
                );
                assert_err(s, 1, &mut error);

                let s = psr_writer_create_with_advanced_options(
                    columns.as_ptr(),
                    columns.len(),
                    &options,
                    b"test".as_ptr(),
                    4,
                    std::ptr::null(),
                    0,
                    0,
                    std::ptr::null(),
                    0,
                    0,
                    &bad_sort,
                    1,
                    (&mut sink_buf as *mut Vec<u8>).cast(),
                    Some(vec_sink),
                    &mut handle,
                    &mut error,
                );
                assert_err(s, 1, &mut error);

                // Verify faulting in-engine writer errors: stale generation, out-of-range column index,
                // mismatched byte count, repetition levels on non-repeated column, and invalid bool byte.
                // Each in-engine error transitions the writer to faulted (`Error::State` = 2 on next call).
                for case in 0..5 {
                    let mut temp_handle: *mut c_void = std::ptr::null_mut();
                    let mut temp_gen = 0u64;
                    assert_eq!(
                        psr_writer_create(
                            columns.as_ptr(),
                            columns.len(),
                            &options,
                            b"test".as_ptr(),
                            4,
                            (&mut sink_buf as *mut Vec<u8>).cast(),
                            Some(vec_sink),
                            &mut temp_handle,
                            &mut error,
                        ),
                        0
                    );
                    assert_eq!(
                        psr_writer_append_row_group(temp_handle, &mut temp_gen, &mut error),
                        0
                    );
                    let val_bytes = 42i32.to_le_bytes();
                    let def_levels = [1i16, 0i16];
                    let rep_levels = [0i16, 0i16];
                    match case {
                        0 => {
                            assert_err(
                                psr_writer_open_column(temp_handle, temp_gen + 99, 0, &mut error),
                                2,
                                &mut error,
                            );
                        }
                        1 => {
                            assert_err(
                                psr_writer_open_column(temp_handle, temp_gen, 99, &mut error),
                                1,
                                &mut error,
                            );
                        }
                        2 => {
                            assert_eq!(
                                psr_writer_open_column(temp_handle, temp_gen, 0, &mut error),
                                0
                            );
                            assert_err(
                                psr_writer_write_batch(
                                    temp_handle,
                                    temp_gen,
                                    0,
                                    val_bytes.as_ptr(),
                                    3, // invalid byte count for 1 i32
                                    1,
                                    def_levels.as_ptr(),
                                    1,
                                    std::ptr::null(),
                                    &mut error,
                                ),
                                3,
                                &mut error,
                            );
                        }
                        3 => {
                            assert_eq!(
                                psr_writer_open_column(temp_handle, temp_gen, 0, &mut error),
                                0
                            );
                            assert_err(
                                psr_writer_write_batch_levels(
                                    temp_handle,
                                    temp_gen,
                                    0,
                                    val_bytes.as_ptr(),
                                    4,
                                    1,
                                    def_levels.as_ptr(),
                                    rep_levels.as_ptr(),
                                    2,
                                    std::ptr::null(),
                                    &mut error,
                                ),
                                1,
                                &mut error,
                            );
                        }
                        _ => {
                            assert_eq!(
                                psr_writer_open_column(temp_handle, temp_gen, 1, &mut error),
                                0
                            );
                            let bad_bools = [0u8, 2u8];
                            assert_err(
                                psr_writer_write_batch(
                                    temp_handle,
                                    temp_gen,
                                    1,
                                    bad_bools.as_ptr(),
                                    2,
                                    2,
                                    std::ptr::null(),
                                    0,
                                    std::ptr::null(),
                                    &mut error,
                                ),
                                3,
                                &mut error,
                            );
                        }
                    }
                    // Subsequent operation on faulted writer returns State error (2).
                    assert_err(
                        psr_writer_close(temp_handle, std::ptr::null(), &mut error),
                        2,
                        &mut error,
                    );
                    psr_writer_free(temp_handle);
                }

                // Create valid writer and verify pre-engine boundary errors do not fault the writer.
                assert_eq!(
                    psr_writer_create(
                        columns.as_ptr(),
                        columns.len(),
                        &options,
                        b"test".as_ptr(),
                        4,
                        (&mut sink_buf as *mut Vec<u8>).cast(),
                        Some(vec_sink),
                        &mut handle,
                        &mut error,
                    ),
                    0
                );
                assert!(!handle.is_null());
                assert!(error.is_null());
                assert!(crate::psr_memory_bytes_allocated() > 0);
                assert!(crate::psr_memory_max_bytes() >= crate::psr_memory_bytes_allocated());

                // Null handle / null output pointers on writer operations.
                let mut generation = 0u64;
                assert_err(
                    psr_writer_append_row_group(std::ptr::null_mut(), &mut generation, &mut error),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_writer_append_row_group(handle, std::ptr::null_mut(), &mut error),
                    1,
                    &mut error,
                );
                assert_eq!(
                    psr_writer_append_row_group(handle, &mut generation, &mut error),
                    0
                );

                // Null output pointer on next_column.
                let mut col_idx = 0u32;
                assert_err(
                    psr_writer_next_column(handle, generation, std::ptr::null_mut(), &mut error),
                    1,
                    &mut error,
                );

                assert_eq!(
                    psr_writer_next_column(handle, generation, &mut col_idx, &mut error),
                    0
                );
                assert_eq!(col_idx, 0);

                let val_bytes = 42i32.to_le_bytes();
                let def_levels = [1i16, 0i16];
                // Unaligned i16 definition levels pointer is caught before with_writer.
                let unaligned_levels = (def_levels.as_ptr().cast::<u8>())
                    .wrapping_add(1)
                    .cast::<i16>();
                assert_err(
                    psr_writer_write_batch(
                        handle,
                        generation,
                        0,
                        val_bytes.as_ptr(),
                        4,
                        1,
                        unaligned_levels,
                        2,
                        std::ptr::null(),
                        &mut error,
                    ),
                    1,
                    &mut error,
                );

                // Valid write_batch for nullable column 0 (2 rows: [Some(42), None]).
                assert_eq!(
                    psr_writer_write_batch(
                        handle,
                        generation,
                        0,
                        val_bytes.as_ptr(),
                        4,
                        1,
                        def_levels.as_ptr(),
                        2,
                        std::ptr::null(),
                        &mut error,
                    ),
                    0
                );

                // Metrics null pointer & invalid flag checks.
                let mut written = 0u64;
                let mut compressed = 0u64;
                assert_err(
                    psr_writer_row_group_metrics(
                        handle,
                        generation,
                        0,
                        std::ptr::null_mut(),
                        &mut compressed,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_writer_row_group_metrics(
                        handle,
                        generation,
                        2, // invalid buffered flag > 1
                        &mut written,
                        &mut compressed,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_writer_row_group_live_metrics(
                        handle,
                        generation,
                        std::ptr::null_mut(),
                        &mut written,
                        &mut compressed,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                let (mut m1, mut m2, mut m3, mut m4, mut m5, mut m6, mut m7) =
                    (0u64, 0u64, 0u64, 0u64, 0u64, 0u64, 0u64);
                assert_err(
                    psr_writer_live_metrics(
                        handle,
                        std::ptr::null_mut(),
                        &mut m1,
                        &mut m2,
                        &mut m3,
                        &mut m4,
                        &mut m5,
                        &mut m6,
                        &mut m7,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_writer_close_column(
                        handle,
                        generation,
                        0,
                        std::ptr::null_mut(),
                        std::ptr::null(),
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_eq!(
                    psr_writer_close_column(
                        handle,
                        generation,
                        0,
                        &mut written,
                        std::ptr::null(),
                        &mut error
                    ),
                    0
                );

                // Open boolean column 1 and write valid booleans.
                assert_eq!(
                    psr_writer_next_column(handle, generation, &mut col_idx, &mut error),
                    0
                );
                assert_eq!(col_idx, 1);
                let good_bools = [1u8, 0u8];
                assert_eq!(
                    psr_writer_write_batch(
                        handle,
                        generation,
                        1,
                        good_bools.as_ptr(),
                        2,
                        2,
                        std::ptr::null(),
                        0,
                        std::ptr::null(),
                        &mut error,
                    ),
                    0
                );
                assert_eq!(
                    psr_writer_close_column(
                        handle,
                        generation,
                        1,
                        &mut written,
                        std::ptr::null(),
                        &mut error
                    ),
                    0
                );
                assert_eq!(
                    psr_writer_close_row_group(handle, generation, std::ptr::null(), &mut error),
                    0
                );

                // Invalid UTF-8 metadata key/value.
                assert_err(
                    psr_writer_metadata(handle, b"\xff".as_ptr(), 1, b"v".as_ptr(), 1, &mut error),
                    1,
                    &mut error,
                );
                assert_eq!(
                    psr_writer_metadata(handle, b"k".as_ptr(), 1, b"v".as_ptr(), 1, &mut error,),
                    0
                );

                // Close writer once, verify second psr_writer_close returns State error (2),
                // and verify psr_writer_close_with_metadata still succeeds on closed writer.
                assert_eq!(psr_writer_close(handle, std::ptr::null(), &mut error), 0);
                assert_err(
                    psr_writer_close(handle, std::ptr::null(), &mut error),
                    2,
                    &mut error,
                );

                let mut meta_ptr: *mut u8 = std::ptr::null_mut();
                let mut meta_len: usize = 0;
                assert_eq!(
                    psr_writer_close_with_metadata(
                        handle,
                        &mut meta_ptr,
                        &mut meta_len,
                        std::ptr::null(),
                        &mut error,
                    ),
                    0
                );
                assert!(!meta_ptr.is_null());
                assert!(meta_len > 0);
                psr_reader_buffer_free(meta_ptr, meta_len);

                psr_writer_free(handle);
            }
            assert_eq!(crate::thread_allocated_bytes(), baseline_thread_bytes);
        }
    }

    #[test]
    fn reader_ffi_corrupted_truncated_and_adversarial_inputs_return_errors_without_leaks() {
        unsafe extern "C" fn failing_read_at(
            context: *mut c_void,
            _position: u64,
            _buffer: *mut u8,
            length: usize,
            bytes_read: *mut usize,
        ) -> i32 {
            let mode = context.addr();
            if mode == 1 {
                // Report more bytes read than requested to trigger over-read guard.
                // SAFETY: `bytes_read` is a valid mutable `usize` pointer from `CallbackSource`.
                unsafe { *bytes_read = length + 1 };
                0
            } else {
                -1
            }
        }

        // SAFETY: Exercises `psr_reader_*`, `psr_variant_*`, and `psr_bloom_filter_*` with
        // malformed/corrupted slices and null pointers, freeing all error strings and buffers.
        unsafe {
            let assert_err = |status: i32, expected: i32, error: &mut *mut c_char| {
                assert_eq!(status, expected);
                assert!(!(*error).is_null());
                psr_error_free(*error);
                *error = std::ptr::null_mut();
            };

            let mut baseline_thread_bytes = 0;
            for pass in 0..2 {
                if pass == 1 {
                    baseline_thread_bytes = crate::thread_allocated_bytes();
                }
                let mut reader: *mut c_void = std::ptr::null_mut();
                let mut out_ptr: *mut u8 = std::ptr::null_mut();
                let mut out_len: usize = 0;
                let mut error: *mut c_char = std::ptr::null_mut();

                // Corrupted / truncated Parquet byte payloads: 0 bytes, 3 bytes, 7 bytes, invalid magic,
                // and 12-byte PAR1..PAR1 with an out-of-bounds footer length.
                let corrupted_inputs: &[(&[u8], i32)] = &[
                    (b"", 1),
                    (b"PAR", 3),
                    (b"PAR1PAR", 3),
                    (b"BAD!0000PAR1", 3),
                    (b"PAR10000BAD!", 3),
                    (b"PAR1\xff\xff\xff\x7fPAR1", 3),
                ];

                for &(payload, expected_status) in corrupted_inputs {
                    let s = psr_reader_create_from_bytes(
                        payload.as_ptr(),
                        payload.len(),
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    );
                    assert!(reader.is_null());
                    assert!(out_ptr.is_null());
                    assert_eq!(out_len, 0);
                    assert_err(s, expected_status, &mut error);

                    let s = psr_reader_metadata_json(
                        payload.as_ptr(),
                        payload.len(),
                        &mut out_ptr,
                        &mut out_len,
                        &mut error,
                    );
                    assert_err(s, expected_status, &mut error);

                    let s = psr_reader_column_json(
                        payload.as_ptr(),
                        payload.len(),
                        0,
                        0,
                        &mut out_ptr,
                        &mut out_len,
                        &mut error,
                    );
                    assert_err(s, expected_status, &mut error);
                }

                // Null pointer with non-zero length in reader entrypoints.
                assert_err(
                    psr_reader_create_from_bytes(
                        std::ptr::null(),
                        16,
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    ),
                    1,
                    &mut error,
                );

                // Path reader validation: empty path and invalid UTF-8 path (pure-Rust checks).
                assert_err(
                    psr_reader_create_from_path(
                        b"".as_ptr(),
                        0,
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_reader_create_from_path(
                        b"\xff\xfe".as_ptr(),
                        2,
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    ),
                    1,
                    &mut error,
                );

                // Callback reader validation: null callback, failing callback, and over-reading callback.
                assert_err(
                    psr_reader_create_from_callbacks(
                        std::ptr::null_mut(),
                        None,
                        16,
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_reader_create_from_callbacks(
                        std::ptr::null_mut(),
                        Some(failing_read_at),
                        16,
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    ),
                    3,
                    &mut error,
                );
                assert_err(
                    psr_reader_create_from_callbacks(
                        std::ptr::dangling_mut::<c_void>(),
                        Some(failing_read_at),
                        16,
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    ),
                    3,
                    &mut error,
                );

                // Null reader handle on handle-based reader operations.
                assert_err(
                    psr_reader_set_verify_checksums(std::ptr::null_mut(), 1, &mut error),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_reader_set_verify_checksums(std::ptr::null_mut(), 2, &mut error),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_reader_handle_column_json(
                        std::ptr::null_mut(),
                        0,
                        0,
                        &mut out_ptr,
                        &mut out_len,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_reader_handle_variant(
                        std::ptr::null_mut(),
                        0,
                        std::ptr::null(),
                        0,
                        0,
                        &mut out_ptr,
                        &mut out_len,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_reader_handle_bloom_filter(
                        std::ptr::null_mut(),
                        0,
                        0,
                        &mut out_ptr,
                        &mut out_len,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );

                // Variant & Bloom filter FFI boundary validation.
                assert_err(
                    psr_variant_from_json(b"".as_ptr(), 0, &mut out_ptr, &mut out_len, &mut error),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_variant_from_json(
                        b"\xff".as_ptr(),
                        1,
                        &mut out_ptr,
                        &mut out_len,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_variant_to_json(
                        [0u8].as_ptr(),
                        1,
                        [0u8].as_ptr(),
                        1,
                        &mut out_ptr,
                        &mut out_len,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_variant_validate([0u8].as_ptr(), 1, [0u8].as_ptr(), 1, &mut error),
                    1,
                    &mut error,
                );

                let mut hash = 0u64;
                let mut found = 0u8;
                assert_err(
                    psr_bloom_filter_hash(b"abc".as_ptr(), 3, std::ptr::null_mut(), &mut error),
                    1,
                    &mut error,
                );
                assert_eq!(
                    psr_bloom_filter_hash(b"abc".as_ptr(), 3, &mut hash, &mut error),
                    0
                );
                assert_err(
                    psr_bloom_filter_find_hash(
                        b"short".as_ptr(),
                        5, // not a multiple of 32 bytes
                        hash,
                        &mut found,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
                assert_err(
                    psr_bloom_filter_check(
                        b"short".as_ptr(),
                        5,
                        b"abc".as_ptr(),
                        3,
                        &mut found,
                        &mut error,
                    ),
                    1,
                    &mut error,
                );
            }
            assert_eq!(crate::thread_allocated_bytes(), baseline_thread_bytes);
        }
    }

    #[test]
    fn fuzz_malformed_variant_and_parquet_ffi_inputs_without_memory_leaks() {
        // SAFETY: Passes valid slices of deterministic pseudo-random bytes into `psr_variant_*`
        // and `psr_reader_*` entrypoints and frees every returned error string.
        unsafe {
            let mut baseline_thread_bytes = 0;
            for pass in 0..2 {
                if pass == 1 {
                    baseline_thread_bytes = crate::thread_allocated_bytes();
                }
                let mut state = 0xD1B5_4A32_D192_ED03_u64;
                let mut next_u64 = || {
                    state ^= state >> 12;
                    state ^= state << 25;
                    state ^= state >> 27;
                    state.wrapping_mul(0x2545_F491_4F6C_DD1D)
                };

                for _ in 0..32 {
                    let len = (next_u64() as usize) % 48;
                    let mut buf = vec![0u8; len];
                    for b in &mut buf {
                        *b = next_u64() as u8;
                    }
                    let mut out_ptr: *mut u8 = std::ptr::null_mut();
                    let mut out_len: usize = 0;
                    let mut error: *mut c_char = std::ptr::null_mut();

                    let status = psr_variant_validate(
                        buf.as_ptr(),
                        buf.len() / 2,
                        buf.as_ptr().wrapping_add(buf.len() / 2),
                        buf.len() - buf.len() / 2,
                        &mut error,
                    );
                    if status != 0 {
                        psr_error_free(error);
                    }

                    let mut reader: *mut c_void = std::ptr::null_mut();
                    let status = psr_reader_create_from_bytes(
                        buf.as_ptr(),
                        buf.len(),
                        std::ptr::null(),
                        0,
                        0,
                        &mut reader,
                        &mut out_ptr,
                        &mut out_len,
                        std::ptr::null(),
                        &mut error,
                    );
                    if status == 0 {
                        psr_reader_buffer_free(out_ptr, out_len);
                        psr_reader_free(reader);
                    } else {
                        psr_error_free(error);
                    }
                }
            }
            assert_eq!(crate::thread_allocated_bytes(), baseline_thread_bytes);
        }
    }

    #[test]
    fn writer_and_reader_handle_in_memory_round_trip_and_adversarial_queries_have_zero_leaks() {
        unsafe extern "C" fn vec_sink(context: *mut c_void, data: *const u8, length: usize) -> i32 {
            // SAFETY: `context` points to a local `Vec<u8>` alive for the writer call, and
            // `data`/`length` form a valid slice in `CallbackSink::write`.
            unsafe {
                let buf = &mut *context.cast::<Vec<u8>>();
                let bytes = std::slice::from_raw_parts(data, length);
                buf.extend_from_slice(bytes);
            }
            0
        }

        unsafe extern "C" fn vec_read_at(
            context: *mut c_void,
            position: u64,
            buffer: *mut u8,
            length: usize,
            bytes_read: *mut usize,
        ) -> i32 {
            // SAFETY: `context` points to a local `Vec<u8>` alive for the reader handle's lifetime,
            // `buffer` is writable for `length` bytes, and `bytes_read` is a valid output pointer.
            unsafe {
                let slice = &*context.cast::<Vec<u8>>();
                let start = position as usize;
                if start >= slice.len() {
                    *bytes_read = 0;
                    return 0;
                }
                let available = (slice.len() - start).min(length);
                std::ptr::copy_nonoverlapping(slice.as_ptr().add(start), buffer, available);
                *bytes_read = available;
            }
            0
        }

        // SAFETY: Exercises full writer -> reader handle round-trip in pure Rust (uncompressed,
        // in-memory callbacks) and frees all handles, buffers, and error strings.
        unsafe {
            let mut baseline_thread_bytes = 0;
            for pass in 0..2 {
                if pass == 1 {
                    baseline_thread_bytes = crate::thread_allocated_bytes();
                }
                let mut parquet_bytes: Vec<u8> = Vec::new();
                let column = PsrColumn {
                    name: b"id".as_ptr(),
                    name_length: 2,
                    nullable: 0,
                    field_id: -1,
                    data_type: PsrType {
                        physical: 1, // INT32
                        ..Default::default()
                    },
                    schema_json: std::ptr::null(),
                    schema_json_length: 0,
                };
                let options = PsrOptions {
                    compression: 0, // UNCOMPRESSED
                    page_checksum: 1,
                    bloom_filter_enabled: 1,
                    bloom_filter_fpp: 0.05,
                    bloom_filter_ndv: 16,
                    ..Default::default()
                };

                let mut writer: *mut c_void = std::ptr::null_mut();
                let mut error: *mut c_char = std::ptr::null_mut();
                assert_eq!(
                    psr_writer_create(
                        &column,
                        1,
                        &options,
                        b"miri-test".as_ptr(),
                        9,
                        (&mut parquet_bytes as *mut Vec<u8>).cast(),
                        Some(vec_sink),
                        &mut writer,
                        &mut error,
                    ),
                    0
                );
                let mut generation = 0u64;
                assert_eq!(
                    psr_writer_append_row_group(writer, &mut generation, &mut error),
                    0
                );
                let mut col_idx = u32::MAX;
                assert_eq!(
                    psr_writer_next_column(writer, generation, &mut col_idx, &mut error),
                    0
                );
                let values = [10i32, 20i32, 30i32];
                assert_eq!(
                    psr_writer_write_batch(
                        writer,
                        generation,
                        col_idx,
                        values.as_ptr().cast::<u8>(),
                        size_of_val(&values),
                        values.len(),
                        std::ptr::null(),
                        0,
                        std::ptr::null(),
                        &mut error,
                    ),
                    0
                );
                let mut written = 0u64;
                assert_eq!(
                    psr_writer_close_column(
                        writer,
                        generation,
                        col_idx,
                        &mut written,
                        std::ptr::null(),
                        &mut error
                    ),
                    0
                );
                assert_eq!(
                    psr_writer_close_row_group(writer, generation, std::ptr::null(), &mut error),
                    0
                );
                assert_eq!(psr_writer_close(writer, std::ptr::null(), &mut error), 0);
                psr_writer_free(writer);

                // Open via both bytes and callbacks, verify column JSON, Bloom filter, checksums,
                // and out-of-range row group / column index errors on the live reader handle.
                for use_callbacks in [false, true] {
                    let mut reader: *mut c_void = std::ptr::null_mut();
                    let mut meta_ptr: *mut u8 = std::ptr::null_mut();
                    let mut meta_len: usize = 0;
                    let file_len = parquet_bytes.len() as u64;
                    let read_ctx: *mut c_void = std::ptr::addr_of!(parquet_bytes).cast_mut().cast();
                    let status = if use_callbacks {
                        psr_reader_create_from_callbacks(
                            read_ctx,
                            Some(vec_read_at),
                            file_len,
                            std::ptr::null(),
                            0,
                            0,
                            &mut reader,
                            &mut meta_ptr,
                            &mut meta_len,
                            std::ptr::null(),
                            &mut error,
                        )
                    } else {
                        psr_reader_create_from_bytes(
                            parquet_bytes.as_ptr(),
                            parquet_bytes.len(),
                            std::ptr::null(),
                            0,
                            0,
                            &mut reader,
                            &mut meta_ptr,
                            &mut meta_len,
                            std::ptr::null(),
                            &mut error,
                        )
                    };
                    assert_eq!(status, 0);
                    assert!(!reader.is_null());
                    assert!(psr_reader_footer_size(reader) > 0);
                    psr_reader_buffer_free(meta_ptr, meta_len);

                    assert_eq!(psr_reader_set_verify_checksums(reader, 1, &mut error), 0);

                    let mut col_ptr: *mut u8 = std::ptr::null_mut();
                    let mut col_len: usize = 0;
                    assert_eq!(
                        psr_reader_handle_column_json(
                            reader,
                            0,
                            0,
                            &mut col_ptr,
                            &mut col_len,
                            &mut error,
                        ),
                        0
                    );
                    assert!(!col_ptr.is_null() && col_len > 0);
                    psr_reader_buffer_free(col_ptr, col_len);

                    // Out-of-range row_group_index and column_index on reader handle.
                    assert_eq!(
                        psr_reader_handle_column_json(
                            reader,
                            99,
                            0,
                            &mut col_ptr,
                            &mut col_len,
                            &mut error,
                        ),
                        3
                    );
                    psr_error_free(error);
                    assert_eq!(
                        psr_reader_handle_column_json(
                            reader,
                            0,
                            99,
                            &mut col_ptr,
                            &mut col_len,
                            &mut error,
                        ),
                        1
                    );
                    psr_error_free(error);

                    let mut bf_ptr: *mut u8 = std::ptr::null_mut();
                    let mut bf_len: usize = 0;
                    assert_eq!(
                        psr_reader_handle_bloom_filter(
                            reader,
                            0,
                            0,
                            &mut bf_ptr,
                            &mut bf_len,
                            &mut error,
                        ),
                        0
                    );
                    assert!(!bf_ptr.is_null() && bf_len > 0);
                    let mut found = 0u8;
                    assert_eq!(
                        psr_bloom_filter_check(
                            bf_ptr,
                            bf_len,
                            20i32.to_le_bytes().as_ptr(),
                            4,
                            &mut found,
                            &mut error,
                        ),
                        0
                    );
                    assert_eq!(found, 1);
                    psr_reader_buffer_free(bf_ptr, bf_len);

                    // Out-of-range / non-Variant column on psr_reader_handle_variant.
                    let mut var_ptr: *mut u8 = std::ptr::null_mut();
                    let mut var_len: usize = 0;
                    assert_eq!(
                        psr_reader_handle_variant(
                            reader,
                            0,
                            b"id".as_ptr(),
                            2,
                            0,
                            &mut var_ptr,
                            &mut var_len,
                            &mut error,
                        ),
                        1
                    );
                    psr_error_free(error);

                    psr_reader_free(reader);
                }
            }
            assert_eq!(crate::thread_allocated_bytes(), baseline_thread_bytes);
        }
    }
}
