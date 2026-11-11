use std::io::{self, Write};
use std::sync::Arc;

use arrow_array::{
    Array, ArrayRef, Decimal32Array, Decimal64Array, Decimal128Array, RecordBatch, StructArray,
    builder::FixedSizeBinaryBuilder,
};
use arrow_schema::{DataType, Field, FieldRef, Schema};
use bytes::Bytes;
use parquet::arrow::arrow_reader::ParquetRecordBatchReaderBuilder;
use parquet::arrow::arrow_writer::{ArrowWriter, ArrowWriterOptions};
use parquet::encryption::encrypt::FileEncryptionProperties;
use parquet::file::metadata::{KeyValue, ParquetMetaData};
use parquet::file::properties::WriterPropertiesPtr;
use parquet::file::writer::SerializedFileWriter;
use parquet::schema::types::{SchemaDescriptor, Type};

use crate::column_writer::{ColumnWriter, EncodedColumn, EncodedColumnData};
use crate::error::{Error, Result};
use crate::schema::PsrType;
#[cfg(test)]
use crate::writer_properties::ColumnEncoding;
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
        _ => {
            let column = columns
                .next()
                .expect("validated scalar schema has one descriptor per leaf");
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
            .ok_or_else(|| Error::State("expected a struct array for a required group".into()))?;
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

pub(crate) struct ParquetFileWriter {
    file: Option<OutputBackend>,
    schema: Arc<Type>,
    schema_descriptor: SchemaDescriptor,
    column_properties: WriterPropertiesPtr,
    page_indexes: Vec<bool>,
    in_memory_staging: bool,
    encrypted_schema: Option<Arc<Schema>>,
    pub(crate) active: Option<ColumnWriter>,
    chunks: Vec<EncodedColumn>,
    column_bytes: Vec<u64>,
    generation: u64,
    row_group_open: bool,
    faulted: bool,
    column_index: usize,
}

impl ParquetFileWriter {
    #[cfg(test)]
    pub(crate) fn new(
        sink: CallbackSink,
        columns: Vec<ColumnDefinition>,
        compression: u32,
    ) -> Result<Self> {
        Self::with_options(
            sink,
            columns,
            PsrOptions {
                compression,
                ..Default::default()
            },
            "ParquetSharpRust".into(),
        )
    }

    #[cfg(test)]
    pub(crate) fn with_options(
        sink: CallbackSink,
        columns: Vec<ColumnDefinition>,
        options: PsrOptions,
        created_by: String,
    ) -> Result<Self> {
        Self::with_column_options(sink, columns, options, created_by, vec![])
    }

    #[cfg(test)]
    pub(crate) fn with_column_options(
        sink: CallbackSink,
        columns: Vec<ColumnDefinition>,
        options: PsrOptions,
        created_by: String,
        column_options: Vec<ColumnOptions>,
    ) -> Result<Self> {
        Self::with_encoding_options(
            sink,
            columns,
            options,
            created_by,
            column_options,
            0,
            vec![],
        )
    }

    #[cfg(test)]
    pub(crate) fn with_encoding_options(
        sink: CallbackSink,
        columns: Vec<ColumnDefinition>,
        options: PsrOptions,
        created_by: String,
        column_options: Vec<ColumnOptions>,
        default_encoding: u32,
        column_encodings: Vec<ColumnEncoding>,
    ) -> Result<Self> {
        Self::with_advanced_options(
            sink,
            columns,
            options,
            created_by,
            column_options,
            WriterAdvancedOptions {
                default_encoding,
                column_encodings,
                ..Default::default()
            },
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
        if encryption.is_some()
            && descriptor
                .columns()
                .iter()
                .any(|column| column.max_rep_level() > 0)
        {
            return Err(Error::Argument(
                "encrypted repeated columns are not supported".into(),
            ));
        }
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

        Ok(Self {
            file: Some(file),
            schema,
            schema_descriptor,
            column_properties,
            page_indexes,
            in_memory_staging: encryption.is_some(),
            encrypted_schema,
            active: None,
            chunks: Vec::new(),
            column_bytes: Vec::new(),
            generation: 0,
            row_group_open: false,
            faulted: false,
            column_index: 0,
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
            self.active = None;
            self.chunks.clear();
        }
        result
    }

    pub(crate) fn append_row_group(&mut self) -> Result<u64> {
        self.finish_row_group()?;
        self.generation = self
            .generation
            .checked_add(1)
            .ok_or_else(|| Error::State("row group generation overflow".into()))?;
        self.row_group_open = true;
        self.column_index = 0;
        self.column_bytes.clear();
        Ok(self.generation)
    }

    pub(crate) fn next_column(&mut self, generation: u64) -> Result<u32> {
        self.check_generation(generation)?;
        let index = self.chunks.len() + usize::from(self.active.is_some());
        if index >= self.schema_descriptor.num_columns() {
            return Err(Error::State(
                "all columns have already been requested".into(),
            ));
        }
        let descriptor = self.schema_descriptor.column(index);
        let properties = Arc::clone(&self.column_properties);
        if let Some(column) = self.active.take() {
            self.finish_column(column)?;
        }
        self.active = Some(ColumnWriter::new(
            descriptor,
            properties,
            self.in_memory_staging,
        )?);
        self.column_index = index;
        Ok(index as u32)
    }

    pub(crate) fn close_column(&mut self, generation: u64, index: u32) -> Result<u64> {
        if generation != self.generation {
            return Err(Error::State("row group writer is stale".into()));
        }
        let index = index as usize;
        if let Some(&bytes_written) = self.column_bytes.get(index) {
            return Ok(bytes_written);
        }
        self.check_generation(generation)?;
        if index != self.column_index || self.active.is_none() {
            return Err(Error::State("column writer is stale".into()));
        }
        let column = self
            .active
            .take()
            .ok_or_else(|| Error::State("no active column".into()))?;
        self.finish_column(column)?;
        self.column_bytes
            .last()
            .copied()
            .ok_or_else(|| Error::State("column close result is missing".into()))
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
        self.active
            .as_mut()
            .ok_or_else(|| Error::State("no active column".into()))?
            .write_batch(values, nullable.then_some(levels))?;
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
        self.active
            .as_mut()
            .ok_or_else(|| Error::State("no active column".into()))?
            .write_encoded(
                bytes,
                count,
                nullable.then_some(levels),
                repeated.then_some(repetitions),
            )?;
        Ok(())
    }

    pub(crate) fn write_variant(&mut self, generation: u64, bytes: &[u8]) -> Result<u32> {
        self.check_generation(generation)?;
        let first_column_index = self.chunks.len() + usize::from(self.active.is_some());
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
                self.active
                    .as_mut()
                    .ok_or_else(|| Error::State("no active column".into()))?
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

    fn check_batch(&self, generation: u64, index: u32, count: usize, levels: &[i16]) -> Result<()> {
        self.check_generation(generation)?;
        if index as usize != self.column_index || self.active.is_none() {
            return Err(Error::State("column writer is stale".into()));
        }
        let max_definition = self
            .schema_descriptor
            .column(index as usize)
            .max_def_level();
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
        if let Some(column) = self.active.take() {
            self.finish_column(column)?;
        }
        if self.chunks.len() != self.schema_descriptor.num_columns() {
            return Err(Error::State("row group is missing columns".into()));
        }
        let rows = self.chunks[0].result.rows_written;
        if self
            .chunks
            .iter()
            .any(|chunk| chunk.result.rows_written != rows)
        {
            return Err(Error::State("column row counts do not match".into()));
        }
        let chunks = std::mem::take(&mut self.chunks);
        match self
            .file
            .as_mut()
            .ok_or_else(|| Error::State("writer is closed".into()))?
        {
            OutputBackend::Serialized(file) => {
                let mut group = file.next_row_group()?;
                for chunk in chunks {
                    match chunk.data {
                        EncodedColumnData::File(staged) => {
                            group.append_column(staged.as_file(), chunk.result)?
                        }
                        EncodedColumnData::Memory(_) => {
                            return Err(Error::State(
                                "unencrypted output unexpectedly used in-memory staging".into(),
                            ));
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
                    match chunk.data {
                        EncodedColumnData::File(file) => {
                            scratch_group.append_column(file.as_file(), chunk.result)?
                        }
                        EncodedColumnData::Memory(bytes) => {
                            scratch_group.append_column(&bytes, chunk.result)?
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
        self.row_group_open = false;
        Ok(())
    }

    fn finish_column(&mut self, column: ColumnWriter) -> Result<()> {
        let mut encoded = column.close()?;
        if !self.page_indexes[self.chunks.len()] {
            // parquet-rs enables offset indexes globally; suppress both indexes here.
            encoded.result.column_index = None;
            encoded.result.offset_index = None;
        }
        self.column_bytes.push(encoded.result.bytes_written);
        self.chunks.push(encoded);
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
        let metadata = self.finish()?;
        crate::parquet_reader::metadata_snapshot_json(&metadata)
    }

    fn finish(&mut self) -> Result<ParquetMetaData> {
        self.finish_row_group()?;
        let file = self
            .file
            .as_mut()
            .ok_or_else(|| Error::State("writer is closed".into()))?;
        let metadata = match file {
            OutputBackend::Serialized(file) => {
                let metadata = file.finish()?;
                file.inner_mut().enabled = false;
                metadata
            }
            OutputBackend::Encrypted(file) => {
                let metadata = file.finish()?;
                file.inner_mut().enabled = false;
                metadata
            }
        };
        self.file = None;
        Ok(metadata)
    }
}

impl Drop for ParquetFileWriter {
    fn drop(&mut self) {
        // TrackedWrite contains a BufWriter that attempts to flush on drop.
        // Disarm the sink before that can call into managed code on a finalizer.
        if let Some(file) = self.file.as_mut() {
            match file {
                OutputBackend::Serialized(file) => file.inner_mut().enabled = false,
                OutputBackend::Encrypted(file) => file.inner_mut().enabled = false,
            }
        }
    }
}
