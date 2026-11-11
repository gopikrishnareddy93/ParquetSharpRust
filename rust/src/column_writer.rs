use std::io::{Cursor, Write};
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

struct Storage {
    file: TrackedWrite<StagingStorage>,
}

enum StagingStorage {
    File(tempfile::NamedTempFile),
    Memory(Cursor<Vec<u8>>),
}

impl Write for StagingStorage {
    fn write(&mut self, bytes: &[u8]) -> std::io::Result<usize> {
        match self {
            Self::File(file) => file.write(bytes),
            Self::Memory(memory) => memory.write(bytes),
        }
    }

    fn flush(&mut self) -> std::io::Result<()> {
        match self {
            Self::File(file) => file.flush(),
            Self::Memory(memory) => memory.flush(),
        }
    }
}

struct StagedPageWriter(Arc<Mutex<Storage>>);

impl StagedPageWriter {
    fn lock_storage(&self) -> Result<std::sync::MutexGuard<'_, Storage>> {
        self.0
            .lock()
            .map_err(|_| ParquetError::General("page storage lock poisoned".into()))
    }
}

impl PageWriter for StagedPageWriter {
    fn write_page(&mut self, page: CompressedPage) -> Result<PageWriteSpec> {
        let mut storage = self.lock_storage()?;
        let mut page_writer = SerializedPageWriter::new(&mut storage.file);
        page_writer.write_page(page)
    }

    fn close(&mut self) -> Result<()> {
        self.lock_storage()?.file.flush()?;
        Ok(())
    }
}

pub(crate) struct EncodedColumn {
    pub(crate) data: EncodedColumnData,
    pub(crate) result: ColumnCloseResult,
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
}

impl ColumnWriter {
    pub(crate) fn new(
        descriptor: ColumnDescPtr,
        properties: WriterPropertiesPtr,
        in_memory: bool,
    ) -> Result<Self> {
        let staging = if in_memory {
            StagingStorage::Memory(Cursor::new(Vec::new()))
        } else {
            StagingStorage::File(tempfile::NamedTempFile::new()?)
        };
        let storage = Arc::new(Mutex::new(Storage {
            file: TrackedWrite::new(staging),
        }));
        let max_rows = properties.max_row_group_row_count().unwrap_or(usize::MAX) as u64;
        let fixed_length = descriptor.type_length();
        let writer = get_column_writer(
            descriptor,
            properties,
            Box::new(StagedPageWriter(Arc::clone(&storage))),
        );
        Ok(Self {
            writer,
            storage,
            rows: 0,
            max_rows,
            fixed_length,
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
        let invalid = || ParquetError::General("invalid physical batch encoding".into());
        macro_rules! numeric {
            ($writer:expr, $ty:ty, $size:expr) => {{
                if bytes.len() != count.checked_mul($size).ok_or_else(invalid)? {
                    return Err(invalid());
                }
                // All bit patterns are valid for these primitive types. Borrow only
                // aligned little-endian input; unaligned ABI callers use the copy path.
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
                let values: Vec<bool> = bytes.iter().map(|&b| b != 0).collect();
                writer.write_batch(&values, levels, repetitions)?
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
                let values = Self::binary_values(bytes, count)?;
                writer.write_batch(&values, levels, repetitions)?
            }
            PhysicalWriter::FixedLenByteArrayColumnWriter(writer) => {
                let binary = Self::binary_values(bytes, count)?;
                if binary
                    .iter()
                    .any(|value| value.len() != self.fixed_length as usize)
                {
                    return Err(invalid());
                }
                let values: Vec<FixedLenByteArray> = binary.into_iter().map(Into::into).collect();
                writer.write_batch(&values, levels, repetitions)?
            }
        };
        if written != count {
            return Err(invalid());
        }
        self.rows += rows;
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
        Ok(())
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
        let data = match storage.file.into_inner()? {
            StagingStorage::File(file) => EncodedColumnData::File(file),
            StagingStorage::Memory(memory) => {
                EncodedColumnData::Memory(Bytes::from(memory.into_inner()))
            }
        };
        Ok(EncodedColumn { data, result })
    }

    fn binary_values(bytes: &[u8], count: usize) -> Result<Vec<ByteArray>> {
        if count > bytes.len() / 4 {
            return Err(ParquetError::General("missing binary length".into()));
        }
        let bytes = Bytes::copy_from_slice(bytes);
        let mut offset = 0;
        let mut values = Vec::with_capacity(count);
        for _ in 0..count {
            if bytes.len() - offset < 4 {
                return Err(ParquetError::General("missing binary length".into()));
            }
            let length = u32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap()) as usize;
            offset += 4;
            if length > bytes.len() - offset {
                return Err(ParquetError::General("invalid binary length".into()));
            }
            values.push(ByteArray::from(bytes.slice(offset..offset + length)));
            offset += length;
        }
        if offset != bytes.len() {
            return Err(ParquetError::General("trailing binary data".into()));
        }
        Ok(values)
    }

    #[cfg(test)]
    pub(crate) fn temporary_path(&self) -> std::path::PathBuf {
        match self.storage.lock().unwrap().file.inner() {
            StagingStorage::File(file) => file.path().to_path_buf(),
            StagingStorage::Memory(_) => panic!("in-memory staging has no temporary path"),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::ColumnWriter;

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
}
