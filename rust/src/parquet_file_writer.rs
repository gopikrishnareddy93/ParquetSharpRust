use std::io::{self, Write};
use std::sync::atomic::{AtomicU64, AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};

use arrow_array::{
    Array, ArrayRef, Decimal32Array, Decimal64Array, Decimal128Array, FixedSizeListArray,
    LargeListArray, ListArray, MapArray, RecordBatch, StructArray, builder::FixedSizeBinaryBuilder,
};
use arrow_schema::{DataType, Field, FieldRef, Schema};
use bytes::Bytes;
use parquet::arrow::arrow_reader::ParquetRecordBatchReaderBuilder;
use parquet::arrow::arrow_writer::{
    ArrowColumnChunk, ArrowColumnWriter, ArrowRowGroupWriterFactory, ArrowWriter,
    ArrowWriterOptions, PageKey, PageStore, PageStoreArgs, PageStoreFactory, compute_leaves,
};
use parquet::column::writer::ColumnCloseResult;
use parquet::encryption::encrypt::FileEncryptionProperties;
use parquet::file::metadata::{KeyValue, ParquetMetaData};
use parquet::file::properties::WriterPropertiesPtr;
use parquet::file::writer::SerializedFileWriter;
use parquet::schema::types::{SchemaDescriptor, Type};

use crate::column_writer::{
    ColumnWriter, EncodedColumn, EncodedColumnData, IN_MEMORY_SPILL_THRESHOLD_BYTES,
    MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES,
};
use crate::error::{Error, Result};
use crate::schema::PsrType;
use crate::writer_properties::{ColumnOptions, PsrOptions, WriterAdvancedOptions};

pub type WriteCallback = Option<
    unsafe extern "C" fn(context: *mut std::ffi::c_void, data: *const u8, length: usize) -> i32,
>;

pub(crate) struct CallbackSink {
    pub(crate) context: usize,
    pub(crate) callback: unsafe extern "C" fn(*mut std::ffi::c_void, *const u8, usize) -> i32,
    pub(crate) enabled: bool,
}

impl Write for CallbackSink {
    fn write(&mut self, bytes: &[u8]) -> io::Result<usize> {
        if !self.enabled {
            return Err(io::Error::other("writer output is disabled"));
        }
        if bytes.is_empty() {
            return Ok(0);
        }
        // SAFETY: `self.callback` is a validated non-null `extern "C"` function pointer provided at
        // writer creation, `self.context` is the opaque caller-owned context valid while `self.enabled`
        // is true during synchronous FFI writer calls, and `bytes` is a valid non-empty slice for the
        // duration of the synchronous callback invocation.
        let status =
            unsafe { (self.callback)(self.context as *mut _, bytes.as_ptr(), bytes.len()) };
        if status != 0 {
            return Err(io::Error::other("managed stream callback failed"));
        }
        Ok(bytes.len())
    }

    fn flush(&mut self) -> io::Result<()> {
        Ok(())
    }
}

pub(crate) struct ColumnDefinition {
    pub(crate) name: String,
    pub(crate) nullable: bool,
    pub(crate) field_id: i32,
    pub(crate) data_type: PsrType,
}

enum OutputBackend {
    Serialized(SerializedFileWriter<CallbackSink>),
    Encrypted(ArrowWriter<CallbackSink>),
}

impl OutputBackend {
    fn disable_sink(&mut self) {
        match self {
            Self::Serialized(file) => file.inner_mut().enabled = false,
            Self::Encrypted(file) => file.inner_mut().enabled = false,
        }
    }
}

fn arrow_schema_for(
    schema: Arc<Type>,
    properties: WriterPropertiesPtr,
) -> Result<Arc<arrow_schema::Schema>> {
    let scratch_schema = crate::schema::strip_non_arrow_leaf_annotations(&schema)?;
    let scratch =
        SerializedFileWriter::new(std::io::Cursor::new(Vec::new()), scratch_schema, properties)?
            .into_inner()?;
    let reader = ParquetRecordBatchReaderBuilder::try_new(Bytes::from(scratch.into_inner()))?;
    let descriptor = SchemaDescriptor::new(reader.parquet_schema().root_schema_ptr());
    let mut columns = descriptor.columns().iter();
    let fields = reader
        .schema()
        .fields()
        .iter()
        .map(|field| encrypted_arrow_field(field, &mut columns))
        .collect::<Vec<_>>();
    Ok(Arc::new(Schema::new_with_metadata(
        fields,
        reader.schema().metadata().clone(),
    )))
}

fn encrypted_arrow_field(
    field: &FieldRef,
    columns: &mut std::slice::Iter<'_, Arc<parquet::schema::types::ColumnDescriptor>>,
) -> FieldRef {
    let data_type = match field.data_type() {
        DataType::Struct(fields) => DataType::Struct(
            fields
                .iter()
                .map(|field| encrypted_arrow_field(field, columns))
                .collect(),
        ),
        DataType::List(item) => DataType::List(encrypted_arrow_field(item, columns)),
        DataType::LargeList(item) => DataType::LargeList(encrypted_arrow_field(item, columns)),
        DataType::FixedSizeList(item, size) => {
            DataType::FixedSizeList(encrypted_arrow_field(item, columns), *size)
        }
        DataType::Map(entries, keys_sorted) => {
            DataType::Map(encrypted_arrow_field(entries, columns), *keys_sorted)
        }
        _ => {
            let column = columns
                .next()
                .expect("validated schema has one descriptor per leaf");
            match field.data_type() {
                DataType::Decimal32(_, _)
                | DataType::Decimal64(_, _)
                | DataType::Decimal128(_, _)
                    if column.physical_type() == parquet::basic::Type::FIXED_LEN_BYTE_ARRAY =>
                {
                    // ArrowWriter sizes decimal bytes from precision, ignoring explicit Parquet width.
                    DataType::FixedSizeBinary(column.type_length())
                }
                other => other.clone(),
            }
        }
    };
    Arc::new(field.as_ref().clone().with_data_type(data_type))
}

fn encrypted_array(array: &ArrayRef, field: &Field) -> Result<ArrayRef> {
    if let DataType::Struct(fields) = field.data_type() {
        let values = array
            .as_any()
            .downcast_ref::<StructArray>()
            .ok_or_else(|| Error::State("expected a struct array for a group".into()))?;
        let children = values
            .columns()
            .iter()
            .zip(fields.iter())
            .map(|(array, field)| encrypted_array(array, field))
            .collect::<Result<Vec<_>>>()?;
        return Ok(Arc::new(
            StructArray::try_new(fields.clone(), children, values.nulls().cloned())
                .map_err(|error| Error::Parquet(error.into()))?,
        ));
    }
    if let DataType::List(item_field) = field.data_type() {
        let values = array
            .as_any()
            .downcast_ref::<ListArray>()
            .ok_or_else(|| Error::State("expected a list array".into()))?;
        let child = encrypted_array(values.values(), item_field)?;
        return Ok(Arc::new(
            ListArray::try_new(
                Arc::clone(item_field),
                values.offsets().clone(),
                child,
                values.nulls().cloned(),
            )
            .map_err(|error| Error::Parquet(error.into()))?,
        ));
    }
    if let DataType::LargeList(item_field) = field.data_type() {
        let values = array
            .as_any()
            .downcast_ref::<LargeListArray>()
            .ok_or_else(|| Error::State("expected a large list array".into()))?;
        let child = encrypted_array(values.values(), item_field)?;
        return Ok(Arc::new(
            LargeListArray::try_new(
                Arc::clone(item_field),
                values.offsets().clone(),
                child,
                values.nulls().cloned(),
            )
            .map_err(|error| Error::Parquet(error.into()))?,
        ));
    }
    if let DataType::FixedSizeList(item_field, size) = field.data_type() {
        let values = array
            .as_any()
            .downcast_ref::<FixedSizeListArray>()
            .ok_or_else(|| Error::State("expected a fixed-size list array".into()))?;
        let child = encrypted_array(values.values(), item_field)?;
        return Ok(Arc::new(
            FixedSizeListArray::try_new(
                Arc::clone(item_field),
                *size,
                child,
                values.nulls().cloned(),
            )
            .map_err(|error| Error::Parquet(error.into()))?,
        ));
    }
    if let DataType::Map(entries_field, keys_sorted) = field.data_type() {
        let values = array
            .as_any()
            .downcast_ref::<MapArray>()
            .ok_or_else(|| Error::State("expected a map array".into()))?;
        let DataType::Struct(entry_fields) = entries_field.data_type() else {
            return Err(Error::State(
                "expected a struct field for map entries".into(),
            ));
        };
        let entries_array: ArrayRef = Arc::new(values.entries().clone());
        let converted_entries = encrypted_array(&entries_array, entries_field)?;
        let entries_struct = converted_entries
            .as_any()
            .downcast_ref::<StructArray>()
            .ok_or_else(|| Error::State("expected a struct array for map entries".into()))?
            .clone();
        let _ = entry_fields;
        return Ok(Arc::new(
            MapArray::try_new(
                Arc::clone(entries_field),
                values.offsets().clone(),
                entries_struct,
                values.nulls().cloned(),
                *keys_sorted,
            )
            .map_err(|error| Error::Parquet(error.into()))?,
        ));
    }
    if let DataType::FixedSizeBinary(width) = field.data_type()
        && matches!(
            array.data_type(),
            DataType::Decimal32(_, _) | DataType::Decimal64(_, _) | DataType::Decimal128(_, _)
        )
    {
        let mut builder = FixedSizeBinaryBuilder::with_capacity(array.len(), *width);
        for index in 0..array.len() {
            if array.is_null(index) {
                builder.append_null();
                continue;
            }
            let value = if let Some(values) = array.as_any().downcast_ref::<Decimal128Array>() {
                values.value(index)
            } else if let Some(values) = array.as_any().downcast_ref::<Decimal64Array>() {
                i128::from(values.value(index))
            } else {
                i128::from(
                    array
                        .as_any()
                        .downcast_ref::<Decimal32Array>()
                        .ok_or_else(|| Error::State("expected a supported decimal array".into()))?
                        .value(index),
                )
            };
            let bytes = value.to_be_bytes();
            builder
                .append_value(&bytes[16 - *width as usize..])
                .map_err(|error| Error::Parquet(error.into()))?;
        }
        return Ok(Arc::new(builder.finish()));
    }
    Ok(Arc::clone(array))
}

#[derive(Debug)]
struct SpillingPageStore {
    state: SpillingPageStoreState,
    staged_bytes: Arc<AtomicU64>,
    resident_bytes: Arc<AtomicUsize>,
    row_group_memory_bytes: Arc<AtomicUsize>,
}

#[derive(Debug)]
enum SpillingPageStoreState {
    Memory {
        pages: Vec<Option<Bytes>>,
        allow_spill: bool,
        spill_threshold_bytes: usize,
        row_group_max_memory_bytes: usize,
    },
    Spilled {
        file: tempfile::NamedTempFile,
        end: u64,
        locs: Vec<(u64, usize)>,
    },
}

impl Drop for SpillingPageStore {
    fn drop(&mut self) {
        let resident = self.resident_bytes.swap(0, Ordering::Relaxed);
        if resident > 0 {
            self.row_group_memory_bytes
                .fetch_sub(resident, Ordering::Relaxed);
        }
    }
}

impl PageStore for SpillingPageStore {
    fn put(&mut self, value: Bytes) -> parquet::errors::Result<PageKey> {
        crate::cancellation::check()?;
        self.staged_bytes
            .fetch_add(value.len() as u64, Ordering::Relaxed);
        match &mut self.state {
            SpillingPageStoreState::Memory {
                pages,
                allow_spill,
                spill_threshold_bytes,
                row_group_max_memory_bytes,
            } => {
                let current_resident = self.resident_bytes.load(Ordering::Relaxed);
                let exceeds_column_limit = current_resident
                    .checked_add(value.len())
                    .is_none_or(|total| total > *spill_threshold_bytes);
                let exceeds_row_group_limit = self
                    .row_group_memory_bytes
                    .load(Ordering::Relaxed)
                    .checked_add(value.len())
                    .is_none_or(|total| total > *row_group_max_memory_bytes);
                if *allow_spill && (exceeds_column_limit || exceeds_row_group_limit) {
                    let mut file = tempfile::NamedTempFile::new()?;
                    let mut end = 0u64;
                    let mut locs = Vec::with_capacity(pages.len() + 1);
                    for page in pages.drain(..) {
                        if let Some(bytes) = page {
                            file.write_all(&bytes)?;
                            locs.push((end, bytes.len()));
                            end += bytes.len() as u64;
                        } else {
                            locs.push((0, 0));
                        }
                    }
                    let released = self.resident_bytes.swap(0, Ordering::Relaxed);
                    if released > 0 {
                        self.row_group_memory_bytes
                            .fetch_sub(released, Ordering::Relaxed);
                    }
                    file.write_all(&value)?;
                    let key = PageKey::new(locs.len() as u64);
                    locs.push((end, value.len()));
                    end += value.len() as u64;
                    self.state = SpillingPageStoreState::Spilled { file, end, locs };
                    Ok(key)
                } else {
                    let key = PageKey::new(pages.len() as u64);
                    self.resident_bytes
                        .fetch_add(value.len(), Ordering::Relaxed);
                    self.row_group_memory_bytes
                        .fetch_add(value.len(), Ordering::Relaxed);
                    pages.push(Some(value));
                    Ok(key)
                }
            }
            SpillingPageStoreState::Spilled { file, end, locs } => {
                use std::io::Seek;
                file.seek(std::io::SeekFrom::Start(*end))?;
                file.write_all(&value)?;
                let key = PageKey::new(locs.len() as u64);
                locs.push((*end, value.len()));
                *end += value.len() as u64;
                Ok(key)
            }
        }
    }

    fn take(&mut self, key: PageKey) -> parquet::errors::Result<Bytes> {
        crate::cancellation::check()?;
        match &mut self.state {
            SpillingPageStoreState::Memory { pages, .. } => {
                let bytes = pages
                    .get_mut(key.get() as usize)
                    .and_then(Option::take)
                    .ok_or_else(|| {
                        parquet::errors::ParquetError::General(
                            "missing page in memory page store".into(),
                        )
                    })?;
                self.resident_bytes
                    .fetch_sub(bytes.len(), Ordering::Relaxed);
                self.row_group_memory_bytes
                    .fetch_sub(bytes.len(), Ordering::Relaxed);
                Ok(bytes)
            }
            SpillingPageStoreState::Spilled { file, locs, .. } => {
                use std::io::{Read, Seek};
                let &(offset, len) = locs.get(key.get() as usize).ok_or_else(|| {
                    parquet::errors::ParquetError::General(
                        "missing page in spilled page store".into(),
                    )
                })?;
                let mut buffer = vec![0u8; len];
                file.seek(std::io::SeekFrom::Start(offset))?;
                file.read_exact(&mut buffer)?;
                Ok(Bytes::from(buffer))
            }
        }
    }

    fn memory_size(&self) -> usize {
        self.resident_bytes.load(Ordering::Relaxed)
    }
}

#[derive(Debug)]
struct SharedPageStoreFactoryState {
    allow_spill: bool,
    row_group_memory_bytes: Arc<AtomicUsize>,
    created_handles: Vec<(Arc<AtomicU64>, Arc<AtomicUsize>)>,
}

#[derive(Debug)]
struct SharedPageStoreFactory {
    state: Mutex<SharedPageStoreFactoryState>,
}

impl SharedPageStoreFactory {
    fn new(allow_spill: bool, row_group_memory_bytes: Arc<AtomicUsize>) -> Self {
        Self {
            state: Mutex::new(SharedPageStoreFactoryState {
                allow_spill,
                row_group_memory_bytes,
                created_handles: Vec::new(),
            }),
        }
    }

    fn prepare(&self, row_group_memory_bytes: Arc<AtomicUsize>) -> Result<()> {
        let mut guard = self
            .state
            .lock()
            .map_err(|_| Error::State("page store factory lock poisoned".into()))?;
        guard.row_group_memory_bytes = row_group_memory_bytes;
        guard.created_handles.clear();
        Ok(())
    }

    fn take_handles(&self) -> Result<Vec<(Arc<AtomicU64>, Arc<AtomicUsize>)>> {
        let mut guard = self
            .state
            .lock()
            .map_err(|_| Error::State("page store factory lock poisoned".into()))?;
        Ok(std::mem::take(&mut guard.created_handles))
    }
}

impl PageStoreFactory for SharedPageStoreFactory {
    fn create(&self, _args: &PageStoreArgs<'_>) -> parquet::errors::Result<Box<dyn PageStore>> {
        let mut guard = self.state.lock().map_err(|_| {
            parquet::errors::ParquetError::General("page store factory lock poisoned".into())
        })?;
        let staged_bytes = Arc::new(AtomicU64::new(0));
        let resident_bytes = Arc::new(AtomicUsize::new(0));
        guard
            .created_handles
            .push((Arc::clone(&staged_bytes), Arc::clone(&resident_bytes)));
        Ok(Box::new(SpillingPageStore {
            state: SpillingPageStoreState::Memory {
                pages: Vec::new(),
                allow_spill: guard.allow_spill,
                spill_threshold_bytes: IN_MEMORY_SPILL_THRESHOLD_BYTES,
                row_group_max_memory_bytes: MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES,
            },
            staged_bytes,
            resident_bytes,
            row_group_memory_bytes: Arc::clone(&guard.row_group_memory_bytes),
        }))
    }
}

struct ActiveArrowColumn {
    writer: ArrowColumnWriter,
    rows: u64,
    max_rows: u64,
    staged_bytes: Arc<AtomicU64>,
    resident_bytes: Arc<AtomicUsize>,
}

impl ActiveArrowColumn {
    fn total_bytes_written(&self) -> u64 {
        self.writer.get_estimated_total_bytes() as u64
    }

    fn total_compressed_bytes(&self) -> u64 {
        self.staged_bytes.load(Ordering::Relaxed)
    }

    fn staged_bytes(&self) -> u64 {
        self.staged_bytes.load(Ordering::Relaxed)
    }

    fn staged_uncompressed_bytes(&self) -> u64 {
        self.writer.get_estimated_total_bytes() as u64
    }

    fn estimated_in_progress_bytes(&self) -> u64 {
        self.writer.get_estimated_total_bytes() as u64
    }

    fn estimated_memory_bytes(&self) -> u64 {
        (self.writer.memory_size() + self.resident_bytes.load(Ordering::Relaxed)) as u64
    }
}

struct ClosedArrowColumn {
    chunk: ArrowColumnChunk,
    resident_bytes: Arc<AtomicUsize>,
}

impl ClosedArrowColumn {
    fn rows_written(&self) -> u64 {
        self.chunk.close().rows_written
    }

    fn uncompressed_bytes(&self) -> u64 {
        self.chunk.close().metadata.uncompressed_size().max(0) as u64
    }

    fn compressed_bytes(&self) -> u64 {
        self.chunk.close().bytes_written
    }

    fn estimated_in_progress_bytes(&self) -> u64 {
        self.chunk.close().bytes_written
    }

    fn estimated_memory_bytes(&self) -> u64 {
        self.resident_bytes.load(Ordering::Relaxed) as u64
    }
}

enum FinishedChunk {
    Encoded(EncodedColumn),
    Arrow(ArrowColumnChunk),
}

impl FinishedChunk {
    fn result(&self) -> &ColumnCloseResult {
        match self {
            Self::Encoded(encoded) => &encoded.result,
            Self::Arrow(chunk) => chunk.close(),
        }
    }
}

fn count_parquet_leaves(node: &Type) -> usize {
    if node.is_primitive() {
        1
    } else {
        node.get_fields()
            .iter()
            .map(|child| count_parquet_leaves(child))
            .sum()
    }
}

enum ColumnSlot {
    Unopened,
    Active(Box<ColumnWriter>),
    ActiveArrow(Box<ActiveArrowColumn>),
    Closed(Box<EncodedColumn>),
    ClosedArrow(Box<ClosedArrowColumn>),
}

#[derive(Debug, Clone, Copy, Default)]
pub(crate) struct WriterLiveMetrics {
    pub(crate) in_progress_rows: u64,
    pub(crate) estimated_in_progress_bytes: u64,
    pub(crate) estimated_memory_bytes: u64,
    pub(crate) total_rows_written: u64,
    pub(crate) row_groups_flushed: u64,
    pub(crate) total_uncompressed_bytes: u64,
    pub(crate) total_compressed_bytes: u64,
    pub(crate) peak_estimated_memory_bytes: u64,
}

pub(crate) struct ParquetFileWriter {
    file: Option<OutputBackend>,
    closed_metadata: Option<ParquetMetaData>,
    schema: Arc<Type>,
    schema_descriptor: SchemaDescriptor,
    column_properties: WriterPropertiesPtr,
    page_indexes: Vec<bool>,
    write_page_checksum: bool,
    size_statistics_level: u8,
    max_statistics_size: u64,
    in_memory_staging: bool,
    encrypted_schema: Option<Arc<Schema>>,
    top_level_leaf_ranges: Vec<(usize, usize, Arc<Type>)>,
    arrow_field_factories: Vec<Option<(DataType, bool, ArrowRowGroupWriterFactory)>>,
    page_store_factory: Arc<SharedPageStoreFactory>,
    row_group_memory_bytes: Arc<AtomicUsize>,
    slots: Vec<ColumnSlot>,
    closed_row_group_bytes: std::collections::HashMap<u64, u64>,
    peak_memory_bytes: AtomicU64,
    generation: u64,
    row_group_open: bool,
    faulted: bool,
    column_index: usize,
    current_column: Option<usize>,
}

impl ParquetFileWriter {
    #[cfg(test)]
    pub(crate) fn new(
        sink: CallbackSink,
        columns: Vec<ColumnDefinition>,
        compression: u32,
    ) -> Result<Self> {
        Self::with_advanced_options(
            sink,
            columns,
            PsrOptions {
                compression,
                ..Default::default()
            },
            "ParquetSharpRust".into(),
            vec![],
            WriterAdvancedOptions::default(),
        )
    }

    #[cfg(test)]
    pub(crate) fn with_advanced_options(
        sink: CallbackSink,
        columns: Vec<ColumnDefinition>,
        options: PsrOptions,
        created_by: String,
        column_options: Vec<ColumnOptions>,
        advanced_options: WriterAdvancedOptions,
    ) -> Result<Self> {
        Self::with_advanced_options_and_encryption(
            sink,
            columns,
            options,
            created_by,
            column_options,
            advanced_options,
            None,
        )
    }

    pub(crate) fn with_advanced_options_and_encryption(
        sink: CallbackSink,
        columns: Vec<ColumnDefinition>,
        options: PsrOptions,
        created_by: String,
        column_options: Vec<ColumnOptions>,
        mut advanced_options: WriterAdvancedOptions,
        encryption: Option<Arc<FileEncryptionProperties>>,
    ) -> Result<Self> {
        if columns.is_empty() {
            return Err(Error::Argument(
                "schema must have at least one column".into(),
            ));
        }
        let mut sorted_indices = std::collections::HashSet::new();
        for sorting_column in &advanced_options.sorting_columns {
            if sorting_column.column_idx < 0
                || sorting_column.column_idx as usize >= columns.len()
                || !sorted_indices.insert(sorting_column.column_idx)
            {
                return Err(Error::Argument(
                    "sorting columns must contain unique valid column indices".into(),
                ));
            }
        }
        let schema_json = advanced_options.schema_json.take();
        let schema = crate::schema::writer_schema(&columns, schema_json.as_deref())?;
        let descriptor = SchemaDescriptor::new(Arc::clone(&schema));
        let binary_columns = columns
            .iter()
            .enumerate()
            .filter(|(_, column)| column.data_type.physical == 5)
            .map(|(index, _)| descriptor.column(index).path().string())
            .collect::<Vec<_>>();
        let page_indexes = descriptor
            .columns()
            .iter()
            .map(|column| {
                column_options
                    .iter()
                    .find(|option| option.path == column.path().string())
                    .and_then(|option| option.page_index)
                    .unwrap_or(advanced_options.write_page_index)
            })
            .collect();
        let mut effective_column_options = column_options;
        for column in std::mem::take(&mut advanced_options.column_encodings) {
            if let Some(existing) = effective_column_options
                .iter_mut()
                .find(|option| option.path == column.path)
            {
                existing.encoding = Some(column.encoding);
            } else {
                effective_column_options.push(ColumnOptions {
                    path: column.path,
                    encoding: Some(column.encoding),
                    compression: None,
                    compression_level: None,
                    dictionary: None,
                    statistics: None,
                    page_index: None,
                    bloom_filter: None,
                    bloom_filter_fpp: None,
                    bloom_filter_ndv: None,
                });
            }
        }
        let properties = options.properties_with_advanced_and_encryption(
            created_by.clone(),
            binary_columns.clone(),
            effective_column_options.clone(),
            advanced_options.clone(),
            encryption.clone(),
            Some(&descriptor),
        )?;
        let column_properties = if encryption.is_some() {
            options.properties_with_advanced_and_encryption(
                created_by,
                binary_columns,
                effective_column_options,
                advanced_options,
                None,
                Some(&descriptor),
            )?
        } else {
            Arc::clone(&properties)
        };
        let schema_descriptor = SchemaDescriptor::new(Arc::clone(&schema));
        let mut encrypted_schema = None;
        crate::geospatial::ensure_geo_stats_accumulator_initialized();
        let file = if encryption.is_some() {
            let arrow_schema =
                arrow_schema_for(Arc::clone(&schema), Arc::clone(&column_properties))?;
            encrypted_schema = Some(Arc::clone(&arrow_schema));
            OutputBackend::Encrypted(ArrowWriter::try_new_with_options(
                sink,
                arrow_schema,
                ArrowWriterOptions::new()
                    .with_properties(properties.as_ref().clone())
                    .with_skip_arrow_metadata(true)
                    .with_parquet_schema(SchemaDescriptor::new(Arc::clone(&schema))),
            )?)
        } else {
            let mut file = SerializedFileWriter::new(sink, Arc::clone(&schema), properties)?;
            if let Err(error) = file.flush() {
                file.inner_mut().enabled = false;
                return Err(Error::Parquet(error.into()));
            }
            OutputBackend::Serialized(file)
        };

        let in_memory_staging = encryption.is_some();
        let mut top_level_leaf_ranges = Vec::with_capacity(schema.get_fields().len());
        let mut leaf_cursor = 0usize;
        for top_field in schema.get_fields() {
            let count = count_parquet_leaves(top_field);
            top_level_leaf_ranges.push((leaf_cursor, leaf_cursor + count, Arc::clone(top_field)));
            leaf_cursor += count;
        }
        let mut arrow_field_factories = Vec::with_capacity(top_level_leaf_ranges.len());
        arrow_field_factories.resize_with(top_level_leaf_ranges.len(), || None);
        let row_group_memory_bytes = Arc::new(AtomicUsize::new(0));
        let page_store_factory = Arc::new(SharedPageStoreFactory::new(
            !in_memory_staging,
            Arc::clone(&row_group_memory_bytes),
        ));

        Ok(Self {
            file: Some(file),
            closed_metadata: None,
            schema,
            schema_descriptor,
            column_properties,
            page_indexes,
            write_page_checksum: options.page_checksum != 0,
            size_statistics_level: options.size_statistics_level,
            max_statistics_size: options.max_statistics_size,
            in_memory_staging,
            encrypted_schema,
            top_level_leaf_ranges,
            arrow_field_factories,
            page_store_factory,
            row_group_memory_bytes,
            slots: Vec::new(),
            closed_row_group_bytes: std::collections::HashMap::new(),
            peak_memory_bytes: AtomicU64::new(0),
            generation: 0,
            row_group_open: false,
            faulted: false,
            column_index: 0,
            current_column: None,
        })
    }

    fn usable(&self) -> Result<()> {
        if self.faulted || self.file.is_none() {
            return Err(Error::State("writer is closed or faulted".into()));
        }
        Ok(())
    }

    pub(crate) fn apply<T>(&mut self, operation: impl FnOnce(&mut Self) -> Result<T>) -> Result<T> {
        self.usable()?;
        let result = operation(self);
        if result.is_err() {
            self.faulted = true;
            self.slots.clear();
        }
        result
    }

    pub(crate) fn apply_or_closed<T>(
        &mut self,
        operation: impl FnOnce(&mut Self) -> Result<T>,
    ) -> Result<T> {
        if self.faulted || (self.file.is_none() && self.closed_metadata.is_none()) {
            return Err(Error::State("writer is closed or faulted".into()));
        }
        let result = operation(self);
        if result.is_err() {
            self.faulted = true;
            self.slots.clear();
        }
        result
    }

    pub(crate) fn inspect<T>(&self, operation: impl FnOnce(&Self) -> Result<T>) -> Result<T> {
        if self.faulted {
            return Err(Error::State("writer is closed or faulted".into()));
        }
        operation(self)
    }

    #[cfg(test)]
    pub(crate) fn active_column(&self, index: usize) -> Option<&ColumnWriter> {
        match self.slots.get(index) {
            Some(ColumnSlot::Active(writer)) => Some(writer),
            _ => None,
        }
    }

    fn active_column_mut(&mut self, index: usize) -> Result<&mut ColumnWriter> {
        match self.slots.get_mut(index) {
            Some(ColumnSlot::Active(writer)) => Ok(writer),
            _ => Err(Error::State("no active column".into())),
        }
    }

    fn active_arrow_column_mut(&mut self, index: usize) -> Result<&mut ActiveArrowColumn> {
        match self.slots.get_mut(index) {
            Some(ColumnSlot::ActiveArrow(writer)) => Ok(writer),
            _ => Err(Error::State("no active column".into())),
        }
    }

    fn open_slot(&mut self, index: usize) -> Result<()> {
        let descriptor = self.schema_descriptor.column(index);
        let properties = Arc::clone(&self.column_properties);
        let writer = ColumnWriter::new_with_row_group_budget(
            descriptor,
            properties,
            self.in_memory_staging,
            self.write_page_checksum && !self.in_memory_staging,
            crate::column_writer::IN_MEMORY_SPILL_THRESHOLD_BYTES,
            Arc::clone(&self.row_group_memory_bytes),
            crate::column_writer::MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES,
        )?;
        self.slots[index] = ColumnSlot::Active(Box::new(writer));
        self.record_peak_memory();
        Ok(())
    }

    fn close_slot(&mut self, index: usize) -> Result<u64> {
        match &self.slots[index] {
            ColumnSlot::Closed(encoded) => return Ok(encoded.result.bytes_written),
            ColumnSlot::ClosedArrow(closed) => return Ok(closed.compressed_bytes()),
            ColumnSlot::Unopened => return Err(Error::State("column writer is stale".into())),
            ColumnSlot::Active(_) | ColumnSlot::ActiveArrow(_) => {}
        }
        self.record_peak_memory();
        match std::mem::replace(&mut self.slots[index], ColumnSlot::Unopened) {
            ColumnSlot::Active(writer) => {
                let encoded = self.finish_column(index, *writer)?;
                let bytes_written = encoded.result.bytes_written;
                self.slots[index] = ColumnSlot::Closed(Box::new(encoded));
                self.record_peak_memory();
                Ok(bytes_written)
            }
            ColumnSlot::ActiveArrow(active) => {
                let ActiveArrowColumn {
                    writer,
                    resident_bytes,
                    ..
                } = *active;
                let mut chunk = writer.close()?;
                self.apply_close_result_policies(index, chunk.close_mut())?;
                let bytes_written = chunk.close().bytes_written;
                self.slots[index] = ColumnSlot::ClosedArrow(Box::new(ClosedArrowColumn {
                    chunk,
                    resident_bytes,
                }));
                self.record_peak_memory();
                Ok(bytes_written)
            }
            _ => unreachable!(),
        }
    }

    pub(crate) fn append_row_group(&mut self) -> Result<u64> {
        self.finish_row_group()?;
        self.generation = self
            .generation
            .checked_add(1)
            .ok_or_else(|| Error::State("row group generation overflow".into()))?;
        self.row_group_open = true;
        self.column_index = 0;
        self.current_column = None;
        self.row_group_memory_bytes.store(0, Ordering::Relaxed);
        self.slots = (0..self.schema_descriptor.num_columns())
            .map(|_| ColumnSlot::Unopened)
            .collect();
        Ok(self.generation)
    }

    pub(crate) fn next_column(&mut self, generation: u64) -> Result<u32> {
        self.check_generation(generation)?;
        let index = self.column_index;
        if index >= self.schema_descriptor.num_columns()
            || !matches!(self.slots.get(index), Some(ColumnSlot::Unopened))
        {
            return Err(Error::State(
                "all columns have already been requested".into(),
            ));
        }
        if let Some(current) = self.current_column
            && matches!(
                self.slots.get(current),
                Some(ColumnSlot::Active(_) | ColumnSlot::ActiveArrow(_))
            )
        {
            self.close_slot(current)?;
        }
        self.open_slot(index)?;
        self.current_column = Some(index);
        self.column_index = index + 1;
        Ok(index as u32)
    }

    pub(crate) fn open_column(&mut self, generation: u64, index: u32) -> Result<()> {
        self.check_generation(generation)?;
        let index = index as usize;
        if index >= self.schema_descriptor.num_columns() {
            return Err(Error::Argument("column index is out of range".into()));
        }
        if matches!(self.slots[index], ColumnSlot::Unopened) {
            self.open_slot(index)?;
        }
        self.current_column = Some(index);
        Ok(())
    }

    pub(crate) fn close_column(&mut self, generation: u64, index: u32) -> Result<u64> {
        if generation != self.generation {
            return Err(Error::State("row group writer is stale".into()));
        }
        let index = index as usize;
        match self.slots.get(index) {
            Some(ColumnSlot::Closed(encoded)) => return Ok(encoded.result.bytes_written),
            Some(ColumnSlot::ClosedArrow(closed)) => return Ok(closed.compressed_bytes()),
            _ => {}
        }
        self.check_generation(generation)?;
        if index >= self.slots.len() {
            return Err(Error::State("column writer is stale".into()));
        }
        self.close_slot(index)
    }

    pub(crate) fn row_group_metrics(&self, generation: u64, buffered: bool) -> Result<(u64, u64)> {
        if self.row_group_open && generation == self.generation {
            if buffered {
                let mut bytes_written = 0u64;
                let mut compressed_bytes = 0u64;
                for slot in &self.slots {
                    match slot {
                        ColumnSlot::Unopened => {}
                        ColumnSlot::Active(writer) => {
                            bytes_written += writer.total_bytes_written();
                            compressed_bytes += writer.total_compressed_bytes();
                        }
                        ColumnSlot::ActiveArrow(writer) => {
                            bytes_written += writer.total_bytes_written();
                            compressed_bytes += writer.total_compressed_bytes();
                        }
                        ColumnSlot::Closed(encoded) => {
                            bytes_written += encoded.result.bytes_written;
                        }
                        ColumnSlot::ClosedArrow(closed) => {
                            bytes_written += closed.compressed_bytes();
                        }
                    }
                }
                return Ok((bytes_written, compressed_bytes));
            }
            return match self.current_column.and_then(|index| self.slots.get(index)) {
                None | Some(ColumnSlot::Unopened) => Ok((0, 0)),
                Some(ColumnSlot::Active(writer)) => Ok((
                    writer.total_bytes_written(),
                    writer.total_compressed_bytes(),
                )),
                Some(ColumnSlot::ActiveArrow(writer)) => Ok((
                    writer.total_bytes_written(),
                    writer.total_compressed_bytes(),
                )),
                Some(ColumnSlot::Closed(encoded)) => Ok((encoded.result.bytes_written, 0)),
                Some(ColumnSlot::ClosedArrow(closed)) => Ok((closed.compressed_bytes(), 0)),
            };
        }
        if let Some(&bytes_written) = self.closed_row_group_bytes.get(&generation) {
            return Ok((bytes_written, 0));
        }
        Err(Error::State("row group writer is stale".into()))
    }

    fn current_in_progress_estimates(&self) -> (u64, u64, u64) {
        if !self.row_group_open {
            if let Some(OutputBackend::Encrypted(writer)) = &self.file {
                return (
                    writer.in_progress_rows() as u64,
                    writer.in_progress_size() as u64,
                    writer.memory_size() as u64,
                );
            }
            return (0, 0, 0);
        }
        let mut in_progress_rows = 0u64;
        let mut estimated_in_progress_bytes = 0u64;
        let mut estimated_memory_bytes = 0u64;
        for slot in &self.slots {
            match slot {
                ColumnSlot::Unopened => {}
                ColumnSlot::Active(writer) => {
                    in_progress_rows = in_progress_rows.max(writer.rows_written());
                    estimated_in_progress_bytes = estimated_in_progress_bytes
                        .saturating_add(writer.estimated_in_progress_bytes());
                    estimated_memory_bytes =
                        estimated_memory_bytes.saturating_add(writer.estimated_memory_bytes());
                }
                ColumnSlot::ActiveArrow(writer) => {
                    in_progress_rows = in_progress_rows.max(writer.rows);
                    estimated_in_progress_bytes = estimated_in_progress_bytes
                        .saturating_add(writer.estimated_in_progress_bytes());
                    estimated_memory_bytes =
                        estimated_memory_bytes.saturating_add(writer.estimated_memory_bytes());
                }
                ColumnSlot::Closed(encoded) => {
                    in_progress_rows = in_progress_rows.max(encoded.rows_written());
                    estimated_in_progress_bytes = estimated_in_progress_bytes
                        .saturating_add(encoded.estimated_in_progress_bytes());
                    estimated_memory_bytes =
                        estimated_memory_bytes.saturating_add(encoded.estimated_memory_bytes());
                }
                ColumnSlot::ClosedArrow(closed) => {
                    in_progress_rows = in_progress_rows.max(closed.rows_written());
                    estimated_in_progress_bytes = estimated_in_progress_bytes
                        .saturating_add(closed.estimated_in_progress_bytes());
                    estimated_memory_bytes =
                        estimated_memory_bytes.saturating_add(closed.estimated_memory_bytes());
                }
            }
        }
        if let Some(OutputBackend::Encrypted(writer)) = &self.file {
            in_progress_rows = in_progress_rows.max(writer.in_progress_rows() as u64);
            estimated_in_progress_bytes =
                estimated_in_progress_bytes.saturating_add(writer.in_progress_size() as u64);
            estimated_memory_bytes =
                estimated_memory_bytes.saturating_add(writer.memory_size() as u64);
        }
        (
            in_progress_rows,
            estimated_in_progress_bytes,
            estimated_memory_bytes,
        )
    }

    fn record_peak_memory(&self) -> u64 {
        let (_, _, memory_bytes) = self.current_in_progress_estimates();
        self.peak_memory_bytes
            .fetch_max(memory_bytes, Ordering::Relaxed)
            .max(memory_bytes)
    }

    fn flushed_row_group_totals(&self) -> (u64, u64, u64, u64) {
        let groups = match &self.file {
            Some(OutputBackend::Serialized(writer)) => writer.flushed_row_groups(),
            Some(OutputBackend::Encrypted(writer)) => writer.flushed_row_groups(),
            None => self
                .closed_metadata
                .as_ref()
                .map(|m| m.row_groups())
                .unwrap_or(&[]),
        };
        let row_groups_flushed = groups.len() as u64;
        let mut total_rows = 0u64;
        let mut total_uncompressed = 0u64;
        let mut total_compressed = 0u64;
        for rg in groups {
            total_rows = total_rows.saturating_add(rg.num_rows().max(0) as u64);
            total_uncompressed =
                total_uncompressed.saturating_add(rg.total_byte_size().max(0) as u64);
            total_compressed = total_compressed.saturating_add(rg.compressed_size().max(0) as u64);
        }
        (
            row_groups_flushed,
            total_rows,
            total_uncompressed,
            total_compressed,
        )
    }

    pub(crate) fn live_metrics(&self) -> Result<WriterLiveMetrics> {
        let (in_progress_rows, estimated_in_progress_bytes, estimated_memory_bytes) =
            self.current_in_progress_estimates();
        let peak_estimated_memory_bytes = self
            .peak_memory_bytes
            .fetch_max(estimated_memory_bytes, Ordering::Relaxed)
            .max(estimated_memory_bytes);
        let (row_groups_flushed, flushed_rows, flushed_uncompressed, flushed_compressed) =
            self.flushed_row_group_totals();
        let mut active_uncompressed = 0u64;
        let mut active_compressed = 0u64;
        if self.row_group_open {
            for slot in &self.slots {
                match slot {
                    ColumnSlot::Unopened => {}
                    ColumnSlot::Active(writer) => {
                        active_uncompressed =
                            active_uncompressed.saturating_add(writer.staged_uncompressed_bytes());
                        active_compressed = active_compressed.saturating_add(writer.staged_bytes());
                    }
                    ColumnSlot::ActiveArrow(writer) => {
                        active_uncompressed =
                            active_uncompressed.saturating_add(writer.staged_uncompressed_bytes());
                        active_compressed = active_compressed.saturating_add(writer.staged_bytes());
                    }
                    ColumnSlot::Closed(encoded) => {
                        active_uncompressed =
                            active_uncompressed.saturating_add(encoded.uncompressed_bytes());
                        active_compressed =
                            active_compressed.saturating_add(encoded.compressed_bytes());
                    }
                    ColumnSlot::ClosedArrow(closed) => {
                        active_uncompressed =
                            active_uncompressed.saturating_add(closed.uncompressed_bytes());
                        active_compressed =
                            active_compressed.saturating_add(closed.compressed_bytes());
                    }
                }
            }
        }
        Ok(WriterLiveMetrics {
            in_progress_rows,
            estimated_in_progress_bytes,
            estimated_memory_bytes,
            total_rows_written: flushed_rows.saturating_add(in_progress_rows),
            row_groups_flushed,
            total_uncompressed_bytes: flushed_uncompressed.saturating_add(active_uncompressed),
            total_compressed_bytes: flushed_compressed.saturating_add(active_compressed),
            peak_estimated_memory_bytes,
        })
    }

    pub(crate) fn row_group_live_metrics(&self, generation: u64) -> Result<(u64, u64, u64)> {
        if self.row_group_open && generation == self.generation {
            let (rows, bytes, mem) = self.current_in_progress_estimates();
            self.peak_memory_bytes.fetch_max(mem, Ordering::Relaxed);
            return Ok((rows, bytes, mem));
        }
        if self.closed_row_group_bytes.contains_key(&generation) {
            return Ok((0, 0, 0));
        }
        Err(Error::State("row group writer is stale".into()))
    }

    pub(crate) fn close_row_group(&mut self, generation: u64) -> Result<()> {
        if generation != self.generation {
            return Err(Error::State("row group writer is stale".into()));
        }
        self.finish_row_group()
    }

    #[cfg(test)]
    pub(crate) fn write_batch(
        &mut self,
        generation: u64,
        index: u32,
        values: &[i32],
        levels: &[i16],
    ) -> Result<()> {
        self.check_batch(generation, index, values.len(), levels)?;
        let nullable = self
            .schema_descriptor
            .column(index as usize)
            .max_def_level()
            > 0;
        self.active_column_mut(index as usize)?
            .write_batch(values, nullable.then_some(levels))?;
        self.record_peak_memory();
        Ok(())
    }

    pub(crate) fn write_encoded(
        &mut self,
        generation: u64,
        index: u32,
        bytes: &[u8],
        count: usize,
        levels: &[i16],
    ) -> Result<()> {
        self.write_encoded_levels(generation, index, bytes, count, levels, &[])
    }

    pub(crate) fn write_encoded_levels(
        &mut self,
        generation: u64,
        index: u32,
        bytes: &[u8],
        count: usize,
        levels: &[i16],
        repetitions: &[i16],
    ) -> Result<()> {
        self.check_batch(generation, index, count, levels)?;
        let descriptor = self.schema_descriptor.column(index as usize);
        let nullable = descriptor.max_def_level() > 0;
        let repeated = descriptor.max_rep_level() > 0;
        if repeated {
            if repetitions.len() != levels.len()
                || repetitions.first().is_some_and(|&level| level != 0)
                || repetitions
                    .iter()
                    .any(|&level| level < 0 || level > descriptor.max_rep_level())
            {
                return Err(Error::Argument(
                    "invalid repetition levels; batches must start at a row boundary".into(),
                ));
            }
            let mut thresholds = Vec::new();
            let mut definition = 0;
            let mut node = self.schema_descriptor.root_schema();
            for name in descriptor.path().parts() {
                node = node
                    .get_fields()
                    .iter()
                    .find(|field| field.name() == name)
                    .ok_or_else(|| {
                        Error::Argument("column path is not present in schema".into())
                    })?;
                let repetition = node.get_basic_info().repetition();
                if repetition != parquet::basic::Repetition::REQUIRED {
                    definition += 1;
                }
                if repetition == parquet::basic::Repetition::REPEATED {
                    thresholds.push(definition);
                }
            }
            for position in 1..repetitions.len() {
                let repetition = repetitions[position];
                if repetition > 0 {
                    let threshold = thresholds[repetition as usize - 1];
                    if levels[position - 1] < threshold || levels[position] < threshold {
                        return Err(Error::Argument(
                            "repetition level continues an undefined collection".into(),
                        ));
                    }
                }
            }
        } else if !repetitions.is_empty() {
            return Err(Error::Argument(
                "non-repeated columns cannot have repetition levels".into(),
            ));
        }
        self.active_column_mut(index as usize)?.write_encoded(
            bytes,
            count,
            nullable.then_some(levels),
            repeated.then_some(repetitions),
        )?;
        self.record_peak_memory();
        Ok(())
    }

    pub(crate) fn write_variant(&mut self, generation: u64, bytes: &[u8]) -> Result<u32> {
        self.check_generation(generation)?;
        let first_column_index = self.column_index;
        if first_column_index >= self.schema_descriptor.num_columns() {
            return Err(Error::State(
                "all columns have already been requested".into(),
            ));
        }
        let location = crate::variant::find_variant_group(&self.schema, first_column_index)?;
        let (num_rows, scratch_reader) = crate::variant::encode_variant_columns_to_scratch(
            &location,
            Arc::clone(&self.column_properties),
            bytes,
        )?;

        if let Some(reader) = scratch_reader {
            use parquet::file::reader::FileReader;
            let row_group = reader.get_row_group(0)?;
            for local_idx in 0..location.column_count {
                let col_idx = self.next_column(generation)?;
                let descriptor = self.schema_descriptor.column(col_idx as usize);
                let col_reader = row_group.get_column_reader(local_idx)?;
                self.active_column_mut(col_idx as usize)?
                    .write_from_reader(
                        col_reader,
                        num_rows as u64,
                        descriptor.max_def_level() > 0,
                        descriptor.max_rep_level() > 0,
                    )?;
                self.close_column(generation, col_idx)?;
            }
        } else {
            for _ in 0..location.column_count {
                let col_idx = self.next_column(generation)?;
                self.close_column(generation, col_idx)?;
            }
        }

        Ok(location.column_count as u32)
    }

    pub(crate) fn write_arrow_column(
        &mut self,
        generation: u64,
        first_column_index: usize,
        field: &Field,
        array: &ArrayRef,
    ) -> Result<(u32, u64)> {
        self.check_generation(generation)?;
        if !field.is_nullable() && array.null_count() > 0 {
            return Err(Error::Argument(
                "required column cannot contain null values".into(),
            ));
        }
        let top_idx = self
            .top_level_leaf_ranges
            .iter()
            .position(|&(start, _, _)| start == first_column_index)
            .ok_or_else(|| Error::Argument("column index is out of range".into()))?;
        let (expected_start, expected_end, _) = self.top_level_leaf_ranges[top_idx];
        let leaves = compute_leaves(field, array)?;
        let leaf_count = leaves.len();
        if expected_start + leaf_count != expected_end {
            return Err(Error::Argument(
                "Arrow field leaf count does not match Parquet schema".into(),
            ));
        }

        if matches!(
            self.slots.get(first_column_index),
            Some(ColumnSlot::Unopened)
        ) {
            if self.slots[expected_start..expected_end]
                .iter()
                .any(|slot| !matches!(slot, ColumnSlot::Unopened))
            {
                return Err(Error::State("column writer is stale".into()));
            }
            let needs_rebuild = match &self.arrow_field_factories[top_idx] {
                Some((cached_type, cached_nullable, _)) => {
                    cached_type != field.data_type() || *cached_nullable != field.is_nullable()
                }
                None => true,
            };
            if needs_rebuild {
                let top_parquet_type = Arc::clone(&self.top_level_leaf_ranges[top_idx].2);
                let sub_root = Arc::new(
                    Type::group_type_builder(self.schema.name())
                        .with_fields(vec![top_parquet_type])
                        .build()?,
                );
                let sub_arrow_schema = Arc::new(Schema::new(vec![field.clone()]));
                let temp_file_writer = SerializedFileWriter::new(
                    io::sink(),
                    sub_root,
                    Arc::clone(&self.column_properties),
                )?;
                let factory =
                    ArrowRowGroupWriterFactory::try_new(&temp_file_writer, sub_arrow_schema)?
                        .with_page_store_factory(
                            Arc::clone(&self.page_store_factory) as Arc<dyn PageStoreFactory>
                        );
                self.arrow_field_factories[top_idx] =
                    Some((field.data_type().clone(), field.is_nullable(), factory));
            }
            self.page_store_factory
                .prepare(Arc::clone(&self.row_group_memory_bytes))?;
            let (_, _, factory) = self.arrow_field_factories[top_idx]
                .as_ref()
                .ok_or_else(|| Error::State("arrow field factory missing".into()))?;
            let writers = factory.create_column_writers(0)?;
            let handles = self.page_store_factory.take_handles()?;
            if writers.len() != leaf_count || handles.len() != leaf_count {
                return Err(Error::State(
                    "Arrow column writer count does not match leaf count".into(),
                ));
            }
            let max_rows = self
                .column_properties
                .max_row_group_row_count()
                .unwrap_or(usize::MAX) as u64;
            for ((offset, writer), (staged_bytes, resident_bytes)) in
                writers.into_iter().enumerate().zip(handles)
            {
                self.slots[expected_start + offset] =
                    ColumnSlot::ActiveArrow(Box::new(ActiveArrowColumn {
                        writer,
                        rows: 0,
                        max_rows,
                        staged_bytes,
                        resident_bytes,
                    }));
            }
            if self.column_index == expected_start {
                self.column_index = expected_end;
            }
        }

        let batch_rows = array.len() as u64;
        for col_index in expected_start..expected_end {
            let active = self.active_arrow_column_mut(col_index)?;
            if active
                .rows
                .checked_add(batch_rows)
                .is_none_or(|total| total > active.max_rows)
            {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "maximum row group length exceeded".into(),
                )));
            }
        }
        for (offset, leaf) in leaves.into_iter().enumerate() {
            crate::cancellation::check()?;
            let active = self.active_arrow_column_mut(expected_start + offset)?;
            active.writer.write(&leaf)?;
            active.rows += batch_rows;
        }
        self.current_column = Some(expected_end - 1);
        self.record_peak_memory();
        Ok((leaf_count as u32, batch_rows))
    }

    fn check_batch(&self, generation: u64, index: u32, count: usize, levels: &[i16]) -> Result<()> {
        self.check_generation(generation)?;
        let index = index as usize;
        if !matches!(self.slots.get(index), Some(ColumnSlot::Active(_))) {
            return Err(Error::State("column writer is stale".into()));
        }
        let max_definition = self.schema_descriptor.column(index).max_def_level();
        if max_definition > 0 {
            if levels
                .iter()
                .any(|&level| level < 0 || level > max_definition)
                || levels
                    .iter()
                    .filter(|&&level| level == max_definition)
                    .count()
                    != count
            {
                return Err(Error::Argument(
                    "definition levels do not match physical values".into(),
                ));
            }
        } else if !levels.is_empty() {
            return Err(Error::Argument(
                "required column cannot have definition levels".into(),
            ));
        }
        Ok(())
    }

    fn check_generation(&self, generation: u64) -> Result<()> {
        if !self.row_group_open || generation != self.generation {
            return Err(Error::State("row group writer is stale".into()));
        }
        Ok(())
    }

    fn finish_row_group(&mut self) -> Result<()> {
        if !self.row_group_open {
            return Ok(());
        }
        if self.slots.len() != self.schema_descriptor.num_columns()
            || self
                .slots
                .iter()
                .any(|slot| matches!(slot, ColumnSlot::Unopened))
        {
            return Err(Error::State("row group is missing columns".into()));
        }
        for index in 0..self.slots.len() {
            crate::cancellation::check()?;
            if matches!(
                self.slots[index],
                ColumnSlot::Active(_) | ColumnSlot::ActiveArrow(_)
            ) {
                self.close_slot(index)?;
            }
        }
        self.record_peak_memory();
        let mut chunks = Vec::with_capacity(self.slots.len());
        for slot in std::mem::take(&mut self.slots) {
            match slot {
                ColumnSlot::Closed(chunk) => chunks.push(FinishedChunk::Encoded(*chunk)),
                ColumnSlot::ClosedArrow(closed) => chunks.push(FinishedChunk::Arrow(closed.chunk)),
                _ => return Err(Error::State("row group is missing columns".into())),
            }
        }
        let rows = chunks[0].result().rows_written;
        if chunks
            .iter()
            .any(|chunk| chunk.result().rows_written != rows)
        {
            return Err(Error::State("column row counts do not match".into()));
        }
        let total_bytes: u64 = chunks
            .iter()
            .map(|chunk| chunk.result().bytes_written)
            .sum();
        match self
            .file
            .as_mut()
            .ok_or_else(|| Error::State("writer is closed".into()))?
        {
            OutputBackend::Serialized(file) => {
                let mut group = file.next_row_group()?;
                for chunk in chunks {
                    crate::cancellation::check()?;
                    match chunk {
                        FinishedChunk::Encoded(chunk) => match chunk.data {
                            EncodedColumnData::File(staged) => {
                                group.append_column(staged.as_file(), chunk.result)?
                            }
                            EncodedColumnData::Memory(bytes) => {
                                group.append_column(&bytes, chunk.result)?
                            }
                        },
                        FinishedChunk::Arrow(chunk) => {
                            chunk.append_to_row_group(&mut group)?;
                        }
                    }
                }
                group.close()?;
            }
            OutputBackend::Encrypted(file) => {
                if rows == 0 {
                    return Err(Error::Argument(
                        "Encrypted output does not support empty row groups".into(),
                    ));
                }
                let arrow_schema = self
                    .encrypted_schema
                    .as_ref()
                    .ok_or_else(|| Error::State("encrypted writer schema is missing".into()))?;
                let mut scratch_writer = SerializedFileWriter::new(
                    std::io::Cursor::new(Vec::new()),
                    Arc::clone(&self.schema),
                    Arc::clone(&self.column_properties),
                )?;
                let mut scratch_group = scratch_writer.next_row_group()?;
                for chunk in chunks {
                    crate::cancellation::check()?;
                    match chunk {
                        FinishedChunk::Encoded(chunk) => match chunk.data {
                            EncodedColumnData::File(file) => {
                                scratch_group.append_column(file.as_file(), chunk.result)?
                            }
                            EncodedColumnData::Memory(bytes) => {
                                scratch_group.append_column(&bytes, chunk.result)?
                            }
                        },
                        FinishedChunk::Arrow(chunk) => {
                            chunk.append_to_row_group(&mut scratch_group)?;
                        }
                    }
                }
                scratch_group.close()?;
                let scratch_file = scratch_writer.into_inner()?;
                let scratch_reader_schema = Arc::new(SchemaDescriptor::new(
                    crate::schema::strip_non_arrow_leaf_annotations(&self.schema)?,
                ));
                let batches = ParquetRecordBatchReaderBuilder::try_new_with_options(
                    Bytes::from(scratch_file.into_inner()),
                    parquet::arrow::arrow_reader::ArrowReaderOptions::new()
                        .with_skip_arrow_metadata(true)
                        .with_parquet_schema(scratch_reader_schema),
                )?
                .build()?;
                for batch in batches {
                    crate::cancellation::check()?;
                    let batch = batch.map_err(|error| Error::Parquet(error.into()))?;
                    let arrays = batch
                        .columns()
                        .iter()
                        .zip(arrow_schema.fields().iter())
                        .map(|(array, field)| encrypted_array(array, field))
                        .collect::<Result<Vec<_>>>()?;
                    let batch = RecordBatch::try_new(Arc::clone(arrow_schema), arrays)
                        .map_err(|error| Error::Parquet(error.into()))?;
                    file.write(&batch)?;
                }
                file.flush()?;
            }
        }
        self.closed_row_group_bytes
            .insert(self.generation, total_bytes);
        self.row_group_open = false;
        Ok(())
    }

    fn finish_column(&self, index: usize, column: ColumnWriter) -> Result<EncodedColumn> {
        let mut encoded = column.close()?;
        self.apply_close_result_policies(index, &mut encoded.result)?;
        Ok(encoded)
    }

    fn apply_close_result_policies(
        &self,
        index: usize,
        result: &mut ColumnCloseResult,
    ) -> Result<()> {
        if !self.page_indexes[index] {
            // parquet-rs enables offset indexes globally; suppress both indexes here.
            result.column_index = None;
            result.offset_index = None;
        }
        if self.max_statistics_size == 0
            && let Some(stats) = result.metadata.statistics().cloned()
        {
            use parquet::file::statistics::{Statistics as FStats, ValueStatistics};
            let stripped = match stats {
                FStats::ByteArray(s) => Some(FStats::ByteArray(
                    ValueStatistics::new(None, None, s.distinct_count(), s.null_count_opt(), false)
                        .with_min_is_exact(false)
                        .with_max_is_exact(false),
                )),
                FStats::FixedLenByteArray(s) => Some(FStats::FixedLenByteArray(
                    ValueStatistics::new(None, None, s.distinct_count(), s.null_count_opt(), false)
                        .with_nan_count(s.nan_count_opt())
                        .with_min_is_exact(false)
                        .with_max_is_exact(false),
                )),
                _ => None,
            };
            if let Some(stripped) = stripped {
                result.metadata = result
                    .metadata
                    .clone()
                    .into_builder()
                    .set_statistics(stripped)
                    .build()?;
            }
        }
        if self.size_statistics_level == 0 {
            result.metadata = result
                .metadata
                .clone()
                .into_builder()
                .set_unencoded_byte_array_data_bytes(None)
                .set_repetition_level_histogram(None)
                .set_definition_level_histogram(None)
                .build()?;
        }
        if self.size_statistics_level < 2 {
            if let Some(ref mut offset_index) = result.offset_index {
                offset_index.unencoded_byte_array_data_bytes = None;
            }
            if let Some(column_index) = result.column_index.take() {
                result.column_index = Some(strip_column_index_histograms(column_index)?);
            }
        }
        Ok(())
    }

    pub(crate) fn metadata(&mut self, key: String, value: String) -> Result<()> {
        match self
            .file
            .as_mut()
            .ok_or_else(|| Error::State("writer is closed".into()))?
        {
            OutputBackend::Serialized(file) => {
                file.append_key_value_metadata(KeyValue::new(key, Some(value)))
            }
            OutputBackend::Encrypted(file) => {
                file.append_key_value_metadata(KeyValue::new(key, Some(value)))
            }
        }
        Ok(())
    }

    pub(crate) fn close(&mut self) -> Result<()> {
        self.finish().map(|_| ())
    }

    pub(crate) fn close_with_metadata(&mut self) -> Result<Vec<u8>> {
        if self.file.is_none()
            && !self.faulted
            && let Some(metadata) = self.closed_metadata.as_ref()
        {
            return crate::parquet_reader::metadata_snapshot_json(metadata);
        }
        let metadata = self.finish()?;
        crate::parquet_reader::metadata_snapshot_json(&metadata)
    }

    fn finish(&mut self) -> Result<ParquetMetaData> {
        self.finish_row_group()?;
        crate::cancellation::check()?;
        let file = self
            .file
            .as_mut()
            .ok_or_else(|| Error::State("writer is closed".into()))?;
        let mut metadata = match file {
            OutputBackend::Serialized(file) => file.finish()?,
            OutputBackend::Encrypted(file) => file.finish()?,
        };
        if self.size_statistics_level == 0 {
            let mut builder = metadata.into_builder();
            let row_groups = builder
                .take_row_groups()
                .into_iter()
                .map(|rg| {
                    let columns = rg
                        .columns()
                        .iter()
                        .cloned()
                        .map(|col| {
                            col.into_builder()
                                .set_unencoded_byte_array_data_bytes(None)
                                .set_repetition_level_histogram(None)
                                .set_definition_level_histogram(None)
                                .build()
                        })
                        .collect::<std::result::Result<Vec<_>, _>>()?;
                    rg.into_builder().set_column_metadata(columns).build()
                })
                .collect::<std::result::Result<Vec<_>, _>>()?;
            for rg in row_groups {
                builder = builder.add_row_group(rg);
            }
            metadata = builder.build();
        }
        file.disable_sink();
        self.file = None;
        self.closed_metadata = Some(metadata.clone());
        Ok(metadata)
    }
}

fn strip_column_index_histograms(
    column_index: parquet::file::page_index::column_index::ColumnIndexMetaData,
) -> Result<parquet::file::page_index::column_index::ColumnIndexMetaData> {
    use parquet::data_type::AsBytes;
    use parquet::file::metadata::ColumnIndexBuilder;
    use parquet::file::page_index::column_index::ColumnIndexMetaData;

    let column_type = match &column_index {
        ColumnIndexMetaData::BOOLEAN(_) => parquet::basic::Type::BOOLEAN,
        ColumnIndexMetaData::INT32(_) => parquet::basic::Type::INT32,
        ColumnIndexMetaData::INT64(_) => parquet::basic::Type::INT64,
        ColumnIndexMetaData::INT96(_) => parquet::basic::Type::INT96,
        ColumnIndexMetaData::FLOAT(_) => parquet::basic::Type::FLOAT,
        ColumnIndexMetaData::DOUBLE(_) => parquet::basic::Type::DOUBLE,
        ColumnIndexMetaData::BYTE_ARRAY(_) => parquet::basic::Type::BYTE_ARRAY,
        ColumnIndexMetaData::FIXED_LEN_BYTE_ARRAY(_) => parquet::basic::Type::FIXED_LEN_BYTE_ARRAY,
    };
    let mut builder = ColumnIndexBuilder::new(column_type);
    if let Some(order) = column_index.get_boundary_order() {
        builder.set_boundary_order(order);
    }
    let num_pages = column_index.num_pages() as usize;
    for page_idx in 0..num_pages {
        let null_page = column_index.is_null_page(page_idx);
        let null_count = column_index.null_count(page_idx).unwrap_or(0);
        let nan_count = column_index.nan_count(page_idx);
        let (min_bytes, max_bytes) = match &column_index {
            ColumnIndexMetaData::BOOLEAN(idx) => (
                idx.min_value(page_idx)
                    .map(|v| vec![u8::from(*v)])
                    .unwrap_or_default(),
                idx.max_value(page_idx)
                    .map(|v| vec![u8::from(*v)])
                    .unwrap_or_default(),
            ),
            ColumnIndexMetaData::INT32(idx) => (
                idx.min_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
                idx.max_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
            ),
            ColumnIndexMetaData::INT64(idx) => (
                idx.min_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
                idx.max_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
            ),
            ColumnIndexMetaData::INT96(idx) => (
                idx.min_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
                idx.max_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
            ),
            ColumnIndexMetaData::FLOAT(idx) => (
                idx.min_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
                idx.max_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
            ),
            ColumnIndexMetaData::DOUBLE(idx) => (
                idx.min_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
                idx.max_value(page_idx)
                    .map(|v| v.as_bytes().to_vec())
                    .unwrap_or_default(),
            ),
            ColumnIndexMetaData::BYTE_ARRAY(idx)
            | ColumnIndexMetaData::FIXED_LEN_BYTE_ARRAY(idx) => (
                idx.min_value(page_idx)
                    .map(|v| v.to_vec())
                    .unwrap_or_default(),
                idx.max_value(page_idx)
                    .map(|v| v.to_vec())
                    .unwrap_or_default(),
            ),
        };
        builder.append(null_page, min_bytes, max_bytes, null_count, nan_count);
    }
    Ok(builder.build()?)
}

impl Drop for ParquetFileWriter {
    fn drop(&mut self) {
        // TrackedWrite contains a BufWriter that attempts to flush on drop.
        // Disarm the sink before that can call into managed code on a finalizer.
        if let Some(file) = self.file.as_mut() {
            file.disable_sink();
        }
    }
}
