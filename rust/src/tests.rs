use std::ffi::c_void;
use std::io::Write;
use std::sync::Mutex;

use parquet::file::reader::{FileReader, SerializedFileReader};
use parquet::record::RowAccessor;

use crate::parquet_file_writer::{CallbackSink, ColumnDefinition, ParquetFileWriter};

mod dependency_versions {
    use std::collections::BTreeMap;
    use std::path::Path;

    fn is_arrow_parquet(name: &str) -> bool {
        name == "arrow"
            || name.starts_with("arrow-")
            || name == "parquet"
            || name.starts_with("parquet-")
    }

    fn check_versions(dependencies: &serde_json::Value, lock: &str) -> Result<String, String> {
        let dependencies = dependencies
            .as_array()
            .ok_or("Cargo metadata is missing dependencies")?;
        let mut direct = BTreeMap::new();
        let mut expected = None;
        for dependency in dependencies {
            let name = dependency["name"]
                .as_str()
                .ok_or("Cargo metadata dependency is missing a name")?;
            if !is_arrow_parquet(name) {
                continue;
            }
            let requirement = dependency["req"]
                .as_str()
                .ok_or_else(|| format!("{name}: missing version requirement"))?;
            let version = requirement
                .strip_prefix('=')
                .filter(|value| !value.is_empty() && !value.contains(','))
                .ok_or_else(|| format!("{name}: expected an exact pin, got {requirement}"))?;
            if let Some(expected) = expected {
                if version != expected {
                    return Err(format!("{name}: expected {expected}, got {version}"));
                }
            } else {
                expected = Some(version);
            }
            direct.insert(name, false);
        }
        let expected = expected.ok_or("No Arrow or Parquet dependencies found")?;
        if !direct.contains_key("parquet") || !direct.keys().any(|name| name.starts_with("arrow-"))
        {
            return Err("Expected direct Parquet and Arrow dependencies".into());
        }

        for block in lock.split("[[package]]").skip(1) {
            let field = |key: &str| {
                block.lines().find_map(|line| {
                    line.trim()
                        .strip_prefix(key)?
                        .trim()
                        .strip_prefix('=')?
                        .trim()
                        .strip_prefix('"')?
                        .strip_suffix('"')
                })
            };
            let name = field("name").ok_or("Cargo.lock package is missing a name")?;
            if !is_arrow_parquet(name) {
                continue;
            }
            let version =
                field("version").ok_or_else(|| format!("{name}: missing lock version"))?;
            if version != expected {
                return Err(format!(
                    "Cargo.lock {name}: expected {expected}, got {version}"
                ));
            }
            if let Some(found) = direct.get_mut(name) {
                *found = true;
            }
        }
        for (name, found) in direct {
            if !found {
                return Err(format!("Cargo.lock is missing {name}"));
            }
        }
        Ok(expected.to_owned())
    }

    fn version_after<'a>(text: &'a str, marker: &str) -> Option<&'a str> {
        let (_, text) = text.split_once(marker)?;
        text.split(|c: char| !c.is_ascii_digit() && c != '.')
            .find(|token| {
                let parts: Vec<_> = token.split('.').collect();
                parts.len() == 3
                    && parts
                        .iter()
                        .all(|part| !part.is_empty() && part.bytes().all(|c| c.is_ascii_digit()))
            })
    }

    fn check_document(path: &str, content: &str, expected: &str) -> Result<(), String> {
        let version = content
            .lines()
            .filter(|line| line.to_ascii_lowercase().contains("parquet"))
            .find_map(|line| version_after(line, "crate"))
            .ok_or_else(|| format!("{path}: missing current Parquet crate version"))?;
        if version != expected {
            return Err(format!("{path}: expected {expected}, got {version}"));
        }
        Ok(())
    }

    #[test]
    fn check() {
        let root = Path::new(env!("CARGO_MANIFEST_DIR"))
            .parent()
            .expect("repository root");
        let output =
            std::process::Command::new(std::env::var_os("CARGO").unwrap_or_else(|| "cargo".into()))
                .args([
                    "metadata",
                    "--offline",
                    "--no-deps",
                    "--format-version",
                    "1",
                ])
                .current_dir(root.join("rust"))
                .output()
                .expect("run cargo metadata");
        assert!(
            output.status.success(),
            "cargo metadata failed: {}",
            String::from_utf8_lossy(&output.stderr)
        );
        let metadata: serde_json::Value = serde_json::from_slice(&output.stdout).unwrap();
        let package = metadata["packages"]
            .as_array()
            .unwrap()
            .iter()
            .find(|package| package["name"] == "parquet_sharp_rust_ffi")
            .expect("native package metadata");
        let lock =
            std::fs::read_to_string(root.join("rust").join("Cargo.lock")).expect("read Cargo.lock");
        let version = check_versions(&package["dependencies"], &lock)
            .unwrap_or_else(|error| panic!("{error}"));
        let documents: &[&[&str]] = &[
            &["README.md"],
            &["README.NuGet.md"],
            &["llms.txt"],
            &["AGENTS.md"],
            &[".github", "copilot-instructions.md"],
            &["skills", "parquetsharprust", "SKILL.md"],
            &["docs", "parquet-spec-compatibility.md"],
        ];
        for parts in documents {
            let path = parts
                .iter()
                .fold(root.to_path_buf(), |path, part| path.join(part));
            let content = std::fs::read_to_string(&path)
                .unwrap_or_else(|error| panic!("{}: {error}", path.display()));
            check_document(&path.display().to_string(), &content, &version)
                .unwrap_or_else(|error| panic!("{error}"));
        }
        let compatibility =
            std::fs::read_to_string(root.join("docs").join("parquet-spec-compatibility.md"))
                .unwrap();
        let variant = compatibility
            .lines()
            .find_map(|line| version_after(line, "parquet-variant"))
            .expect("current parquet-variant version");
        assert_eq!(variant, version, "parquet-variant documentation");
    }

    #[test]
    fn rejects_inconsistent_versions_and_ignores_historical_results() {
        let dependencies = serde_json::json!([
            {"name": "parquet", "req": "=1.2.3"},
            {"name": "arrow-schema", "req": "=1.2.3"}
        ]);
        let lock = "\n[[package]]\nname = \"parquet\"\nversion = \"1.2.3\"\n\
                    [[package]]\nname = \"arrow-schema\"\nversion = \"1.2.3\"\n";
        assert_eq!(check_versions(&dependencies, lock).unwrap(), "1.2.3");
        assert!(check_versions(&dependencies, &lock.replace("1.2.3", "1.2.2")).is_err());
        let mixed_lock =
            format!("{lock}[[package]]\nname = \"arrow-buffer\"\nversion = \"1.2.2\"\n");
        assert!(check_versions(&dependencies, &mixed_lock).is_err());
        assert!(check_versions(&dependencies, "").is_err());
        let mut mismatch = dependencies.clone();
        mismatch[1]["req"] = serde_json::json!("=1.2.2");
        assert!(check_versions(&mismatch, lock).is_err());
        mismatch[1]["req"] = serde_json::json!("1.2.3");
        assert!(check_versions(&mismatch, lock).is_err());
        assert!(
            check_document("README", "Parquet crate `1.2.3`\nBenchmark: 1.0.0", "1.2.3").is_ok()
        );
        assert!(check_document("README", "Parquet crate `1.2.2`", "1.2.3").is_err());
        assert!(check_document("README", "Parquet", "1.2.3").is_err());
    }
}

struct Sink {
    file: std::fs::File,
    fail: bool,
    calls: usize,
}

unsafe extern "C" fn write(context: *mut c_void, bytes: *const u8, length: usize) -> i32 {
    // SAFETY: Test callers pass `&sink as *const Mutex<Sink> as *mut c_void` and keep `sink`
    // alive for the entire lifetime of the writer using this callback.
    let sink = unsafe { &*context.cast::<Mutex<Sink>>() };
    let mut sink = sink.lock().unwrap();
    sink.calls += 1;
    if sink.fail {
        return -1;
    }
    // SAFETY: `CallbackSink::write` only invokes `write` for non-empty valid `[u8]` slices.
    let data = unsafe { std::slice::from_raw_parts(bytes, length) };
    match sink.file.write_all(data) {
        Ok(()) => 0,
        Err(_) => -1,
    }
}

fn create(sink: &Mutex<Sink>, compression: u32) -> ParquetFileWriter {
    ParquetFileWriter::new(
        CallbackSink {
            context: sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![
            ColumnDefinition {
                name: "id".into(),
                nullable: false,
                field_id: 42,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "optional value".into(),
                nullable: true,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
        ],
        compression,
    )
    .unwrap()
}

#[test]
fn native_abi_and_struct_layout_are_stable_on_64_bit_targets() {
    use crate::{
        ffi::{PsrColumn, PsrColumnEncoding, PsrColumnOptions, PsrSortingColumn},
        schema::PsrType,
        writer_properties::PsrOptions,
    };
    assert_eq!(size_of::<usize>(), 8);
    assert_eq!(size_of::<PsrType>(), 36);
    assert_eq!(std::mem::offset_of!(PsrType, unit), 28);
    assert_eq!(size_of::<PsrOptions>(), 80);
    assert_eq!(std::mem::offset_of!(PsrOptions, page_checksum), 10);
    assert_eq!(std::mem::offset_of!(PsrOptions, bloom_filter_enabled), 11);
    assert_eq!(std::mem::offset_of!(PsrOptions, size_statistics_level), 12);
    assert_eq!(std::mem::offset_of!(PsrOptions, page_size), 16);
    assert_eq!(std::mem::offset_of!(PsrOptions, max_statistics_size), 48);
    assert_eq!(std::mem::offset_of!(PsrOptions, writer_version), 56);
    assert_eq!(std::mem::offset_of!(PsrOptions, bloom_filter_fpp), 64);
    assert_eq!(std::mem::offset_of!(PsrOptions, bloom_filter_ndv), 72);
    assert_eq!(crate::psr_abi_version(), 12);
    assert_eq!(size_of::<PsrColumn>(), 80);
    assert_eq!(std::mem::offset_of!(PsrColumn, data_type), 24);
    assert_eq!(std::mem::offset_of!(PsrColumn, schema_json), 64);
    assert_eq!(std::mem::offset_of!(PsrColumn, schema_json_length), 72);
    assert_eq!(size_of::<PsrColumnEncoding>(), 24);
    assert_eq!(std::mem::offset_of!(PsrColumnEncoding, encoding), 16);
    assert_eq!(size_of::<PsrColumnOptions>(), 48);
    assert_eq!(std::mem::offset_of!(PsrColumnOptions, write_page_index), 26);
    assert_eq!(std::mem::offset_of!(PsrColumnOptions, bloom_filter), 27);
    assert_eq!(std::mem::offset_of!(PsrColumnOptions, bloom_filter_fpp), 32);
    assert_eq!(std::mem::offset_of!(PsrColumnOptions, bloom_filter_ndv), 40);
    assert_eq!(size_of::<PsrSortingColumn>(), 8);
    assert_eq!(std::mem::offset_of!(PsrSortingColumn, descending), 4);
    assert_eq!(std::mem::offset_of!(PsrSortingColumn, nulls_first), 5);
}

#[test]
fn finalized_metadata_export_owns_snapshot_and_resets_outputs_on_failure() {
    use crate::ffi::*;
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    let generation = writer.append_row_group().unwrap();
    let first = writer.next_column(generation).unwrap();
    writer
        .write_batch(generation, first, &[7, 11], &[])
        .unwrap();
    let second = writer.next_column(generation).unwrap();
    writer
        .write_batch(generation, second, &[9], &[1, 0])
        .unwrap();
    writer.metadata("source".into(), "snapshot".into()).unwrap();
    let handle = Box::into_raw(Box::new(Mutex::new(writer))).cast();
    let mut result = std::ptr::null_mut();
    let mut length = 0;
    let mut error = std::ptr::null_mut();
    // SAFETY: `handle` is a valid heap-allocated `Mutex<ParquetFileWriter>` pointer, output pointers
    // reference stack variables, and returned error/buffer allocations are freed with their matching
    // FFI release functions.
    unsafe {
        assert_ne!(
            psr_writer_close_with_metadata(
                handle,
                std::ptr::null_mut(),
                &mut length,
                std::ptr::null(),
                &mut error
            ),
            0
        );
        psr_error_free(error);
        assert_eq!(
            psr_writer_close_with_metadata(
                handle,
                &mut result,
                &mut length,
                std::ptr::null(),
                &mut error
            ),
            0
        );
        assert!(error.is_null());
        psr_writer_free(handle);
        let snapshot = std::slice::from_raw_parts(result, length).to_vec();
        psr_reader_buffer_free(result, length);
        let bytes = std::fs::read(output.path()).unwrap();
        assert_eq!(
            snapshot,
            crate::parquet_reader::metadata_json(&bytes, None).unwrap()
        );
        let parsed: serde_json::Value = serde_json::from_slice(&snapshot).unwrap();
        assert_eq!(parsed["rowGroups"][0]["columns"][0]["numValues"], 2);
        assert_eq!(
            parsed["rowGroups"][0]["columns"][0]["statistics"]["numValues"],
            2
        );
        assert_eq!(
            parsed["rowGroups"][0]["columns"][0]["cryptoMetadata"],
            serde_json::Value::Null
        );
        assert_eq!(parsed["rowGroups"][0]["columns"][1]["numValues"], 2);
        assert_eq!(
            parsed["rowGroups"][0]["columns"][1]["statistics"]["nullCount"],
            1
        );
        assert_eq!(
            parsed["rowGroups"][0]["columns"][1]["statistics"]["numValues"],
            1
        );
        assert_eq!(
            parsed["rowGroups"][0]["columns"][1]["cryptoMetadata"],
            serde_json::Value::Null
        );
        result = std::ptr::dangling_mut();
        length = usize::MAX;
        assert_ne!(
            psr_writer_close_with_metadata(
                std::ptr::null_mut(),
                &mut result,
                &mut length,
                std::ptr::null(),
                &mut error
            ),
            0
        );
        assert!(result.is_null());
        assert_eq!(length, 0);
        psr_error_free(error);
    }
}

fn nested_columns() -> Vec<ColumnDefinition> {
    [false, true]
        .into_iter()
        .enumerate()
        .map(|(index, nullable)| ColumnDefinition {
            name: "value".into(),
            nullable,
            field_id: index as i32 + 10,
            data_type: crate::schema::PsrType {
                physical: 1,
                length: -1,
                ..Default::default()
            },
        })
        .collect()
}

fn nested_tree() -> serde_json::Value {
    serde_json::json!({
        "name": "records", "repetition": 0, "fieldId": 7, "logicalType": "none",
        "children": [
            {"name": "left", "repetition": 0, "fieldId": 1, "logicalType": "none",
             "children": [
                 {"name": "value", "repetition": 0, "fieldId": 10, "columnIndex": 0}
             ]},
            {"name": "right", "repetition": 0, "fieldId": -1, "logicalType": "none",
             "children": [
                 {"name": "inner", "repetition": 0, "fieldId": 2, "logicalType": "none",
                  "children": [
                      {"name": "value", "repetition": 1, "fieldId": 11, "columnIndex": 1}
                  ]}
             ]}
        ]
    })
}

fn rewrite_row_group_count(original: &[u8], row_count: i64) -> Vec<u8> {
    use parquet::file::metadata::{ParquetMetaDataReader, ParquetMetaDataWriter};
    let metadata = ParquetMetaDataReader::new()
        .parse_and_finish(&bytes::Bytes::copy_from_slice(original))
        .unwrap();
    let row_group = metadata
        .row_group(0)
        .clone()
        .into_builder()
        .set_num_rows(row_count)
        .build()
        .unwrap();
    let metadata = metadata
        .into_builder()
        .set_row_groups(vec![row_group])
        .build();
    let footer_len = u32::from_le_bytes(
        original[original.len() - 8..original.len() - 4]
            .try_into()
            .unwrap(),
    ) as usize;
    let mut crafted = original[..original.len() - 8 - footer_len].to_vec();
    let footer_start = crafted.len();
    ParquetMetaDataWriter::new(&mut crafted, &metadata)
        .finish()
        .unwrap();
    let footer_len = (crafted.len() - footer_start) as u32;
    crafted.extend_from_slice(&footer_len.to_le_bytes());
    crafted.extend_from_slice(b"PAR1");
    crafted
}

#[test]
fn oversized_row_group_counts_fail_after_bounded_column_reads() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 0);
    let generation = writer.append_row_group().unwrap();
    let column = writer.next_column(generation).unwrap();
    writer.write_batch(generation, column, &[7], &[]).unwrap();
    let column = writer.next_column(generation).unwrap();
    writer.write_batch(generation, column, &[9], &[1]).unwrap();
    writer.close().unwrap();
    let original = std::fs::read(output.path()).unwrap();
    crate::parquet_reader::ParquetFileReaderState::from_source_with_limits(
        crate::parquet_reader::ReaderSource::Bytes(crate::parquet_reader::BytesSource(
            bytes::Bytes::from(original.clone()),
        )),
        None,
        16,
        1024,
    )
    .unwrap();
    let crafted = rewrite_row_group_count(&original, i64::MAX);
    let baseline = crate::thread_allocated_bytes();
    let (reader, _) = crate::parquet_reader::ParquetFileReaderState::from_source(
        crate::parquet_reader::ReaderSource::Bytes(crate::parquet_reader::BytesSource(
            bytes::Bytes::from(crafted),
        )),
        None,
    )
    .unwrap();
    assert!(reader.column_json(0, 0).is_err());
    assert!(reader.column_binary(0, 0).is_err());
    assert!(crate::thread_allocated_bytes() - baseline < 4 * 1024 * 1024);
}

#[test]
fn ffi_required_groups_roundtrip_values_paths_and_schema_tree() {
    use crate::ffi::*;
    use crate::writer_properties::PsrOptions;
    use std::ffi::CStr;

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let tree = nested_tree();
    let json = serde_json::to_vec(&tree).unwrap();
    let definitions = nested_columns();
    let columns = definitions
        .iter()
        .enumerate()
        .map(|(index, column)| PsrColumn {
            name: column.name.as_ptr(),
            name_length: column.name.len(),
            nullable: column.nullable as u8,
            field_id: column.field_id,
            data_type: column.data_type,
            schema_json: if index == 0 {
                json.as_ptr()
            } else {
                std::ptr::null()
            },
            schema_json_length: if index == 0 { json.len() } else { 0 },
        })
        .collect::<Vec<_>>();
    let path = b"right.inner.value";
    let column_options = PsrColumnOptions {
        path: path.as_ptr(),
        path_length: path.len(),
        compression: 1,
        compression_level: i32::MIN,
        dictionary: 0,
        statistics: 0,
        write_page_index: 0,
        bloom_filter: 0,
        bloom_filter_fpp: 0.0,
        bloom_filter_ndv: 0,
    };
    let options = PsrOptions {
        compression: 0,
        ..Default::default()
    };
    let mut handle = std::ptr::null_mut();
    let mut error = std::ptr::null_mut();
    // SAFETY: All pointers passed to the FFI writer entrypoints reference valid local stack values
    // and slices that outlive the synchronous FFI calls, and `handle` is freed exactly once.
    unsafe {
        let status = psr_writer_create_with_column_options(
            columns.as_ptr(),
            columns.len(),
            &options,
            b"nested-test".as_ptr(),
            11,
            &column_options,
            1,
            &sink as *const _ as *mut c_void,
            Some(write),
            &mut handle,
            &mut error,
        );
        assert_eq!(
            status,
            0,
            "{}",
            if error.is_null() {
                "".into()
            } else {
                CStr::from_ptr(error).to_string_lossy()
            }
        );
        let mut generation = 0;
        assert_eq!(
            psr_writer_append_row_group(handle, &mut generation, &mut error),
            0
        );
        for (index, values, levels) in [
            (0, vec![1_i32, 2, 3], vec![]),
            (1, vec![10_i32, 30], vec![1_i16, 0, 1]),
        ] {
            let mut actual_index = u32::MAX;
            assert_eq!(
                psr_writer_next_column(handle, generation, &mut actual_index, &mut error),
                0
            );
            assert_eq!(actual_index, index);
            let bytes = values
                .iter()
                .flat_map(|value| value.to_le_bytes())
                .collect::<Vec<_>>();
            assert_eq!(
                psr_writer_write_batch(
                    handle,
                    generation,
                    index,
                    bytes.as_ptr(),
                    bytes.len(),
                    values.len(),
                    levels.as_ptr(),
                    levels.len(),
                    std::ptr::null(),
                    &mut error,
                ),
                0
            );
        }
        assert_eq!(psr_writer_close(handle, std::ptr::null(), &mut error), 0);
        psr_writer_free(handle);
    }
    let bytes = std::fs::read(output.path()).unwrap();
    let metadata: serde_json::Value =
        serde_json::from_slice(&crate::parquet_reader::metadata_json(&bytes, None).unwrap())
            .unwrap();
    assert_eq!(metadata["schemaTree"], tree);
    assert_eq!(
        metadata["schema"][0]["path"],
        serde_json::json!(["left", "value"])
    );
    assert_eq!(
        metadata["schema"][1]["path"],
        serde_json::json!(["right", "inner", "value"])
    );
    assert_eq!(
        metadata["rowGroups"][0]["columns"][0]["compression"],
        "UNCOMPRESSED"
    );
    assert_eq!(
        metadata["rowGroups"][0]["columns"][1]["compression"],
        "SNAPPY"
    );
    for (index, values, levels) in [
        (0, serde_json::json!([1, 2, 3]), serde_json::Value::Null),
        (1, serde_json::json!([10, 30]), serde_json::json!([1, 0, 1])),
    ] {
        let column: serde_json::Value = serde_json::from_slice(
            &crate::parquet_reader::column_json(&bytes, 0, index, None).unwrap(),
        )
        .unwrap();
        assert_eq!(column["recordCount"], 3);
        assert_eq!(column["values"], values);
        assert_eq!(column["definitionLevels"], levels);
    }
}

#[test]
fn writer_rejects_unsupported_or_inconsistent_schema_trees() {
    let mut cases = Vec::new();
    for repetition in [2, 3] {
        let mut tree = nested_tree();
        tree["children"][0]["repetition"] = repetition.into();
        cases.push(tree);
    }
    for logical in ["list", "map", "unsupported"] {
        let mut tree = nested_tree();
        tree["children"][0]["logicalType"] = logical.into();
        cases.push(tree);
    }
    for (key, value) in [
        ("repetition", serde_json::json!(2)),
        ("columnIndex", serde_json::json!(1)),
        ("name", serde_json::json!("wrong")),
        ("fieldId", serde_json::json!(99)),
        ("children", serde_json::json!([])),
        ("physicalType", serde_json::json!("DOUBLE")),
    ] {
        let mut tree = nested_tree();
        tree["children"][0]["children"][0][key] = value;
        cases.push(tree);
    }
    let mut missing = nested_tree();
    missing["children"].as_array_mut().unwrap().pop();
    cases.push(missing);
    let mut duplicate = nested_tree();
    duplicate["children"][1]["name"] = "left".into();
    cases.push(duplicate);
    for tree in cases {
        let json = serde_json::to_vec(&tree).unwrap();
        assert!(
            crate::schema::writer_schema(&nested_columns(), Some(&json)).is_err(),
            "{tree}"
        );
    }
    let mut invalid_type = nested_columns();
    invalid_type[1].data_type.physical = u32::MAX;
    assert!(
        crate::schema::writer_schema(
            &invalid_type,
            Some(&serde_json::to_vec(&nested_tree()).unwrap())
        )
        .is_err()
    );
}

#[test]
fn nested_binary_columns_use_full_paths_for_automatic_dictionaries() {
    use crate::writer_properties::PsrOptions;
    use crate::writer_properties::WriterAdvancedOptions;

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut columns = nested_columns();
    columns[1].data_type.physical = 5;
    columns[1].data_type.logical = 2;
    let mut writer = ParquetFileWriter::with_advanced_options(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        columns,
        PsrOptions {
            compression: 0,
            dictionary: 2,
            ..Default::default()
        },
        "nested-test".into(),
        vec![],
        WriterAdvancedOptions {
            schema_json: Some(serde_json::to_vec(&nested_tree()).unwrap()),
            ..Default::default()
        },
    )
    .unwrap();
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 0, &[1, 2, 3], &[]))
        .unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_encoded(generation, 1, b"\x01\0\0\0a\x01\0\0\0a", 2, &[1, 0, 1]))
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();
    let bytes = std::fs::read(output.path()).unwrap();
    let metadata: serde_json::Value =
        serde_json::from_slice(&crate::parquet_reader::metadata_json(&bytes, None).unwrap())
            .unwrap();
    assert!(
        metadata["rowGroups"][0]["columns"][1]["encodings"]
            .as_array()
            .unwrap()
            .iter()
            .any(|encoding| encoding == "RLE_DICTIONARY")
    );
    let column: serde_json::Value =
        serde_json::from_slice(&crate::parquet_reader::column_json(&bytes, 0, 1, None).unwrap())
            .unwrap();
    assert_eq!(column["values"], serde_json::json!([[97], [97]]));
    assert_eq!(column["definitionLevels"], serde_json::json!([1, 0, 1]));
}

#[test]
fn repeated_batches_preserve_null_empty_and_nullable_elements_and_reject_invalid_levels() {
    use crate::writer_properties::PsrOptions;
    use crate::writer_properties::WriterAdvancedOptions;
    let schema = serde_json::to_vec(&serde_json::json!({
        "name": "schema", "repetition": 0, "fieldId": -1, "logicalType": "none",
        "children": [{
            "name": "values", "repetition": 1, "fieldId": 7, "logicalType": "list",
            "children": [{
                "name": "list", "repetition": 2, "fieldId": -1, "logicalType": "none",
                "children": [{"name": "element", "repetition": 1, "fieldId": 77, "columnIndex": 0}]
            }]
        }]
    }))
    .unwrap();
    for invalid in 0..6 {
        let output = tempfile::NamedTempFile::new().unwrap();
        let sink = Mutex::new(Sink {
            file: output.reopen().unwrap(),
            fail: false,
            calls: 0,
        });
        let mut writer = ParquetFileWriter::with_advanced_options(
            CallbackSink {
                context: &sink as *const _ as usize,
                callback: write,
                enabled: true,
            },
            vec![ColumnDefinition {
                name: "element".into(),
                nullable: true,
                field_id: 77,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            }],
            PsrOptions::default(),
            "repeated-test".into(),
            vec![],
            WriterAdvancedOptions {
                schema_json: Some(schema.clone()),
                ..Default::default()
            },
        )
        .unwrap();
        let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
        writer.apply(|w| w.next_column(generation)).unwrap();
        let bytes = [10_i32, 30]
            .iter()
            .flat_map(|value| value.to_le_bytes())
            .collect::<Vec<_>>();
        match invalid {
            0 => {
                writer
                    .apply(|w| {
                        w.write_encoded_levels(
                            generation,
                            0,
                            &bytes,
                            2,
                            &[0, 1, 2, 3, 2, 3],
                            &[0, 0, 0, 0, 1, 1],
                        )
                    })
                    .unwrap();
                writer
                    .apply(|w| w.write_encoded_levels(generation, 0, &[], 0, &[1], &[0]))
                    .unwrap();
                writer.apply(ParquetFileWriter::close).unwrap();
                let data = std::fs::read(output.path()).unwrap();
                let column: serde_json::Value = serde_json::from_slice(
                    &crate::parquet_reader::column_json(&data, 0, 0, None).unwrap(),
                )
                .unwrap();
                assert_eq!(column["recordCount"], 7);
                assert_eq!(column["values"], serde_json::json!([10, 30]));
                assert_eq!(
                    column["definitionLevels"],
                    serde_json::json!([0, 1, 2, 3, 2, 3, 1])
                );
                assert_eq!(
                    column["repetitionLevels"],
                    serde_json::json!([0, 0, 0, 0, 1, 1, 0])
                );
                let reader = SerializedFileReader::new(output.reopen().unwrap()).unwrap();
                assert_eq!(reader.metadata().file_metadata().num_rows(), 5);
            }
            1 => assert!(
                writer
                    .apply(|w| w.write_encoded_levels(generation, 0, &bytes, 2, &[3, 3], &[1, 1]))
                    .is_err()
            ),
            2 => assert!(
                writer
                    .apply(|w| w.write_encoded_levels(generation, 0, &bytes, 2, &[3, 3], &[0, 2]))
                    .is_err()
            ),
            3 => assert!(
                writer
                    .apply(|w| w.write_encoded_levels(generation, 0, &bytes, 2, &[3, 3], &[0]))
                    .is_err()
            ),
            4 => assert!(
                writer
                    .apply(|w| w.write_encoded_levels(generation, 0, &[], 0, &[1, 1], &[0, 1]))
                    .is_err()
            ),
            _ => assert!(
                writer
                    .apply(|w| w.write_encoded(generation, 0, &bytes, 2, &[3, 3]))
                    .is_err()
            ),
        }
    }
}

#[test]
fn metadata_preserves_unsupported_shapes_but_value_reads_reject_them() {
    use parquet::file::writer::SerializedFileWriter;
    use parquet::schema::parser::parse_message_type;
    use std::sync::Arc;

    for (message, repetition, logical) in [
        (
            "message root { REPEATED group g { REQUIRED INT32 v; } }",
            2,
            "none",
        ),
        (
            "message root { REQUIRED group g { REPEATED INT32 v; } }",
            0,
            "none",
        ),
        (
            "message root { REQUIRED group g (LIST) { REPEATED INT32 v; } }",
            0,
            "list",
        ),
    ] {
        let schema = Arc::new(parse_message_type(message).unwrap());
        let descriptor = parquet::schema::types::SchemaDescriptor::new(Arc::clone(&schema));
        let mut writer =
            SerializedFileWriter::new(std::io::Cursor::new(Vec::new()), schema, Default::default())
                .unwrap();
        let mut group = writer.next_row_group().unwrap();
        let mut index = 0;
        while let Some(mut column) = group.next_column().unwrap() {
            let repetitions = (descriptor.column(index).max_rep_level() > 0).then_some([0_i16]);
            let definitions = [descriptor.column(index).max_def_level()];
            column
                .typed::<parquet::data_type::Int32Type>()
                .write_batch(
                    &[42],
                    Some(&definitions),
                    repetitions.as_ref().map(|levels| levels.as_slice()),
                )
                .unwrap();
            column.close().unwrap();
            index += 1;
        }
        group.close().unwrap();
        let bytes = writer.into_inner().unwrap().into_inner();
        let metadata: serde_json::Value =
            serde_json::from_slice(&crate::parquet_reader::metadata_json(&bytes, None).unwrap())
                .unwrap();
        assert_eq!(
            metadata["schemaTree"]["children"][0]["repetition"],
            repetition
        );
        assert_eq!(
            metadata["schemaTree"]["children"][0]["logicalType"],
            logical
        );
        assert!(
            crate::parquet_reader::column_json(&bytes, 0, 0, None).is_err(),
            "{message}"
        );
    }
}

#[test]
fn per_column_page_indexes_write_only_the_selected_column_indexes_and_offsets() {
    use crate::writer_properties::WriterAdvancedOptions;
    use crate::writer_properties::{ColumnOptions, PsrOptions};

    for global in [false, true] {
        let output = tempfile::NamedTempFile::new().unwrap();
        let sink = Mutex::new(Sink {
            file: output.reopen().unwrap(),
            fail: false,
            calls: 0,
        });
        let names = ["literal.dot", "other"];
        let mut writer = ParquetFileWriter::with_advanced_options(
            CallbackSink {
                context: &sink as *const _ as usize,
                callback: write,
                enabled: true,
            },
            names
                .iter()
                .map(|name| ColumnDefinition {
                    name: (*name).into(),
                    nullable: false,
                    field_id: -1,
                    data_type: crate::schema::PsrType {
                        physical: 1,
                        length: -1,
                        ..Default::default()
                    },
                })
                .collect(),
            PsrOptions {
                page_size: 128,
                batch_size: 16,
                ..Default::default()
            },
            "selective-index-test".into(),
            vec![ColumnOptions {
                path: names[usize::from(global)].into(),
                encoding: None,
                compression: None,
                compression_level: None,
                dictionary: None,
                statistics: if global { Some(false) } else { None },
                page_index: Some(!global),
                bloom_filter: None,
                bloom_filter_fpp: None,
                bloom_filter_ndv: None,
            }],
            WriterAdvancedOptions {
                write_page_index: global,
                ..Default::default()
            },
        )
        .unwrap();
        let values: Vec<i32> = (0..2048).collect();
        for _ in 0..2 {
            let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
            for column in 0..2 {
                writer.apply(|w| w.next_column(generation)).unwrap();
                writer
                    .apply(|w| w.write_batch(generation, column, &values, &[]))
                    .unwrap();
            }
            writer.apply(|w| w.close_row_group(generation)).unwrap();
        }
        writer.apply(ParquetFileWriter::close).unwrap();
        let reader = SerializedFileReader::new(output.reopen().unwrap()).unwrap();
        for row_group in reader.metadata().row_groups() {
            for column in 0..2 {
                assert_eq!(
                    row_group.column(column).column_index_offset().is_some(),
                    column == 0
                );
                assert_eq!(
                    row_group.column(column).offset_index_offset().is_some(),
                    column == 0
                );
                assert_eq!(
                    row_group.column(column).statistics().is_some(),
                    !global || column == 0
                );
            }
        }
        let rows: Vec<_> = reader
            .get_row_iter(None)
            .unwrap()
            .map(|row| row.unwrap().get_int(0).unwrap())
            .collect();
        assert_eq!(rows, [values.clone(), values].concat());
    }
}

#[test]
fn unaligned_numeric_batches_use_the_copy_path() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 0);
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    let mut aligned = [0_u32; 3];
    // SAFETY: `aligned` is a valid initialized `[u32; 3]` array on the stack, and `u8` has alignment 1
    // with no invalid bit patterns.
    let bytes = unsafe {
        std::slice::from_raw_parts_mut(aligned.as_mut_ptr().cast::<u8>(), size_of_val(&aligned))
    };
    bytes[1..5].copy_from_slice(&i32::MIN.to_le_bytes());
    bytes[5..9].copy_from_slice(&i32::MAX.to_le_bytes());
    writer
        .apply(|w| w.write_encoded(generation, 0, &bytes[1..9], 2, &[]))
        .unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_encoded(generation, 1, &[], 0, &[0, 0]))
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();
    let reader = SerializedFileReader::new(output.reopen().unwrap()).unwrap();
    let values: Vec<_> = reader
        .get_row_iter(None)
        .unwrap()
        .map(|row| row.unwrap().get_int(0).unwrap())
        .collect();
    assert_eq!(values, vec![i32::MIN, i32::MAX]);
}

#[test]
fn advanced_writer_options_write_sorting_and_page_index_metadata() {
    use crate::writer_properties::PsrOptions;
    use crate::writer_properties::{ColumnEncoding, WriterAdvancedOptions};
    use parquet::file::metadata::SortingColumn;

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = ParquetFileWriter::with_advanced_options(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![
            ColumnDefinition {
                name: "id".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "rank".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
        ],
        PsrOptions::default(),
        "test".into(),
        vec![],
        WriterAdvancedOptions {
            default_encoding: 0,
            column_encodings: vec![ColumnEncoding {
                path: "id".into(),
                encoding: 0,
            }],
            write_page_index: true,
            sorting_columns: vec![SortingColumn {
                column_idx: 1,
                descending: true,
                nulls_first: false,
            }],
            ..Default::default()
        },
    )
    .unwrap();
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 0, &[1, 2, 3], &[]))
        .unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 1, &[3, 2, 1], &[]))
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();

    let reader = SerializedFileReader::new(output.reopen().unwrap()).unwrap();
    let row_group = reader.metadata().row_group(0);
    assert_eq!(
        row_group.sorting_columns().unwrap(),
        &[SortingColumn {
            column_idx: 1,
            descending: true,
            nulls_first: false,
        }]
    );
    for column in 0..2 {
        assert!(row_group.column(column).column_index_offset().is_some());
        assert!(row_group.column(column).offset_index_offset().is_some());
    }
}

#[test]
fn malformed_batches_fault_the_writer() {
    for (bytes, count, levels) in [
        (vec![1, 2, 3], 1, vec![]),
        (vec![0; 4], usize::MAX, vec![]),
        (vec![0; 4], 1, vec![1]),
    ] {
        let output = tempfile::NamedTempFile::new().unwrap();
        let sink = Mutex::new(Sink {
            file: output.reopen().unwrap(),
            fail: false,
            calls: 0,
        });
        let mut writer = create(&sink, 0);
        let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
        writer.apply(|w| w.next_column(generation)).unwrap();
        assert!(
            writer
                .apply(|w| w.write_encoded(generation, 0, &bytes, count, &levels))
                .is_err()
        );
        assert!(writer.apply(ParquetFileWriter::close).is_err());
    }
}

#[test]
fn repeated_batches_multiple_groups_and_nullable_values_round_trip() {
    for compression in [0, 1, 2, 3, 4, 5, 6] {
        let output = tempfile::NamedTempFile::new().unwrap();
        let sink = Mutex::new(Sink {
            file: output.reopen().unwrap(),
            fail: false,
            calls: 0,
        });
        let mut writer = create(&sink, compression);
        for _ in 0..2 {
            let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
            assert_eq!(writer.apply(|w| w.next_column(generation)).unwrap(), 0);
            writer
                .apply(|w| w.write_batch(generation, 0, &[1, 2], &[]))
                .unwrap();
            writer
                .apply(|w| w.write_batch(generation, 0, &[3], &[]))
                .unwrap();
            assert_eq!(writer.apply(|w| w.next_column(generation)).unwrap(), 1);
            writer
                .apply(|w| w.write_batch(generation, 1, &[7], &[1, 0]))
                .unwrap();
            writer
                .apply(|w| w.write_batch(generation, 1, &[9], &[1]))
                .unwrap();
        }
        writer
            .apply(|w| w.metadata("application".into(), "test".into()))
            .unwrap();
        writer.apply(ParquetFileWriter::close).unwrap();
        let reader = SerializedFileReader::new(output.reopen().unwrap()).unwrap();
        assert_eq!(reader.metadata().num_row_groups(), 2);
        assert_eq!(reader.metadata().file_metadata().num_rows(), 6);
        assert_eq!(
            reader
                .metadata()
                .file_metadata()
                .schema_descr()
                .column(0)
                .self_type()
                .get_basic_info()
                .id(),
            42
        );
        let rows: Vec<_> = reader
            .get_row_iter(None)
            .unwrap()
            .map(|row| {
                let row = row.unwrap();
                (row.get_int(0).unwrap(), row.get_int(1).ok())
            })
            .collect();
        assert_eq!(
            rows,
            vec![
                (1, Some(7)),
                (2, None),
                (3, Some(9)),
                (1, Some(7)),
                (2, None),
                (3, Some(9))
            ]
        );
        let metadata = reader
            .metadata()
            .file_metadata()
            .key_value_metadata()
            .unwrap();
        assert!(
            metadata
                .iter()
                .any(|kv| kv.key == "application" && kv.value.as_deref() == Some("test"))
        );
    }
}

#[test]
fn failure_removes_temporary_chunks_and_faults_writer() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    let path = writer.active_column(0).unwrap().temporary_path();
    writer
        .apply(|w| w.write_batch(generation, 0, &[1], &[]))
        .unwrap();
    assert!(path.exists());
    assert!(
        writer
            .apply(ParquetFileWriter::close)
            .unwrap_err()
            .to_string()
            .contains("missing columns")
    );
    assert!(!path.exists());
    assert!(writer.apply(ParquetFileWriter::append_row_group).is_err());
}

#[test]
fn unequal_row_counts_are_rejected() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 0, &[1, 2], &[]))
        .unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 1, &[1], &[1]))
        .unwrap();
    assert!(
        writer
            .apply(ParquetFileWriter::close)
            .unwrap_err()
            .to_string()
            .contains("row counts")
    );
}

#[test]
fn drop_never_calls_managed_sink_even_after_failure() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 0, &[1], &[]))
        .unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 1, &[], &[0]))
        .unwrap();
    sink.lock().unwrap().fail = true;
    assert!(writer.apply(ParquetFileWriter::close).is_err());
    let calls = sink.lock().unwrap().calls;
    drop(writer);
    assert_eq!(calls, sink.lock().unwrap().calls);
}

#[test]
fn abandoning_unfinished_writer_does_not_flush_buffered_output() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    writer.apply(ParquetFileWriter::append_row_group).unwrap();
    let calls = sink.lock().unwrap().calls;
    drop(writer);
    assert_eq!(calls, sink.lock().unwrap().calls);
}

#[test]
fn successful_close_removes_staged_column_files() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 0, &[1], &[]))
        .unwrap();
    let first = writer.active_column(0).unwrap().temporary_path();
    writer.apply(|w| w.next_column(generation)).unwrap();
    let second = writer.active_column(1).unwrap().temporary_path();
    writer
        .apply(|w| w.write_batch(generation, 1, &[], &[0]))
        .unwrap();
    assert!(first.exists() && second.exists());
    writer.apply(ParquetFileWriter::close).unwrap();
    assert!(!first.exists() && !second.exists());
}

#[test]
fn page_crc32_checksum_writing_and_verification_detects_corrupted_payloads() {
    use crate::writer_properties::PsrOptions;
    use bytes::Bytes;
    use parquet::file::reader::{FileReader, SerializedFileReader};

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = ParquetFileWriter::with_advanced_options(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![ColumnDefinition {
            name: "id".into(),
            nullable: false,
            field_id: -1,
            data_type: crate::schema::PsrType {
                physical: 1,
                length: -1,
                ..Default::default()
            },
        }],
        PsrOptions {
            compression: 0,
            dictionary: 0,
            page_checksum: 1,
            ..Default::default()
        },
        "crc-test".into(),
        vec![],
        Default::default(),
    )
    .unwrap();
    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, 0, &[10, 20, 30, 40], &[]))
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();

    let mut bytes = std::fs::read(output.path()).unwrap();
    let valid: serde_json::Value = serde_json::from_slice(
        &crate::parquet_reader::column_json_with_options(&bytes, 0, 0, None, true).unwrap(),
    )
    .unwrap();
    assert_eq!(valid["values"], serde_json::json!([10, 20, 30, 40]));

    let reader = SerializedFileReader::new(Bytes::copy_from_slice(&bytes)).unwrap();
    let chunk = reader.metadata().row_group(0).column(0);
    let data_page_offset = chunk.data_page_offset() as usize;
    let compressed_size = chunk.compressed_size() as usize;
    // Flip a bit in the last 4 bytes of the page payload (the 4th i32 value).
    bytes[data_page_offset + compressed_size - 1] ^= 0x01;

    assert!(crate::parquet_reader::column_json_with_options(&bytes, 0, 0, None, false).is_ok());
    let err =
        crate::parquet_reader::column_json_with_options(&bytes, 0, 0, None, true).unwrap_err();
    assert!(
        err.to_string().to_lowercase().contains("crc"),
        "expected CRC mismatch error, got: {err}"
    );
}

#[test]
fn variant_json_and_validation_roundtrip() {
    let encoded =
        crate::variant::variant_from_json(br#"{"name":"Alice","score":42,"tags":["a","b"]}"#)
            .unwrap();
    let meta_len = u32::from_le_bytes(encoded[0..4].try_into().unwrap()) as usize;
    let meta = &encoded[4..4 + meta_len];
    let val_len =
        u32::from_le_bytes(encoded[4 + meta_len..8 + meta_len].try_into().unwrap()) as usize;
    let val = &encoded[8 + meta_len..8 + meta_len + val_len];

    crate::variant::variant_validate(meta, val).unwrap();
    let json = crate::variant::variant_to_json(meta, val).unwrap();
    let parsed: serde_json::Value = serde_json::from_slice(&json).unwrap();
    assert_eq!(parsed["name"], "Alice");
    assert_eq!(parsed["score"], 42);
    assert_eq!(parsed["tags"], serde_json::json!(["a", "b"]));

    assert!(crate::variant::variant_validate(&[], &[0xFF]).is_err());
}

#[test]
fn variant_schema_validation_accepts_non_shredded_and_shredded_and_rejects_invalid() {
    let byte_array_col = |name: &str, nullable: bool| ColumnDefinition {
        name: name.into(),
        nullable,
        field_id: -1,
        data_type: crate::schema::PsrType {
            physical: 5,
            length: -1,
            ..Default::default()
        },
    };
    let int64_col = |name: &str, nullable: bool| ColumnDefinition {
        name: name.into(),
        nullable,
        field_id: -1,
        data_type: crate::schema::PsrType {
            physical: 2,
            length: -1,
            logical: 1,
            bit_width: 64,
            signed: 1,
            ..Default::default()
        },
    };

    let cols2 = vec![
        byte_array_col("metadata", false),
        byte_array_col("value", false),
    ];
    let non_shredded = br#"{
        "name": "schema",
        "repetition": 0,
        "fieldId": -1,
        "children": [{
            "name": "v",
            "repetition": 1,
            "fieldId": -1,
            "logicalType": "variant",
            "specificationVersion": 1,
            "children": [
                { "name": "metadata", "repetition": 0, "fieldId": -1, "columnIndex": 0 },
                { "name": "value", "repetition": 0, "fieldId": -1, "columnIndex": 1 }
            ]
        }]
    }"#;
    assert!(crate::schema::writer_schema(&cols2, Some(non_shredded)).is_ok());

    let cols4 = vec![
        byte_array_col("metadata", false),
        byte_array_col("value", true),
        byte_array_col("value", true),
        int64_col("typed_value", true),
        byte_array_col("value", true),
    ];
    let shredded_object_and_untyped = br#"{
        "name": "schema",
        "repetition": 0,
        "fieldId": -1,
        "children": [{
            "name": "v",
            "repetition": 1,
            "fieldId": -1,
            "logicalType": "variant",
            "specificationVersion": 1,
            "children": [
                { "name": "metadata", "repetition": 0, "fieldId": -1, "columnIndex": 0 },
                { "name": "value", "repetition": 1, "fieldId": -1, "columnIndex": 1 },
                {
                    "name": "typed_value",
                    "repetition": 1,
                    "fieldId": -1,
                    "children": [
                        {
                            "name": "a",
                            "repetition": 0,
                            "fieldId": -1,
                            "children": [
                                { "name": "value", "repetition": 1, "fieldId": -1, "columnIndex": 2 },
                                { "name": "typed_value", "repetition": 1, "fieldId": -1, "columnIndex": 3 }
                            ]
                        },
                        {
                            "name": "untyped_b",
                            "repetition": 0,
                            "fieldId": -1,
                            "children": [
                                { "name": "value", "repetition": 1, "fieldId": -1, "columnIndex": 4 }
                            ]
                        }
                    ]
                }
            ]
        }]
    }"#;
    assert!(crate::schema::writer_schema(&cols4, Some(shredded_object_and_untyped)).is_ok());

    let invalid_version = br#"{
        "name": "schema",
        "repetition": 0,
        "fieldId": -1,
        "children": [{
            "name": "v",
            "repetition": 1,
            "fieldId": -1,
            "logicalType": "variant",
            "specificationVersion": 0,
            "children": [
                { "name": "metadata", "repetition": 0, "fieldId": -1, "columnIndex": 0 },
                { "name": "value", "repetition": 0, "fieldId": -1, "columnIndex": 1 }
            ]
        }]
    }"#;
    assert!(crate::schema::writer_schema(&cols2, Some(invalid_version)).is_err());

    let cols3 = vec![
        byte_array_col("metadata", false),
        byte_array_col("value", false),
        int64_col("typed_value", true),
    ];
    let invalid_both_required = br#"{
        "name": "schema",
        "repetition": 0,
        "fieldId": -1,
        "children": [{
            "name": "v",
            "repetition": 1,
            "fieldId": -1,
            "logicalType": "variant",
            "specificationVersion": 1,
            "children": [
                { "name": "metadata", "repetition": 0, "fieldId": -1, "columnIndex": 0 },
                { "name": "value", "repetition": 0, "fieldId": -1, "columnIndex": 1 },
                { "name": "typed_value", "repetition": 1, "fieldId": -1, "columnIndex": 2 }
            ]
        }]
    }"#;
    assert!(crate::schema::writer_schema(&cols3, Some(invalid_both_required)).is_err());
}

#[test]
fn write_and_read_non_shredded_and_shredded_variant_columns() {
    use crate::writer_properties::{PsrOptions, WriterAdvancedOptions};

    let byte_array_col = |name: &str, nullable: bool| ColumnDefinition {
        name: name.into(),
        nullable,
        field_id: -1,
        data_type: crate::schema::PsrType {
            physical: 5,
            length: -1,
            ..Default::default()
        },
    };
    let int64_col = |name: &str, nullable: bool| ColumnDefinition {
        name: name.into(),
        nullable,
        field_id: -1,
        data_type: crate::schema::PsrType {
            physical: 2,
            length: -1,
            logical: 1,
            bit_width: 64,
            signed: 1,
            ..Default::default()
        },
    };

    let columns = vec![
        byte_array_col("metadata", false),
        byte_array_col("value", false),
        byte_array_col("metadata", false),
        byte_array_col("value", true),
        byte_array_col("value", true),
        int64_col("typed_value", true),
        byte_array_col("value", true),
    ];
    let schema_json = br#"{
        "name": "schema",
        "repetition": 0,
        "fieldId": -1,
        "children": [
            {
                "name": "plain_v",
                "repetition": 1,
                "fieldId": -1,
                "logicalType": "variant",
                "specificationVersion": 1,
                "children": [
                    { "name": "metadata", "repetition": 0, "fieldId": -1, "columnIndex": 0 },
                    { "name": "value", "repetition": 0, "fieldId": -1, "columnIndex": 1 }
                ]
            },
            {
                "name": "shredded_v",
                "repetition": 1,
                "fieldId": -1,
                "logicalType": "variant",
                "specificationVersion": 1,
                "children": [
                    { "name": "metadata", "repetition": 0, "fieldId": -1, "columnIndex": 2 },
                    { "name": "value", "repetition": 1, "fieldId": -1, "columnIndex": 3 },
                    {
                        "name": "typed_value",
                        "repetition": 1,
                        "fieldId": -1,
                        "children": [
                            {
                                "name": "a",
                                "repetition": 0,
                                "fieldId": -1,
                                "children": [
                                    { "name": "value", "repetition": 1, "fieldId": -1, "columnIndex": 4 },
                                    { "name": "typed_value", "repetition": 1, "fieldId": -1, "columnIndex": 5 }
                                ]
                            },
                            {
                                "name": "b",
                                "repetition": 0,
                                "fieldId": -1,
                                "children": [
                                    { "name": "value", "repetition": 1, "fieldId": -1, "columnIndex": 6 }
                                ]
                            }
                        ]
                    }
                ]
            }
        ]
    }"#;

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = ParquetFileWriter::with_advanced_options(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        columns,
        PsrOptions::default(),
        "ParquetSharpRust".into(),
        vec![],
        WriterAdvancedOptions {
            schema_json: Some(schema_json.to_vec()),
            ..Default::default()
        },
    )
    .unwrap();

    let v1_encoded =
        crate::variant::variant_from_json(br#"{"a": 100, "b": true, "c": "extra"}"#).unwrap();
    let v2_encoded =
        crate::variant::variant_from_json(br#"{"a": "not_an_int", "b": 123}"#).unwrap();

    let mut payload = Vec::new();
    payload.extend_from_slice(&3u32.to_le_bytes());
    payload.push(1u8);
    payload.extend_from_slice(&v1_encoded);
    payload.push(0u8);
    payload.push(1u8);
    payload.extend_from_slice(&v2_encoded);

    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    let count1 = writer
        .apply(|w| w.write_variant(generation, &payload))
        .unwrap();
    assert_eq!(count1, 2);

    let count2 = writer
        .apply(|w| w.write_variant(generation, &payload))
        .unwrap();
    assert_eq!(count2, 5);
    writer.apply(ParquetFileWriter::close).unwrap();

    let data = std::fs::read(output.path()).unwrap();
    let reader_plain = crate::variant::read_variant(&data, 0, 0, None).unwrap();
    let reader_shredded = crate::variant::read_variant(&data, 0, 2, None).unwrap();
    let crafted = rewrite_row_group_count(&data, i64::from(u32::MAX));
    let baseline = crate::thread_allocated_bytes();
    assert!(crate::variant::read_variant(&crafted, 0, 0, None).is_err());
    assert!(crate::thread_allocated_bytes() - baseline < 4 * 1024 * 1024);

    for r in [reader_plain, reader_shredded] {
        let count = u32::from_le_bytes(r[0..4].try_into().unwrap());
        assert_eq!(count, 3);
        let mut pos = 4usize;

        // Row 0: valid
        assert_eq!(r[pos], 1);
        pos += 1;
        let m0_len = u32::from_le_bytes(r[pos..pos + 4].try_into().unwrap()) as usize;
        pos += 4;
        let r0_m = &r[pos..pos + m0_len];
        pos += m0_len;
        let v0_len = u32::from_le_bytes(r[pos..pos + 4].try_into().unwrap()) as usize;
        pos += 4;
        let r0_v = &r[pos..pos + v0_len];
        pos += v0_len;
        let j0: serde_json::Value =
            serde_json::from_slice(&crate::variant::variant_to_json(r0_m, r0_v).unwrap()).unwrap();
        assert_eq!(j0, serde_json::json!({"a": 100, "b": true, "c": "extra"}));

        // Row 1: null
        assert_eq!(r[pos], 0);
        pos += 1;

        // Row 2: valid
        assert_eq!(r[pos], 1);
        pos += 1;
        let m2_len = u32::from_le_bytes(r[pos..pos + 4].try_into().unwrap()) as usize;
        pos += 4;
        let r2_m = &r[pos..pos + m2_len];
        pos += m2_len;
        let v2_len = u32::from_le_bytes(r[pos..pos + 4].try_into().unwrap()) as usize;
        pos += 4;
        let r2_v = &r[pos..pos + v2_len];
        let j2: serde_json::Value =
            serde_json::from_slice(&crate::variant::variant_to_json(r2_m, r2_v).unwrap()).unwrap();
        assert_eq!(j2, serde_json::json!({"a": "not_an_int", "b": 123}));
    }
}

#[test]
fn encrypted_columns_serialize_crypto_metadata_in_metadata_json() {
    use crate::writer_properties::{PsrOptions, WriterAdvancedOptions};
    use parquet::encryption::decrypt::FileDecryptionProperties;
    use parquet::encryption::encrypt::FileEncryptionProperties;

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let footer_key = vec![1u8; 16];
    let column_key = vec![2u8; 16];
    let encryption = FileEncryptionProperties::builder(footer_key.clone())
        .with_plaintext_footer(true)
        .with_column_key_and_metadata(
            "optional value",
            column_key.clone(),
            b"col-key-meta".to_vec(),
        )
        .build()
        .unwrap();
    let mut writer = ParquetFileWriter::with_advanced_options_and_encryption(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![
            ColumnDefinition {
                name: "id".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "optional value".into(),
                nullable: true,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
        ],
        PsrOptions::default(),
        "ParquetSharpRust".into(),
        vec![],
        WriterAdvancedOptions::default(),
        Some(encryption),
    )
    .unwrap();

    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    let first = writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, first, &[10, 20], &[]))
        .unwrap();
    let second = writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, second, &[30], &[1, 0]))
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();

    let bytes = std::fs::read(output.path()).unwrap();
    let decryption = FileDecryptionProperties::builder(footer_key)
        .with_column_key("optional value", column_key)
        .build()
        .unwrap();
    let metadata: serde_json::Value = serde_json::from_slice(
        &crate::parquet_reader::metadata_json(&bytes, Some(decryption)).unwrap(),
    )
    .unwrap();
    assert_eq!(
        metadata["rowGroups"][0]["columns"][0]["cryptoMetadata"],
        serde_json::Value::Null
    );
    assert_eq!(
        metadata["rowGroups"][0]["columns"][1]["cryptoMetadata"],
        serde_json::json!({
            "encryptedWithFooterKey": false,
            "path": ["optional value"],
            "keyMetadata": "col-key-meta"
        })
    );
}

#[test]
fn close_followed_by_close_with_metadata_returns_cached_snapshot() {
    use crate::ffi::*;
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    let generation = writer.append_row_group().unwrap();
    let first = writer.next_column(generation).unwrap();
    writer
        .write_batch(generation, first, &[13, 17], &[])
        .unwrap();
    let second = writer.next_column(generation).unwrap();
    writer
        .write_batch(generation, second, &[19], &[1, 0])
        .unwrap();
    writer.metadata("lazy".into(), "true".into()).unwrap();
    let handle = Box::into_raw(Box::new(Mutex::new(writer))).cast();
    let mut result = std::ptr::null_mut();
    let mut length = 0;
    let mut error = std::ptr::null_mut();
    // SAFETY: `handle` owns a valid `Box<Mutex<ParquetFileWriter>>` freed once by `psr_writer_free`,
    // and `result`/`length` receive a valid buffer freed once by `psr_reader_buffer_free`.
    unsafe {
        assert_eq!(psr_writer_close(handle, std::ptr::null(), &mut error), 0);
        assert!(error.is_null());
        assert_eq!(
            psr_writer_close_with_metadata(
                handle,
                &mut result,
                &mut length,
                std::ptr::null(),
                &mut error
            ),
            0
        );
        assert!(error.is_null());
        psr_writer_free(handle);
        let snapshot = std::slice::from_raw_parts(result, length).to_vec();
        psr_reader_buffer_free(result, length);
        let bytes = std::fs::read(output.path()).unwrap();
        assert_eq!(
            snapshot,
            crate::parquet_reader::metadata_json(&bytes, None).unwrap()
        );
    }
}

#[test]
fn bloom_filter_writing_metadata_reading_and_xxhash_probing_round_trip() {
    use crate::writer_properties::{ColumnOptions, PsrOptions, WriterAdvancedOptions};

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = ParquetFileWriter::with_advanced_options(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![
            ColumnDefinition {
                name: "id".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "no_bloom".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
        ],
        PsrOptions {
            bloom_filter_enabled: 1,
            bloom_filter_fpp: 0.001,
            bloom_filter_ndv: 256,
            ..Default::default()
        },
        "bloom-test".into(),
        vec![ColumnOptions {
            path: "no_bloom".into(),
            encoding: None,
            compression: None,
            compression_level: None,
            dictionary: None,
            statistics: None,
            page_index: None,
            bloom_filter: Some(false),
            bloom_filter_fpp: None,
            bloom_filter_ndv: None,
        }],
        WriterAdvancedOptions::default(),
    )
    .unwrap();

    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    let first = writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, first, &[101, 202, 303], &[]))
        .unwrap();
    let second = writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, second, &[404, 505, 606], &[]))
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();

    let bytes = std::fs::read(output.path()).unwrap();
    let metadata: serde_json::Value =
        serde_json::from_slice(&crate::parquet_reader::metadata_json(&bytes, None).unwrap())
            .unwrap();
    let col0 = &metadata["rowGroups"][0]["columns"][0];
    let col1 = &metadata["rowGroups"][0]["columns"][1];
    assert!(col0["bloomFilterOffset"].as_i64().unwrap() > 0);
    assert!(col0["bloomFilterLength"].as_i64().unwrap() > 0);
    assert!(col1["bloomFilterOffset"].is_null());
    assert!(col1["bloomFilterLength"].is_null());

    let bitset = crate::parquet_reader::bloom_filter_bytes(&bytes, 0, 0, None).unwrap();
    assert!(!bitset.is_empty());
    assert!(
        crate::parquet_reader::bloom_filter_bytes(&bytes, 0, 1, None)
            .unwrap()
            .is_empty()
    );

    for present in [101i32, 202, 303] {
        let val_bytes = present.to_le_bytes();
        assert!(crate::parquet_reader::bloom_filter_check(&bitset, &val_bytes).unwrap());
        let hash = crate::parquet_reader::bloom_filter_hash(&val_bytes);
        assert!(crate::parquet_reader::bloom_filter_find_hash(&bitset, hash).unwrap());
    }
    let absent_bytes = 999_999i32.to_le_bytes();
    assert!(!crate::parquet_reader::bloom_filter_check(&bitset, &absent_bytes).unwrap());
    let absent_hash = crate::parquet_reader::bloom_filter_hash(&absent_bytes);
    assert!(!crate::parquet_reader::bloom_filter_find_hash(&bitset, absent_hash).unwrap());

    // Also test long input (> 32 bytes) to exercise the 32-byte loop in bloom_filter_hash.
    let long_input = [0x5Au8; 100];
    let mut sbbf = parquet::bloom_filter::Sbbf::new_with_ndv_fpp(100, 0.001).unwrap();
    sbbf.insert(&long_input[..]);
    let mut long_bitset = Vec::new();
    sbbf.write_bitset(&mut long_bitset).unwrap();
    let long_hash = crate::parquet_reader::bloom_filter_hash(&long_input);
    assert!(crate::parquet_reader::bloom_filter_find_hash(&long_bitset, long_hash).unwrap());
    assert!(crate::parquet_reader::bloom_filter_check(&long_bitset, &long_input).unwrap());
}

#[test]
fn page_index_metadata_json_serializes_column_and_offset_indexes_across_pages_and_encryption() {
    use crate::writer_properties::{PsrOptions, WriterAdvancedOptions};
    use parquet::encryption::decrypt::FileDecryptionProperties;
    use parquet::encryption::encrypt::FileEncryptionProperties;

    for encrypted in [false, true] {
        let output = tempfile::NamedTempFile::new().unwrap();
        let sink = Mutex::new(Sink {
            file: output.reopen().unwrap(),
            fail: false,
            calls: 0,
        });
        let footer_key = vec![7u8; 16];
        let encryption = encrypted.then(|| {
            FileEncryptionProperties::builder(footer_key.clone())
                .build()
                .unwrap()
        });
        let mut writer = ParquetFileWriter::with_advanced_options_and_encryption(
            CallbackSink {
                context: &sink as *const _ as usize,
                callback: write,
                enabled: true,
            },
            vec![
                ColumnDefinition {
                    name: "id".into(),
                    nullable: false,
                    field_id: -1,
                    data_type: crate::schema::PsrType {
                        physical: 1,
                        length: -1,
                        ..Default::default()
                    },
                },
                ColumnDefinition {
                    name: "value".into(),
                    nullable: true,
                    field_id: -1,
                    data_type: crate::schema::PsrType {
                        physical: 4,
                        length: -1,
                        ..Default::default()
                    },
                },
            ],
            PsrOptions {
                compression: 0,
                dictionary: 0,
                page_size: 64,
                batch_size: 16,
                ..Default::default()
            },
            "page-index-test".into(),
            vec![],
            WriterAdvancedOptions {
                write_page_index: true,
                ..Default::default()
            },
            encryption,
        )
        .unwrap();

        let ids: Vec<i32> = (0..64).collect();
        let mut defs = Vec::with_capacity(64);
        let mut vals = Vec::new();
        for i in 0..64 {
            if i % 4 == 0 {
                defs.push(0i16);
            } else {
                defs.push(1i16);
                if i == 1 {
                    vals.push(f64::NAN);
                } else {
                    vals.push((64 - i) as f64);
                }
            }
        }
        let mut val_bytes = Vec::with_capacity(vals.len() * 8);
        for v in &vals {
            val_bytes.extend_from_slice(&v.to_le_bytes());
        }

        let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
        let col0 = writer.apply(|w| w.next_column(generation)).unwrap();
        writer
            .apply(|w| w.write_batch(generation, col0, &ids, &[]))
            .unwrap();
        let col1 = writer.apply(|w| w.next_column(generation)).unwrap();
        writer
            .apply(|w| w.write_encoded(generation, col1, &val_bytes, vals.len(), &defs))
            .unwrap();
        let writer_snapshot = writer
            .apply(ParquetFileWriter::close_with_metadata)
            .unwrap();

        let bytes = std::fs::read(output.path()).unwrap();
        let decryption = encrypted.then(|| {
            FileDecryptionProperties::builder(footer_key)
                .build()
                .unwrap()
        });
        let reader_snapshot = crate::parquet_reader::metadata_json(&bytes, decryption).unwrap();
        assert_eq!(writer_snapshot, reader_snapshot);

        let parsed: serde_json::Value = serde_json::from_slice(&reader_snapshot).unwrap();
        let col0_json = &parsed["rowGroups"][0]["columns"][0];
        assert!(col0_json["columnIndexOffset"].as_i64().unwrap() > 0);
        assert!(col0_json["columnIndexLength"].as_i64().unwrap() > 0);
        assert!(col0_json["offsetIndexOffset"].as_i64().unwrap() > 0);
        assert!(col0_json["offsetIndexLength"].as_i64().unwrap() > 0);

        let col0_idx = &col0_json["columnIndex"];
        assert_eq!(col0_idx["physicalType"], "INT32");
        assert_eq!(col0_idx["boundaryOrder"], "ASCENDING");
        let num_pages = col0_idx["nullPages"].as_array().unwrap().len();
        assert!(num_pages >= 2, "expected multiple pages, got {num_pages}");
        let off0_idx = &col0_json["offsetIndex"];
        let locations = off0_idx["pageLocations"].as_array().unwrap();
        assert_eq!(locations.len(), num_pages);
        assert_eq!(locations[0]["firstRowIndex"], 0);
        assert!(locations[1]["firstRowIndex"].as_i64().unwrap() > 0);

        let col1_json = &parsed["rowGroups"][0]["columns"][1];
        let col1_idx = &col1_json["columnIndex"];
        assert_eq!(col1_idx["physicalType"], "DOUBLE");
        let nan_counts = col1_idx["nanCounts"].as_array().unwrap();
        assert_eq!(nan_counts[0], 1);
    }
}

#[test]
fn extended_row_group_and_column_chunk_metadata_fields_serialize_in_metadata_json() {
    use crate::writer_properties::{ColumnOptions, PsrOptions, WriterAdvancedOptions};

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = ParquetFileWriter::with_advanced_options(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![
            ColumnDefinition {
                name: "id".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "label".into(),
                nullable: true,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 5,
                    logical: 2,
                    length: -1,
                    ..Default::default()
                },
            },
        ],
        PsrOptions {
            compression: 1,
            dictionary: 2,
            ..Default::default()
        },
        "ParquetSharpRust".into(),
        vec![ColumnOptions {
            path: "label".into(),
            encoding: None,
            compression: None,
            compression_level: None,
            dictionary: Some(true),
            statistics: None,
            page_index: Some(true),
            bloom_filter: None,
            bloom_filter_fpp: None,
            bloom_filter_ndv: None,
        }],
        WriterAdvancedOptions {
            write_page_index: true,
            ..Default::default()
        },
    )
    .unwrap();

    for group_idx in 0..2 {
        let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
        let col0 = writer.apply(|w| w.next_column(generation)).unwrap();
        writer
            .apply(|w| {
                w.write_batch(
                    generation,
                    col0,
                    &[group_idx * 10 + 1, group_idx * 10 + 2],
                    &[],
                )
            })
            .unwrap();
        let col1 = writer.apply(|w| w.next_column(generation)).unwrap();
        writer
            .apply(|w| w.write_encoded(generation, col1, b"\x01\0\0\0a\x01\0\0\0a", 2, &[1, 1]))
            .unwrap();
    }
    let snapshot = writer
        .apply_or_closed(ParquetFileWriter::close_with_metadata)
        .unwrap();
    let bytes = std::fs::read(output.path()).unwrap();
    let reader_json = crate::parquet_reader::metadata_json(&bytes, None).unwrap();
    assert_eq!(snapshot, reader_json);

    let parsed: serde_json::Value = serde_json::from_slice(&reader_json).unwrap();
    let row_groups = parsed["rowGroups"].as_array().unwrap();
    assert_eq!(row_groups.len(), 2);
    for (idx, rg) in row_groups.iter().enumerate() {
        assert_eq!(rg["ordinal"], serde_json::json!(idx as i16));
        assert!(rg["fileOffset"].as_i64().unwrap() >= 4);
        let col0_comp = rg["columns"][0]["totalCompressedSize"].as_i64().unwrap();
        let col1_comp = rg["columns"][1]["totalCompressedSize"].as_i64().unwrap();
        assert!(col0_comp > 0 && col1_comp > 0);
        assert_eq!(
            rg["totalCompressedSize"].as_i64().unwrap(),
            col0_comp + col1_comp
        );

        let col0 = &rg["columns"][0];
        assert!(col0["dataPageOffset"].as_i64().unwrap() >= 4);
        assert_eq!(col0["dictionaryPageOffset"], serde_json::Value::Null);
        assert_eq!(col0["indexPageOffset"], serde_json::Value::Null);
        assert_eq!(col0["keyValueMetadata"], serde_json::json!({}));
        let col0_stats = col0["encodingStats"].as_array().unwrap();
        assert!(!col0_stats.is_empty());
        assert_eq!(col0_stats[0]["pageType"], "DATA_PAGE_V2");
        assert_eq!(col0_stats[0]["encoding"], "PLAIN");
        assert_eq!(col0_stats[0]["count"], 1);

        let col1 = &rg["columns"][1];
        assert!(col1["dictionaryPageOffset"].as_i64().unwrap() >= 4);
        assert!(
            col1["dataPageOffset"].as_i64().unwrap()
                > col1["dictionaryPageOffset"].as_i64().unwrap()
        );
        let col1_stats = col1["encodingStats"].as_array().unwrap();
        assert!(
            col1_stats
                .iter()
                .any(|s| s["pageType"] == "DICTIONARY_PAGE" && s["encoding"] == "PLAIN")
        );
        assert!(
            col1_stats
                .iter()
                .any(|s| s["pageType"] == "DATA_PAGE_V2" && s["encoding"] == "RLE_DICTIONARY")
        );
    }
}

#[test]
fn encrypted_repeated_list_and_map_columns_roundtrip_via_column_json() {
    use crate::writer_properties::{PsrOptions, WriterAdvancedOptions};
    use parquet::encryption::decrypt::FileDecryptionProperties;
    use parquet::encryption::encrypt::FileEncryptionProperties;

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let schema = serde_json::to_vec(&serde_json::json!({
        "name": "schema", "repetition": 0, "fieldId": -1, "logicalType": "none",
        "children": [
            {
                "name": "numbers", "repetition": 1, "fieldId": -1, "logicalType": "list",
                "children": [{
                    "name": "list", "repetition": 2, "fieldId": -1, "logicalType": "none",
                    "children": [{"name": "element", "repetition": 1, "fieldId": -1, "columnIndex": 0}]
                }]
            },
            {
                "name": "entries", "repetition": 1, "fieldId": -1, "logicalType": "map",
                "children": [{
                    "name": "key_value", "repetition": 2, "fieldId": -1, "logicalType": "none",
                    "children": [
                        {"name": "key", "repetition": 0, "fieldId": -1, "columnIndex": 1},
                        {"name": "value", "repetition": 1, "fieldId": -1, "columnIndex": 2}
                    ]
                }]
            }
        ]
    }))
    .unwrap();
    let footer_key = vec![0x11u8; 16];
    let list_key = vec![0x22u8; 16];
    let map_key_key = vec![0x33u8; 16];
    let map_val_key = vec![0x44u8; 16];
    let encryption = FileEncryptionProperties::builder(footer_key.clone())
        .with_column_key("numbers.list.element", list_key.clone())
        .with_column_key("entries.key_value.key", map_key_key.clone())
        .with_column_key("entries.key_value.value", map_val_key.clone())
        .build()
        .unwrap();

    let mut writer = ParquetFileWriter::with_advanced_options_and_encryption(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![
            ColumnDefinition {
                name: "element".into(),
                nullable: true,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "key".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 5,
                    logical: 2,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "value".into(),
                nullable: true,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 6,
                    logical: 3,
                    length: 8,
                    precision: 12,
                    scale: 2,
                    ..Default::default()
                },
            },
        ],
        PsrOptions::default(),
        "ParquetSharpRust".into(),
        vec![],
        WriterAdvancedOptions {
            schema_json: Some(schema),
            ..Default::default()
        },
        Some(encryption),
    )
    .unwrap();

    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    // 4 rows for numbers:
    // row 0: null (def=0, rep=0)
    // row 1: [] (def=1, rep=0)
    // row 2: [10, null, 30] (def=[3, 2, 3], rep=[0, 1, 1])
    // row 3: [40] (def=3, rep=0)
    let c0 = writer.apply(|w| w.next_column(generation)).unwrap();
    let c0_bytes = [10i32, 30, 40]
        .into_iter()
        .flat_map(|v| v.to_le_bytes())
        .collect::<Vec<_>>();
    writer
        .apply(|w| {
            w.write_encoded_levels(
                generation,
                c0,
                &c0_bytes,
                3,
                &[0, 1, 3, 2, 3, 3],
                &[0, 0, 0, 1, 1, 0],
            )
        })
        .unwrap();

    // 4 rows for entries map:
    // row 0: null (def=0, rep=0)
    // row 1: {} (def=1, rep=0)
    // row 2: {"a": null, "b": 12.34} (key def=[2, 2], rep=[0, 1]; val def=[2, 3], rep=[0, 1])
    // row 3: {"c": -0.50} (key def=2, rep=0; val def=3, rep=0)
    let c1 = writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| {
            w.write_encoded_levels(
                generation,
                c1,
                b"\x01\0\0\0a\x01\0\0\0b\x01\0\0\0c",
                3,
                &[0, 1, 2, 2, 2],
                &[0, 0, 0, 1, 0],
            )
        })
        .unwrap();

    let c2 = writer.apply(|w| w.next_column(generation)).unwrap();
    let mut c2_bytes = Vec::new();
    c2_bytes.extend_from_slice(&1234i64.to_be_bytes());
    c2_bytes.extend_from_slice(&(-50i64).to_be_bytes());
    writer
        .apply(|w| {
            w.write_encoded_levels(
                generation,
                c2,
                &c2_bytes,
                2,
                &[0, 1, 2, 3, 3],
                &[0, 0, 0, 1, 0],
            )
        })
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();

    let bytes = std::fs::read(output.path()).unwrap();
    // Verify we can decrypt each column with ONLY its own column key!
    let dec0 = FileDecryptionProperties::builder(footer_key.clone())
        .with_column_key("numbers.list.element", list_key)
        .build()
        .unwrap();
    let col0: serde_json::Value = serde_json::from_slice(
        &crate::parquet_reader::column_json(&bytes, 0, 0, Some(dec0)).unwrap(),
    )
    .unwrap();
    assert_eq!(col0["recordCount"], 6);
    assert_eq!(col0["values"], serde_json::json!([10, 30, 40]));
    assert_eq!(
        col0["definitionLevels"],
        serde_json::json!([0, 1, 3, 2, 3, 3])
    );
    assert_eq!(
        col0["repetitionLevels"],
        serde_json::json!([0, 0, 0, 1, 1, 0])
    );

    let dec1 = FileDecryptionProperties::builder(footer_key.clone())
        .with_column_key("entries.key_value.key", map_key_key)
        .build()
        .unwrap();
    let col1: serde_json::Value = serde_json::from_slice(
        &crate::parquet_reader::column_json(&bytes, 0, 1, Some(dec1)).unwrap(),
    )
    .unwrap();
    assert_eq!(col1["recordCount"], 5);
    assert_eq!(col1["values"], serde_json::json!([[97], [98], [99]]));
    assert_eq!(col1["definitionLevels"], serde_json::json!([0, 1, 2, 2, 2]));
    assert_eq!(col1["repetitionLevels"], serde_json::json!([0, 0, 0, 1, 0]));

    let dec2 = FileDecryptionProperties::builder(footer_key)
        .with_column_key("entries.key_value.value", map_val_key)
        .build()
        .unwrap();
    let col2: serde_json::Value = serde_json::from_slice(
        &crate::parquet_reader::column_json(&bytes, 0, 2, Some(dec2)).unwrap(),
    )
    .unwrap();
    assert_eq!(col2["recordCount"], 5);
    assert_eq!(
        col2["values"],
        serde_json::json!([
            1234i64.to_be_bytes().to_vec(),
            (-50i64).to_be_bytes().to_vec()
        ])
    );
    assert_eq!(col2["definitionLevels"], serde_json::json!([0, 1, 2, 3, 3]));
    assert_eq!(col2["repetitionLevels"], serde_json::json!([0, 0, 0, 1, 0]));
}

#[test]
fn size_statistics_level_controls_chunk_and_page_index_size_statistics() {
    use crate::writer_properties::{PsrOptions, WriterAdvancedOptions};
    use bytes::Bytes;
    use parquet::file::page_index::column_index::ColumnIndexMetaData;
    use parquet::file::reader::{FileReader, SerializedFileReader};
    use parquet::file::serialized_reader::ReadOptionsBuilder;

    let encode_strings = |values: &[&[u8]]| {
        let mut encoded = Vec::new();
        for value in values {
            encoded.extend_from_slice(&(value.len() as u32).to_le_bytes());
            encoded.extend_from_slice(value);
        }
        encoded
    };

    for level in [0u8, 1u8, 2u8] {
        let output = tempfile::NamedTempFile::new().unwrap();
        let sink = Mutex::new(Sink {
            file: output.reopen().unwrap(),
            fail: false,
            calls: 0,
        });
        let mut writer = ParquetFileWriter::with_advanced_options(
            CallbackSink {
                context: &sink as *const _ as usize,
                callback: write,
                enabled: true,
            },
            vec![ColumnDefinition {
                name: "text".into(),
                nullable: true,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 5,
                    logical: 2,
                    length: -1,
                    ..Default::default()
                },
            }],
            PsrOptions {
                size_statistics_level: level,
                ..Default::default()
            },
            "size-stats-test".into(),
            vec![],
            WriterAdvancedOptions {
                write_page_index: true,
                ..Default::default()
            },
        )
        .unwrap();

        let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
        writer.apply(|w| w.next_column(generation)).unwrap();
        let encoded = encode_strings(&[b"alpha", b"beta"]);
        writer
            .apply(|w| w.write_encoded(generation, 0, &encoded, 2, &[1, 0, 1]))
            .unwrap();
        writer.apply(ParquetFileWriter::close).unwrap();

        let bytes = std::fs::read(output.path()).unwrap();
        let metadata: serde_json::Value =
            serde_json::from_slice(&crate::parquet_reader::metadata_json(&bytes, None).unwrap())
                .unwrap();
        let size_stats = &metadata["rowGroups"][0]["columns"][0]["sizeStatistics"];
        if level == 0 {
            assert_eq!(*size_stats, serde_json::Value::Null);
        } else {
            assert_eq!(size_stats["unencodedByteArrayDataBytes"], 9);
            assert_eq!(
                size_stats["repetitionLevelHistogram"],
                serde_json::json!([])
            );
            assert_eq!(
                size_stats["definitionLevelHistogram"],
                serde_json::json!([1, 2])
            );
        }

        let reader = SerializedFileReader::new_with_options(
            Bytes::from(bytes),
            ReadOptionsBuilder::new().with_page_index().build(),
        )
        .unwrap();
        let chunk = reader.metadata().row_group(0).column(0);
        assert_eq!(
            chunk.unencoded_byte_array_data_bytes().is_some(),
            level != 0
        );
        assert!(chunk.repetition_level_histogram().is_none());
        assert_eq!(chunk.definition_level_histogram().is_some(), level != 0);

        let page_index = reader.metadata().page_index().unwrap();
        let offset_index = page_index.offset_index(0, 0).unwrap();
        assert_eq!(
            offset_index.unencoded_byte_array_data_bytes().is_some(),
            level == 2
        );

        let column_index = page_index.column_index(0, 0).unwrap();
        if let ColumnIndexMetaData::BYTE_ARRAY(index) = column_index {
            assert!(index.repetition_level_histogram(0).is_none());
            assert_eq!(index.definition_level_histogram(0).is_some(), level == 2);
        } else {
            panic!("expected BYTE_ARRAY column index");
        }
    }
}

#[test]
fn max_statistics_size_nan_count_and_column_order_metadata() {
    use crate::writer_properties::{PsrOptions, WriterAdvancedOptions};

    let encode_strings = |values: &[&[u8]]| {
        let mut encoded = Vec::new();
        for value in values {
            encoded.extend_from_slice(&(value.len() as u32).to_le_bytes());
            encoded.extend_from_slice(value);
        }
        encoded
    };

    for (max_stats_size, expect_min_max, expect_max_exact) in
        [(4u64, true, false), (0u64, false, false)]
    {
        let output = tempfile::NamedTempFile::new().unwrap();
        let sink = Mutex::new(Sink {
            file: output.reopen().unwrap(),
            fail: false,
            calls: 0,
        });
        let mut writer = ParquetFileWriter::with_advanced_options(
            CallbackSink {
                context: &sink as *const _ as usize,
                callback: write,
                enabled: true,
            },
            vec![
                ColumnDefinition {
                    name: "text".into(),
                    nullable: true,
                    field_id: -1,
                    data_type: crate::schema::PsrType {
                        physical: 5,
                        logical: 2,
                        length: -1,
                        ..Default::default()
                    },
                },
                ColumnDefinition {
                    name: "flt".into(),
                    nullable: false,
                    field_id: -1,
                    data_type: crate::schema::PsrType {
                        physical: 3,
                        length: -1,
                        ..Default::default()
                    },
                },
                ColumnDefinition {
                    name: "int96_col".into(),
                    nullable: false,
                    field_id: -1,
                    data_type: crate::schema::PsrType {
                        physical: 7,
                        length: -1,
                        ..Default::default()
                    },
                },
            ],
            PsrOptions {
                max_statistics_size: max_stats_size,
                ..Default::default()
            },
            "stats-test".into(),
            vec![],
            WriterAdvancedOptions::default(),
        )
        .unwrap();

        let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
        writer.apply(|w| w.next_column(generation)).unwrap();
        let encoded_strings = encode_strings(&[b"aaaa", b"zzzz_truncated"]);
        writer
            .apply(|w| w.write_encoded(generation, 0, &encoded_strings, 2, &[1, 0, 1]))
            .unwrap();

        writer.apply(|w| w.next_column(generation)).unwrap();
        let mut flt_bytes = Vec::new();
        for v in [1.5f32, f32::NAN, -2.0f32] {
            flt_bytes.extend_from_slice(&v.to_le_bytes());
        }
        writer
            .apply(|w| w.write_encoded(generation, 1, &flt_bytes, 3, &[]))
            .unwrap();

        writer.apply(|w| w.next_column(generation)).unwrap();
        writer
            .apply(|w| w.write_encoded(generation, 2, &[0u8; 36], 3, &[]))
            .unwrap();

        writer.apply(ParquetFileWriter::close).unwrap();

        let bytes = std::fs::read(output.path()).unwrap();
        let metadata: serde_json::Value =
            serde_json::from_slice(&crate::parquet_reader::metadata_json(&bytes, None).unwrap())
                .unwrap();

        assert_eq!(metadata["schema"][0]["columnOrder"], "TYPE_DEFINED_ORDER");
        assert_eq!(metadata["schema"][1]["columnOrder"], "IEEE_754_TOTAL_ORDER");
        assert_eq!(metadata["schema"][2]["columnOrder"], "UNDEFINED");

        let text_stats = &metadata["rowGroups"][0]["columns"][0]["statistics"];
        assert_eq!(text_stats["nullCount"], 1);
        assert_eq!(text_stats["nanCount"], serde_json::Value::Null);
        if expect_min_max {
            assert_eq!(text_stats["isMinValueExact"], true);
            assert_eq!(text_stats["isMaxValueExact"], expect_max_exact);
            assert_eq!(text_stats["min"].as_array().unwrap().len(), 4);
            assert_eq!(text_stats["max"].as_array().unwrap().len(), 4);
        } else {
            assert_eq!(text_stats["min"], serde_json::Value::Null);
            assert_eq!(text_stats["max"], serde_json::Value::Null);
            assert_eq!(text_stats["isMinValueExact"], false);
            assert_eq!(text_stats["isMaxValueExact"], false);
        }

        let flt_stats = &metadata["rowGroups"][0]["columns"][1]["statistics"];
        assert_eq!(flt_stats["nanCount"], 1);
        assert_eq!(flt_stats["isMinValueExact"], true);
        assert_eq!(flt_stats["isMaxValueExact"], true);
    }
}

#[test]
fn writer_live_metrics_track_in_progress_rows_bytes_and_peak_memory() {
    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let mut writer = create(&sink, 1);
    let initial = writer.live_metrics().unwrap();
    assert_eq!(initial.in_progress_rows, 0);
    assert_eq!(initial.estimated_in_progress_bytes, 0);

    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    let col0 = writer.apply(|w| w.next_column(generation)).unwrap();
    let batch1: Vec<i32> = (0..256).collect();
    writer
        .apply(|w| w.write_batch(generation, col0, &batch1, &[]))
        .unwrap();

    let after_batch1 = writer.live_metrics().unwrap();
    let rg_after_batch1 = writer.row_group_live_metrics(generation).unwrap();
    assert_eq!(after_batch1.in_progress_rows, 256);
    assert_eq!(rg_after_batch1.0, 256);
    assert!(after_batch1.estimated_in_progress_bytes >= 1024);
    assert_eq!(after_batch1.estimated_in_progress_bytes, rg_after_batch1.1);
    assert!(after_batch1.estimated_memory_bytes > 0);
    assert!(after_batch1.peak_estimated_memory_bytes >= after_batch1.estimated_memory_bytes);

    let batch2: Vec<i32> = (256..512).collect();
    writer
        .apply(|w| w.write_batch(generation, col0, &batch2, &[]))
        .unwrap();

    let after_batch2 = writer.live_metrics().unwrap();
    assert_eq!(after_batch2.in_progress_rows, 512);
    assert!(after_batch2.estimated_in_progress_bytes > after_batch1.estimated_in_progress_bytes);
    assert!(after_batch2.peak_estimated_memory_bytes >= after_batch1.peak_estimated_memory_bytes);

    let col1 = writer.apply(|w| w.next_column(generation)).unwrap();
    let defs = vec![1i16; 512];
    let values: Vec<i32> = (0..512).collect();
    writer
        .apply(|w| w.write_batch(generation, col1, &values, &defs))
        .unwrap();

    let after_col1 = writer.live_metrics().unwrap();
    assert_eq!(after_col1.in_progress_rows, 512);
    assert!(after_col1.estimated_in_progress_bytes > after_batch2.estimated_in_progress_bytes);

    writer.apply(|w| w.close_row_group(generation)).unwrap();

    let after_flush = writer.live_metrics().unwrap();
    assert_eq!(after_flush.in_progress_rows, 0);
    assert_eq!(after_flush.estimated_in_progress_bytes, 0);
    assert!(after_flush.peak_estimated_memory_bytes >= after_col1.estimated_memory_bytes);

    writer.apply(ParquetFileWriter::close).unwrap();
    let after_close = writer.live_metrics().unwrap();
    assert_eq!(after_close.in_progress_rows, 0);
    assert_eq!(after_close.estimated_in_progress_bytes, 0);
    assert!(after_close.peak_estimated_memory_bytes >= after_flush.peak_estimated_memory_bytes);
}

#[test]
fn reader_handle_sources_round_trip_columns_variants_and_bloom_filters() {
    use crate::ffi::*;
    use crate::writer_properties::{PsrOptions, WriterAdvancedOptions};
    use std::ffi::c_void;

    unsafe extern "C" fn read_at_slice(
        context: *mut c_void,
        position: u64,
        buffer: *mut u8,
        length: usize,
        bytes_read: *mut usize,
    ) -> i32 {
        // SAFETY: `context` points to the local `bytes: Vec<u8>` kept alive for the reader test.
        let slice = unsafe { &*(context as *const Vec<u8>) };
        let start = position as usize;
        if start >= slice.len() {
            // SAFETY: `bytes_read` is a valid mutable `usize` pointer supplied by `CallbackSource`.
            unsafe { *bytes_read = 0 };
            return 0;
        }
        // Return at most 17 bytes at a time to exercise partial-read looping in CallbackSource!
        let available = (slice.len() - start).min(length).min(17);
        // SAFETY: `start + available <= slice.len()`, `buffer` is valid for `length >= available`
        // bytes and does not overlap `slice`, and `bytes_read` is a valid output pointer.
        unsafe {
            std::ptr::copy_nonoverlapping(slice.as_ptr().add(start), buffer, available);
            *bytes_read = available;
        }
        0
    }

    let output = tempfile::NamedTempFile::new().unwrap();
    let sink = Mutex::new(Sink {
        file: output.reopen().unwrap(),
        fail: false,
        calls: 0,
    });
    let schema_json = br#"{
        "name": "schema",
        "repetition": 0,
        "fieldId": -1,
        "children": [
            { "name": "id", "repetition": 0, "fieldId": -1, "columnIndex": 0 },
            {
                "name": "v",
                "repetition": 1,
                "fieldId": -1,
                "logicalType": "variant",
                "specificationVersion": 1,
                "children": [
                    { "name": "metadata", "repetition": 0, "fieldId": -1, "columnIndex": 1 },
                    { "name": "value", "repetition": 0, "fieldId": -1, "columnIndex": 2 }
                ]
            }
        ]
    }"#;
    let mut writer = ParquetFileWriter::with_advanced_options(
        CallbackSink {
            context: &sink as *const _ as usize,
            callback: write,
            enabled: true,
        },
        vec![
            ColumnDefinition {
                name: "id".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 1,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "metadata".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 5,
                    length: -1,
                    ..Default::default()
                },
            },
            ColumnDefinition {
                name: "value".into(),
                nullable: false,
                field_id: -1,
                data_type: crate::schema::PsrType {
                    physical: 5,
                    length: -1,
                    ..Default::default()
                },
            },
        ],
        PsrOptions {
            bloom_filter_enabled: 1,
            bloom_filter_fpp: 0.01,
            bloom_filter_ndv: 64,
            ..Default::default()
        },
        "reader-handle-test".into(),
        vec![],
        WriterAdvancedOptions {
            schema_json: Some(schema_json.to_vec()),
            ..Default::default()
        },
    )
    .unwrap();

    let generation = writer.apply(ParquetFileWriter::append_row_group).unwrap();
    let col0 = writer.apply(|w| w.next_column(generation)).unwrap();
    writer
        .apply(|w| w.write_batch(generation, col0, &[42, 84], &[]))
        .unwrap();

    let v_encoded = crate::variant::variant_from_json(br#"{"k": 7}"#).unwrap();
    let mut v_payload = Vec::new();
    v_payload.extend_from_slice(&2u32.to_le_bytes());
    v_payload.push(1u8);
    v_payload.extend_from_slice(&v_encoded);
    v_payload.push(0u8);
    writer
        .apply(|w| w.write_variant(generation, &v_payload))
        .unwrap();
    writer.apply(ParquetFileWriter::close).unwrap();

    let path_str = output.path().to_str().unwrap().as_bytes();
    let bytes = std::fs::read(output.path()).unwrap();
    let expected_meta = crate::parquet_reader::metadata_json(&bytes, None).unwrap();
    let expected_col0 = crate::parquet_reader::column_json(&bytes, 0, 0, None).unwrap();
    let expected_bloom = crate::parquet_reader::bloom_filter_bytes(&bytes, 0, 0, None).unwrap();
    let expected_variant = crate::variant::read_variant(&bytes, 0, 1, None).unwrap();

    for mode in 0..3 {
        let mut handle: *mut c_void = std::ptr::null_mut();
        let mut meta_ptr: *mut u8 = std::ptr::null_mut();
        let mut meta_len: usize = 0;
        let mut err: *mut std::ffi::c_char = std::ptr::null_mut();
        // SAFETY: Input slices (`path_str`, `bytes`) and output stack pointers are valid for the
        // duration of the FFI calls, and `read_at_slice` reads from `bytes` while it remains live.
        let status = unsafe {
            match mode {
                0 => psr_reader_create_from_path(
                    path_str.as_ptr(),
                    path_str.len(),
                    std::ptr::null(),
                    0,
                    0,
                    &mut handle,
                    &mut meta_ptr,
                    &mut meta_len,
                    std::ptr::null(),
                    &mut err,
                ),
                1 => psr_reader_create_from_bytes(
                    bytes.as_ptr(),
                    bytes.len(),
                    std::ptr::null(),
                    0,
                    0,
                    &mut handle,
                    &mut meta_ptr,
                    &mut meta_len,
                    std::ptr::null(),
                    &mut err,
                ),
                _ => psr_reader_create_from_callbacks(
                    (&bytes as *const Vec<u8>).cast_mut().cast(),
                    Some(read_at_slice),
                    bytes.len() as u64,
                    std::ptr::null(),
                    0,
                    0,
                    &mut handle,
                    &mut meta_ptr,
                    &mut meta_len,
                    std::ptr::null(),
                    &mut err,
                ),
            }
        };
        assert_eq!(status, 0);
        assert!(err.is_null());
        assert!(!handle.is_null());
        // SAFETY: `handle` is a non-null reader handle returned by `psr_reader_create_*`, and all
        // output buffers (`meta_ptr`, `col_ptr`, `var_ptr`, `bf_ptr`) are freed via `psr_reader_buffer_free`.
        unsafe {
            assert!(psr_reader_footer_size(handle) > 0);
            let meta_slice = std::slice::from_raw_parts(meta_ptr, meta_len);
            assert_eq!(meta_slice, expected_meta.as_slice());
            psr_reader_buffer_free(meta_ptr, meta_len);

            let mut col_ptr: *mut u8 = std::ptr::null_mut();
            let mut col_len: usize = 0;
            assert_eq!(
                psr_reader_handle_column_json(handle, 0, 0, &mut col_ptr, &mut col_len, &mut err),
                0
            );
            assert_eq!(
                std::slice::from_raw_parts(col_ptr, col_len),
                expected_col0.as_slice()
            );
            psr_reader_buffer_free(col_ptr, col_len);

            let mut var_ptr: *mut u8 = std::ptr::null_mut();
            let mut var_len: usize = 0;
            assert_eq!(
                psr_reader_handle_variant(
                    handle,
                    0,
                    b"v".as_ptr(),
                    1,
                    0,
                    &mut var_ptr,
                    &mut var_len,
                    &mut err
                ),
                0
            );
            assert_eq!(
                std::slice::from_raw_parts(var_ptr, var_len),
                expected_variant.as_slice()
            );
            psr_reader_buffer_free(var_ptr, var_len);

            let mut bf_ptr: *mut u8 = std::ptr::null_mut();
            let mut bf_len: usize = 0;
            assert_eq!(
                psr_reader_handle_bloom_filter(handle, 0, 0, &mut bf_ptr, &mut bf_len, &mut err),
                0
            );
            assert_eq!(
                std::slice::from_raw_parts(bf_ptr, bf_len),
                expected_bloom.as_slice()
            );
            psr_reader_buffer_free(bf_ptr, bf_len);

            psr_reader_free(handle);
        }
    }
}
