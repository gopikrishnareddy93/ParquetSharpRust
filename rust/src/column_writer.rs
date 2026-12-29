use std::io::Write;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};

use bytes::Bytes;
use parquet::column::page::{CompressedPage, PageWriteSpec, PageWriter};
use parquet::column::writer::{
    ColumnCloseResult, ColumnWriter as PhysicalWriter, get_column_writer,
};
use parquet::data_type::{ByteArray, FixedLenByteArray};
use parquet::errors::{ParquetError, Result};
use parquet::file::properties::WriterPropertiesPtr;
use parquet::file::writer::{SerializedPageWriter, TrackedWrite};
use parquet::schema::types::ColumnDescPtr;

pub(crate) const IN_MEMORY_SPILL_THRESHOLD_BYTES: usize = 256 * 1024 * 1024;
pub(crate) const MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES: usize = 1024 * 1024 * 1024;

const CRC32_TABLE: [u32; 256] = {
    let mut table = [0u32; 256];
    let mut i = 0;
    while i < 256 {
        let mut crc = i as u32;
        let mut bit = 0;
        while bit < 8 {
            crc = if crc & 1 != 0 {
                (crc >> 1) ^ 0xEDB8_8320
            } else {
                crc >> 1
            };
            bit += 1;
        }
        table[i] = crc;
        i += 1;
    }
    table
};

pub(crate) fn crc32_ieee(bytes: &[u8]) -> u32 {
    let mut crc = 0xFFFF_FFFFu32;
    for &b in bytes {
        let idx = ((crc ^ b as u32) & 0xFF) as usize;
        crc = (crc >> 8) ^ CRC32_TABLE[idx];
    }
    !crc
}

fn inject_page_header_crc(header: &[u8], crc: i32) -> Result<Vec<u8>> {
    let mut pos = 0usize;
    for expected_field in 1..=3 {
        if pos >= header.len() || header[pos] != 0x15 {
            return Err(ParquetError::General(format!(
                "unexpected Thrift PageHeader field {expected_field} marker"
            )));
        }
        pos += 1;
        while pos < header.len() && (header[pos] & 0x80) != 0 {
            pos += 1;
        }
        if pos >= header.len() {
            return Err(ParquetError::General(
                "truncated Thrift PageHeader varint".into(),
            ));
        }
        pos += 1;
    }
    if pos >= header.len() {
        return Err(ParquetError::General("truncated Thrift PageHeader".into()));
    }
    let next_byte = header[pos];
    if (next_byte & 0x0F) != 0x0C || (next_byte >> 4) < 2 {
        return Err(ParquetError::General(
            "unexpected Thrift PageHeader sub-header field marker".into(),
        ));
    }

    let mut out = Vec::with_capacity(header.len() + 6);
    out.extend_from_slice(&header[..pos]);
    out.push(0x15); // field 4 (delta = 4 - 3 = 1), type I32 (5)
    let val = crc as i64;
    let s = (val < 0) as i64;
    let mut zigzag = (((val ^ -s) << 1) + s) as u64;
    while zigzag > 0x7F {
        out.push((zigzag as u8) | 0x80);
        zigzag >>= 7;
    }
    out.push(zigzag as u8);
    out.push(next_byte - 0x10);
    out.extend_from_slice(&header[pos + 1..]);
    Ok(out)
}

struct Storage {
    file: Option<TrackedWrite<StagingStorage>>,
    staged_bytes: u64,
    staged_uncompressed_bytes: u64,
}

impl Storage {
    fn resident_memory_bytes(&self) -> u64 {
        let Some(tracked) = self.file.as_ref() else {
            return 0;
        };
        match tracked.inner() {
            StagingStorage::Memory { buffer, .. } => {
                (buffer.capacity().max(buffer.len()) as u64).max(self.staged_bytes)
            }
            StagingStorage::File(_) => 0,
        }
    }
}

enum StagingStorage {
    Memory {
        buffer: Vec<u8>,
        allow_spill: bool,
        spill_threshold_bytes: usize,
        row_group_memory_bytes: Arc<AtomicUsize>,
        row_group_max_memory_bytes: usize,
    },
    File(tempfile::NamedTempFile),
}

impl StagingStorage {
    fn spill_to_file(&mut self) -> std::io::Result<&mut tempfile::NamedTempFile> {
        if let Self::Memory {
            buffer,
            row_group_memory_bytes,
            ..
        } = self
        {
            let mut file = tempfile::NamedTempFile::new()?;
            if !buffer.is_empty() {
                file.write_all(buffer)?;
                row_group_memory_bytes.fetch_sub(buffer.len(), Ordering::Relaxed);
            }
            *self = Self::File(file);
        }
        match self {
            Self::File(file) => Ok(file),
            Self::Memory { .. } => unreachable!(),
        }
    }

    #[cfg(test)]
    fn temporary_path(&mut self) -> std::path::PathBuf {
        match self {
            Self::Memory {
                allow_spill: false, ..
            } => panic!("in-memory staging has no temporary path"),
            Self::Memory {
                allow_spill: true, ..
            } => self
                .spill_to_file()
                .expect("spill staging buffer to temporary file")
                .path()
                .to_path_buf(),
            Self::File(file) => file.path().to_path_buf(),
        }
    }
}

impl Write for StagingStorage {
    fn write(&mut self, bytes: &[u8]) -> std::io::Result<usize> {
        match self {
            Self::Memory {
                buffer,
                allow_spill,
                spill_threshold_bytes,
                row_group_memory_bytes,
                row_group_max_memory_bytes,
            } => {
                let exceeds_column_limit = buffer
                    .len()
                    .checked_add(bytes.len())
                    .is_none_or(|total| total > *spill_threshold_bytes);
                let exceeds_row_group_limit = row_group_memory_bytes
                    .load(Ordering::Relaxed)
                    .checked_add(bytes.len())
                    .is_none_or(|total| total > *row_group_max_memory_bytes);
                if *allow_spill && (exceeds_column_limit || exceeds_row_group_limit) {
                    let file = self.spill_to_file()?;
                    file.write_all(bytes)?;
                    Ok(bytes.len())
                } else {
                    buffer.extend_from_slice(bytes);
                    row_group_memory_bytes.fetch_add(bytes.len(), Ordering::Relaxed);
                    Ok(bytes.len())
                }
            }
            Self::File(file) => file.write(bytes),
        }
    }

    fn flush(&mut self) -> std::io::Result<()> {
        match self {
            Self::Memory { .. } => Ok(()),
            Self::File(file) => file.flush(),
        }
    }
}

struct StagedPageWriter {
    storage: Arc<Mutex<Storage>>,
    write_page_checksum: bool,
}

impl StagedPageWriter {
    fn lock_storage(&self) -> Result<std::sync::MutexGuard<'_, Storage>> {
        self.storage
            .lock()
            .map_err(|_| ParquetError::General("page storage lock poisoned".into()))
    }
}

impl PageWriter for StagedPageWriter {
    fn write_page(&mut self, page: CompressedPage) -> Result<PageWriteSpec> {
        crate::cancellation::check()?;
        let mut storage = self.lock_storage()?;
        let file = storage
            .file
            .as_mut()
            .ok_or_else(|| ParquetError::General("page storage missing".into()))?;
        if !self.write_page_checksum {
            let mut page_writer = SerializedPageWriter::new(file);
            let spec = page_writer.write_page(page)?;
            storage.staged_bytes += spec.bytes_written;
            storage.staged_uncompressed_bytes += spec.uncompressed_size as u64;
            return Ok(spec);
        }

        let start_pos = file.bytes_written() as u64;
        let data_len = page.data().len();
        let crc = crc32_ieee(page.data()) as i32;
        let mut scratch = TrackedWrite::new(Vec::with_capacity(data_len + 128));
        let mut spec = SerializedPageWriter::new(&mut scratch).write_page(page)?;
        let serialized = scratch.into_inner()?;
        if serialized.len() < data_len {
            return Err(ParquetError::General(
                "serialized page is shorter than page payload".into(),
            ));
        }
        let orig_header_len = serialized.len() - data_len;
        let new_header = inject_page_header_crc(&serialized[..orig_header_len], crc)?;
        let extra_header_bytes = new_header.len() - orig_header_len;
        file.write_all(&new_header)?;
        file.write_all(&serialized[orig_header_len..])?;

        spec.offset = start_pos;
        spec.uncompressed_size += extra_header_bytes;
        spec.compressed_size += extra_header_bytes;
        spec.bytes_written = (new_header.len() + data_len) as u64;
        storage.staged_bytes += spec.bytes_written;
        storage.staged_uncompressed_bytes += spec.uncompressed_size as u64;
        Ok(spec)
    }

    fn close(&mut self) -> Result<()> {
        if let Some(file) = self.lock_storage()?.file.as_mut() {
            file.flush()?;
        }
        Ok(())
    }
}

pub(crate) struct EncodedColumn {
    pub(crate) data: EncodedColumnData,
    pub(crate) result: ColumnCloseResult,
}

impl EncodedColumn {
    pub(crate) fn rows_written(&self) -> u64 {
        self.result.rows_written
    }

    pub(crate) fn estimated_in_progress_bytes(&self) -> u64 {
        self.result.bytes_written
    }

    pub(crate) fn estimated_memory_bytes(&self) -> u64 {
        match &self.data {
            EncodedColumnData::Memory(bytes) => bytes.len() as u64,
            EncodedColumnData::File(_) => 0,
        }
    }

    pub(crate) fn uncompressed_bytes(&self) -> u64 {
        self.result.metadata.uncompressed_size().max(0) as u64
    }

    pub(crate) fn compressed_bytes(&self) -> u64 {
        self.result.metadata.compressed_size().max(0) as u64
    }
}

pub(crate) enum EncodedColumnData {
    File(tempfile::NamedTempFile),
    Memory(Bytes),
}

pub(crate) struct ColumnWriter {
    writer: PhysicalWriter<'static>,
    rows: u64,
    max_rows: u64,
    fixed_length: i32,
    storage: Arc<Mutex<Storage>>,
    unflushed_bytes: u64,
    encoder_allocated_bytes: u64,
    byte_array_scratch: Vec<ByteArray>,
    fixed_byte_array_scratch: Vec<FixedLenByteArray>,
}

impl ColumnWriter {
    #[allow(dead_code)]
    pub(crate) fn new(
        descriptor: ColumnDescPtr,
        properties: WriterPropertiesPtr,
        in_memory: bool,
        write_page_checksum: bool,
    ) -> Result<Self> {
        Self::new_with_row_group_budget(
            descriptor,
            properties,
            in_memory,
            write_page_checksum,
            IN_MEMORY_SPILL_THRESHOLD_BYTES,
            Arc::new(AtomicUsize::new(0)),
            MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES,
        )
    }

    pub(crate) fn new_with_row_group_budget(
        descriptor: ColumnDescPtr,
        properties: WriterPropertiesPtr,
        in_memory: bool,
        write_page_checksum: bool,
        spill_threshold_bytes: usize,
        row_group_memory_bytes: Arc<AtomicUsize>,
        row_group_max_memory_bytes: usize,
    ) -> Result<Self> {
        crate::geospatial::ensure_geo_stats_accumulator_initialized();
        let staging = StagingStorage::Memory {
            buffer: Vec::new(),
            allow_spill: !in_memory,
            spill_threshold_bytes,
            row_group_memory_bytes,
            row_group_max_memory_bytes,
        };
        let storage = Arc::new(Mutex::new(Storage {
            file: Some(TrackedWrite::new(staging)),
            staged_bytes: 0,
            staged_uncompressed_bytes: 0,
        }));
        let max_rows = properties.max_row_group_row_count().unwrap_or(usize::MAX) as u64;
        let fixed_length = descriptor.type_length();
        let before_alloc = crate::thread_allocated_bytes();
        let writer = get_column_writer(
            descriptor,
            properties,
            Box::new(StagedPageWriter {
                storage: Arc::clone(&storage),
                write_page_checksum,
            }),
        );
        let encoder_allocated_bytes =
            (crate::thread_allocated_bytes() - before_alloc).max(0) as u64;
        Ok(Self {
            writer,
            storage,
            rows: 0,
            max_rows,
            fixed_length,
            unflushed_bytes: 0,
            encoder_allocated_bytes,
            byte_array_scratch: Vec::new(),
            fixed_byte_array_scratch: Vec::new(),
        })
    }

    #[cfg(test)]
    pub(crate) fn write_batch(&mut self, values: &[i32], levels: Option<&[i16]>) -> Result<()> {
        let bytes: Vec<u8> = values
            .iter()
            .flat_map(|value| value.to_le_bytes())
            .collect();
        self.write_encoded(&bytes, values.len(), levels, None)
    }

    fn check_row_count(&self, rows: u64) -> Result<()> {
        if self
            .rows
            .checked_add(rows)
            .is_none_or(|rows| rows > self.max_rows)
        {
            return Err(ParquetError::General(
                "maximum row group length exceeded".into(),
            ));
        }
        Ok(())
    }

    pub(crate) fn write_encoded(
        &mut self,
        bytes: &[u8],
        count: usize,
        levels: Option<&[i16]>,
        repetitions: Option<&[i16]>,
    ) -> Result<()> {
        let rows = repetitions.map_or_else(
            || levels.map_or(count, <[i16]>::len),
            |levels| levels.iter().filter(|&&level| level == 0).count(),
        ) as u64;
        self.check_row_count(rows)?;
        let before_written_bytes = self.total_bytes_written();
        let invalid = || ParquetError::General("invalid physical batch encoding".into());
        macro_rules! numeric {
            ($writer:expr, $ty:ty, $size:expr) => {{
                if bytes.len() != count.checked_mul($size).ok_or_else(invalid)? {
                    return Err(invalid());
                }
                // SAFETY: `$ty` is a primitive numeric type (`i32`, `i64`, `f32`, or `f64`) with no
                // padding or invalid bit patterns, and `bytes` is a valid `[u8]` slice. We only use
                // the aligned middle slice when `prefix` and `suffix` are both empty on little-endian
                // targets; unaligned inputs fall back to `from_le_bytes` copying.
                let (prefix, aligned, suffix) = unsafe { bytes.align_to::<$ty>() };
                if cfg!(target_endian = "little") && prefix.is_empty() && suffix.is_empty() {
                    $writer.write_batch(aligned, levels, repetitions)?
                } else {
                    let values: Vec<$ty> = bytes
                        .chunks_exact($size)
                        .map(|b| <$ty>::from_le_bytes(b.try_into().unwrap()))
                        .collect();
                    $writer.write_batch(&values, levels, repetitions)?
                }
            }};
        }
        let written = match &mut self.writer {
            PhysicalWriter::BoolColumnWriter(writer) => {
                if bytes.len() != count || bytes.iter().any(|&b| b > 1) {
                    return Err(invalid());
                }
                // SAFETY: `bytes.len() == count`, every byte in `bytes` has been verified to be `0` or `1`
                // (the only valid bit patterns for Rust `bool`), and `bool` has size 1 and alignment 1.
                let values =
                    unsafe { std::slice::from_raw_parts(bytes.as_ptr().cast::<bool>(), count) };
                writer.write_batch(values, levels, repetitions)?
            }
            PhysicalWriter::Int32ColumnWriter(writer) => numeric!(writer, i32, 4),
            PhysicalWriter::Int64ColumnWriter(writer) => numeric!(writer, i64, 8),
            PhysicalWriter::Int96ColumnWriter(writer) => {
                if bytes.len() != count.checked_mul(12).ok_or_else(invalid)? {
                    return Err(invalid());
                }
                let values: Vec<parquet::data_type::Int96> = bytes
                    .as_chunks::<12>()
                    .0
                    .iter()
                    .map(|b| {
                        parquet::data_type::Int96::from(vec![
                            u32::from_le_bytes(b[0..4].try_into().unwrap()),
                            u32::from_le_bytes(b[4..8].try_into().unwrap()),
                            u32::from_le_bytes(b[8..12].try_into().unwrap()),
                        ])
                    })
                    .collect();
                writer.write_batch(&values, levels, repetitions)?
            }
            PhysicalWriter::FloatColumnWriter(writer) => numeric!(writer, f32, 4),
            PhysicalWriter::DoubleColumnWriter(writer) => numeric!(writer, f64, 8),
            PhysicalWriter::ByteArrayColumnWriter(writer) => {
                Self::fill_binary_values(bytes, count, &mut self.byte_array_scratch)?;
                writer.write_batch(&self.byte_array_scratch, levels, repetitions)?
            }
            PhysicalWriter::FixedLenByteArrayColumnWriter(writer) => {
                Self::fill_fixed_binary_values(
                    bytes,
                    count,
                    self.fixed_length,
                    &mut self.fixed_byte_array_scratch,
                )?;
                writer.write_batch(&self.fixed_byte_array_scratch, levels, repetitions)?
            }
        };
        if written != count {
            return Err(invalid());
        }
        self.rows += rows;
        let level_bytes =
            levels.map_or(0, |l| l.len() * 2) + repetitions.map_or(0, |r| r.len() * 2);
        let batch_raw_bytes = (bytes.len() + level_bytes) as u64;
        let after_flushed_rows = self.total_rows_flushed();
        let after_written_bytes = self.total_bytes_written();
        if after_written_bytes > before_written_bytes {
            let remaining_rows = self.rows.saturating_sub(after_flushed_rows);
            if self.rows > 0 && remaining_rows > 0 {
                let avg_bytes_per_row = (self.unflushed_bytes + batch_raw_bytes) / self.rows.max(1);
                self.unflushed_bytes = remaining_rows.saturating_mul(avg_bytes_per_row.max(1));
            } else {
                self.unflushed_bytes = 0;
            }
        } else {
            self.unflushed_bytes += batch_raw_bytes;
        }
        Ok(())
    }

    pub(crate) fn write_from_reader(
        &mut self,
        reader: parquet::column::reader::ColumnReader,
        num_rows: u64,
        has_def_levels: bool,
        has_rep_levels: bool,
    ) -> Result<()> {
        self.check_row_count(num_rows)?;
        if num_rows == 0 {
            return Ok(());
        }
        macro_rules! copy_records {
            ($writer:expr, $reader:expr, $val_ty:ty) => {{
                let mut def_levels = has_def_levels.then(Vec::new);
                let mut rep_levels = has_rep_levels.then(Vec::new);
                let mut values: Vec<$val_ty> = Vec::new();
                let (_, num_values, _) = $reader.read_records(
                    usize::MAX,
                    def_levels.as_mut(),
                    rep_levels.as_mut(),
                    &mut values,
                )?;
                $writer.write_batch(
                    &values[..num_values],
                    def_levels.as_deref(),
                    rep_levels.as_deref(),
                )?;
            }};
        }
        match (&mut self.writer, reader) {
            (
                PhysicalWriter::BoolColumnWriter(w),
                parquet::column::reader::ColumnReader::BoolColumnReader(mut r),
            ) => copy_records!(w, r, bool),
            (
                PhysicalWriter::Int32ColumnWriter(w),
                parquet::column::reader::ColumnReader::Int32ColumnReader(mut r),
            ) => copy_records!(w, r, i32),
            (
                PhysicalWriter::Int64ColumnWriter(w),
                parquet::column::reader::ColumnReader::Int64ColumnReader(mut r),
            ) => copy_records!(w, r, i64),
            (
                PhysicalWriter::Int96ColumnWriter(w),
                parquet::column::reader::ColumnReader::Int96ColumnReader(mut r),
            ) => copy_records!(w, r, parquet::data_type::Int96),
            (
                PhysicalWriter::FloatColumnWriter(w),
                parquet::column::reader::ColumnReader::FloatColumnReader(mut r),
            ) => copy_records!(w, r, f32),
            (
                PhysicalWriter::DoubleColumnWriter(w),
                parquet::column::reader::ColumnReader::DoubleColumnReader(mut r),
            ) => copy_records!(w, r, f64),
            (
                PhysicalWriter::ByteArrayColumnWriter(w),
                parquet::column::reader::ColumnReader::ByteArrayColumnReader(mut r),
            ) => copy_records!(w, r, ByteArray),
            (
                PhysicalWriter::FixedLenByteArrayColumnWriter(w),
                parquet::column::reader::ColumnReader::FixedLenByteArrayColumnReader(mut r),
            ) => copy_records!(w, r, FixedLenByteArray),
            _ => {
                return Err(ParquetError::General(
                    "mismatched column reader and writer physical types".into(),
                ));
            }
        }
        self.rows += num_rows;
        if self.total_bytes_written() == 0 {
            self.unflushed_bytes += num_rows.saturating_mul(self.fixed_length.max(4) as u64);
        }
        Ok(())
    }

    pub(crate) fn rows_written(&self) -> u64 {
        self.rows
    }

    pub(crate) fn staged_bytes(&self) -> u64 {
        self.storage.lock().map(|s| s.staged_bytes).unwrap_or(0)
    }

    pub(crate) fn staged_uncompressed_bytes(&self) -> u64 {
        self.storage
            .lock()
            .map(|s| s.staged_uncompressed_bytes)
            .unwrap_or(0)
    }

    pub(crate) fn estimated_in_progress_bytes(&self) -> u64 {
        let flushed = self.total_bytes_written().max(self.staged_bytes());
        flushed.saturating_add(self.unflushed_bytes)
    }

    pub(crate) fn estimated_memory_bytes(&self) -> u64 {
        let storage_mem = self
            .storage
            .lock()
            .map(|s| s.resident_memory_bytes())
            .unwrap_or(0);
        let scratch_mem = (self.byte_array_scratch.capacity() * std::mem::size_of::<ByteArray>()
            + self.fixed_byte_array_scratch.capacity() * std::mem::size_of::<FixedLenByteArray>())
            as u64;
        storage_mem
            .saturating_add(self.unflushed_bytes)
            .saturating_add(self.encoder_allocated_bytes)
            .saturating_add(scratch_mem)
    }

    pub(crate) fn total_bytes_written(&self) -> u64 {
        match &self.writer {
            PhysicalWriter::BoolColumnWriter(writer) => writer.get_total_bytes_written(),
            PhysicalWriter::Int32ColumnWriter(writer) => writer.get_total_bytes_written(),
            PhysicalWriter::Int64ColumnWriter(writer) => writer.get_total_bytes_written(),
            PhysicalWriter::Int96ColumnWriter(writer) => writer.get_total_bytes_written(),
            PhysicalWriter::FloatColumnWriter(writer) => writer.get_total_bytes_written(),
            PhysicalWriter::DoubleColumnWriter(writer) => writer.get_total_bytes_written(),
            PhysicalWriter::ByteArrayColumnWriter(writer) => writer.get_total_bytes_written(),
            PhysicalWriter::FixedLenByteArrayColumnWriter(writer) => {
                writer.get_total_bytes_written()
            }
        }
    }

    fn total_rows_flushed(&self) -> u64 {
        match &self.writer {
            PhysicalWriter::BoolColumnWriter(writer) => writer.get_total_rows_written(),
            PhysicalWriter::Int32ColumnWriter(writer) => writer.get_total_rows_written(),
            PhysicalWriter::Int64ColumnWriter(writer) => writer.get_total_rows_written(),
            PhysicalWriter::Int96ColumnWriter(writer) => writer.get_total_rows_written(),
            PhysicalWriter::FloatColumnWriter(writer) => writer.get_total_rows_written(),
            PhysicalWriter::DoubleColumnWriter(writer) => writer.get_total_rows_written(),
            PhysicalWriter::ByteArrayColumnWriter(writer) => writer.get_total_rows_written(),
            PhysicalWriter::FixedLenByteArrayColumnWriter(writer) => {
                writer.get_total_rows_written()
            }
        }
    }

    pub(crate) fn total_compressed_bytes(&self) -> u64 {
        if self.total_bytes_written() == 0 {
            self.total_rows_flushed()
        } else {
            0
        }
    }

    pub(crate) fn close(self) -> Result<EncodedColumn> {
        let result = self.writer.close()?;
        let storage = Arc::try_unwrap(self.storage)
            .map_err(|_| ParquetError::General("page storage still owned by encoder".into()))?
            .into_inner()
            .map_err(|_| ParquetError::General("page storage lock poisoned".into()))?;
        let tracked = storage
            .file
            .ok_or_else(|| ParquetError::General("page storage missing".into()))?;
        let data = match tracked.into_inner()? {
            StagingStorage::File(file) => EncodedColumnData::File(file),
            StagingStorage::Memory { buffer, .. } => EncodedColumnData::Memory(Bytes::from(buffer)),
        };
        Ok(EncodedColumn { data, result })
    }

    fn fill_binary_values(bytes: &[u8], count: usize, values: &mut Vec<ByteArray>) -> Result<()> {
        if count > bytes.len() / 4 {
            return Err(ParquetError::General("missing binary length".into()));
        }
        values.clear();
        values.reserve(count);
        let mut shared: Option<Bytes> = None;
        let mut offset = 0;
        for _ in 0..count {
            if bytes.len() - offset < 4 {
                return Err(ParquetError::General("missing binary length".into()));
            }
            let length = u32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap()) as usize;
            offset += 4;
            if length > bytes.len() - offset {
                return Err(ParquetError::General("invalid binary length".into()));
            }
            if length == 0 {
                values.push(ByteArray::from(Bytes::new()));
            } else {
                let shared = shared.get_or_insert_with(|| Bytes::copy_from_slice(bytes));
                values.push(ByteArray::from(shared.slice(offset..offset + length)));
            }
            offset += length;
        }
        if offset != bytes.len() {
            return Err(ParquetError::General("trailing binary data".into()));
        }
        Ok(())
    }

    fn fill_fixed_binary_values(
        bytes: &[u8],
        count: usize,
        fixed_length: i32,
        values: &mut Vec<FixedLenByteArray>,
    ) -> Result<()> {
        let invalid = || ParquetError::General("invalid physical batch encoding".into());
        let fixed_len = usize::try_from(fixed_length).map_err(|_| invalid())?;
        values.clear();
        if count == 0 {
            if !bytes.is_empty() {
                return Err(ParquetError::General("trailing binary data".into()));
            }
            return Ok(());
        }
        let raw_len = count.checked_mul(fixed_len).ok_or_else(invalid)?;
        if fixed_len > 0 && bytes.len() == raw_len {
            values.reserve(count);
            let shared = Bytes::copy_from_slice(bytes);
            for i in 0..count {
                let start = i * fixed_len;
                values.push(FixedLenByteArray::from(ByteArray::from(
                    shared.slice(start..start + fixed_len),
                )));
            }
            return Ok(());
        }
        if count > bytes.len() / 4 {
            return Err(ParquetError::General("missing binary length".into()));
        }
        values.reserve(count);
        let mut shared: Option<Bytes> = None;
        let mut offset = 0;
        for _ in 0..count {
            if bytes.len() - offset < 4 {
                return Err(ParquetError::General("missing binary length".into()));
            }
            let length = u32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap()) as usize;
            offset += 4;
            if length > bytes.len() - offset {
                return Err(ParquetError::General("invalid binary length".into()));
            }
            if length != fixed_len {
                return Err(invalid());
            }
            if length == 0 {
                values.push(FixedLenByteArray::from(ByteArray::from(Bytes::new())));
            } else {
                let shared = shared.get_or_insert_with(|| Bytes::copy_from_slice(bytes));
                values.push(FixedLenByteArray::from(ByteArray::from(
                    shared.slice(offset..offset + length),
                )));
            }
            offset += length;
        }
        if offset != bytes.len() {
            return Err(ParquetError::General("trailing binary data".into()));
        }
        Ok(())
    }

    #[cfg(test)]
    fn binary_values(bytes: &[u8], count: usize) -> Result<Vec<ByteArray>> {
        let mut values = Vec::new();
        Self::fill_binary_values(bytes, count, &mut values)?;
        Ok(values)
    }

    #[cfg(test)]
    pub(crate) fn temporary_path(&self) -> std::path::PathBuf {
        let mut storage = self.storage.lock().unwrap();
        let tracked = storage.file.take().expect("page storage present");
        assert_eq!(
            tracked.bytes_written(),
            0,
            "temporary_path must be called before pages are flushed"
        );
        let mut staging = tracked.into_inner().expect("unwrap staging storage");
        let path = staging.temporary_path();
        storage.file = Some(TrackedWrite::new(staging));
        path
    }
}

#[cfg(test)]
mod tests {
    use super::ColumnWriter;

    #[test]
    #[cfg_attr(miri, ignore)]
    fn petabyte_staging_thresholds_and_aggregate_row_group_budget_spill_correctly() {
        use super::{
            IN_MEMORY_SPILL_THRESHOLD_BYTES, MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES, StagingStorage,
        };
        use std::io::Write;
        use std::sync::Arc;
        use std::sync::atomic::{AtomicUsize, Ordering};

        assert_eq!(IN_MEMORY_SPILL_THRESHOLD_BYTES, 256 * 1024 * 1024);
        assert_eq!(MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES, 1024 * 1024 * 1024);

        let rg_budget = Arc::new(AtomicUsize::new(0));
        let mut col1 = StagingStorage::Memory {
            buffer: Vec::new(),
            allow_spill: true,
            spill_threshold_bytes: 100,
            row_group_memory_bytes: Arc::clone(&rg_budget),
            row_group_max_memory_bytes: 150,
        };
        let mut col2 = StagingStorage::Memory {
            buffer: Vec::new(),
            allow_spill: true,
            spill_threshold_bytes: 100,
            row_group_memory_bytes: Arc::clone(&rg_budget),
            row_group_max_memory_bytes: 150,
        };

        // col1 writes 90 bytes (< 100 per-column threshold, < 150 row-group cap): stays in memory
        col1.write_all(&[1u8; 90]).unwrap();
        assert!(matches!(col1, StagingStorage::Memory { .. }));
        assert_eq!(rg_budget.load(Ordering::Relaxed), 90);

        // col2 writes 70 bytes (< 100 per-column threshold, but 90 + 70 = 160 > 150 row-group cap): spills to disk
        col2.write_all(&[2u8; 70]).unwrap();
        assert!(matches!(col2, StagingStorage::File(_)));
        assert_eq!(rg_budget.load(Ordering::Relaxed), 90);

        // col1 writes 20 more bytes (90 + 20 = 110 > 100 per-column threshold): spills to disk and releases its 90-byte reservation
        col1.write_all(&[1u8; 20]).unwrap();
        assert!(matches!(col1, StagingStorage::File(_)));
        assert_eq!(rg_budget.load(Ordering::Relaxed), 0);
    }

    #[test]
    fn binary_batches_validate_lengths_counts_and_trailing_bytes() {
        for (bytes, count) in [
            (vec![], 1),
            (vec![0; 4], usize::MAX),
            (vec![1, 0, 0, 0], 1),
            (vec![0, 0, 0, 0, 1], 1),
            (vec![0, 0, 0, 0], 0),
        ] {
            assert!(ColumnWriter::binary_values(&bytes, count).is_err());
        }
        assert!(ColumnWriter::binary_values(&[], 0).unwrap().is_empty());
        let values = ColumnWriter::binary_values(&[0, 0, 0, 0, 2, 0, 0, 0, 128, 255], 2).unwrap();
        assert!(values[0].data().is_empty());
        assert_eq!(values[1].data(), &[128, 255]);
    }

    #[test]
    fn fixed_binary_batches_support_contiguous_and_length_prefixed_inputs() {
        let mut values = Vec::new();
        ColumnWriter::fill_fixed_binary_values(&[1, 2, 3, 4], 2, 2, &mut values).unwrap();
        assert_eq!(values.len(), 2);
        assert_eq!(values[0].data(), &[1, 2]);
        assert_eq!(values[1].data(), &[3, 4]);

        ColumnWriter::fill_fixed_binary_values(
            &[2, 0, 0, 0, 5, 6, 2, 0, 0, 0, 7, 8],
            2,
            2,
            &mut values,
        )
        .unwrap();
        assert_eq!(values.len(), 2);
        assert_eq!(values[0].data(), &[5, 6]);
        assert_eq!(values[1].data(), &[7, 8]);

        assert!(
            ColumnWriter::fill_fixed_binary_values(&[1, 0, 0, 0, 9], 1, 2, &mut values).is_err()
        );
    }

    #[test]
    fn fuzz_malformed_binary_fixed_binary_and_page_header_crc_inputs() {
        let mut binary_out = Vec::new();
        let mut fixed_out = Vec::new();

        // Deterministic xorshift64* PRNG to fuzz malformed byte slices, counts, and fixed lengths.
        let mut state = 0x9E37_79B9_7F4A_7C15_u64;
        let mut next_u64 = || {
            state ^= state >> 12;
            state ^= state << 25;
            state ^= state >> 27;
            state.wrapping_mul(0x2545_F491_4F6C_DD1D)
        };

        for iter in 0..256 {
            let len = (next_u64() as usize) % 64;
            let mut buf = vec![0u8; len];
            for b in &mut buf {
                *b = next_u64() as u8;
            }
            for count in [0, 1, 2, 3, 7, 16, usize::MAX / 2, usize::MAX] {
                let _ = ColumnWriter::fill_binary_values(&buf, count, &mut binary_out);
                for fixed_len in [-5, -1, 0, 1, 2, 4, 8, 16, i32::MIN, i32::MAX] {
                    let _ = ColumnWriter::fill_fixed_binary_values(
                        &buf,
                        count,
                        fixed_len,
                        &mut fixed_out,
                    );
                }
            }
            let crc = next_u64() as i32;
            let _ = super::inject_page_header_crc(&buf, crc);

            // Also test structured near-valid Thrift PageHeader prefixes with truncated/corrupted fields.
            let valid_header = [0x15, 0x00, 0x15, 0x10, 0x15, 0x10, 0x2C, 0x00, 0x00];
            if iter <= 6 {
                assert!(super::inject_page_header_crc(&valid_header[..iter], crc).is_err());
            } else if iter == valid_header.len() {
                let injected = super::inject_page_header_crc(&valid_header, crc).unwrap();
                assert!(injected.len() > valid_header.len());
            }
        }

        // Targeted malformed Thrift PageHeader markers and unterminated varints.
        assert!(super::inject_page_header_crc(&[], 0).is_err());
        assert!(
            super::inject_page_header_crc(&[0x00, 0x00, 0x15, 0x00, 0x15, 0x00, 0x2C], 0).is_err()
        );
        assert!(super::inject_page_header_crc(&[0x15, 0x80, 0x80, 0x80], 0).is_err());
        assert!(
            super::inject_page_header_crc(&[0x15, 0x00, 0x15, 0x00, 0x15, 0x00, 0x1C], 0).is_err()
        );
        assert!(
            super::inject_page_header_crc(&[0x15, 0x00, 0x15, 0x00, 0x15, 0x00, 0x25], 0).is_err()
        );
    }
}
