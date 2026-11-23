use std::sync::Arc;

use parquet::basic::{
    DecimalType, EdgeInterpolationAlgorithm, GeographyType, GeometryType, IntType, LogicalType,
    Repetition, TimeType, TimeUnit, TimestampType, Type as PhysicalType, VariantType,
};
use parquet::schema::types::{SchemaDescriptor, Type, TypePtr};
use serde::Deserialize;

use crate::error::{Error, Result};
use crate::parquet_file_writer::ColumnDefinition;

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct SchemaNode {
    name: String,
    repetition: u8,
    field_id: i32,
    children: Option<Vec<SchemaNode>>,
    column_index: Option<usize>,
    logical_type: Option<String>,
    specification_version: Option<i8>,
    crs: Option<String>,
}

pub(crate) fn writer_schema(
    columns: &[ColumnDefinition],
    schema_json: Option<&[u8]>,
) -> Result<TypePtr> {
    if let Some(json) = schema_json {
        let root: SchemaNode = serde_json::from_slice(json)
            .map_err(|error| Error::Argument(format!("invalid schema JSON: {error}")))?;
        if root.children.is_none() {
            return Err(Error::Argument("schema root must be a group".into()));
        }
        let mut next_column = 0;
        let schema = root.build(columns, &mut next_column, true)?;
        if next_column != columns.len() {
            return Err(Error::Argument(
                "schema leaf count does not match columns".into(),
            ));
        }
        let descriptor = SchemaDescriptor::new(Arc::clone(&schema));
        for index in 0..descriptor.num_columns() {
            validate_value_column(&descriptor, index)?;
        }
        Ok(schema)
    } else {
        let mut names = std::collections::HashSet::new();
        let mut fields = Vec::with_capacity(columns.len());
        for column in columns {
            if column.name.is_empty() || !names.insert(&column.name) {
                return Err(Error::Argument("invalid or duplicate column name".into()));
            }
            fields.push(
                column
                    .data_type
                    .field(&column.name, column.nullable, column.field_id)?,
            );
        }
        Ok(Arc::new(
            Type::group_type_builder("schema")
                .with_fields(fields)
                .build()?,
        ))
    }
}

impl SchemaNode {
    fn build(
        &self,
        columns: &[ColumnDefinition],
        next_column: &mut usize,
        root: bool,
    ) -> Result<TypePtr> {
        if self.name.is_empty() || self.name.contains('\0') || self.field_id < -1 {
            return Err(Error::Argument("invalid schema name or field ID".into()));
        }
        match (&self.children, self.column_index) {
            (Some(children), None) => {
                if self.crs.is_some() {
                    return Err(Error::Argument(
                        "crs is only valid for geometry or geography leaf nodes".into(),
                    ));
                }
                let logical_type = self.logical_type.as_deref().unwrap_or("none");
                if logical_type != "variant" && self.specification_version.is_some() {
                    return Err(Error::Argument(
                        "specificationVersion is only valid for variant groups".into(),
                    ));
                }
                let logical = match logical_type {
                    "none" => None,
                    "list" => Some(LogicalType::List),
                    "map" => Some(LogicalType::Map),
                    "file" => Some(LogicalType::File),
                    "variant" => Some(LogicalType::Variant(VariantType {
                        specification_version: Some(validate_variant_spec_version(
                            self.specification_version.unwrap_or(1),
                        )?),
                    })),
                    _ => return Err(Error::Argument("unsupported group annotation".into())),
                };
                if root && logical.is_some() {
                    return Err(Error::Argument(
                        "annotated groups are not supported for writing".into(),
                    ));
                }
                if self.repetition > 2 || root && self.repetition != 0 {
                    return Err(Error::Argument(
                        "repeated groups and non-required roots are not supported for writing"
                            .into(),
                    ));
                }
                if children.is_empty() {
                    return Err(Error::Argument(
                        "schema groups must contain children".into(),
                    ));
                }
                let mut names = std::collections::HashSet::new();
                let mut fields = Vec::with_capacity(children.len());
                for child in children {
                    if !names.insert(&child.name) {
                        return Err(Error::Argument("duplicate sibling schema name".into()));
                    }
                    fields.push(child.build(columns, next_column, false)?);
                }
                let mut builder = Type::group_type_builder(&self.name)
                    .with_logical_type(logical)
                    .with_id((self.field_id >= 0).then_some(self.field_id))
                    .with_fields(fields);
                if !root {
                    builder = builder.with_repetition(match self.repetition {
                        1 => Repetition::OPTIONAL,
                        2 => Repetition::REPEATED,
                        _ => Repetition::REQUIRED,
                    });
                }
                Ok(Arc::new(builder.build()?))
            }
            (None, Some(index)) => {
                if self.logical_type.is_some() || self.specification_version.is_some() {
                    return Err(Error::Argument(
                        "leaf types must be supplied by column definitions".into(),
                    ));
                }
                if self.repetition > 1 {
                    return Err(Error::Argument(
                        "repeated leaves are not supported for writing".into(),
                    ));
                }
                if index != *next_column || index >= columns.len() {
                    return Err(Error::Argument(
                        "schema column indices must match depth-first column order".into(),
                    ));
                }
                let column = &columns[index];
                if self.name != column.name
                    || (self.repetition == 1) != column.nullable
                    || self.field_id != column.field_id
                {
                    return Err(Error::Argument(
                        "schema leaf name, repetition or field ID does not match column".into(),
                    ));
                }
                let field = column.data_type.field_with_crs(
                    &self.name,
                    column.nullable,
                    self.field_id,
                    self.crs.clone(),
                )?;
                *next_column += 1;
                Ok(field)
            }
            _ => Err(Error::Argument(
                "schema nodes must have exactly one of children or columnIndex".into(),
            )),
        }
    }
}

pub(crate) fn validate_value_column(schema: &SchemaDescriptor, index: usize) -> Result<()> {
    if index >= schema.num_columns() {
        return Err(Error::Argument("column index is out of range".into()));
    }
    let column = schema.column(index);
    let mut node = schema.root_schema();
    for name in column.path().parts() {
        let parent = node;
        node = node
            .get_fields()
            .iter()
            .find(|field| field.name() == name)
            .ok_or_else(|| Error::Argument("column path is not present in schema".into()))?;
        if node.is_group() {
            let info = node.get_basic_info();
            let annotation = info.logical_type_ref();
            if matches!(annotation, Some(LogicalType::Variant { .. })) {
                validate_variant_group_node(node)?;
                return Ok(());
            } else if matches!(annotation, Some(LogicalType::List | LogicalType::Map)) {
                let fields = node.get_fields();
                if info.repetition() == Repetition::REPEATED
                    || fields.len() != 1
                    || !fields[0].is_group()
                    || fields[0].get_basic_info().repetition() != Repetition::REPEATED
                {
                    return Err(Error::Argument(
                        "expected a canonical three-level LIST or MAP".into(),
                    ));
                }
                let entries = fields[0].get_fields();
                let valid = match annotation {
                    Some(LogicalType::List) => entries.len() == 1,
                    Some(LogicalType::Map) => {
                        entries.len() == 2
                            && entries[0].name() == "key"
                            && entries[0].get_basic_info().repetition() == Repetition::REQUIRED
                            && entries[1].name() == "value"
                    }
                    _ => false,
                };
                if !valid {
                    return Err(Error::Argument(
                        "invalid canonical LIST or MAP children".into(),
                    ));
                }
            } else if matches!(annotation, Some(LogicalType::File)) {
                if info.repetition() == Repetition::REPEATED {
                    return Err(Error::Argument(
                        "FILE group cannot be repeated directly".into(),
                    ));
                }
            } else if annotation.is_some()
                || info.converted_type() != parquet::basic::ConvertedType::NONE
                || info.repetition() == Repetition::REPEATED
                    && !matches!(
                        parent.get_basic_info().logical_type_ref(),
                        Some(LogicalType::List | LogicalType::Map)
                    )
            {
                return Err(Error::Argument(
                    "repeated groups must be children of canonical LIST or MAP groups".into(),
                ));
            }
        } else if node.get_basic_info().repetition() == Repetition::REPEATED {
            return Err(Error::Argument(
                "legacy repeated primitive leaves are not supported".into(),
            ));
        }
    }
    Ok(())
}

fn validate_variant_spec_version(specification_version: i8) -> Result<i8> {
    if specification_version <= 0 {
        return Err(Error::Argument(
            "Variant specification version must be positive".into(),
        ));
    }
    Ok(specification_version)
}

pub(crate) fn validate_variant_group_node(node: &Type) -> Result<()> {
    if !node.is_group() {
        return Err(Error::Argument(
            "Variant logical type requires a group node".into(),
        ));
    }
    let info = node.get_basic_info();
    match info.logical_type_ref() {
        Some(LogicalType::Variant(VariantType {
            specification_version: Some(version),
        })) => {
            validate_variant_spec_version(*version)?;
        }
        Some(LogicalType::Variant(_)) => {}
        _ => {
            return Err(Error::Argument(
                "expected a group node with Variant logical type".into(),
            ));
        }
    }
    if info.repetition() == Repetition::REPEATED {
        return Err(Error::Argument(
            "Variant group cannot be repeated directly".into(),
        ));
    }
    validate_variant_fields(node, true)
}

fn validate_variant_fields(node: &Type, is_top_level_variant: bool) -> Result<()> {
    let fields = node.get_fields();
    let mut metadata_field = None;
    let mut value_field = None;
    let mut typed_value_field = None;

    for field in fields {
        match field.name() {
            "metadata" if is_top_level_variant && metadata_field.is_none() => {
                metadata_field = Some(field.as_ref());
            }
            "value" if value_field.is_none() => {
                value_field = Some(field.as_ref());
            }
            "typed_value" if typed_value_field.is_none() => {
                typed_value_field = Some(field.as_ref());
            }
            other => {
                return Err(Error::Argument(format!(
                    "unexpected field '{other}' in Variant group '{}'",
                    node.name()
                )));
            }
        }
    }

    if is_top_level_variant {
        let Some(metadata) = metadata_field else {
            return Err(Error::Argument(format!(
                "Variant group '{}' must contain a 'metadata' field",
                node.name()
            )));
        };
        let meta_info = metadata.get_basic_info();
        if !metadata.is_primitive()
            || meta_info.repetition() != Repetition::REQUIRED
            || metadata.get_physical_type() != PhysicalType::BYTE_ARRAY
            || meta_info.logical_type_ref().is_some()
            || meta_info.converted_type() != parquet::basic::ConvertedType::NONE
        {
            return Err(Error::Argument(format!(
                "Variant 'metadata' field in '{}' must be a required unannotated BYTE_ARRAY primitive",
                node.name()
            )));
        }
    }

    if value_field.is_none() && typed_value_field.is_none() {
        return Err(Error::Argument(format!(
            "Variant group '{}' must contain at least one of 'value' or 'typed_value'",
            node.name()
        )));
    }

    if let Some(value) = value_field {
        let val_info = value.get_basic_info();
        let require_optional = !is_top_level_variant || typed_value_field.is_some();
        if !value.is_primitive()
            || val_info.repetition() == Repetition::REPEATED
            || (require_optional && val_info.repetition() != Repetition::OPTIONAL)
            || value.get_physical_type() != PhysicalType::BYTE_ARRAY
            || val_info.logical_type_ref().is_some()
            || val_info.converted_type() != parquet::basic::ConvertedType::NONE
        {
            return Err(Error::Argument(format!(
                "Variant 'value' field in '{}' must be a {} unannotated BYTE_ARRAY primitive",
                node.name(),
                if require_optional {
                    "optional"
                } else {
                    "non-repeated"
                }
            )));
        }
    }

    if let Some(typed_value) = typed_value_field {
        validate_shredded_typed_value(typed_value, node.name())?;
    }

    Ok(())
}

fn validate_shredded_typed_value(typed_value: &Type, parent_name: &str) -> Result<()> {
    let info = typed_value.get_basic_info();
    if info.repetition() != Repetition::OPTIONAL {
        return Err(Error::Argument(format!(
            "Variant 'typed_value' field in '{parent_name}' must be optional"
        )));
    }
    if typed_value.is_primitive() {
        validate_shredded_primitive_type(typed_value, parent_name)
    } else if matches!(info.logical_type_ref(), Some(LogicalType::List))
        || info.logical_type_ref().is_none()
            && info.converted_type() == parquet::basic::ConvertedType::LIST
    {
        let fields = typed_value.get_fields();
        if fields.len() != 1 || !fields[0].is_group() {
            return Err(Error::Argument(format!(
                "shredded Variant LIST 'typed_value' in '{parent_name}' must have a single repeated group child"
            )));
        }
        let repeated = fields[0].as_ref();
        let rep_info = repeated.get_basic_info();
        if rep_info.repetition() != Repetition::REPEATED
            || rep_info.logical_type_ref().is_some()
            || rep_info.converted_type() != parquet::basic::ConvertedType::NONE
            || repeated.get_fields().len() != 1
        {
            return Err(Error::Argument(format!(
                "shredded Variant LIST repeated group in '{parent_name}' must have a single element group child"
            )));
        }
        let element = repeated.get_fields()[0].as_ref();
        let elem_info = element.get_basic_info();
        if !element.is_group()
            || elem_info.repetition() == Repetition::REPEATED
            || elem_info.logical_type_ref().is_some()
            || elem_info.converted_type() != parquet::basic::ConvertedType::NONE
        {
            return Err(Error::Argument(format!(
                "shredded Variant LIST element in '{parent_name}' must be a non-repeated unannotated group"
            )));
        }
        validate_variant_fields(element, false)
    } else if info.logical_type_ref().is_none()
        && info.converted_type() == parquet::basic::ConvertedType::NONE
    {
        let fields = typed_value.get_fields();
        if fields.is_empty() {
            return Err(Error::Argument(format!(
                "shredded Variant object 'typed_value' in '{parent_name}' must contain at least one field"
            )));
        }
        for field in fields {
            let field_info = field.get_basic_info();
            if !field.is_group()
                || field_info.repetition() == Repetition::REPEATED
                || field_info.logical_type_ref().is_some()
                || field_info.converted_type() != parquet::basic::ConvertedType::NONE
            {
                return Err(Error::Argument(format!(
                    "shredded Variant object field '{}' in '{parent_name}' must be a non-repeated unannotated group",
                    field.name()
                )));
            }
            validate_variant_fields(field, false)?;
        }
        Ok(())
    } else {
        Err(Error::Argument(format!(
            "unsupported group annotation on Variant 'typed_value' in '{parent_name}'"
        )))
    }
}

fn validate_shredded_primitive_type(primitive: &Type, parent_name: &str) -> Result<()> {
    use parquet::basic::ConvertedType;
    let info = primitive.get_basic_info();
    let physical = primitive.get_physical_type();
    let valid = match (physical, info.logical_type_ref(), info.converted_type()) {
        (PhysicalType::BOOLEAN, None, ConvertedType::NONE) => true,
        (
            PhysicalType::INT32,
            None,
            ConvertedType::NONE
            | ConvertedType::INT_8
            | ConvertedType::INT_16
            | ConvertedType::INT_32
            | ConvertedType::DATE
            | ConvertedType::DECIMAL,
        ) => true,
        (
            PhysicalType::INT32,
            Some(LogicalType::Integer(IntType {
                bit_width: 8 | 16 | 32,
                is_signed: true,
            })),
            _,
        ) => true,
        (PhysicalType::INT32, Some(LogicalType::Date), _) => true,
        (PhysicalType::INT32, Some(LogicalType::Decimal(d)), _) => {
            (1..=9).contains(&d.precision) && (0..=d.precision).contains(&d.scale)
        }
        (
            PhysicalType::INT64,
            None,
            ConvertedType::NONE
            | ConvertedType::INT_64
            | ConvertedType::DECIMAL
            | ConvertedType::TIME_MICROS
            | ConvertedType::TIMESTAMP_MICROS,
        ) => true,
        (
            PhysicalType::INT64,
            Some(LogicalType::Integer(IntType {
                bit_width: 64,
                is_signed: true,
            })),
            _,
        ) => true,
        (PhysicalType::INT64, Some(LogicalType::Decimal(d)), _) => {
            (1..=18).contains(&d.precision) && (0..=d.precision).contains(&d.scale)
        }
        (
            PhysicalType::INT64,
            Some(LogicalType::Time(TimeType {
                unit: TimeUnit::MICROS,
                is_adjusted_to_u_t_c: false,
            })),
            _,
        ) => true,
        (
            PhysicalType::INT64,
            Some(LogicalType::Timestamp(TimestampType {
                unit: TimeUnit::MICROS | TimeUnit::NANOS,
                ..
            })),
            _,
        ) => true,
        (PhysicalType::FLOAT, None, ConvertedType::NONE) => true,
        (PhysicalType::DOUBLE, None, ConvertedType::NONE) => true,
        (PhysicalType::BYTE_ARRAY, None, ConvertedType::NONE | ConvertedType::UTF8) => true,
        (PhysicalType::BYTE_ARRAY, Some(LogicalType::String), _) => true,
        (PhysicalType::FIXED_LEN_BYTE_ARRAY, Some(LogicalType::Uuid), _) => {
            matches!(
                primitive,
                Type::PrimitiveType {
                    type_length: 16,
                    ..
                }
            )
        }
        (PhysicalType::FIXED_LEN_BYTE_ARRAY, Some(LogicalType::Decimal(d)), _) => {
            let valid_len = matches!(
                primitive,
                Type::PrimitiveType {
                    type_length: 1..=16,
                    ..
                }
            );
            valid_len && (1..=38).contains(&d.precision) && (0..=d.precision).contains(&d.scale)
        }
        (PhysicalType::FIXED_LEN_BYTE_ARRAY, None, ConvertedType::DECIMAL) => {
            matches!(
                primitive,
                Type::PrimitiveType {
                    type_length: 1..=16,
                    precision: 1..=38,
                    ..
                }
            )
        }
        _ => false,
    };
    if !valid {
        return Err(Error::Argument(format!(
            "unsupported primitive type for Variant 'typed_value' in '{parent_name}'"
        )));
    }
    Ok(())
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct PsrType {
    pub physical: u32,
    pub logical: u32,
    pub length: i32,
    pub precision: i32,
    pub scale: i32,
    pub bit_width: i32,
    pub signed: u8,
    pub unit: u32,
    pub adjusted: u8,
}

impl PsrType {
    pub(crate) fn field(self, name: &str, nullable: bool, field_id: i32) -> Result<TypePtr> {
        self.field_with_crs(name, nullable, field_id, None)
    }

    pub(crate) fn field_with_crs(
        self,
        name: &str,
        nullable: bool,
        field_id: i32,
        crs: Option<String>,
    ) -> Result<TypePtr> {
        if self.signed > 1 || self.adjusted > 1 || field_id < -1 {
            return Err(Error::Argument("invalid type flag or field id".into()));
        }
        let crs = crs.and_then(|value| (!value.is_empty()).then_some(value));
        if crs.is_some() && !matches!(self.logical, 14 | 15) {
            return Err(Error::Argument(
                "crs is only valid for Geometry or Geography logical types".into(),
            ));
        }
        let physical = match self.physical {
            0 => PhysicalType::BOOLEAN,
            1 => PhysicalType::INT32,
            2 => PhysicalType::INT64,
            3 => PhysicalType::FLOAT,
            4 => PhysicalType::DOUBLE,
            5 => PhysicalType::BYTE_ARRAY,
            6 => PhysicalType::FIXED_LEN_BYTE_ARRAY,
            7 => PhysicalType::INT96,
            _ => return Err(Error::Argument("unsupported physical type".into())),
        };
        if physical == PhysicalType::INT96 && self.logical != 0 {
            return Err(Error::Argument(
                "INT96 columns cannot have a logical type".into(),
            ));
        }
        let unit = if self.logical == 15 {
            TimeUnit::MILLIS
        } else {
            match self.unit {
                0 => TimeUnit::MILLIS,
                1 => TimeUnit::MICROS,
                2 => TimeUnit::NANOS,
                _ => return Err(Error::Argument("unsupported time unit".into())),
            }
        };
        let logical = match self.logical {
            0 => None,
            1 => Some(LogicalType::Integer(IntType {
                bit_width: i8::try_from(self.bit_width)
                    .map_err(|_| Error::Argument("invalid bit width".into()))?,
                is_signed: self.signed != 0,
            })),
            2 => Some(LogicalType::String),
            3 => Some(LogicalType::Decimal(DecimalType {
                precision: self.precision,
                scale: self.scale,
            })),
            4 => Some(LogicalType::Uuid),
            5 => Some(LogicalType::Timestamp(TimestampType {
                unit,
                is_adjusted_to_u_t_c: self.adjusted != 0,
            })),
            6 => Some(LogicalType::Time(TimeType {
                unit,
                is_adjusted_to_u_t_c: self.adjusted != 0,
            })),
            7 => Some(LogicalType::Date),
            8 => Some(LogicalType::Enum),
            9 => Some(LogicalType::Json),
            10 => Some(LogicalType::Bson),
            11 => {
                if physical != PhysicalType::FIXED_LEN_BYTE_ARRAY || self.length != 2 {
                    return Err(Error::Argument(
                        "Float16 logical type requires a 2-byte fixed-length byte array".into(),
                    ));
                }
                Some(LogicalType::Float16)
            }
            12 => {
                if physical != PhysicalType::FIXED_LEN_BYTE_ARRAY || self.length != 12 {
                    return Err(Error::Argument(
                        "Interval logical type requires a 12-byte fixed-length byte array".into(),
                    ));
                }
                None
            }
            13 => {
                if physical == PhysicalType::FIXED_LEN_BYTE_ARRAY && self.length <= 0 {
                    return Err(Error::Argument(
                        "Fixed-length byte array requires a positive length".into(),
                    ));
                }
                Some(LogicalType::Unknown)
            }
            14 => {
                if physical != PhysicalType::BYTE_ARRAY {
                    return Err(Error::Argument(
                        "Geometry logical type requires a BYTE_ARRAY physical type".into(),
                    ));
                }
                if self.unit != 0 {
                    return Err(Error::Argument(
                        "Geometry logical type does not use unit".into(),
                    ));
                }
                Some(LogicalType::Geometry(GeometryType { crs }))
            }
            15 => {
                if physical != PhysicalType::BYTE_ARRAY {
                    return Err(Error::Argument(
                        "Geography logical type requires a BYTE_ARRAY physical type".into(),
                    ));
                }
                let algorithm = match self.unit {
                    0 => EdgeInterpolationAlgorithm::SPHERICAL,
                    1 => EdgeInterpolationAlgorithm::VINCENTY,
                    2 => EdgeInterpolationAlgorithm::THOMAS,
                    3 => EdgeInterpolationAlgorithm::ANDOYER,
                    4 => EdgeInterpolationAlgorithm::KARNEY,
                    _ => {
                        return Err(Error::Argument(
                            "unsupported edge interpolation algorithm".into(),
                        ));
                    }
                };
                Some(LogicalType::Geography(GeographyType {
                    crs,
                    algorithm: Some(algorithm),
                }))
            }
            _ => return Err(Error::Argument("unsupported logical type".into())),
        };
        let mut builder = Type::primitive_type_builder(name, physical)
            .with_repetition(if nullable {
                Repetition::OPTIONAL
            } else {
                Repetition::REQUIRED
            })
            .with_id((field_id >= 0).then_some(field_id))
            .with_length(self.length)
            .with_logical_type(logical);
        if self.logical == 3 {
            builder = builder
                .with_precision(self.precision)
                .with_scale(self.scale);
        } else if self.logical == 12 {
            builder = builder.with_converted_type(parquet::basic::ConvertedType::INTERVAL);
        }
        Ok(Arc::new(builder.build()?))
    }
}

pub(crate) fn strip_non_arrow_leaf_annotations(node: &TypePtr) -> Result<TypePtr> {
    let info = node.get_basic_info();
    if node.is_primitive() {
        if matches!(
            info.logical_type_ref(),
            Some(LogicalType::Float16 | LogicalType::Unknown)
        ) || info.converted_type() == parquet::basic::ConvertedType::INTERVAL
        {
            let mut builder = Type::primitive_type_builder(node.name(), node.get_physical_type())
                .with_repetition(info.repetition())
                .with_id(info.has_id().then(|| info.id()))
                .with_length(
                    if let Type::PrimitiveType { type_length, .. } = node.as_ref() {
                        *type_length
                    } else {
                        -1
                    },
                );
            if let Type::PrimitiveType {
                precision, scale, ..
            } = node.as_ref()
                && *precision >= 0
            {
                builder = builder.with_precision(*precision).with_scale(*scale);
            }
            return Ok(Arc::new(builder.build()?));
        }
        return Ok(Arc::clone(node));
    }

    let fields = node
        .get_fields()
        .iter()
        .map(strip_non_arrow_leaf_annotations)
        .collect::<Result<Vec<_>>>()?;
    let mut builder = Type::group_type_builder(node.name())
        .with_logical_type(info.logical_type_ref().cloned())
        .with_converted_type(info.converted_type())
        .with_id(info.has_id().then(|| info.id()))
        .with_fields(fields);
    if info.has_repetition() {
        builder = builder.with_repetition(info.repetition());
    }
    Ok(Arc::new(builder.build()?))
}

pub(crate) fn strip_map_annotations(node: &TypePtr) -> Result<TypePtr> {
    if node.is_primitive() {
        return Ok(Arc::clone(node));
    }
    let info = node.get_basic_info();
    let fields = node
        .get_fields()
        .iter()
        .map(strip_map_annotations)
        .collect::<Result<Vec<_>>>()?;
    let is_map = matches!(info.logical_type_ref(), Some(LogicalType::Map))
        || matches!(
            info.converted_type(),
            parquet::basic::ConvertedType::MAP | parquet::basic::ConvertedType::MAP_KEY_VALUE
        );
    let mut builder = Type::group_type_builder(node.name())
        .with_logical_type(if is_map {
            None
        } else {
            info.logical_type_ref().cloned()
        })
        .with_converted_type(if is_map {
            parquet::basic::ConvertedType::NONE
        } else {
            info.converted_type()
        })
        .with_id(info.has_id().then(|| info.id()))
        .with_fields(fields);
    if info.has_repetition() {
        builder = builder.with_repetition(info.repetition());
    }
    Ok(Arc::new(builder.build()?))
}

#[cfg(test)]
mod tests {
    use super::*;
    use parquet::basic::ConvertedType;

    #[test]
    fn float16_interval_and_null_fields_validate_and_strip_for_arrow() {
        let float16 = PsrType {
            physical: 6,
            logical: 11,
            length: 2,
            ..Default::default()
        }
        .field("half", true, -1)
        .unwrap();
        assert_eq!(
            float16.get_basic_info().logical_type_ref(),
            Some(&LogicalType::Float16)
        );

        assert!(
            PsrType {
                physical: 6,
                logical: 11,
                length: 4,
                ..Default::default()
            }
            .field("bad_half", true, -1)
            .is_err()
        );

        let interval = PsrType {
            physical: 6,
            logical: 12,
            length: 12,
            ..Default::default()
        }
        .field("interval", true, -1)
        .unwrap();
        assert_eq!(
            interval.get_basic_info().converted_type(),
            ConvertedType::INTERVAL
        );

        assert!(
            PsrType {
                physical: 6,
                logical: 12,
                length: 8,
                ..Default::default()
            }
            .field("bad_interval", true, -1)
            .is_err()
        );

        let null_field = PsrType {
            physical: 1,
            logical: 13,
            ..Default::default()
        }
        .field("nil", true, -1)
        .unwrap();
        assert_eq!(
            null_field.get_basic_info().logical_type_ref(),
            Some(&LogicalType::Unknown)
        );

        let root = Arc::new(
            Type::group_type_builder("schema")
                .with_fields(vec![float16, interval, null_field])
                .build()
                .unwrap(),
        );
        let stripped = strip_non_arrow_leaf_annotations(&root).unwrap();
        for field in stripped.get_fields() {
            assert_eq!(field.get_basic_info().logical_type_ref(), None);
            assert_eq!(field.get_basic_info().converted_type(), ConvertedType::NONE);
        }
    }

    #[test]
    fn file_group_annotation_builds_and_validates() {
        let columns = vec![
            ColumnDefinition {
                name: "uri".into(),
                nullable: true,
                field_id: 1,
                data_type: PsrType {
                    physical: 5,
                    logical: 2,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "offset".into(),
                nullable: true,
                field_id: 2,
                data_type: PsrType {
                    physical: 2,
                    logical: 0,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "size".into(),
                nullable: true,
                field_id: 3,
                data_type: PsrType {
                    physical: 2,
                    logical: 0,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "content_type".into(),
                nullable: true,
                field_id: 4,
                data_type: PsrType {
                    physical: 5,
                    logical: 2,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "checksum".into(),
                nullable: true,
                field_id: 5,
                data_type: PsrType {
                    physical: 5,
                    logical: 2,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "inline".into(),
                nullable: true,
                field_id: 6,
                data_type: PsrType {
                    physical: 5,
                    logical: 0,
                    length: -1,
                    ..Default::default()
                },
            },
        ];

        let json = br#"{
            "name": "schema",
            "repetition": 0,
            "fieldId": -1,
            "logicalType": "none",
            "children": [
                {
                    "name": "attachment",
                    "repetition": 1,
                    "fieldId": 10,
                    "logicalType": "file",
                    "children": [
                        { "name": "uri", "repetition": 1, "fieldId": 1, "columnIndex": 0 },
                        { "name": "offset", "repetition": 1, "fieldId": 2, "columnIndex": 1 },
                        { "name": "size", "repetition": 1, "fieldId": 3, "columnIndex": 2 },
                        { "name": "content_type", "repetition": 1, "fieldId": 4, "columnIndex": 3 },
                        { "name": "checksum", "repetition": 1, "fieldId": 5, "columnIndex": 4 },
                        { "name": "inline", "repetition": 1, "fieldId": 6, "columnIndex": 5 }
                    ]
                }
            ]
        }"#;

        let schema = writer_schema(&columns, Some(json)).unwrap();
        let group = &schema.get_fields()[0];
        assert!(group.is_group());
        assert_eq!(group.name(), "attachment");
        assert_eq!(
            group.get_basic_info().logical_type_ref(),
            Some(&LogicalType::File)
        );
        assert_eq!(group.get_basic_info().repetition(), Repetition::OPTIONAL);
        assert_eq!(group.get_basic_info().id(), 10);

        let mut tree_json = String::new();
        let bytes = crate::parquet_reader::metadata_snapshot_json(
            &parquet::file::writer::SerializedFileWriter::new(
                std::io::Cursor::new(Vec::new()),
                schema,
                Arc::new(parquet::file::properties::WriterProperties::builder().build()),
            )
            .unwrap()
            .into_inner()
            .map(|cursor| {
                parquet::file::metadata::ParquetMetaDataReader::new()
                    .parse_and_finish(&bytes::Bytes::from(cursor.into_inner()))
                    .unwrap()
            })
            .unwrap(),
        )
        .unwrap();
        tree_json.push_str(std::str::from_utf8(&bytes).unwrap());
        assert!(tree_json.contains("\"logicalType\":\"file\""));

        let repeated_json = br#"{
            "name": "schema",
            "repetition": 0,
            "fieldId": -1,
            "logicalType": "none",
            "children": [
                {
                    "name": "attachment",
                    "repetition": 2,
                    "fieldId": -1,
                    "logicalType": "file",
                    "children": [
                        { "name": "uri", "repetition": 1, "fieldId": 1, "columnIndex": 0 }
                    ]
                }
            ]
        }"#;
        assert!(writer_schema(&columns[..1], Some(repeated_json)).is_err());

        let spec_version_on_file_json = br#"{
            "name": "schema",
            "repetition": 0,
            "fieldId": -1,
            "logicalType": "none",
            "children": [
                {
                    "name": "attachment",
                    "repetition": 1,
                    "fieldId": -1,
                    "logicalType": "file",
                    "specificationVersion": 1,
                    "children": [
                        { "name": "uri", "repetition": 1, "fieldId": 1, "columnIndex": 0 }
                    ]
                }
            ]
        }"#;
        assert!(writer_schema(&columns[..1], Some(spec_version_on_file_json)).is_err());
    }

    #[test]
    fn geometry_and_geography_fields_validate_crs_and_algorithm() {
        let geom = PsrType {
            physical: 5,
            logical: 14,
            ..Default::default()
        }
        .field_with_crs("geom", true, -1, Some("OGC:CRS84".into()))
        .unwrap();
        assert_eq!(
            geom.get_basic_info().logical_type_ref(),
            Some(&LogicalType::Geometry(GeometryType {
                crs: Some("OGC:CRS84".into())
            }))
        );

        let geog = PsrType {
            physical: 5,
            logical: 15,
            unit: 4,
            ..Default::default()
        }
        .field_with_crs("geog", false, 7, Some("EPSG:4326".into()))
        .unwrap();
        assert_eq!(
            geog.get_basic_info().logical_type_ref(),
            Some(&LogicalType::Geography(GeographyType {
                crs: Some("EPSG:4326".into()),
                algorithm: Some(EdgeInterpolationAlgorithm::KARNEY),
            }))
        );

        assert!(
            PsrType {
                physical: 1,
                logical: 14,
                ..Default::default()
            }
            .field("bad_geom", true, -1)
            .is_err()
        );
        assert!(
            PsrType {
                physical: 5,
                logical: 15,
                unit: 9,
                ..Default::default()
            }
            .field("bad_geog", true, -1)
            .is_err()
        );
    }
}
