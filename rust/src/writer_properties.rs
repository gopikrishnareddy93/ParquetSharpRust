use crate::error::{Error, Result};
use parquet::basic::{BrotliLevel, Compression, Encoding, GzipLevel, ZstdLevel};
use parquet::encryption::encrypt::FileEncryptionProperties;
use parquet::file::metadata::SortingColumn;
use parquet::file::properties::{
    EnabledStatistics, WriterProperties, WriterPropertiesPtr, WriterVersion,
};
use std::sync::Arc;

#[derive(Clone)]
pub(crate) struct ColumnEncoding {
    pub(crate) path: String,
    pub(crate) encoding: u32,
}

#[derive(Clone, Default)]
pub(crate) struct WriterAdvancedOptions {
    pub(crate) default_encoding: u32,
    pub(crate) column_encodings: Vec<ColumnEncoding>,
    pub(crate) write_page_index: bool,
    pub(crate) sorting_columns: Vec<SortingColumn>,
    pub(crate) schema_json: Option<Vec<u8>>,
}

#[derive(Clone)]
pub(crate) struct ColumnOptions {
    pub(crate) path: String,
    pub(crate) encoding: Option<u32>,
    pub(crate) compression: Option<u32>,
    pub(crate) compression_level: Option<i32>,
    pub(crate) dictionary: Option<bool>,
    pub(crate) statistics: Option<bool>,
    pub(crate) page_index: Option<bool>,
    pub(crate) bloom_filter: Option<bool>,
    pub(crate) bloom_filter_fpp: Option<f64>,
    pub(crate) bloom_filter_ndv: Option<u64>,
}

pub(crate) fn encoding(value: u32) -> Result<Encoding> {
    Ok(match value {
        0 => Encoding::PLAIN,
        3 => Encoding::RLE,
        5 => Encoding::DELTA_BINARY_PACKED,
        6 => Encoding::DELTA_LENGTH_BYTE_ARRAY,
        7 => Encoding::DELTA_BYTE_ARRAY,
        9 => Encoding::BYTE_STREAM_SPLIT,
        10 => Encoding::ALP,
        _ => return Err(Error::Argument("unsupported fallback encoding".into())),
    })
}

fn compression(codec: u32, level: i32) -> Result<Compression> {
    let default_level = level == i32::MIN;
    Ok(match codec {
        0 if default_level => Compression::UNCOMPRESSED,
        1 if default_level => Compression::SNAPPY,
        2 => Compression::GZIP(if default_level {
            GzipLevel::default()
        } else {
            GzipLevel::try_new(
                u32::try_from(level).map_err(|_| Error::Argument("invalid gzip level".into()))?,
            )?
        }),
        3 => Compression::BROTLI(if default_level {
            BrotliLevel::default()
        } else {
            BrotliLevel::try_new(
                u32::try_from(level).map_err(|_| Error::Argument("invalid brotli level".into()))?,
            )?
        }),
        4 => Compression::ZSTD(if default_level {
            ZstdLevel::default()
        } else {
            if !(1..=22).contains(&level) {
                return Err(Error::Argument("invalid zstd level".into()));
            }
            ZstdLevel::try_new(level)?
        }),
        5 | 6 if default_level => Compression::LZ4_RAW,
        _ => return Err(Error::Argument("unsupported compression or level".into())),
    })
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct PsrOptions {
    pub compression: u32,
    pub compression_level: i32,
    /// 0 disables dictionaries, 1 enables them, 2 enables them only for byte-array columns.
    pub dictionary: u8,
    pub statistics: u8,
    pub page_checksum: u8,
    pub bloom_filter_enabled: u8,
    pub size_statistics_level: u8,
    pub page_size: u64,
    pub dictionary_size: u64,
    pub batch_size: u64,
    pub row_group_length: u64,
    pub max_statistics_size: u64,
    pub writer_version: u32,
    pub bloom_filter_fpp: f64,
    pub bloom_filter_ndv: u64,
}

impl Default for PsrOptions {
    fn default() -> Self {
        Self {
            compression: 1,
            compression_level: i32::MIN,
            dictionary: 2,
            statistics: 1,
            page_checksum: 0,
            bloom_filter_enabled: 0,
            size_statistics_level: 2,
            page_size: 1024 * 1024,
            dictionary_size: 1024 * 1024,
            batch_size: 1024,
            row_group_length: 1024 * 1024,
            max_statistics_size: 4096,
            writer_version: 3,
            bloom_filter_fpp: 0.05,
            bloom_filter_ndv: 0,
        }
    }
}

impl PsrOptions {
    #[cfg(test)]
    pub(crate) fn properties(
        self,
        created_by: String,
        binary_columns: Vec<String>,
    ) -> Result<WriterPropertiesPtr> {
        self.properties_with_columns(created_by, binary_columns, vec![], 0)
    }

    #[cfg(test)]
    pub(crate) fn properties_with_columns(
        self,
        created_by: String,
        binary_columns: Vec<String>,
        columns: Vec<ColumnOptions>,
        default_encoding: u32,
    ) -> Result<WriterPropertiesPtr> {
        self.properties_with_advanced(
            created_by,
            binary_columns,
            columns,
            default_encoding,
            false,
            vec![],
        )
    }

    #[cfg(test)]
    pub(crate) fn properties_with_advanced(
        self,
        created_by: String,
        binary_columns: Vec<String>,
        columns: Vec<ColumnOptions>,
        default_encoding: u32,
        write_page_index: bool,
        sorting_columns: Vec<SortingColumn>,
    ) -> Result<WriterPropertiesPtr> {
        self.properties_with_advanced_and_encryption(
            created_by,
            binary_columns,
            columns,
            WriterAdvancedOptions {
                default_encoding,
                write_page_index,
                sorting_columns,
                ..Default::default()
            },
            None,
            None,
        )
    }

    pub(crate) fn properties_with_advanced_and_encryption(
        self,
        created_by: String,
        binary_columns: Vec<String>,
        columns: Vec<ColumnOptions>,
        advanced_options: WriterAdvancedOptions,
        encryption: Option<Arc<FileEncryptionProperties>>,
        schema: Option<&parquet::schema::types::SchemaDescriptor>,
    ) -> Result<WriterPropertiesPtr> {
        let WriterAdvancedOptions {
            default_encoding,
            write_page_index,
            sorting_columns,
            ..
        } = advanced_options;
        let default_compression = compression(self.compression, self.compression_level)?;
        let default_encoding = encoding(default_encoding)?;
        for size in [
            self.page_size,
            self.dictionary_size,
            self.batch_size,
            self.row_group_length,
        ] {
            if size == 0 || size > i32::MAX as u64 {
                return Err(Error::Argument(
                    "writer size must be between 1 and Int32.MaxValue".into(),
                ));
            }
        }
        if self.dictionary > 2
            || self.statistics > 1
            || self.page_checksum > 1
            || self.bloom_filter_enabled > 1
            || self.size_statistics_level > 2
        {
            return Err(Error::Argument("invalid writer option flag".into()));
        }
        if !self.bloom_filter_fpp.is_finite()
            || self.bloom_filter_fpp <= 0.0
            || self.bloom_filter_fpp >= 1.0
        {
            return Err(Error::Argument(
                "Bloom filter FPP must be strictly between 0.0 and 1.0".into(),
            ));
        }
        for column in &columns {
            if let Some(fpp) = column.bloom_filter_fpp
                && (!fpp.is_finite() || fpp <= 0.0 || fpp >= 1.0)
            {
                return Err(Error::Argument(
                    "Bloom filter FPP must be strictly between 0.0 and 1.0".into(),
                ));
            }
            if column.bloom_filter_ndv == Some(0) {
                return Err(Error::Argument(
                    "Bloom filter NDV must be greater than 0".into(),
                ));
            }
        }
        if (write_page_index && self.statistics == 0)
            || columns.iter().any(|column| {
                column.page_index.unwrap_or(write_page_index)
                    && !column.statistics.unwrap_or(self.statistics != 0)
            })
        {
            return Err(Error::Argument(
                "page indexes require statistics on indexed columns".into(),
            ));
        }
        if encryption.is_some()
            && columns.iter().any(|column| {
                column
                    .page_index
                    .is_some_and(|enabled| enabled != write_page_index)
            })
        {
            return Err(Error::Argument(
                "encrypted output does not support per-column page-index overrides".into(),
            ));
        }
        let any_page_index =
            write_page_index || columns.iter().any(|column| column.page_index == Some(true));
        let writer_version = match self.writer_version {
            0 => WriterVersion::PARQUET_1_0,
            1..=3 => WriterVersion::PARQUET_2_0,
            _ => return Err(Error::Argument("unsupported Parquet writer version".into())),
        };
        let mut builder = WriterProperties::builder()
            .set_compression(default_compression)
            .set_writer_version(writer_version)
            .set_encoding(default_encoding)
            .set_dictionary_enabled(self.dictionary == 1)
            .set_statistics_enabled(if write_page_index {
                EnabledStatistics::Page
            } else if self.statistics != 0 {
                EnabledStatistics::Chunk
            } else {
                EnabledStatistics::None
            })
            .set_statistics_truncate_length(
                (self.max_statistics_size > 0)
                    .then(|| usize::try_from(self.max_statistics_size).unwrap_or(usize::MAX)),
            )
            .set_offset_index_disabled(!any_page_index)
            .set_sorting_columns((!sorting_columns.is_empty()).then_some(sorting_columns))
            .set_data_page_size_limit(self.page_size as usize)
            .set_dictionary_page_size_limit(self.dictionary_size as usize)
            .set_write_batch_size(self.batch_size as usize)
            .set_data_page_row_count_limit(usize::MAX)
            .set_max_row_group_row_count(Some(self.row_group_length as usize))
            .set_created_by(created_by);
        if let Some(encryption) = encryption {
            builder = builder.with_file_encryption_properties(encryption);
        }
        let has_disabled_bloom_filter = columns
            .iter()
            .any(|column| column.bloom_filter == Some(false));
        let apply_global_bloom_per_column =
            self.bloom_filter_enabled != 0 && has_disabled_bloom_filter && schema.is_some();
        if self.bloom_filter_enabled != 0 && !apply_global_bloom_per_column {
            builder = builder
                .set_bloom_filter_enabled(true)
                .set_bloom_filter_fpp(self.bloom_filter_fpp);
            if self.bloom_filter_ndv > 0 {
                #[allow(deprecated)]
                {
                    builder = builder.set_bloom_filter_ndv(self.bloom_filter_ndv);
                }
            }
        }
        if apply_global_bloom_per_column && let Some(schema) = schema {
            for col_descr in schema.columns() {
                let col_name = col_descr.path().string();
                let explicitly_disabled = columns
                    .iter()
                    .rev()
                    .find(|c| c.path == col_name && c.bloom_filter.is_some())
                    .is_some_and(|c| c.bloom_filter == Some(false));
                if !explicitly_disabled {
                    let path = col_descr.path().clone();
                    builder = builder
                        .set_column_bloom_filter_enabled(path.clone(), true)
                        .set_column_bloom_filter_fpp(path.clone(), self.bloom_filter_fpp);
                    if self.bloom_filter_ndv > 0 {
                        #[allow(deprecated)]
                        {
                            builder =
                                builder.set_column_bloom_filter_ndv(path, self.bloom_filter_ndv);
                        }
                    }
                }
            }
        }
        let column_path = |name: String| {
            schema
                .and_then(|schema| {
                    schema
                        .columns()
                        .iter()
                        .find(|column| column.path().string() == name)
                        .map(|column| column.path().clone())
                })
                .unwrap_or_else(|| parquet::schema::types::ColumnPath::new(vec![name]))
        };
        if self.dictionary == 2 {
            for name in binary_columns {
                builder = builder.set_column_dictionary_enabled(column_path(name), true);
            }
        }
        for column in columns {
            let path = column_path(column.path);
            if let Some(value) = column.encoding {
                builder = builder.set_column_encoding(path.clone(), encoding(value)?);
            }
            if column.compression.is_some() || column.compression_level.is_some() {
                builder = builder.set_column_compression(
                    path.clone(),
                    compression(
                        column.compression.unwrap_or(self.compression),
                        column.compression_level.unwrap_or(self.compression_level),
                    )?,
                );
            }
            if let Some(enabled) = column.dictionary {
                builder = builder.set_column_dictionary_enabled(path.clone(), enabled);
            }
            if column.statistics.is_some() || column.page_index.is_some() {
                let enabled = column.statistics.unwrap_or(self.statistics != 0);
                builder = builder.set_column_statistics_enabled(
                    path.clone(),
                    if enabled && column.page_index.unwrap_or(write_page_index) {
                        EnabledStatistics::Page
                    } else if enabled {
                        EnabledStatistics::Chunk
                    } else {
                        EnabledStatistics::None
                    },
                );
            }
            if column.bloom_filter.is_some()
                || column.bloom_filter_fpp.is_some()
                || column.bloom_filter_ndv.is_some()
            {
                let enabled = column.bloom_filter.unwrap_or(
                    self.bloom_filter_enabled != 0
                        || column.bloom_filter_fpp.is_some()
                        || column.bloom_filter_ndv.is_some(),
                );
                if enabled {
                    builder = builder
                        .set_column_bloom_filter_enabled(path.clone(), true)
                        .set_column_bloom_filter_fpp(
                            path.clone(),
                            column.bloom_filter_fpp.unwrap_or(self.bloom_filter_fpp),
                        );
                    let ndv = column.bloom_filter_ndv.unwrap_or(self.bloom_filter_ndv);
                    if ndv > 0 {
                        #[allow(deprecated)]
                        {
                            builder = builder.set_column_bloom_filter_ndv(path, ndv);
                        }
                    }
                } else {
                    builder = builder.set_column_bloom_filter_enabled(path, false);
                }
            }
        }
        Ok(Arc::new(builder.build()))
    }
}

#[cfg(test)]
mod tests {
    use super::{ColumnOptions, PsrOptions};
    use parquet::basic::{BrotliLevel, Compression, GzipLevel};
    use parquet::file::metadata::SortingColumn;
    use parquet::file::properties::EnabledStatistics;
    use parquet::schema::types::ColumnPath;

    #[test]
    fn brotli_and_lz4_raw_compression_levels_validate_and_apply() {
        let defaults = PsrOptions {
            compression: 3,
            ..Default::default()
        }
        .properties_with_columns(
            "test".into(),
            vec![],
            vec![
                ColumnOptions {
                    path: "brotli_max".into(),
                    encoding: None,
                    compression: Some(3),
                    compression_level: Some(11),
                    dictionary: None,
                    statistics: None,
                    page_index: None,
                    bloom_filter: None,
                    bloom_filter_fpp: None,
                    bloom_filter_ndv: None,
                },
                ColumnOptions {
                    path: "lz4".into(),
                    encoding: None,
                    compression: Some(5),
                    compression_level: None,
                    dictionary: None,
                    statistics: None,
                    page_index: None,
                    bloom_filter: None,
                    bloom_filter_fpp: None,
                    bloom_filter_ndv: None,
                },
                ColumnOptions {
                    path: "lz4_frame".into(),
                    encoding: None,
                    compression: Some(6),
                    compression_level: None,
                    dictionary: None,
                    statistics: None,
                    page_index: None,
                    bloom_filter: None,
                    bloom_filter_fpp: None,
                    bloom_filter_ndv: None,
                },
            ],
            0,
        )
        .unwrap();
        assert_eq!(
            defaults.compression(&ColumnPath::from("default")),
            Compression::BROTLI(BrotliLevel::default())
        );
        assert_eq!(
            defaults.compression(&ColumnPath::from("brotli_max")),
            Compression::BROTLI(BrotliLevel::try_new(11).unwrap())
        );
        assert_eq!(
            defaults.compression(&ColumnPath::from("lz4")),
            Compression::LZ4_RAW
        );
        assert_eq!(
            defaults.compression(&ColumnPath::from("lz4_frame")),
            Compression::LZ4_RAW
        );

        for invalid in [
            (3, -1),
            (3, 12),
            (5, 1),
            (6, 1),
            (7, i32::MIN),
            (8, i32::MIN),
            (9, i32::MIN),
        ] {
            assert!(
                PsrOptions {
                    compression: invalid.0,
                    compression_level: invalid.1,
                    ..Default::default()
                }
                .properties("test".into(), vec![])
                .is_err()
            );
        }
    }

    #[test]
    fn column_overrides_win_over_globals_and_automatic_dictionaries() {
        for mode in 0..=2 {
            let properties = PsrOptions {
                dictionary: mode,
                ..Default::default()
            }
            .properties_with_columns(
                "test".into(),
                vec!["literal.dot".into(), "binary".into()],
                vec![
                    ColumnOptions {
                        path: "literal.dot".into(),
                        encoding: None,
                        compression: Some(2),
                        compression_level: Some(9),
                        dictionary: Some(false),
                        statistics: Some(false),
                        page_index: None,
                        bloom_filter: None,
                        bloom_filter_fpp: None,
                        bloom_filter_ndv: None,
                    },
                    ColumnOptions {
                        path: "id".into(),
                        encoding: None,
                        compression: None,
                        compression_level: None,
                        dictionary: Some(true),
                        statistics: None,
                        page_index: None,
                        bloom_filter: None,
                        bloom_filter_fpp: None,
                        bloom_filter_ndv: None,
                    },
                ],
                0,
            )
            .unwrap();
            let literal = ColumnPath::new(vec!["literal.dot".into()]);
            assert!(!properties.dictionary_enabled(&literal));
            assert_eq!(
                properties.compression(&literal),
                Compression::GZIP(GzipLevel::try_new(9).unwrap())
            );
            assert_eq!(
                properties.statistics_enabled(&literal),
                EnabledStatistics::None
            );
            assert!(properties.dictionary_enabled(&ColumnPath::from("id")));
            assert_eq!(
                properties.dictionary_enabled(&ColumnPath::from("binary")),
                mode != 0
            );
        }
    }

    #[test]
    fn dictionary_modes_preserve_explicit_overrides_and_reject_invalid_flags() {
        for mode in 0..=2 {
            let properties = PsrOptions {
                dictionary: mode,
                ..Default::default()
            }
            .properties("test".into(), vec!["text.with.dot".into()])
            .unwrap();
            assert_eq!(
                properties.dictionary_enabled(&ColumnPath::from("id")),
                mode == 1
            );
            assert_eq!(
                properties.dictionary_enabled(&ColumnPath::from("text.with.dot")),
                mode != 0
            );
        }
        assert!(
            PsrOptions {
                dictionary: 3,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .is_err()
        );
        assert!(
            PsrOptions {
                statistics: 2,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .is_err()
        );
        assert!(
            PsrOptions {
                page_checksum: 2,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .is_err()
        );
        assert!(
            PsrOptions {
                size_statistics_level: 3,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .is_err()
        );
        for level in 0..=2 {
            assert!(
                PsrOptions {
                    size_statistics_level: level,
                    ..Default::default()
                }
                .properties("test".into(), vec![])
                .is_ok()
            );
        }
        assert_eq!(
            PsrOptions::default()
                .properties("test".into(), vec![])
                .unwrap()
                .statistics_truncate_length(),
            Some(4096)
        );
        assert_eq!(
            PsrOptions {
                max_statistics_size: 128,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .unwrap()
            .statistics_truncate_length(),
            Some(128)
        );
        assert_eq!(
            PsrOptions {
                max_statistics_size: 0,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .unwrap()
            .statistics_truncate_length(),
            None
        );
        assert!(
            PsrOptions::default()
                .properties("test".into(), vec![])
                .is_ok()
        );
        assert!(
            PsrOptions {
                page_checksum: 1,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .is_ok()
        );
    }

    #[test]
    fn advanced_properties_emit_page_indexes_and_sorting_metadata() {
        let properties = PsrOptions::default()
            .properties_with_advanced(
                "test".into(),
                vec![],
                vec![],
                0,
                true,
                vec![SortingColumn {
                    column_idx: 1,
                    descending: true,
                    nulls_first: false,
                }],
            )
            .unwrap();
        assert!(!properties.offset_index_disabled());
        assert_eq!(
            properties.sorting_columns().unwrap(),
            &[SortingColumn {
                column_idx: 1,
                descending: true,
                nulls_first: false,
            }]
        );

        let no_indexes = PsrOptions::default()
            .properties_with_advanced("test".into(), vec![], vec![], 0, false, vec![])
            .unwrap();
        assert!(no_indexes.offset_index_disabled());

        assert!(
            PsrOptions {
                statistics: 0,
                ..Default::default()
            }
            .properties_with_advanced("test".into(), vec![], vec![], 0, true, vec![])
            .is_err()
        );
    }

    #[test]
    fn alp_encoding_maps_globally_and_per_column() {
        use parquet::basic::Encoding;
        let properties = PsrOptions::default()
            .properties_with_columns(
                "test".into(),
                vec![],
                vec![ColumnOptions {
                    path: "float_col".into(),
                    encoding: Some(10),
                    compression: None,
                    compression_level: None,
                    dictionary: Some(false),
                    statistics: None,
                    page_index: None,
                    bloom_filter: None,
                    bloom_filter_fpp: None,
                    bloom_filter_ndv: None,
                }],
                10,
            )
            .unwrap();
        assert_eq!(
            properties.encoding(&ColumnPath::from("float_col")),
            Some(Encoding::ALP)
        );
        assert_eq!(
            properties.encoding(&ColumnPath::from("double_col")),
            Some(Encoding::ALP)
        );
    }

    #[test]
    fn bloom_filter_properties_validate_and_apply_globally_and_per_column() {
        let default_props = PsrOptions::default()
            .properties("test".into(), vec![])
            .unwrap();
        assert!(
            default_props
                .bloom_filter_properties(&ColumnPath::from("id"))
                .is_none()
        );

        let enabled = PsrOptions {
            bloom_filter_enabled: 1,
            bloom_filter_fpp: 0.01,
            bloom_filter_ndv: 500,
            ..Default::default()
        }
        .properties_with_columns(
            "test".into(),
            vec![],
            vec![
                ColumnOptions {
                    path: "enabled_ then_disabled".into(),
                    encoding: None,
                    compression: None,
                    compression_level: None,
                    dictionary: None,
                    statistics: None,
                    page_index: None,
                    bloom_filter: Some(true),
                    bloom_filter_fpp: Some(0.03),
                    bloom_filter_ndv: Some(999),
                },
                ColumnOptions {
                    path: "enabled_ then_disabled".into(),
                    encoding: None,
                    compression: None,
                    compression_level: None,
                    dictionary: None,
                    statistics: None,
                    page_index: None,
                    bloom_filter: Some(false),
                    bloom_filter_fpp: None,
                    bloom_filter_ndv: None,
                },
                ColumnOptions {
                    path: "custom".into(),
                    encoding: None,
                    compression: None,
                    compression_level: None,
                    dictionary: None,
                    statistics: None,
                    page_index: None,
                    bloom_filter: Some(true),
                    bloom_filter_fpp: Some(0.02),
                    bloom_filter_ndv: Some(1234),
                },
            ],
            0,
        )
        .unwrap();

        let id_bf = enabled
            .bloom_filter_properties(&ColumnPath::from("id"))
            .unwrap();
        assert_eq!(id_bf.fpp(), 0.01);
        assert_eq!(id_bf.ndv(), 500);

        let custom_bf = enabled
            .bloom_filter_properties(&ColumnPath::from("custom"))
            .unwrap();
        assert_eq!(custom_bf.fpp(), 0.02);
        assert_eq!(custom_bf.ndv(), 1234);

        let per_col_only = PsrOptions::default()
            .properties_with_columns(
                "test".into(),
                vec![],
                vec![
                    ColumnOptions {
                        path: "col_a".into(),
                        encoding: None,
                        compression: None,
                        compression_level: None,
                        dictionary: None,
                        statistics: None,
                        page_index: None,
                        bloom_filter: Some(true),
                        bloom_filter_fpp: Some(0.02),
                        bloom_filter_ndv: Some(1234),
                    },
                    ColumnOptions {
                        path: "col_a".into(),
                        encoding: None,
                        compression: None,
                        compression_level: None,
                        dictionary: None,
                        statistics: None,
                        page_index: None,
                        bloom_filter: Some(false),
                        bloom_filter_fpp: None,
                        bloom_filter_ndv: None,
                    },
                ],
                0,
            )
            .unwrap();
        assert!(
            per_col_only
                .bloom_filter_properties(&ColumnPath::from("col_a"))
                .is_none()
        );

        for invalid_fpp in [0.0, -0.1, 1.0, 1.5, f64::NAN, f64::INFINITY] {
            assert!(
                PsrOptions {
                    bloom_filter_fpp: invalid_fpp,
                    ..Default::default()
                }
                .properties("test".into(), vec![])
                .is_err()
            );
        }
        assert!(
            PsrOptions {
                bloom_filter_enabled: 2,
                ..Default::default()
            }
            .properties("test".into(), vec![])
            .is_err()
        );
    }
}
