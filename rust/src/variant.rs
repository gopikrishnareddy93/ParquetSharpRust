use std::io::Cursor;
use std::sync::Arc;

use arrow_array::builder::{BooleanBufferBuilder, FixedSizeBinaryBuilder};
use arrow_array::{
    Array, ArrayRef, Decimal32Array, Decimal64Array, Decimal128Array, ListArray, RecordBatch,
    StructArray, new_null_array,
};
use arrow_schema::{DataType, Field, FieldRef, Schema};
use bytes::Bytes;
use parquet::arrow::ProjectionMask;
use parquet::arrow::arrow_reader::{ArrowReaderOptions, ParquetRecordBatchReaderBuilder};
use parquet::arrow::arrow_writer::{ArrowWriter, ArrowWriterOptions};
use parquet::basic::{
    ConvertedType, IntType, LogicalType, Repetition, TimeType, TimeUnit, TimestampType,
    Type as PhysicalType,
};
use parquet::encryption::decrypt::FileDecryptionProperties;
use parquet::file::properties::WriterPropertiesPtr;
use parquet::file::reader::SerializedFileReader;
use parquet::file::writer::SerializedFileWriter;
use parquet::schema::types::{SchemaDescriptor, Type, TypePtr};
use parquet_variant::{Variant, VariantBuilder};
use parquet_variant_compute::{VariantArray, VariantArrayBuilder, shred_variant, unshred_variant};
use parquet_variant_json::{JsonToVariant, VariantToJson};

use crate::error::{Error, Result};

pub(crate) struct VariantGroupLocation {
    pub(crate) variant_node: TypePtr,
    pub(crate) ancestor_groups: Vec<TypePtr>,
    pub(crate) first_column_index: usize,
    pub(crate) column_count: usize,
}

pub(crate) fn variant_from_json(json_utf8: &[u8]) -> Result<Vec<u8>> {
    let json_str = std::str::from_utf8(json_utf8)
        .map_err(|e| Error::Argument(format!("invalid UTF-8 JSON string: {e}")))?;
    if json_str.trim().is_empty() {
        return Err(Error::Argument("JSON string must not be empty".into()));
    }
    let mut builder = VariantBuilder::new();
    builder
        .append_json(json_str)
        .map_err(|e| Error::Argument(format!("invalid JSON for Variant: {e}")))?;
    let (metadata, value) = builder.finish();
    let meta_len = u32::try_from(metadata.len())
        .map_err(|_| Error::Argument("Variant metadata exceeds u32 length".into()))?;
    let val_len = u32::try_from(value.len())
        .map_err(|_| Error::Argument("Variant value exceeds u32 length".into()))?;
    let mut out = Vec::with_capacity(8 + metadata.len() + value.len());
    out.extend_from_slice(&meta_len.to_le_bytes());
    out.extend_from_slice(&metadata);
    out.extend_from_slice(&val_len.to_le_bytes());
    out.extend_from_slice(&value);
    Ok(out)
}

pub(crate) fn variant_to_json(metadata: &[u8], value: &[u8]) -> Result<Vec<u8>> {
    let variant = Variant::try_new(metadata, value)
        .and_then(Variant::with_full_validation)
        .map_err(|e| Error::Argument(format!("invalid Variant binary: {e}")))?;
    let json = variant
        .to_json_string()
        .map_err(|e| Error::Argument(format!("failed to convert Variant to JSON: {e}")))?;
    Ok(json.into_bytes())
}

pub(crate) fn variant_validate(metadata: &[u8], value: &[u8]) -> Result<()> {
    Variant::try_new(metadata, value)
        .and_then(Variant::with_full_validation)
        .map_err(|e| Error::Argument(format!("invalid Variant binary: {e}")))?;
    Ok(())
}

pub(crate) fn count_leaves(node: &Type) -> usize {
    if node.is_primitive() {
        1
    } else {
        node.get_fields().iter().map(|f| count_leaves(f)).sum()
    }
}

pub(crate) fn find_variant_group(
    root_schema: &TypePtr,
    target_first_column_index: usize,
) -> Result<VariantGroupLocation> {
    let mut current_leaf_index = 0;
    let mut ancestors = Vec::new();
    for field in root_schema.get_fields() {
        if let Some(found) = find_variant_group_in_node(
            field,
            &mut ancestors,
            &mut current_leaf_index,
            target_first_column_index,
        )? {
            return Ok(found);
        }
    }
    Err(Error::Argument(format!(
        "column index {target_first_column_index} is not the start of a Variant group"
    )))
}

fn find_variant_group_in_node(
    node: &TypePtr,
    ancestors: &mut Vec<TypePtr>,
    current_leaf_index: &mut usize,
    target_first_column_index: usize,
) -> Result<Option<VariantGroupLocation>> {
    if let Some(LogicalType::Variant(vt)) = node.get_basic_info().logical_type_ref() {
        let leaf_count = count_leaves(node);
        if *current_leaf_index == target_first_column_index {
            crate::schema::validate_variant_group_node(node)?;
            if vt.specification_version.unwrap_or(1) != 1 {
                return Err(Error::Argument(format!(
                    "unsupported Variant specification version: {}",
                    vt.specification_version.unwrap_or(1)
                )));
            }
            if ancestors.iter().any(|ancestor| {
                ancestor.get_basic_info().repetition() == Repetition::REPEATED
                    || matches!(
                        ancestor.get_basic_info().logical_type_ref(),
                        Some(LogicalType::List | LogicalType::Map)
                    )
                    || matches!(
                        ancestor.get_basic_info().converted_type(),
                        ConvertedType::LIST | ConvertedType::MAP | ConvertedType::MAP_KEY_VALUE
                    )
            }) {
                return Err(Error::Argument(
                    "Variant groups inside repeated LIST or MAP ancestors are not supported by ReadVariant/WriteVariant".into(),
                ));
            }
            return Ok(Some(VariantGroupLocation {
                variant_node: Arc::clone(node),
                ancestor_groups: ancestors.clone(),
                first_column_index: *current_leaf_index,
                column_count: leaf_count,
            }));
        }
        *current_leaf_index += leaf_count;
        return Ok(None);
    }

    if node.is_primitive() {
        *current_leaf_index += 1;
        return Ok(None);
    }

    ancestors.push(Arc::clone(node));
    for child in node.get_fields() {
        if let Some(found) = find_variant_group_in_node(
            child,
            ancestors,
            current_leaf_index,
            target_first_column_index,
        )? {
            return Ok(Some(found));
        }
    }
    ancestors.pop();
    Ok(None)
}

pub(crate) fn resolve_variant_first_column_index(
    root_schema: &TypePtr,
    column_path: &[u8],
    mode: i32,
) -> Result<usize> {
    if column_path.is_empty() {
        if mode >= 0 {
            return Ok(mode as usize);
        }
        return Err(Error::Argument(
            "Variant column path must not be empty".into(),
        ));
    }
    let path_str = std::str::from_utf8(column_path)
        .map_err(|e| Error::Argument(format!("invalid UTF-8 Variant column path: {e}")))?;
    if path_str.is_empty() {
        return Err(Error::Argument(
            "Variant column path must not be empty".into(),
        ));
    }
    let mut current_leaf_index = 0usize;
    let mut current_path = Vec::new();
    for field in root_schema.get_fields() {
        if let Some(found) =
            find_variant_index_by_path(field, &mut current_path, &mut current_leaf_index, path_str)
        {
            return Ok(found);
        }
    }
    if let Ok(index) = path_str.parse::<usize>() {
        return Ok(index);
    }
    Err(Error::Argument(format!(
        "Variant column '{path_str}' was not found in schema"
    )))
}

fn find_variant_index_by_path(
    node: &TypePtr,
    current_path: &mut Vec<String>,
    current_leaf_index: &mut usize,
    target_path: &str,
) -> Option<usize> {
    current_path.push(node.name().to_owned());
    let joined = current_path.join(".");
    let matches_target = joined == target_path || node.name() == target_path;
    if node
        .get_basic_info()
        .logical_type_ref()
        .is_some_and(|lt| matches!(lt, LogicalType::Variant(_)))
    {
        let leaf_count = count_leaves(node);
        let first_idx = *current_leaf_index;
        *current_leaf_index += leaf_count;
        current_path.pop();
        if matches_target {
            return Some(first_idx);
        }
        return None;
    }
    if node.is_primitive() {
        let first_idx = *current_leaf_index;
        *current_leaf_index += 1;
        current_path.pop();
        if joined == target_path {
            return Some(first_idx);
        }
        return None;
    }
    for child in node.get_fields() {
        if let Some(found) =
            find_variant_index_by_path(child, current_path, current_leaf_index, target_path)
        {
            current_path.pop();
            return Some(found);
        }
    }
    current_path.pop();
    None
}

#[cfg(test)]
pub(crate) fn read_variant(
    data: &[u8],
    row_group_index: usize,
    first_column_index: usize,
    decryption: Option<Arc<FileDecryptionProperties>>,
) -> Result<Vec<u8>> {
    read_variant_with_options(data, row_group_index, first_column_index, decryption, false)
}

pub(crate) fn read_variant_with_options(
    data: &[u8],
    row_group_index: usize,
    first_column_index: usize,
    decryption: Option<Arc<FileDecryptionProperties>>,
    verify_checksums: bool,
) -> Result<Vec<u8>> {
    crate::parquet_reader::validate_input(data)?;
    let source = crate::parquet_reader::ReaderSource::Bytes(crate::parquet_reader::BytesSource(
        Bytes::copy_from_slice(data),
    ));
    read_variant_from_source(
        source,
        row_group_index,
        first_column_index,
        decryption,
        verify_checksums,
    )
}

pub(crate) fn read_variant_from_source(
    source: crate::parquet_reader::ReaderSource,
    row_group_index: usize,
    first_column_index: usize,
    decryption: Option<Arc<FileDecryptionProperties>>,
    verify_checksums: bool,
) -> Result<Vec<u8>> {
    read_variant_from_source_with_limits(
        source,
        row_group_index,
        first_column_index,
        decryption,
        verify_checksums,
        0,
        0,
    )
}

pub(crate) fn read_variant_from_source_with_limits(
    source: crate::parquet_reader::ReaderSource,
    row_group_index: usize,
    first_column_index: usize,
    decryption: Option<Arc<FileDecryptionProperties>>,
    verify_checksums: bool,
    container_limit: u32,
    string_limit: u32,
) -> Result<Vec<u8>> {
    let options = ArrowReaderOptions::new().with_skip_arrow_metadata(true);
    let options = if let Some(decryption) = decryption {
        options.with_file_decryption_properties(decryption)
    } else {
        options
    };

    let builder = ParquetRecordBatchReaderBuilder::try_new_with_options(source.clone(), options)?;
    if row_group_index >= builder.metadata().num_row_groups() {
        return Err(Error::Argument("row group index is out of range".into()));
    }

    let root_schema = builder.parquet_schema().root_schema_ptr();
    let location = find_variant_group(&root_schema, first_column_index)?;
    if verify_checksums {
        for col_idx in
            location.first_column_index..location.first_column_index + location.column_count
        {
            crate::parquet_reader::verify_column_chunk_page_crcs_with_limits(
                &source,
                builder.metadata(),
                row_group_index,
                col_idx,
                container_limit,
                string_limit,
            )?;
        }
    }
    let row_count = usize::try_from(builder.metadata().row_group(row_group_index).num_rows())
        .map_err(|_| Error::Argument("row group row count is negative or too large".into()))?;
    let total_rows_u32 = u32::try_from(row_count)
        .map_err(|_| Error::Argument("row group row count exceeds u32".into()))?;

    let mut out = Vec::new();
    out.extend_from_slice(&total_rows_u32.to_le_bytes());
    if row_count == 0 {
        return Ok(out);
    }

    let leaf_indices: Vec<usize> = (location.first_column_index
        ..location.first_column_index + location.column_count)
        .collect();
    let mask = ProjectionMask::leaves(builder.parquet_schema(), leaf_indices);
    let reader = builder
        .with_row_groups(vec![row_group_index])
        .with_projection(mask)
        .with_batch_size(row_count.clamp(1, 1024))
        .build()?;

    let mut written_rows = 0usize;
    for batch in reader {
        let batch = batch.map_err(|e| Error::Parquet(e.into()))?;
        if batch.num_columns() != 1 {
            return Err(Error::State(
                "expected projected Variant columns to form a single root struct column".into(),
            ));
        }
        let mut current_array: &dyn Array = batch.column(0).as_ref();
        let mut ancestor_structs = Vec::with_capacity(location.ancestor_groups.len());
        for _ in &location.ancestor_groups {
            let group = current_array
                .as_any()
                .downcast_ref::<StructArray>()
                .ok_or_else(|| {
                    Error::State("expected a StructArray for Variant ancestor group".into())
                })?;
            if group.num_columns() != 1 {
                return Err(Error::State(
                    "expected projected Variant ancestor group to contain a single child".into(),
                ));
            }
            ancestor_structs.push(group);
            current_array = group.column(0).as_ref();
        }

        let variant_struct = current_array
            .as_any()
            .downcast_ref::<StructArray>()
            .ok_or_else(|| Error::State("expected a StructArray for Variant group".into()))?;

        let effective_struct = if ancestor_structs.iter().any(|g| g.null_count() > 0) {
            let mut valid_builder = BooleanBufferBuilder::new(variant_struct.len());
            for row in 0..variant_struct.len() {
                let is_null =
                    ancestor_structs.iter().any(|g| g.is_null(row)) || variant_struct.is_null(row);
                valid_builder.append(!is_null);
            }
            StructArray::try_new(
                variant_struct.fields().clone(),
                variant_struct.columns().to_vec(),
                Some(valid_builder.finish().into()),
            )
            .map_err(|e| Error::Parquet(e.into()))?
        } else {
            variant_struct.clone()
        };

        let variant_array = VariantArray::try_new(&effective_struct)
            .map_err(|e| Error::Argument(format!("invalid Variant column structure: {e}")))?;
        let unshredded = unshred_variant(&variant_array)
            .map_err(|e| Error::Argument(format!("failed to unshred Variant column: {e}")))?;
        let metadata_cast = arrow_cast::cast(unshredded.metadata_column(), &DataType::Binary)
            .map_err(|e| Error::Parquet(e.into()))?;
        let value_cast = arrow_cast::cast(unshredded.value_column(), &DataType::Binary)
            .map_err(|e| Error::Parquet(e.into()))?;
        let metadata_col = metadata_cast
            .as_any()
            .downcast_ref::<arrow_array::BinaryArray>()
            .ok_or_else(|| Error::State("expected BinaryArray for Variant metadata".into()))?;
        let value_col = value_cast
            .as_any()
            .downcast_ref::<arrow_array::BinaryArray>()
            .ok_or_else(|| Error::State("expected BinaryArray for Variant value".into()))?;

        for row in 0..unshredded.len() {
            if unshredded.is_null(row) {
                out.push(0);
            } else {
                let metadata = metadata_col.value(row);
                let value = value_col.value(row);
                Variant::try_new(metadata, value)
                    .and_then(Variant::with_full_validation)
                    .map_err(|e| {
                        Error::Argument(format!("corrupt Variant value at row {row}: {e}"))
                    })?;
                let meta_len = u32::try_from(metadata.len())
                    .map_err(|_| Error::Argument("Variant metadata exceeds u32 length".into()))?;
                let val_len = u32::try_from(value.len())
                    .map_err(|_| Error::Argument("Variant value exceeds u32 length".into()))?;
                out.push(1);
                out.extend_from_slice(&meta_len.to_le_bytes());
                out.extend_from_slice(metadata);
                out.extend_from_slice(&val_len.to_le_bytes());
                out.extend_from_slice(value);
            }
            written_rows += 1;
        }
    }

    if written_rows != row_count {
        return Err(Error::State(
            "Variant reader row count did not match row group metadata".into(),
        ));
    }
    Ok(out)
}

type RawVariantSlice<'a> = (&'a [u8], &'a [u8]);

fn decode_variant_batch(bytes: &[u8]) -> Result<Vec<Option<RawVariantSlice<'_>>>> {
    if bytes.len() < 4 {
        return Err(Error::Argument(
            "Variant batch buffer is missing row count".into(),
        ));
    }
    let row_count = u32::from_le_bytes(bytes[0..4].try_into().unwrap()) as usize;
    let mut offset = 4usize;
    if row_count > bytes.len() - offset {
        return Err(Error::Argument(
            "Variant batch row count exceeds buffer length".into(),
        ));
    }
    let mut rows = Vec::with_capacity(row_count);
    for _ in 0..row_count {
        if offset >= bytes.len() {
            return Err(Error::Argument("truncated Variant batch buffer".into()));
        }
        let flag = bytes[offset];
        offset += 1;
        match flag {
            0 => rows.push(None),
            1 => {
                if bytes.len() - offset < 4 {
                    return Err(Error::Argument("truncated Variant metadata length".into()));
                }
                let meta_len =
                    u32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap()) as usize;
                offset += 4;
                if bytes.len() - offset < meta_len {
                    return Err(Error::Argument("truncated Variant metadata bytes".into()));
                }
                let metadata = &bytes[offset..offset + meta_len];
                offset += meta_len;

                if bytes.len() - offset < 4 {
                    return Err(Error::Argument("truncated Variant value length".into()));
                }
                let val_len =
                    u32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap()) as usize;
                offset += 4;
                if bytes.len() - offset < val_len {
                    return Err(Error::Argument("truncated Variant value bytes".into()));
                }
                let value = &bytes[offset..offset + val_len];
                offset += val_len;

                Variant::try_new(metadata, value)
                    .and_then(Variant::with_full_validation)
                    .map_err(|e| Error::Argument(format!("invalid Variant binary: {e}")))?;
                rows.push(Some((metadata, value)));
            }
            _ => {
                return Err(Error::Argument(
                    "invalid Variant validity flag in batch buffer".into(),
                ));
            }
        }
    }
    if offset != bytes.len() {
        return Err(Error::Argument(
            "trailing bytes in Variant batch buffer".into(),
        ));
    }
    Ok(rows)
}

pub(crate) fn encode_variant_columns_to_scratch(
    location: &VariantGroupLocation,
    properties: WriterPropertiesPtr,
    encoded_batch: &[u8],
) -> Result<(usize, Option<SerializedFileReader<Bytes>>)> {
    let rows = decode_variant_batch(encoded_batch)?;
    let has_nulls = rows.iter().any(|r| r.is_none());
    let variant_nullable =
        location.variant_node.get_basic_info().repetition() == Repetition::OPTIONAL;
    let ancestor_optional_count = location
        .ancestor_groups
        .iter()
        .filter(|g| g.get_basic_info().repetition() == Repetition::OPTIONAL)
        .count();

    if ancestor_optional_count > 1 || (ancestor_optional_count == 1 && variant_nullable) {
        return Err(Error::Argument(
            "WriteVariant does not support disambiguating multiple optional group levels above Variant".into(),
        ));
    }
    let can_accept_nulls = variant_nullable || ancestor_optional_count == 1;
    if has_nulls && !can_accept_nulls {
        return Err(Error::Argument(format!(
            "Variant group '{}' is required and cannot contain null values",
            location.variant_node.name()
        )));
    }

    if rows.is_empty() {
        return Ok((0, None));
    }

    let mut builder = VariantArrayBuilder::new(rows.len());
    for row in &rows {
        match row {
            Some((metadata, value)) => {
                let v = Variant::try_new(metadata, value)
                    .map_err(|e| Error::Argument(format!("invalid Variant binary: {e}")))?;
                builder.append_variant(v);
            }
            None => builder.append_null(),
        }
    }
    let variant_array = builder.build();

    let typed_value_node = location
        .variant_node
        .get_fields()
        .iter()
        .find(|f| f.name() == "typed_value");
    let raw_struct: StructArray = if let Some(typed_value_node) = typed_value_node {
        let shredding_type = parquet_type_to_shredding_arrow_type(typed_value_node)?;
        shred_variant(&variant_array, &shredding_type)
            .map_err(|e| Error::Argument(format!("failed to shred Variant column: {e}")))?
            .into()
    } else {
        variant_array.into()
    };

    // Build mini Parquet schema wrapping variant_node in any ancestor groups
    let mut mini_node = Arc::clone(&location.variant_node);
    for ancestor in location.ancestor_groups.iter().rev() {
        let info = ancestor.get_basic_info();
        let mut group_builder = Type::group_type_builder(ancestor.name())
            .with_logical_type(info.logical_type_ref().cloned())
            .with_converted_type(info.converted_type())
            .with_id(info.has_id().then(|| info.id()))
            .with_fields(vec![mini_node]);
        if info.has_repetition() {
            group_builder = group_builder.with_repetition(info.repetition());
        }
        mini_node = Arc::new(group_builder.build()?);
    }
    let mini_schema = Arc::new(
        Type::group_type_builder("schema")
            .with_fields(vec![mini_node])
            .build()?,
    );

    let arrow_schema = mini_arrow_schema(Arc::clone(&mini_schema), Arc::clone(&properties))?;
    let top_field = &arrow_schema.fields()[0];

    // Descend target Arrow fields to the Variant struct field
    let mut variant_target_field = Arc::clone(top_field);
    for _ in &location.ancestor_groups {
        let DataType::Struct(fields) = variant_target_field.data_type() else {
            return Err(Error::State(
                "expected Struct Arrow field for Variant ancestor group".into(),
            ));
        };
        variant_target_field = Arc::clone(&fields[0]);
    }

    let top_nulls = raw_struct.nulls().cloned();
    let aligned_variant = align_variant_struct(&raw_struct, &variant_target_field)?;

    // Wrap aligned_variant in any ancestor StructArrays
    let mut current_array = aligned_variant;
    let mut field_chain = Vec::with_capacity(location.ancestor_groups.len());
    let mut f = Arc::clone(top_field);
    for _ in &location.ancestor_groups {
        field_chain.push(Arc::clone(&f));
        let DataType::Struct(fields) = f.data_type() else {
            unreachable!();
        };
        f = Arc::clone(&fields[0]);
    }
    for ancestor_field in field_chain.into_iter().rev() {
        let DataType::Struct(children) = ancestor_field.data_type() else {
            unreachable!();
        };
        let nulls = if ancestor_field.is_nullable() {
            top_nulls.clone()
        } else {
            None
        };
        current_array = Arc::new(
            StructArray::try_new(children.clone(), vec![current_array], nulls)
                .map_err(|e| Error::Parquet(e.into()))?,
        );
    }

    let batch = RecordBatch::try_new(Arc::clone(&arrow_schema), vec![current_array])
        .map_err(|e| Error::Parquet(e.into()))?;

    let mut scratch_buf = Cursor::new(Vec::new());
    let mut arrow_writer = ArrowWriter::try_new_with_options(
        &mut scratch_buf,
        arrow_schema,
        ArrowWriterOptions::new()
            .with_properties(properties.as_ref().clone())
            .with_skip_arrow_metadata(true)
            .with_parquet_schema(SchemaDescriptor::new(mini_schema)),
    )?;
    arrow_writer.write(&batch)?;
    arrow_writer.close()?;

    let reader = SerializedFileReader::new(Bytes::from(scratch_buf.into_inner()))?;
    Ok((rows.len(), Some(reader)))
}

fn mini_arrow_schema(schema: Arc<Type>, properties: WriterPropertiesPtr) -> Result<Arc<Schema>> {
    let scratch =
        SerializedFileWriter::new(Cursor::new(Vec::new()), Arc::clone(&schema), properties)?
            .into_inner()?;
    let reader = ParquetRecordBatchReaderBuilder::try_new(Bytes::from(scratch.into_inner()))?;
    let descriptor = SchemaDescriptor::new(reader.parquet_schema().root_schema_ptr());
    let mut columns = descriptor.columns().iter();
    let fields = reader
        .schema()
        .fields()
        .iter()
        .map(|field| adjust_arrow_field(field, &mut columns))
        .collect::<Vec<_>>();
    Ok(Arc::new(Schema::new(fields)))
}

fn adjust_arrow_field(
    field: &FieldRef,
    columns: &mut std::slice::Iter<'_, Arc<parquet::schema::types::ColumnDescriptor>>,
) -> FieldRef {
    let data_type = match field.data_type() {
        DataType::Struct(fields) => DataType::Struct(
            fields
                .iter()
                .map(|child| adjust_arrow_field(child, columns))
                .collect(),
        ),
        DataType::List(elem_field) => DataType::List(adjust_arrow_field(elem_field, columns)),
        _ => {
            let column = columns
                .next()
                .expect("Variant schema has one column descriptor per primitive leaf");
            match field.data_type() {
                DataType::Decimal32(_, _)
                | DataType::Decimal64(_, _)
                | DataType::Decimal128(_, _)
                    if column.physical_type() == PhysicalType::FIXED_LEN_BYTE_ARRAY =>
                {
                    DataType::FixedSizeBinary(column.type_length())
                }
                other => other.clone(),
            }
        }
    };
    Arc::new(field.as_ref().clone().with_data_type(data_type))
}

fn align_variant_struct(struct_array: &StructArray, target_field: &Field) -> Result<ArrayRef> {
    let DataType::Struct(target_fields) = target_field.data_type() else {
        return Err(Error::State(
            "expected DataType::Struct for Variant group node".into(),
        ));
    };

    // If the target schema omits 'value', verify that no non-null row fell back to 'value'
    if !target_fields.iter().any(|f| f.name() == "value")
        && let Some(value_col) = struct_array.column_by_name("value")
    {
        for row in 0..struct_array.len() {
            if !struct_array.is_null(row) && !value_col.is_null(row) {
                return Err(Error::Argument(format!(
                    "Variant value at row {row} could not be shredded into '{}' and schema omits fallback 'value' field",
                    target_field.name()
                )));
            }
        }
    }

    let mut aligned_children = Vec::with_capacity(target_fields.len());
    let has_target_typed_value = target_fields.iter().any(|f| f.name() == "typed_value");
    for child_field in target_fields {
        let aligned_child = if child_field.name() == "value"
            && !has_target_typed_value
            && let Some(typed_col) = struct_array.column_by_name("typed_value")
        {
            let merged = merge_untyped_bool_into_value(
                struct_array.column_by_name("value"),
                typed_col,
                child_field.data_type(),
            )?;
            if !child_field.is_nullable() && merged.nulls().is_some() {
                strip_null_buffer(&merged)?
            } else {
                merged
            }
        } else if let Some(existing_col) = struct_array.column_by_name(child_field.name()) {
            align_variant_child(existing_col, child_field)?
        } else if child_field.name() == "value" {
            let null_arr = new_null_array(child_field.data_type(), struct_array.len());
            if child_field.is_nullable() {
                null_arr
            } else {
                strip_null_buffer(&null_arr)?
            }
        } else {
            return Err(Error::State(format!(
                "missing expected Variant field '{}' in shredded StructArray",
                child_field.name()
            )));
        };
        aligned_children.push(aligned_child);
    }

    let nulls = if target_field.is_nullable() {
        struct_array.nulls().cloned()
    } else {
        None
    };

    Ok(Arc::new(
        StructArray::try_new(target_fields.clone(), aligned_children, nulls)
            .map_err(|e| Error::Parquet(e.into()))?,
    ))
}

fn align_variant_child(array: &ArrayRef, target_field: &Field) -> Result<ArrayRef> {
    let aligned = match target_field.data_type() {
        DataType::Struct(_) => {
            let child_struct = array
                .as_any()
                .downcast_ref::<StructArray>()
                .ok_or_else(|| {
                    Error::State("expected StructArray for Variant child group".into())
                })?;
            return align_variant_struct(child_struct, target_field);
        }
        DataType::List(target_elem_field) => {
            let list_array = array.as_any().downcast_ref::<ListArray>().ok_or_else(|| {
                Error::State("expected ListArray for shredded Variant LIST".into())
            })?;
            let elem_struct = list_array
                .values()
                .as_any()
                .downcast_ref::<StructArray>()
                .ok_or_else(|| {
                    Error::State("expected StructArray for shredded Variant LIST element".into())
                })?;
            let aligned_elem = align_variant_struct(elem_struct, target_elem_field)?;
            let nulls = if target_field.is_nullable() {
                list_array.nulls().cloned()
            } else {
                None
            };
            return Ok(Arc::new(
                ListArray::try_new(
                    Arc::clone(target_elem_field),
                    list_array.offsets().clone(),
                    aligned_elem,
                    nulls,
                )
                .map_err(|e| Error::Parquet(e.into()))?,
            ));
        }
        DataType::FixedSizeBinary(width)
            if matches!(
                array.data_type(),
                DataType::Decimal32(_, _) | DataType::Decimal64(_, _) | DataType::Decimal128(_, _)
            ) =>
        {
            decimal_to_fixed_size_binary(array, *width)?
        }
        target_dt if array.data_type() != target_dt => {
            arrow_cast::cast(array, target_dt).map_err(|e| Error::Parquet(e.into()))?
        }
        _ => Arc::clone(array),
    };

    if !target_field.is_nullable() && aligned.nulls().is_some() {
        strip_null_buffer(&aligned)
    } else {
        Ok(aligned)
    }
}

fn strip_null_buffer(array: &ArrayRef) -> Result<ArrayRef> {
    let data = array
        .to_data()
        .into_builder()
        .nulls(None)
        .build()
        .map_err(|e| Error::Parquet(e.into()))?;
    Ok(arrow_array::make_array(data))
}

fn merge_untyped_bool_into_value(
    value_col: Option<&ArrayRef>,
    typed_bool_col: &ArrayRef,
    target_type: &DataType,
) -> Result<ArrayRef> {
    let bools = typed_bool_col
        .as_any()
        .downcast_ref::<arrow_array::BooleanArray>()
        .ok_or_else(|| Error::State("expected BooleanArray for untyped shredded field".into()))?;
    let existing_bin = value_col
        .map(|col| arrow_cast::cast(col, &DataType::Binary))
        .transpose()
        .map_err(|e| Error::Parquet(e.into()))?;
    let existing_bin = existing_bin
        .as_ref()
        .and_then(|col| col.as_any().downcast_ref::<arrow_array::BinaryArray>());

    let mut true_builder = VariantBuilder::new();
    true_builder.append_value(Variant::BooleanTrue);
    let (_, true_bytes) = true_builder.finish();

    let mut false_builder = VariantBuilder::new();
    false_builder.append_value(Variant::BooleanFalse);
    let (_, false_bytes) = false_builder.finish();

    let mut builder =
        arrow_array::builder::BinaryBuilder::with_capacity(bools.len(), bools.len() * 8);
    for i in 0..bools.len() {
        if !bools.is_null(i) {
            builder.append_value(if bools.value(i) {
                &true_bytes
            } else {
                &false_bytes
            });
        } else if let Some(bin) = existing_bin
            && !bin.is_null(i)
        {
            builder.append_value(bin.value(i));
        } else {
            builder.append_null();
        }
    }
    let merged: ArrayRef = Arc::new(builder.finish());
    if merged.data_type() != target_type {
        arrow_cast::cast(&merged, target_type).map_err(|e| Error::Parquet(e.into()))
    } else {
        Ok(merged)
    }
}

fn decimal_to_fixed_size_binary(array: &ArrayRef, width: i32) -> Result<ArrayRef> {
    let mut builder = FixedSizeBinaryBuilder::with_capacity(array.len(), width);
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
            .append_value(&bytes[16 - width as usize..])
            .map_err(|e| Error::Parquet(e.into()))?;
    }
    Ok(Arc::new(builder.finish()))
}

fn parquet_type_to_shredding_arrow_type(typed_value_node: &TypePtr) -> Result<DataType> {
    let info = typed_value_node.get_basic_info();
    if typed_value_node.is_primitive() {
        let (precision, scale, type_length) = match typed_value_node.as_ref() {
            Type::PrimitiveType {
                precision,
                scale,
                type_length,
                ..
            } => (*precision, *scale, *type_length),
            _ => (-1, -1, -1),
        };
        match (
            typed_value_node.get_physical_type(),
            info.logical_type_ref(),
            info.converted_type(),
        ) {
            (PhysicalType::BOOLEAN, None, ConvertedType::NONE) => Ok(DataType::Boolean),
            (
                PhysicalType::INT32,
                Some(LogicalType::Integer(IntType {
                    bit_width: 8,
                    is_signed: true,
                })),
                _,
            )
            | (PhysicalType::INT32, None, ConvertedType::INT_8) => Ok(DataType::Int8),
            (
                PhysicalType::INT32,
                Some(LogicalType::Integer(IntType {
                    bit_width: 16,
                    is_signed: true,
                })),
                _,
            )
            | (PhysicalType::INT32, None, ConvertedType::INT_16) => Ok(DataType::Int16),
            (
                PhysicalType::INT32,
                Some(LogicalType::Integer(IntType {
                    bit_width: 32,
                    is_signed: true,
                })),
                _,
            )
            | (PhysicalType::INT32, None, ConvertedType::NONE | ConvertedType::INT_32) => {
                Ok(DataType::Int32)
            }
            (PhysicalType::INT32, Some(LogicalType::Date), _)
            | (PhysicalType::INT32, None, ConvertedType::DATE) => Ok(DataType::Date32),
            (PhysicalType::INT32, Some(LogicalType::Decimal(d)), _) => {
                Ok(DataType::Decimal32(d.precision as u8, d.scale as i8))
            }
            (PhysicalType::INT32, None, ConvertedType::DECIMAL) => {
                Ok(DataType::Decimal32(precision as u8, scale as i8))
            }
            (
                PhysicalType::INT64,
                Some(LogicalType::Integer(IntType {
                    bit_width: 64,
                    is_signed: true,
                })),
                _,
            )
            | (PhysicalType::INT64, None, ConvertedType::NONE | ConvertedType::INT_64) => {
                Ok(DataType::Int64)
            }
            (PhysicalType::INT64, Some(LogicalType::Decimal(d)), _) => {
                Ok(DataType::Decimal64(d.precision as u8, d.scale as i8))
            }
            (PhysicalType::INT64, None, ConvertedType::DECIMAL) => {
                Ok(DataType::Decimal64(precision as u8, scale as i8))
            }
            (
                PhysicalType::INT64,
                Some(LogicalType::Time(TimeType {
                    unit: TimeUnit::MICROS,
                    is_adjusted_to_u_t_c: false,
                })),
                _,
            )
            | (PhysicalType::INT64, None, ConvertedType::TIME_MICROS) => {
                Ok(DataType::Time64(arrow_schema::TimeUnit::Microsecond))
            }
            (
                PhysicalType::INT64,
                Some(LogicalType::Timestamp(TimestampType {
                    unit,
                    is_adjusted_to_u_t_c,
                })),
                _,
            ) => {
                let arrow_unit = match unit {
                    TimeUnit::MICROS => arrow_schema::TimeUnit::Microsecond,
                    TimeUnit::NANOS => arrow_schema::TimeUnit::Nanosecond,
                    TimeUnit::MILLIS => {
                        return Err(Error::Argument(
                            "Variant shredding does not support millisecond timestamps".into(),
                        ));
                    }
                };
                let tz = is_adjusted_to_u_t_c.then(|| Arc::from("+00:00"));
                Ok(DataType::Timestamp(arrow_unit, tz))
            }
            (PhysicalType::INT64, None, ConvertedType::TIMESTAMP_MICROS) => Ok(
                DataType::Timestamp(arrow_schema::TimeUnit::Microsecond, None),
            ),
            (PhysicalType::FLOAT, None, ConvertedType::NONE) => Ok(DataType::Float32),
            (PhysicalType::DOUBLE, None, ConvertedType::NONE) => Ok(DataType::Float64),
            (PhysicalType::BYTE_ARRAY, Some(LogicalType::String), _)
            | (PhysicalType::BYTE_ARRAY, None, ConvertedType::UTF8) => Ok(DataType::Utf8),
            (PhysicalType::BYTE_ARRAY, None, ConvertedType::NONE) => Ok(DataType::Binary),
            (PhysicalType::FIXED_LEN_BYTE_ARRAY, Some(LogicalType::Uuid), _)
                if type_length == 16 =>
            {
                Ok(DataType::FixedSizeBinary(16))
            }
            (PhysicalType::FIXED_LEN_BYTE_ARRAY, Some(LogicalType::Decimal(d)), _) => {
                Ok(DataType::Decimal128(d.precision as u8, d.scale as i8))
            }
            (PhysicalType::FIXED_LEN_BYTE_ARRAY, None, ConvertedType::DECIMAL) => {
                Ok(DataType::Decimal128(precision as u8, scale as i8))
            }
            _ => Err(Error::Argument(format!(
                "unsupported primitive type for Variant shredding on '{}'",
                typed_value_node.name()
            ))),
        }
    } else if matches!(info.logical_type_ref(), Some(LogicalType::List))
        || (info.logical_type_ref().is_none() && info.converted_type() == ConvertedType::LIST)
    {
        let repeated = &typed_value_node.get_fields()[0];
        let element = &repeated.get_fields()[0];
        let elem_dt = if let Some(elem_typed_value) = element
            .get_fields()
            .iter()
            .find(|f| f.name() == "typed_value")
        {
            parquet_type_to_shredding_arrow_type(elem_typed_value)?
        } else {
            DataType::Boolean
        };
        let elem_nullable = element.get_basic_info().repetition() == Repetition::OPTIONAL;
        Ok(DataType::List(Arc::new(Field::new(
            element.name(),
            elem_dt,
            elem_nullable,
        ))))
    } else {
        let mut fields = Vec::with_capacity(typed_value_node.get_fields().len());
        for field_group in typed_value_node.get_fields() {
            let field_dt = if let Some(field_typed_value) = field_group
                .get_fields()
                .iter()
                .find(|f| f.name() == "typed_value")
            {
                parquet_type_to_shredding_arrow_type(field_typed_value)?
            } else {
                DataType::Boolean
            };
            let field_nullable = field_group.get_basic_info().repetition() == Repetition::OPTIONAL;
            fields.push(Field::new(field_group.name(), field_dt, field_nullable));
        }
        Ok(DataType::Struct(fields.into()))
    }
}
