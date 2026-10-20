use std::sync::Arc;

use parquet::basic::{
    DecimalType, IntType, LogicalType, Repetition, TimeType, TimeUnit, TimestampType,
    Type as PhysicalType,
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
                let logical = match self.logical_type.as_deref().unwrap_or("none") {
                    "none" => None,
                    "list" => Some(LogicalType::List),
                    "map" => Some(LogicalType::Map),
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
                if self.logical_type.is_some() {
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
                let field = column
                    .data_type
                    .field(&self.name, column.nullable, self.field_id)?;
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
            if matches!(annotation, Some(LogicalType::List | LogicalType::Map)) {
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
        if self.signed > 1 || self.adjusted > 1 || field_id < -1 {
            return Err(Error::Argument("invalid type flag or field id".into()));
        }
        let physical = match self.physical {
            0 => PhysicalType::BOOLEAN,
            1 => PhysicalType::INT32,
            2 => PhysicalType::INT64,
            3 => PhysicalType::FLOAT,
            4 => PhysicalType::DOUBLE,
            5 => PhysicalType::BYTE_ARRAY,
            6 => PhysicalType::FIXED_LEN_BYTE_ARRAY,
            _ => return Err(Error::Argument("unsupported physical type".into())),
        };
        let unit = match self.unit {
            0 => TimeUnit::MILLIS,
            1 => TimeUnit::MICROS,
            2 => TimeUnit::NANOS,
            _ => return Err(Error::Argument("unsupported time unit".into())),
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
        }
        Ok(Arc::new(builder.build()?))
    }
}
