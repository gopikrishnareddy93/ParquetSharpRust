use arrow_array::{
    Array, BinaryArray, Decimal32Array, Decimal64Array, Decimal128Array, FixedSizeBinaryArray,
    LargeBinaryArray, LargeStringArray, ListArray, RecordBatch, StringArray, StructArray,
    ffi::FFI_ArrowArray,
};
use arrow_schema::{Schema, ffi::FFI_ArrowSchema};
use bytes::Bytes;
use parquet::arrow::ProjectionMask;
use parquet::arrow::arrow_reader::{
    ArrowReaderMetadata, ArrowReaderOptions, ParquetRecordBatchReaderBuilder,
};
use parquet::basic::{BoundaryOrder, ConvertedType, LogicalType, Repetition};
use parquet::bloom_filter::Sbbf;
use parquet::column::reader::{ColumnReader, ColumnReaderImpl};
use parquet::data_type::{
    AsBytes, ByteArray, ByteArrayType, DataType, DoubleType, FixedLenByteArray,
    FixedLenByteArrayType, FloatType, Int32Type, Int64Type,
};
use parquet::encryption::decrypt::FileDecryptionProperties;
use parquet::file::metadata::{
    PageIndexPolicy, ParquetMetaData, ParquetMetaDataOptions, ParquetMetaDataReader,
};
use parquet::file::page_index::column_index::ColumnIndexMetaData;
use parquet::file::page_index::offset_index::OffsetIndexMetaData;
use parquet::file::reader::{ChunkReader, FileReader, Length, SerializedFileReader};
use parquet::file::serialized_reader::SerializedPageReader;
use parquet::schema::types::Type;
use std::collections::HashSet;
use std::io::Read;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};

use crate::error::{Error, Result};

pub(crate) type ReadAtCallbackFn = unsafe extern "C" fn(
    context: *mut std::ffi::c_void,
    position: u64,
    buffer: *mut u8,
    length: usize,
    bytes_read: *mut usize,
) -> i32;

const TAIL_PREFETCH_BYTES: u64 = 64 * 1024;
const COLUMN_RECORD_BATCH_SIZE: usize = 1024;

#[derive(Clone)]
pub(crate) struct FileSource {
    file: Arc<std::fs::File>,
    len: u64,
}

impl FileSource {
    pub(crate) fn open(path: &str) -> Result<Self> {
        if path.is_empty() {
            return Err(Error::Argument(
                "Parquet file path must not be empty".into(),
            ));
        }
        let file = std::fs::File::open(path).map_err(|error| {
            Error::Parquet(parquet::errors::ParquetError::General(format!(
                "Failed to open Parquet file '{path}': {error}"
            )))
        })?;
        let len = file
            .metadata()
            .map_err(|error| {
                Error::Parquet(parquet::errors::ParquetError::General(format!(
                    "Failed to query Parquet file metadata '{path}': {error}"
                )))
            })?
            .len();
        if len == 0 {
            return Err(Error::Argument("Parquet input must not be empty".into()));
        }
        Ok(Self {
            file: Arc::new(file),
            len,
        })
    }

    fn read_at(&self, position: u64, buf: &mut [u8]) -> std::io::Result<usize> {
        if buf.is_empty() || position >= self.len {
            return Ok(0);
        }
        let max_len = ((self.len - position).min(buf.len() as u64)) as usize;
        #[cfg(windows)]
        {
            std::os::windows::fs::FileExt::seek_read(&*self.file, &mut buf[..max_len], position)
        }
        #[cfg(unix)]
        {
            std::os::unix::fs::FileExt::read_at(&*self.file, &mut buf[..max_len], position)
        }
    }

    fn get_bytes_impl(&self, start: u64, length: usize) -> parquet::errors::Result<Bytes> {
        let end = start.checked_add(length as u64).ok_or_else(|| {
            parquet::errors::ParquetError::General("file read offset overflow".into())
        })?;
        if end > self.len {
            return Err(parquet::errors::ParquetError::EOF(format!(
                "Expected to read {} bytes at offset {}, while file has length {}",
                length, start, self.len
            )));
        }
        if length == 0 {
            return Ok(Bytes::new());
        }
        let mut buffer = vec![0u8; length];
        #[cfg(unix)]
        {
            std::os::unix::fs::FileExt::read_exact_at(&*self.file, &mut buffer, start)
                .map_err(|e| parquet::errors::ParquetError::External(Box::new(e)))?;
        }
        #[cfg(windows)]
        {
            let mut filled = 0usize;
            while filled < length {
                let pos = start + filled as u64;
                let n = std::os::windows::fs::FileExt::seek_read(
                    &*self.file,
                    &mut buffer[filled..],
                    pos,
                )
                .map_err(|e| parquet::errors::ParquetError::External(Box::new(e)))?;
                if n == 0 {
                    return Err(parquet::errors::ParquetError::EOF(
                        "Unexpected EOF while reading file chunk".into(),
                    ));
                }
                filled += n;
            }
        }
        Ok(Bytes::from(buffer))
    }
}

#[derive(Clone)]
pub(crate) struct BytesSource(pub(crate) Bytes);

impl BytesSource {
    fn read_at(&self, position: u64, buf: &mut [u8]) -> std::io::Result<usize> {
        let total_len = self.0.len() as u64;
        if buf.is_empty() || position >= total_len {
            return Ok(0);
        }
        let start = position as usize;
        let to_read = ((total_len - position).min(buf.len() as u64)) as usize;
        buf[..to_read].copy_from_slice(&self.0[start..start + to_read]);
        Ok(to_read)
    }

    fn get_bytes_impl(&self, start: u64, length: usize) -> parquet::errors::Result<Bytes> {
        let start_usize = usize::try_from(start)
            .map_err(|_| parquet::errors::ParquetError::EOF("byte slice offset overflow".into()))?;
        let end_usize = start_usize.checked_add(length).ok_or_else(|| {
            parquet::errors::ParquetError::EOF("byte slice length overflow".into())
        })?;
        if end_usize > self.0.len() {
            return Err(parquet::errors::ParquetError::EOF(format!(
                "Expected to read {} bytes at offset {}, while byte slice has length {}",
                length,
                start,
                self.0.len()
            )));
        }
        Ok(self.0.slice(start_usize..end_usize))
    }
}

#[derive(Clone)]
pub(crate) struct CallbackSource {
    context: usize,
    callback: ReadAtCallbackFn,
    len: u64,
}

impl CallbackSource {
    pub(crate) fn new(
        context: *mut std::ffi::c_void,
        callback: ReadAtCallbackFn,
        len: u64,
    ) -> Self {
        Self {
            context: context as usize,
            callback,
            len,
        }
    }

    fn read_at(&self, position: u64, buf: &mut [u8]) -> std::io::Result<usize> {
        if buf.is_empty() || position >= self.len {
            return Ok(0);
        }
        let max_len = ((self.len - position).min(buf.len() as u64)) as usize;
        let mut bytes_read = 0usize;
        // SAFETY: `self.callback` is a validated non-null `extern "C"` function pointer,
        // `self.context` is the caller-rooted context valid for the lifetime of the reader handle,
        // `buf.as_mut_ptr()` is valid and writable for `max_len` bytes (`max_len <= buf.len()`),
        // and `&mut bytes_read` is a valid writable `usize` output pointer.
        let status = unsafe {
            (self.callback)(
                self.context as *mut std::ffi::c_void,
                position,
                buf.as_mut_ptr(),
                max_len,
                &mut bytes_read,
            )
        };
        if status != 0 {
            return Err(std::io::Error::other(format!(
                "managed read callback failed with status {status}"
            )));
        }
        if bytes_read > max_len {
            return Err(std::io::Error::new(
                std::io::ErrorKind::InvalidData,
                "managed read callback returned more bytes than requested",
            ));
        }
        Ok(bytes_read)
    }

    fn get_bytes_impl(&self, start: u64, length: usize) -> parquet::errors::Result<Bytes> {
        let end = start.checked_add(length as u64).ok_or_else(|| {
            parquet::errors::ParquetError::General("callback read offset overflow".into())
        })?;
        if end > self.len {
            return Err(parquet::errors::ParquetError::EOF(format!(
                "Expected to read {} bytes at offset {}, while callback source has length {}",
                length, start, self.len
            )));
        }
        if length == 0 {
            return Ok(Bytes::new());
        }
        let mut buffer = vec![0u8; length];
        let mut filled = 0usize;
        while filled < length {
            let pos = start + filled as u64;
            let n = self
                .read_at(pos, &mut buffer[filled..])
                .map_err(|e| parquet::errors::ParquetError::External(Box::new(e)))?;
            if n == 0 {
                return Err(parquet::errors::ParquetError::EOF(
                    "Unexpected EOF while reading from managed callback".into(),
                ));
            }
            filled += n;
        }
        Ok(Bytes::from(buffer))
    }
}

#[derive(Clone)]
pub(crate) enum ReaderSource {
    File(FileSource),
    Bytes(BytesSource),
    Callback(CallbackSource),
}

impl ReaderSource {
    fn read_at(&self, position: u64, buf: &mut [u8]) -> std::io::Result<usize> {
        match self {
            Self::File(file) => file.read_at(position, buf),
            Self::Bytes(bytes) => bytes.read_at(position, buf),
            Self::Callback(cb) => cb.read_at(position, buf),
        }
    }
}

pub(crate) struct ReaderSourceCursor {
    source: ReaderSource,
    pos: u64,
}

impl Read for ReaderSourceCursor {
    fn read(&mut self, buf: &mut [u8]) -> std::io::Result<usize> {
        let n = self.source.read_at(self.pos, buf)?;
        self.pos = self.pos.saturating_add(n as u64);
        Ok(n)
    }
}

impl Length for ReaderSource {
    fn len(&self) -> u64 {
        match self {
            Self::File(file) => file.len,
            Self::Bytes(bytes) => bytes.0.len() as u64,
            Self::Callback(cb) => cb.len,
        }
    }
}

impl ChunkReader for ReaderSource {
    type T = ReaderSourceCursor;

    fn get_read(&self, start: u64) -> parquet::errors::Result<Self::T> {
        crate::cancellation::check()?;
        if start > self.len() {
            return Err(parquet::errors::ParquetError::EOF(format!(
                "Expected to read at offset {}, while source has length {}",
                start,
                self.len()
            )));
        }
        Ok(ReaderSourceCursor {
            source: self.clone(),
            pos: start,
        })
    }

    fn get_bytes(&self, start: u64, length: usize) -> parquet::errors::Result<Bytes> {
        crate::cancellation::check()?;
        match self {
            Self::File(file) => file.get_bytes_impl(start, length),
            Self::Bytes(bytes) => bytes.get_bytes_impl(start, length),
            Self::Callback(cb) => cb.get_bytes_impl(start, length),
        }
    }
}

#[derive(Clone)]
struct TailCachedSource {
    inner: ReaderSource,
    tail_start: u64,
    tail_bytes: Bytes,
    footer: Option<(u64, Bytes)>,
}

struct TailCachedCursor {
    source: TailCachedSource,
    pos: u64,
}

impl Read for TailCachedCursor {
    fn read(&mut self, buf: &mut [u8]) -> std::io::Result<usize> {
        let total_len = self.source.len();
        if buf.is_empty() || self.pos >= total_len {
            return Ok(0);
        }
        if let Some((start, bytes)) = self.source.cached_range(self.pos) {
            let rel = (self.pos - start) as usize;
            let avail = bytes.len().saturating_sub(rel);
            let to_copy = avail.min(buf.len());
            buf[..to_copy].copy_from_slice(&bytes[rel..rel + to_copy]);
            self.pos += to_copy as u64;
            return Ok(to_copy);
        }
        let mut read_len = buf.len();
        if self.pos < self.source.tail_start {
            read_len = read_len
                .min(usize::try_from(self.source.tail_start - self.pos).unwrap_or(usize::MAX));
        }
        if let Some((footer_start, _)) = &self.source.footer
            && self.pos < *footer_start
        {
            read_len =
                read_len.min(usize::try_from(*footer_start - self.pos).unwrap_or(usize::MAX));
        }
        let n = self.source.inner.read_at(self.pos, &mut buf[..read_len])?;
        self.pos = self.pos.saturating_add(n as u64);
        Ok(n)
    }
}

impl TailCachedSource {
    fn cached_range(&self, position: u64) -> Option<(u64, &Bytes)> {
        if position >= self.tail_start {
            return Some((self.tail_start, &self.tail_bytes));
        }
        self.footer.as_ref().and_then(|(start, bytes)| {
            (position >= *start && position < start.saturating_add(bytes.len() as u64))
                .then_some((*start, bytes))
        })
    }
}

impl Length for TailCachedSource {
    fn len(&self) -> u64 {
        self.inner.len()
    }
}

impl ChunkReader for TailCachedSource {
    type T = TailCachedCursor;

    fn get_read(&self, start: u64) -> parquet::errors::Result<Self::T> {
        if start > self.len() {
            return Err(parquet::errors::ParquetError::EOF(format!(
                "Expected to read at offset {}, while source has length {}",
                start,
                self.len()
            )));
        }
        Ok(TailCachedCursor {
            source: self.clone(),
            pos: start,
        })
    }

    fn get_bytes(&self, start: u64, length: usize) -> parquet::errors::Result<Bytes> {
        crate::cancellation::check()?;
        let end = start.checked_add(length as u64).ok_or_else(|| {
            parquet::errors::ParquetError::General("tail cache offset overflow".into())
        })?;
        if end > self.len() {
            return Err(parquet::errors::ParquetError::EOF(format!(
                "Expected to read {} bytes at offset {}, while source has length {}",
                length,
                start,
                self.len()
            )));
        }
        if start >= self.tail_start {
            let rel_start = (start - self.tail_start) as usize;
            let rel_end = rel_start + length;
            if rel_end <= self.tail_bytes.len() {
                return Ok(self.tail_bytes.slice(rel_start..rel_end));
            }
        }
        if let Some((footer_start, footer)) = &self.footer
            && start >= *footer_start
        {
            let rel_start = (start - footer_start) as usize;
            let rel_end = rel_start.checked_add(length).ok_or_else(|| {
                parquet::errors::ParquetError::General("footer cache range overflow".into())
            })?;
            if rel_end <= footer.len() {
                return Ok(footer.slice(rel_start..rel_end));
            }
        }
        self.inner.get_bytes(start, length)
    }
}

#[cfg(test)]
mod tail_cache_tests {
    use super::*;

    #[test]
    fn footer_cache_serves_byte_and_cursor_reads() {
        let contents: Vec<u8> = (0..128 * 1024).map(|index| (index % 251) as u8).collect();
        let bytes = Bytes::from(contents.clone());
        let tail_start = bytes.len() as u64 - TAIL_PREFETCH_BYTES;
        let footer_start = tail_start - 4096;
        let footer_end = bytes.len() - 8;
        let source = TailCachedSource {
            inner: ReaderSource::Bytes(BytesSource(bytes.clone())),
            tail_start,
            tail_bytes: bytes.slice(tail_start as usize..),
            footer: Some((footer_start, bytes.slice(footer_start as usize..footer_end))),
        };

        assert_eq!(
            source.get_bytes(footer_start, 64).unwrap().as_ref(),
            &contents[footer_start as usize..footer_start as usize + 64]
        );

        let cursor_start = footer_start - 8;
        let mut cursor = source.get_read(cursor_start).unwrap();
        let mut read = Vec::new();
        cursor.read_to_end(&mut read).unwrap();
        assert_eq!(read, contents[cursor_start as usize..]);
    }
}

pub(crate) struct ParquetFileReaderState {
    pub(crate) source: ReaderSource,
    pub(crate) metadata: Arc<ParquetMetaData>,
    pub(crate) decryption: Option<Arc<FileDecryptionProperties>>,
    #[allow(dead_code)]
    pub(crate) resident_bytes: u64,
    pub(crate) footer_size: u32,
    pub(crate) verify_checksums: AtomicBool,
    verified_arrow_chunks: Mutex<HashSet<(usize, usize)>>,
    thrift_container_size_limit: u32,
    thrift_string_size_limit: u32,
}

impl ParquetFileReaderState {
    pub(crate) fn from_source(
        source: ReaderSource,
        decryption: Option<Arc<FileDecryptionProperties>>,
    ) -> Result<(Self, Vec<u8>)> {
        Self::from_source_with_limits(source, decryption, 0, 0)
    }

    pub(crate) fn from_source_with_limits(
        source: ReaderSource,
        decryption: Option<Arc<FileDecryptionProperties>>,
        thrift_container_size_limit: u32,
        thrift_string_size_limit: u32,
    ) -> Result<(Self, Vec<u8>)> {
        let file_len = source.len();
        if file_len == 0 {
            return Err(Error::Argument("Parquet input must not be empty".into()));
        }
        if file_len < 8 {
            return Err(Error::Parquet(parquet::errors::ParquetError::EOF(
                "Parquet input is smaller than 8 bytes".into(),
            )));
        }
        let resident_bytes = match &source {
            ReaderSource::Bytes(b) => b.0.len() as u64,
            ReaderSource::File(_) | ReaderSource::Callback(_) => 0,
        };
        let tail_len = file_len.min(TAIL_PREFETCH_BYTES) as usize;
        let tail_start = file_len - tail_len as u64;
        let tail_bytes = source.get_bytes(tail_start, tail_len)?;
        let mut footer_cache = None;
        if (thrift_container_size_limit != 0 || thrift_string_size_limit != 0)
            && tail_len >= 8
            && matches!(&tail_bytes[tail_len - 4..], b"PAR1" | b"PARE")
        {
            let footer_len =
                u32::from_le_bytes(tail_bytes[tail_len - 8..tail_len - 4].try_into().unwrap())
                    as u64;
            if footer_len > file_len - 8 {
                return Err(Error::Parquet(parquet::errors::ParquetError::EOF(
                    "invalid footer length".into(),
                )));
            }
            let footer_start = file_len - 8 - footer_len;
            if footer_len > 0 {
                let footer = if footer_start >= tail_start {
                    tail_bytes.slice((footer_start - tail_start) as usize..tail_len - 8)
                } else {
                    source.get_bytes(
                        footer_start,
                        usize::try_from(footer_len)
                            .map_err(|_| Error::Argument("footer length is too large".into()))?,
                    )?
                };
                if footer_start < tail_start {
                    footer_cache = Some((footer_start, footer.clone()));
                }
                validate_thrift_metadata(
                    &footer,
                    thrift_container_size_limit as usize,
                    thrift_string_size_limit as usize,
                )?;
            }
        }
        let footer_size = u32::from_le_bytes([
            tail_bytes[tail_len - 8],
            tail_bytes[tail_len - 7],
            tail_bytes[tail_len - 6],
            tail_bytes[tail_len - 5],
        ]);
        let cached_source = TailCachedSource {
            inner: source.clone(),
            tail_start,
            tail_bytes,
            footer: footer_cache,
        };
        let metadata_options = ParquetMetaDataOptions::new().with_encoding_stats_as_mask(false);
        let metadata = ParquetMetaDataReader::new()
            .with_page_index_policy(PageIndexPolicy::Optional)
            .with_metadata_options(Some(metadata_options.clone()))
            .with_decryption_properties(decryption.clone())
            .parse_and_finish(&cached_source)
            .or_else(|_| {
                crate::cancellation::check()?;
                ParquetMetaDataReader::new()
                    .with_page_index_policy(PageIndexPolicy::Skip)
                    .with_metadata_options(Some(metadata_options))
                    .with_decryption_properties(decryption.clone())
                    .parse_and_finish(&cached_source)
            })?;
        if thrift_container_size_limit != 0 || thrift_string_size_limit != 0 {
            validate_parsed_metadata_limits(
                &metadata,
                thrift_container_size_limit as usize,
                thrift_string_size_limit as usize,
            )?;
        }
        let column_kv_metadata = parse_column_chunk_key_value_metadata_from_source(&cached_source);
        let metadata_json_bytes =
            metadata_snapshot_json_with_column_kv(&metadata, column_kv_metadata.as_deref())?;
        Ok((
            Self {
                source,
                metadata: Arc::new(metadata),
                decryption,
                resident_bytes,
                footer_size,
                verify_checksums: AtomicBool::new(false),
                verified_arrow_chunks: Mutex::new(HashSet::new()),
                thrift_container_size_limit,
                thrift_string_size_limit,
            },
            metadata_json_bytes,
        ))
    }

    pub(crate) fn set_verify_checksums(&self, verify_checksums: bool) {
        self.verify_checksums
            .store(verify_checksums, Ordering::Relaxed);
    }

    fn verify_arrow_chunk_page_crcs(
        &self,
        row_group_index: usize,
        column_index: usize,
    ) -> Result<()> {
        {
            let verified = self.verified_arrow_chunks.lock().map_err(|_| {
                Error::State("Arrow checksum verification cache is unavailable".into())
            })?;
            if verified.contains(&(row_group_index, column_index)) {
                return Ok(());
            }
        }
        verify_column_chunk_page_crcs_with_limits(
            &self.source,
            &self.metadata,
            row_group_index,
            column_index,
            self.thrift_container_size_limit,
            self.thrift_string_size_limit,
        )?;
        self.verified_arrow_chunks
            .lock()
            .map_err(|_| Error::State("Arrow checksum verification cache is unavailable".into()))?
            .insert((row_group_index, column_index));
        Ok(())
    }

    pub(crate) fn column_json(
        &self,
        row_group_index: usize,
        column_index: usize,
    ) -> Result<Vec<u8>> {
        let verify_checksums = self.verify_checksums.load(Ordering::Relaxed);
        if let Some(decryption) = &self.decryption {
            return encrypted_column_json_from_source(
                self.source.clone(),
                &self.metadata,
                row_group_index,
                column_index,
                Arc::clone(decryption),
                verify_checksums,
                self.thrift_container_size_limit,
                self.thrift_string_size_limit,
            );
        }
        if row_group_index >= self.metadata.num_row_groups() {
            return Err(Error::Parquet(
                parquet::errors::ParquetError::IndexOutOfBound(
                    row_group_index,
                    self.metadata.num_row_groups(),
                ),
            ));
        }
        let row_group = self.metadata.row_group(row_group_index);
        let row_count = usize::try_from(row_group.num_rows())
            .map_err(|_| Error::Argument("Row group is too large for this process".into()))?;
        let schema = row_group.schema_descr();
        crate::schema::validate_value_column(schema, column_index)?;
        if verify_checksums {
            verify_column_chunk_page_crcs_with_limits(
                &self.source,
                &self.metadata,
                row_group_index,
                column_index,
                self.thrift_container_size_limit,
                self.thrift_string_size_limit,
            )?;
        }
        let column = schema.column(column_index);
        let column_chunk = row_group.column(column_index);
        let page_reader = SerializedPageReader::new(
            Arc::new(self.source.clone()),
            column_chunk,
            row_count,
            None,
        )?;
        let reader =
            parquet::column::reader::get_column_reader(column.clone(), Box::new(page_reader));
        encode_column(
            reader,
            row_count,
            column.max_def_level(),
            column.max_rep_level(),
        )
    }

    pub(crate) fn column_binary(
        &self,
        row_group_index: usize,
        column_index: usize,
    ) -> Result<Vec<u8>> {
        let verify_checksums = self.verify_checksums.load(Ordering::Relaxed);
        if let Some(decryption) = &self.decryption {
            return encrypted_column_binary_from_source(
                self.source.clone(),
                &self.metadata,
                row_group_index,
                column_index,
                Arc::clone(decryption),
                verify_checksums,
                self.thrift_container_size_limit,
                self.thrift_string_size_limit,
            );
        }
        if row_group_index >= self.metadata.num_row_groups() {
            return Err(Error::Parquet(
                parquet::errors::ParquetError::IndexOutOfBound(
                    row_group_index,
                    self.metadata.num_row_groups(),
                ),
            ));
        }
        let row_group = self.metadata.row_group(row_group_index);
        let row_count = usize::try_from(row_group.num_rows())
            .map_err(|_| Error::Argument("Row group is too large for this process".into()))?;
        let schema = row_group.schema_descr();
        crate::schema::validate_value_column(schema, column_index)?;
        if verify_checksums {
            verify_column_chunk_page_crcs_with_limits(
                &self.source,
                &self.metadata,
                row_group_index,
                column_index,
                self.thrift_container_size_limit,
                self.thrift_string_size_limit,
            )?;
        }
        let column = schema.column(column_index);
        let column_chunk = row_group.column(column_index);
        let page_reader = SerializedPageReader::new(
            Arc::new(self.source.clone()),
            column_chunk,
            row_count,
            None,
        )?;
        let reader =
            parquet::column::reader::get_column_reader(column.clone(), Box::new(page_reader));
        encode_column_binary(
            reader,
            row_count,
            column.max_def_level(),
            column.max_rep_level(),
            column.type_length(),
        )
    }

    pub(crate) fn read_variant(
        &self,
        row_group_index: usize,
        column_path: &[u8],
        mode: i32,
    ) -> Result<Vec<u8>> {
        let verify_checksums =
            self.verify_checksums.load(Ordering::Relaxed) || (!column_path.is_empty() && mode != 0);
        let root_schema = self
            .metadata
            .file_metadata()
            .schema_descr()
            .root_schema_ptr();
        let first_column_index =
            crate::variant::resolve_variant_first_column_index(&root_schema, column_path, mode)?;
        crate::variant::read_variant_from_source_with_limits(
            self.source.clone(),
            row_group_index,
            first_column_index,
            self.decryption.clone(),
            verify_checksums,
            self.thrift_container_size_limit,
            self.thrift_string_size_limit,
        )
    }

    pub(crate) fn bloom_filter_bytes(
        &self,
        row_group_index: usize,
        column_index: usize,
    ) -> Result<Vec<u8>> {
        if row_group_index >= self.metadata.num_row_groups() {
            return Err(Error::Argument("row group index is out of range".into()));
        }
        let row_group = self.metadata.row_group(row_group_index);
        if column_index >= row_group.num_columns() {
            return Err(Error::Argument("column index is out of range".into()));
        }
        let column = row_group.column(column_index);
        match Sbbf::read_from_column_chunk(column, &self.source)? {
            Some(sbbf) => {
                let mut bitset = Vec::new();
                sbbf.write_bitset(&mut bitset)?;
                Ok(bitset)
            }
            None => Ok(Vec::new()),
        }
    }

    pub(crate) fn read_arrow_batch(
        &self,
        row_group_index: usize,
        row_offset: usize,
        max_rows: usize,
        leaf_indices: &[usize],
        target_schema: Option<Schema>,
    ) -> Result<(FFI_ArrowArray, FFI_ArrowSchema)> {
        if row_group_index >= self.metadata.num_row_groups() {
            return Err(Error::Parquet(
                parquet::errors::ParquetError::IndexOutOfBound(
                    row_group_index,
                    self.metadata.num_row_groups(),
                ),
            ));
        }
        let verify_checksums = self.verify_checksums.load(Ordering::Relaxed);
        if verify_checksums {
            for &col_idx in leaf_indices {
                self.verify_arrow_chunk_page_crcs(row_group_index, col_idx)?;
            }
        }
        let stripped = crate::schema::strip_non_arrow_leaf_annotations(
            &self
                .metadata
                .file_metadata()
                .schema_descr()
                .root_schema_ptr(),
        )?;
        let reader_schema = Arc::new(parquet::schema::types::SchemaDescriptor::new(stripped));
        let mut options = ArrowReaderOptions::new()
            .with_skip_arrow_metadata(true)
            .with_parquet_schema(reader_schema);
        if let Some(decryption) = &self.decryption {
            options = options.with_file_decryption_properties(Arc::clone(decryption));
        }
        if let Some(schema) = target_schema {
            options = options.with_schema(Arc::new(schema));
        }
        let arrow_metadata = ArrowReaderMetadata::try_new(Arc::clone(&self.metadata), options)?;
        let builder =
            ParquetRecordBatchReaderBuilder::new_with_metadata(self.source.clone(), arrow_metadata);
        let parquet_schema = builder.parquet_schema().clone();
        let projection = ProjectionMask::leaves(&parquet_schema, leaf_indices.iter().copied());
        let builder = builder
            .with_row_groups(vec![row_group_index])
            .with_projection(projection)
            .with_offset(row_offset)
            .with_limit(max_rows)
            .with_batch_size(max_rows.max(1));
        let projected_schema = Arc::clone(builder.schema());
        let mut reader = builder.build()?;
        let batch = match reader.next() {
            Some(result) => result.map_err(|error| Error::Parquet(error.into()))?,
            None => RecordBatch::new_empty(projected_schema),
        };
        let out_schema = FFI_ArrowSchema::try_from(batch.schema().as_ref()).map_err(|error| {
            Error::Parquet(parquet::errors::ParquetError::ArrowError(error.to_string()))
        })?;
        let struct_array = StructArray::from(batch);
        let out_array = FFI_ArrowArray::new(&struct_array.into_data());
        Ok((out_array, out_schema))
    }
}

fn string(value: &str, output: &mut String) {
    output.push('"');
    for character in value.chars() {
        match character {
            '"' => output.push_str("\\\""),
            '\\' => output.push_str("\\\\"),
            '\n' => output.push_str("\\n"),
            '\r' => output.push_str("\\r"),
            '\t' => output.push_str("\\t"),
            character if character.is_control() => {
                output.push_str(&format!("\\u{:04x}", character as u32));
            }
            character => output.push(character),
        }
    }
    output.push('"');
}

fn optional_bytes(value: Option<&[u8]>, output: &mut String) {
    match value {
        Some(value) => {
            output.push('[');
            for (index, byte) in value.iter().enumerate() {
                if index != 0 {
                    output.push(',');
                }
                output.push_str(&byte.to_string());
            }
            output.push(']');
        }
        None => output.push_str("null"),
    }
}

fn optional_i64(value: Option<i64>, output: &mut String) {
    match value {
        Some(value) => output.push_str(&value.to_string()),
        None => output.push_str("null"),
    }
}

fn optional_i32(value: Option<i32>, output: &mut String) {
    match value {
        Some(value) => output.push_str(&value.to_string()),
        None => output.push_str("null"),
    }
}

fn optional_float(value: Option<f64>, output: &mut String) {
    match value {
        Some(value) => append_float(value, output),
        None => output.push_str("null"),
    }
}

fn optional_i64_slice(value: Option<&[i64]>, output: &mut String) {
    match value {
        Some(values) => {
            output.push('[');
            for (index, item) in values.iter().enumerate() {
                if index != 0 {
                    output.push(',');
                }
                output.push_str(&item.to_string());
            }
            output.push(']');
        }
        None => output.push_str("null"),
    }
}

fn boundary_order_str(boundary_order: BoundaryOrder) -> &'static str {
    if boundary_order == BoundaryOrder::ASCENDING {
        "ASCENDING"
    } else if boundary_order == BoundaryOrder::DESCENDING {
        "DESCENDING"
    } else {
        "UNORDERED"
    }
}

fn column_index_common_json(
    column_index: &ColumnIndexMetaData,
    physical_type: &str,
    output: &mut String,
) {
    let num_pages = column_index.num_pages() as usize;
    output.push_str("{\"physicalType\":");
    string(physical_type, output);
    output.push_str(",\"nullPages\":[");
    for page_idx in 0..num_pages {
        if page_idx != 0 {
            output.push(',');
        }
        output.push_str(if column_index.is_null_page(page_idx) {
            "true"
        } else {
            "false"
        });
    }
    output.push_str("],\"boundaryOrder\":");
    string(
        boundary_order_str(
            column_index
                .get_boundary_order()
                .unwrap_or(BoundaryOrder::UNORDERED),
        ),
        output,
    );
    output.push_str(",\"nullCounts\":");
    optional_i64_slice(column_index.null_counts().map(|v| v.as_slice()), output);
    output.push_str(",\"nanCounts\":");
    optional_i64_slice(column_index.nan_counts().map(|v| v.as_slice()), output);
    output.push_str(",\"repetitionLevelHistograms\":");
    if num_pages > 0 && column_index.repetition_level_histogram(0).is_some() {
        output.push('[');
        let mut first = true;
        for page_idx in 0..num_pages {
            if let Some(hist) = column_index.repetition_level_histogram(page_idx) {
                for val in hist {
                    if !first {
                        output.push(',');
                    }
                    first = false;
                    output.push_str(&val.to_string());
                }
            }
        }
        output.push(']');
    } else {
        output.push_str("null");
    }
    output.push_str(",\"definitionLevelHistograms\":");
    if num_pages > 0 && column_index.definition_level_histogram(0).is_some() {
        output.push('[');
        let mut first = true;
        for page_idx in 0..num_pages {
            if let Some(hist) = column_index.definition_level_histogram(page_idx) {
                for val in hist {
                    if !first {
                        output.push(',');
                    }
                    first = false;
                    output.push_str(&val.to_string());
                }
            }
        }
        output.push(']');
    } else {
        output.push_str("null");
    }
}

fn column_index_json(column_index: &ColumnIndexMetaData, output: &mut String) {
    match column_index {
        ColumnIndexMetaData::BOOLEAN(idx) => {
            column_index_common_json(column_index, "BOOLEAN", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("]}");
        }
        ColumnIndexMetaData::INT32(idx) => {
            column_index_common_json(column_index, "INT32", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("]}");
        }
        ColumnIndexMetaData::INT64(idx) => {
            column_index_common_json(column_index, "INT64", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("]}");
        }
        ColumnIndexMetaData::INT96(idx) => {
            column_index_common_json(column_index, "INT96", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("]}");
        }
        ColumnIndexMetaData::FLOAT(idx) => {
            column_index_common_json(column_index, "FLOAT", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("]}");
        }
        ColumnIndexMetaData::DOUBLE(idx) => {
            column_index_common_json(column_index, "DOUBLE", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx).map(|v| v.as_bytes()), output);
            }
            output.push_str("]}");
        }
        ColumnIndexMetaData::BYTE_ARRAY(idx) => {
            column_index_common_json(column_index, "BYTE_ARRAY", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx), output);
            }
            output.push_str("]}");
        }
        ColumnIndexMetaData::FIXED_LEN_BYTE_ARRAY(idx) => {
            column_index_common_json(column_index, "FIXED_LEN_BYTE_ARRAY", output);
            let num_pages = idx.num_pages() as usize;
            output.push_str(",\"minValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.min_value(page_idx), output);
            }
            output.push_str("],\"maxValues\":[");
            for page_idx in 0..num_pages {
                if page_idx != 0 {
                    output.push(',');
                }
                optional_bytes(idx.max_value(page_idx), output);
            }
            output.push_str("]}");
        }
    }
}

fn offset_index_json(offset_index: &OffsetIndexMetaData, output: &mut String) {
    output.push_str("{\"pageLocations\":[");
    for (page_idx, location) in offset_index.page_locations().iter().enumerate() {
        if page_idx != 0 {
            output.push(',');
        }
        output.push_str("{\"offset\":");
        output.push_str(&location.offset.to_string());
        output.push_str(",\"compressedPageSize\":");
        output.push_str(&location.compressed_page_size.to_string());
        output.push_str(",\"firstRowIndex\":");
        output.push_str(&location.first_row_index.to_string());
        output.push('}');
    }
    output.push_str("],\"unencodedByteArrayDataBytes\":");
    optional_i64_slice(
        offset_index
            .unencoded_byte_array_data_bytes()
            .map(|v| v.as_slice()),
        output,
    );
    output.push('}');
}

fn schema_element_count(node: &Type) -> usize {
    1 + if node.is_primitive() {
        0
    } else {
        node.get_fields()
            .iter()
            .map(|field| schema_element_count(field))
            .sum()
    }
}

fn schema_tree_json(node: &Type, column_index: &mut usize, output: &mut String) {
    output.push_str("{\"name\":");
    string(node.name(), output);
    let info = node.get_basic_info();
    output.push_str(",\"repetition\":");
    output.push_str(if !info.has_repetition() {
        "0"
    } else {
        match info.repetition() {
            Repetition::REQUIRED => "0",
            Repetition::OPTIONAL => "1",
            Repetition::REPEATED => "2",
        }
    });
    output.push_str(",\"fieldId\":");
    output.push_str(&if info.has_id() { info.id() } else { -1 }.to_string());
    if node.is_primitive() {
        output.push_str(",\"columnIndex\":");
        output.push_str(&column_index.to_string());
        *column_index += 1;
    } else {
        output.push_str(",\"logicalType\":");
        let mut specification_version = None;
        let logical = match info.logical_type_ref() {
            Some(LogicalType::List) => "list",
            Some(LogicalType::Map) => "map",
            Some(LogicalType::File) => "file",
            Some(LogicalType::Variant(variant)) => {
                specification_version = Some(variant.specification_version.unwrap_or(1));
                "variant"
            }
            Some(_) => "unsupported",
            None => match info.converted_type() {
                ConvertedType::NONE => "none",
                ConvertedType::LIST => "list",
                ConvertedType::MAP | ConvertedType::MAP_KEY_VALUE => "map",
                _ => "unsupported",
            },
        };
        string(logical, output);
        if let Some(version) = specification_version {
            output.push_str(",\"specificationVersion\":");
            output.push_str(&version.to_string());
        }
        output.push_str(",\"children\":[");
        for (index, child) in node.get_fields().iter().enumerate() {
            if index != 0 {
                output.push(',');
            }
            schema_tree_json(child, column_index, output);
        }
        output.push(']');
    }
    output.push('}');
}

pub(crate) fn metadata_json(
    data: &[u8],
    decryption: Option<Arc<FileDecryptionProperties>>,
) -> Result<Vec<u8>> {
    let bytes = Bytes::copy_from_slice(data);
    let metadata_options = ParquetMetaDataOptions::new().with_encoding_stats_as_mask(false);
    let metadata = ParquetMetaDataReader::new()
        .with_page_index_policy(PageIndexPolicy::Optional)
        .with_metadata_options(Some(metadata_options))
        .with_decryption_properties(decryption)
        .parse_and_finish(&bytes)?;
    let column_kv_metadata = parse_column_chunk_key_value_metadata(data);
    metadata_snapshot_json_with_column_kv(&metadata, column_kv_metadata.as_deref())
}

pub(crate) fn metadata_snapshot_json(metadata: &ParquetMetaData) -> Result<Vec<u8>> {
    metadata_snapshot_json_with_column_kv(metadata, None)
}

type ColumnKeyValueList = Vec<(String, Option<String>)>;
type RowGroupColumnKeyValues = Vec<ColumnKeyValueList>;

fn metadata_snapshot_json_with_column_kv(
    metadata: &ParquetMetaData,
    column_kv_metadata: Option<&[RowGroupColumnKeyValues]>,
) -> Result<Vec<u8>> {
    let file = metadata.file_metadata();
    let schema = file.schema_descr();
    let mut output = String::new();

    output.push_str("{\"version\":");
    output.push_str(&file.version().to_string());
    output.push_str(",\"numRows\":");
    output.push_str(&file.num_rows().to_string());
    output.push_str(",\"numColumns\":");
    output.push_str(&schema.num_columns().to_string());
    output.push_str(",\"numSchemaElements\":");
    output.push_str(&schema_element_count(file.schema()).to_string());
    output.push_str(",\"schemaName\":");
    string(file.schema().name(), &mut output);
    output.push_str(",\"schemaTree\":");
    schema_tree_json(file.schema(), &mut 0, &mut output);
    output.push_str(",\"numRowGroups\":");
    output.push_str(&metadata.num_row_groups().to_string());
    output.push_str(",\"createdBy\":");
    match file.created_by() {
        Some(created_by) => string(created_by, &mut output),
        None => output.push_str("null"),
    }

    output.push_str(",\"keyValueMetadata\":{");
    if let Some(values) = file.key_value_metadata() {
        for (index, value) in values.iter().enumerate() {
            if index != 0 {
                output.push(',');
            }
            string(&value.key, &mut output);
            output.push(':');
            match &value.value {
                Some(value) => string(value, &mut output),
                None => output.push_str("null"),
            }
        }
    }
    output.push_str("},\"schema\":[");
    for index in 0..schema.num_columns() {
        crate::cancellation::check()?;
        if index != 0 {
            output.push(',');
        }
        let column = schema.column(index);
        output.push_str("{\"name\":");
        string(column.name(), &mut output);
        output.push_str(",\"path\":[");
        for (path_index, part) in column.path().parts().iter().enumerate() {
            if path_index != 0 {
                output.push(',');
            }
            string(part, &mut output);
        }
        output.push(']');
        output.push_str(",\"physicalType\":");
        string(&format!("{:?}", column.physical_type()), &mut output);
        output.push_str(",\"typeLength\":");
        output.push_str(&column.type_length().to_string());
        output.push_str(",\"precision\":");
        output.push_str(&column.type_precision().to_string());
        output.push_str(",\"scale\":");
        output.push_str(&column.type_scale().to_string());
        output.push_str(",\"logicalType\":");
        let mut bit_width = 0;
        let mut is_signed = false;
        let mut unit = String::new();
        let mut adjusted = false;
        let mut crs: Option<&str> = None;
        let mut algorithm: Option<String> = None;
        let logical = match column.logical_type_ref() {
            Some(LogicalType::Integer(value)) => {
                bit_width = value.bit_width;
                is_signed = value.is_signed;
                "integer"
            }
            Some(LogicalType::Decimal(_)) => "decimal",
            Some(LogicalType::String) => "string",
            Some(LogicalType::Date) => "date",
            Some(LogicalType::Time(value)) => {
                unit = format!("{:?}", value.unit);
                adjusted = value.is_adjusted_to_u_t_c;
                "time"
            }
            Some(LogicalType::Timestamp(value)) => {
                unit = format!("{:?}", value.unit);
                adjusted = value.is_adjusted_to_u_t_c;
                "timestamp"
            }
            Some(LogicalType::Enum) => "enum",
            Some(LogicalType::Json) => "json",
            Some(LogicalType::Bson) => "bson",
            Some(LogicalType::Uuid) => "uuid",
            Some(LogicalType::Float16) => "float16",
            Some(LogicalType::Unknown) => "null",
            Some(LogicalType::Geometry(value)) => {
                crs = value.crs.as_deref().filter(|s| !s.is_empty());
                "geometry"
            }
            Some(LogicalType::Geography(value)) => {
                crs = value.crs.as_deref().filter(|s| !s.is_empty());
                algorithm = Some(value.algorithm.unwrap_or_default().to_string());
                "geography"
            }
            None => match column.converted_type() {
                ConvertedType::INTERVAL => "interval",
                _ => "none",
            },
            Some(_) => "unsupported",
        };
        string(logical, &mut output);
        output.push_str(",\"bitWidth\":");
        output.push_str(&bit_width.to_string());
        output.push_str(",\"isSigned\":");
        output.push_str(if is_signed { "true" } else { "false" });
        output.push_str(",\"unit\":");
        string(&unit, &mut output);
        output.push_str(",\"adjusted\":");
        output.push_str(if adjusted { "true" } else { "false" });
        output.push_str(",\"crs\":");
        match crs {
            Some(value) => string(value, &mut output),
            None => output.push_str("null"),
        }
        output.push_str(",\"algorithm\":");
        match algorithm.as_deref() {
            Some(value) => string(value, &mut output),
            None => output.push_str("null"),
        }
        output.push_str(",\"maxDefinitionLevel\":");
        output.push_str(&column.max_def_level().to_string());
        output.push_str(",\"maxRepetitionLevel\":");
        output.push_str(&column.max_rep_level().to_string());
        let column_order = match file.column_order(index) {
            parquet::basic::ColumnOrder::TYPE_DEFINED_ORDER(_) => "TYPE_DEFINED_ORDER",
            parquet::basic::ColumnOrder::IEEE_754_TOTAL_ORDER => "IEEE_754_TOTAL_ORDER",
            parquet::basic::ColumnOrder::UNDEFINED
            | parquet::basic::ColumnOrder::INT96_TIMESTAMP_ORDER
            | parquet::basic::ColumnOrder::UNKNOWN => "UNDEFINED",
        };
        output.push_str(",\"columnOrder\":");
        string(column_order, &mut output);
        output.push('}');
    }
    output.push_str("],\"rowGroups\":[");
    for (group_index, group) in metadata.row_groups().iter().enumerate() {
        if group_index != 0 {
            output.push(',');
        }
        output.push_str("{\"numRows\":");
        output.push_str(&group.num_rows().to_string());
        output.push_str(",\"totalByteSize\":");
        output.push_str(&group.total_byte_size().to_string());
        output.push_str(",\"totalCompressedSize\":");
        output.push_str(&group.compressed_size().to_string());
        output.push_str(",\"fileOffset\":");
        match group.file_offset() {
            Some(offset) => output.push_str(&offset.to_string()),
            None => output.push_str("null"),
        }
        output.push_str(",\"ordinal\":");
        match group.ordinal().and_then(|ord| i16::try_from(ord).ok()) {
            Some(ordinal) => output.push_str(&ordinal.to_string()),
            None => output.push_str("null"),
        }
        output.push_str(",\"sortingColumns\":[");
        if let Some(columns) = group.sorting_columns() {
            for (index, column) in columns.iter().enumerate() {
                if index != 0 {
                    output.push(',');
                }
                output.push_str("{\"columnIndex\":");
                output.push_str(&column.column_idx.to_string());
                output.push_str(",\"descending\":");
                output.push_str(if column.descending { "true" } else { "false" });
                output.push_str(",\"nullsFirst\":");
                output.push_str(if column.nulls_first { "true" } else { "false" });
                output.push('}');
            }
        }
        output.push_str("],\"columns\":[");
        for (column_index, chunk) in group.columns().iter().enumerate() {
            crate::cancellation::check()?;
            if column_index != 0 {
                output.push(',');
            }
            output.push_str("{\"physicalType\":");
            string(
                &format!("{:?}", chunk.column_descr().physical_type()),
                &mut output,
            );
            output.push_str(",\"compression\":");
            string(&format!("{:?}", chunk.compression_codec()), &mut output);
            output.push_str(",\"fileOffset\":");
            output.push_str(&chunk.file_offset().to_string());
            output.push_str(",\"dataPageOffset\":");
            output.push_str(&chunk.data_page_offset().to_string());
            output.push_str(",\"dictionaryPageOffset\":");
            match chunk.dictionary_page_offset() {
                Some(offset) => output.push_str(&offset.to_string()),
                None => output.push_str("null"),
            }
            output.push_str(",\"indexPageOffset\":");
            match chunk.index_page_offset() {
                Some(offset) => output.push_str(&offset.to_string()),
                None => output.push_str("null"),
            }
            output.push_str(",\"numValues\":");
            output.push_str(&chunk.num_values().to_string());
            output.push_str(",\"totalCompressedSize\":");
            output.push_str(&chunk.compressed_size().to_string());
            output.push_str(",\"totalUncompressedSize\":");
            output.push_str(&chunk.uncompressed_size().to_string());
            output.push_str(",\"bloomFilterOffset\":");
            match chunk.bloom_filter_offset() {
                Some(offset) => output.push_str(&offset.to_string()),
                None => output.push_str("null"),
            }
            output.push_str(",\"bloomFilterLength\":");
            match chunk.bloom_filter_length() {
                Some(length) => output.push_str(&length.to_string()),
                None => output.push_str("null"),
            }
            output.push_str(",\"encodings\":[");
            for (encoding_index, encoding) in chunk.encodings().enumerate() {
                if encoding_index != 0 {
                    output.push(',');
                }
                string(&format!("{:?}", encoding), &mut output);
            }
            output.push_str("],\"encodingStats\":[");
            if let Some(stats) = chunk.page_encoding_stats() {
                for (stat_index, stat) in stats.iter().enumerate() {
                    if stat_index != 0 {
                        output.push(',');
                    }
                    output.push_str("{\"pageType\":");
                    string(&format!("{:?}", stat.page_type), &mut output);
                    output.push_str(",\"encoding\":");
                    string(&format!("{:?}", stat.encoding), &mut output);
                    output.push_str(",\"count\":");
                    output.push_str(&stat.count.to_string());
                    output.push('}');
                }
            }
            output.push_str("],\"keyValueMetadata\":{");
            if let Some(kv_list) = column_kv_metadata
                .and_then(|groups| groups.get(group_index))
                .and_then(|cols| cols.get(column_index))
            {
                for (kv_index, (key, value)) in kv_list.iter().enumerate() {
                    if kv_index != 0 {
                        output.push(',');
                    }
                    string(key, &mut output);
                    output.push(':');
                    match value {
                        Some(val) => string(val, &mut output),
                        None => output.push_str("null"),
                    }
                }
            }
            output.push_str("},\"statistics\":");
            if let Some(statistics) = chunk.statistics() {
                output.push_str("{\"physicalType\":");
                string(&format!("{:?}", statistics.physical_type()), &mut output);
                output.push_str(",\"nullCount\":");
                match statistics.null_count_opt() {
                    Some(count) => output.push_str(&count.to_string()),
                    None => output.push_str("null"),
                }
                output.push_str(",\"distinctCount\":");
                match statistics.distinct_count_opt() {
                    Some(count) => output.push_str(&count.to_string()),
                    None => output.push_str("null"),
                }
                output.push_str(",\"numValues\":");
                output.push_str(
                    &chunk
                        .num_values()
                        .saturating_sub(statistics.null_count_opt().unwrap_or(0) as i64)
                        .to_string(),
                );
                output.push_str(",\"min\":");
                optional_bytes(statistics.min_bytes_opt(), &mut output);
                output.push_str(",\"max\":");
                optional_bytes(statistics.max_bytes_opt(), &mut output);
                output.push_str(",\"isMinValueExact\":");
                output.push_str(if statistics.min_is_exact() {
                    "true"
                } else {
                    "false"
                });
                output.push_str(",\"isMaxValueExact\":");
                output.push_str(if statistics.max_is_exact() {
                    "true"
                } else {
                    "false"
                });
                output.push_str(",\"nanCount\":");
                match statistics.nan_count_opt() {
                    Some(count) => output.push_str(&count.to_string()),
                    None => output.push_str("null"),
                }
                output.push('}');
            } else {
                output.push_str("null");
            }
            output.push_str(",\"sizeStatistics\":");
            if chunk.unencoded_byte_array_data_bytes().is_some()
                || chunk.repetition_level_histogram().is_some()
                || chunk.definition_level_histogram().is_some()
            {
                output.push_str("{\"unencodedByteArrayDataBytes\":");
                match chunk.unencoded_byte_array_data_bytes() {
                    Some(bytes) => output.push_str(&bytes.to_string()),
                    None => output.push_str("null"),
                }
                output.push_str(",\"repetitionLevelHistogram\":[");
                if let Some(hist) = chunk.repetition_level_histogram() {
                    for (idx, val) in hist.values().iter().enumerate() {
                        if idx != 0 {
                            output.push(',');
                        }
                        output.push_str(&val.to_string());
                    }
                }
                output.push_str("],\"definitionLevelHistogram\":[");
                if let Some(hist) = chunk.definition_level_histogram() {
                    for (idx, val) in hist.values().iter().enumerate() {
                        if idx != 0 {
                            output.push(',');
                        }
                        output.push_str(&val.to_string());
                    }
                }
                output.push_str("]}");
            } else {
                output.push_str("null");
            }
            output.push_str(",\"geospatialStatistics\":");
            if let Some(geo) = chunk.geo_statistics() {
                output.push_str("{\"boundingBox\":");
                if let Some(bbox) = geo.bounding_box() {
                    output.push_str("{\"xMin\":");
                    append_float(bbox.get_xmin(), &mut output);
                    output.push_str(",\"xMax\":");
                    append_float(bbox.get_xmax(), &mut output);
                    output.push_str(",\"yMin\":");
                    append_float(bbox.get_ymin(), &mut output);
                    output.push_str(",\"yMax\":");
                    append_float(bbox.get_ymax(), &mut output);
                    output.push_str(",\"zMin\":");
                    optional_float(bbox.get_zmin(), &mut output);
                    output.push_str(",\"zMax\":");
                    optional_float(bbox.get_zmax(), &mut output);
                    output.push_str(",\"mMin\":");
                    optional_float(bbox.get_mmin(), &mut output);
                    output.push_str(",\"mMax\":");
                    optional_float(bbox.get_mmax(), &mut output);
                    output.push('}');
                } else {
                    output.push_str("null");
                }
                output.push_str(",\"geospatialTypes\":");
                if let Some(types) = geo.geospatial_types() {
                    output.push('[');
                    for (idx, val) in types.iter().enumerate() {
                        if idx != 0 {
                            output.push(',');
                        }
                        output.push_str(&val.to_string());
                    }
                    output.push(']');
                } else {
                    output.push_str("null");
                }
                output.push('}');
            } else {
                output.push_str("null");
            }
            output.push_str(",\"cryptoMetadata\":");
            match chunk.crypto_metadata() {
                Some(
                    parquet::file::column_crypto_metadata::ColumnCryptoMetaData::ENCRYPTION_WITH_FOOTER_KEY,
                ) => output.push_str(
                    "{\"encryptedWithFooterKey\":true,\"path\":[],\"keyMetadata\":\"\"}",
                ),
                Some(
                    parquet::file::column_crypto_metadata::ColumnCryptoMetaData::ENCRYPTION_WITH_COLUMN_KEY(
                        column_key,
                    ),
                ) => {
                    output.push_str("{\"encryptedWithFooterKey\":false,\"path\":[");
                    for (path_index, part) in column_key.path_in_schema.iter().enumerate() {
                        if path_index != 0 {
                            output.push(',');
                        }
                        string(part, &mut output);
                    }
                    output.push_str("],\"keyMetadata\":");
                    string(
                        &String::from_utf8_lossy(
                            column_key.key_metadata.as_deref().unwrap_or(&[]),
                        ),
                        &mut output,
                    );
                    output.push('}');
                }
                None => output.push_str("null"),
            }
            output.push_str(",\"columnIndexOffset\":");
            optional_i64(chunk.column_index_offset(), &mut output);
            output.push_str(",\"columnIndexLength\":");
            optional_i32(chunk.column_index_length(), &mut output);
            output.push_str(",\"offsetIndexOffset\":");
            optional_i64(chunk.offset_index_offset(), &mut output);
            output.push_str(",\"offsetIndexLength\":");
            optional_i32(chunk.offset_index_length(), &mut output);
            output.push_str(",\"columnIndex\":");
            match metadata
                .page_index()
                .and_then(|page_index| page_index.column_index(group_index, column_index))
            {
                Some(col_idx) => column_index_json(col_idx, &mut output),
                None => output.push_str("null"),
            }
            output.push_str(",\"offsetIndex\":");
            match metadata
                .page_index()
                .and_then(|page_index| page_index.offset_index(group_index, column_index))
            {
                Some(off_idx) => offset_index_json(off_idx, &mut output),
                None => output.push_str("null"),
            }
            output.push('}');
        }
        output.push_str("]}");
    }
    output.push_str("]}");
    Ok(output.into_bytes())
}

pub(crate) fn validate_input(data: &[u8]) -> Result<()> {
    if data.is_empty() {
        return Err(Error::Argument("Parquet input must not be empty".into()));
    }
    Ok(())
}

fn append_byte_values(values: &[u8], output: &mut String) {
    output.push('[');
    for (index, value) in values.iter().enumerate() {
        if index != 0 {
            output.push(',');
        }
        output.push_str(&value.to_string());
    }
    output.push(']');
}

fn append_levels(levels: &[i16], output: &mut String) {
    output.push('[');
    for (index, level) in levels.iter().enumerate() {
        if index != 0 {
            output.push(',');
        }
        output.push_str(&level.to_string());
    }
    output.push(']');
}

fn append_column<T, F>(
    reader: ColumnReaderImpl<T>,
    row_count: usize,
    max_definition_level: i16,
    max_repetition_level: i16,
    serialize_value: F,
) -> Result<Vec<u8>>
where
    T: DataType,
    T::T: Default + Clone,
    F: Fn(&T::T, &mut String),
{
    let (values, values_read, definition_levels, repetition_levels, levels_read) =
        read_column_records(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
        )?;

    let mut output = String::new();
    output.push_str("{\"recordCount\":");
    output.push_str(&levels_read.to_string());
    output.push_str(",\"values\":[");
    for (index, value) in values.iter().take(values_read).enumerate() {
        if index != 0 {
            output.push(',');
        }
        serialize_value(value, &mut output);
    }
    output.push_str("],\"definitionLevels\":");
    if max_definition_level > 0 {
        append_levels(&definition_levels[..levels_read], &mut output);
    } else {
        output.push_str("null");
    }
    output.push_str(",\"repetitionLevels\":");
    if max_repetition_level > 0 {
        append_levels(&repetition_levels[..levels_read], &mut output);
    } else {
        output.push_str("null");
    }
    output.push('}');
    Ok(output.into_bytes())
}

fn encode_column(
    reader: ColumnReader,
    row_count: usize,
    max_definition_level: i16,
    max_repetition_level: i16,
) -> Result<Vec<u8>> {
    match reader {
        ColumnReader::BoolColumnReader(reader) => append_column::<parquet::data_type::BoolType, _>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            |value, output| output.push_str(if *value { "true" } else { "false" }),
        ),
        ColumnReader::Int32ColumnReader(reader) => append_column::<Int32Type, _>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            |value, output| output.push_str(&value.to_string()),
        ),
        ColumnReader::Int64ColumnReader(reader) => append_column::<Int64Type, _>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            |value, output| output.push_str(&value.to_string()),
        ),
        ColumnReader::FloatColumnReader(reader) => append_column::<FloatType, _>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            |value, output| {
                if value.is_finite() {
                    output.push_str(&value.to_string());
                } else if value.is_nan() {
                    string("NaN", output);
                } else if value.is_sign_positive() {
                    string("Infinity", output);
                } else {
                    string("-Infinity", output);
                }
            },
        ),
        ColumnReader::DoubleColumnReader(reader) => append_column::<DoubleType, _>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            |value, output| {
                if value.is_finite() {
                    output.push_str(&value.to_string());
                } else if value.is_nan() {
                    string("NaN", output);
                } else if value.is_sign_positive() {
                    string("Infinity", output);
                } else {
                    string("-Infinity", output);
                }
            },
        ),
        ColumnReader::ByteArrayColumnReader(reader) => append_column::<ByteArrayType, _>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            |value: &ByteArray, output| append_byte_values(value.data(), output),
        ),
        ColumnReader::FixedLenByteArrayColumnReader(reader) => {
            append_column::<FixedLenByteArrayType, _>(
                reader,
                row_count,
                max_definition_level,
                max_repetition_level,
                |value: &FixedLenByteArray, output| append_byte_values(value.data(), output),
            )
        }
        ColumnReader::Int96ColumnReader(reader) => {
            append_column::<parquet::data_type::Int96Type, _>(
                reader,
                row_count,
                max_definition_level,
                max_repetition_level,
                |value: &parquet::data_type::Int96, output| {
                    let data = value.data();
                    output.push('[');
                    output.push_str(&(data[0] as i32).to_string());
                    output.push(',');
                    output.push_str(&(data[1] as i32).to_string());
                    output.push(',');
                    output.push_str(&(data[2] as i32).to_string());
                    output.push(']');
                },
            )
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn write_binary_column_header_and_levels(
    physical_type_code: u8,
    fixed_len: u32,
    levels_read: usize,
    values_read: usize,
    byte_payload_len: usize,
    max_definition_level: i16,
    max_repetition_level: i16,
    definition_levels: &[i16],
    repetition_levels: &[i16],
    values_byte_capacity: usize,
) -> Result<Vec<u8>> {
    let mut flags = 0u8;
    if max_definition_level > 0 {
        flags |= 1;
    }
    if max_repetition_level > 0 {
        flags |= 2;
    }
    let def_bytes_len = if max_definition_level > 0 {
        levels_read
            .checked_mul(std::mem::size_of::<i16>())
            .ok_or_else(|| Error::Argument("Definition levels size overflow".into()))?
    } else {
        0
    };
    let rep_bytes_len = if max_repetition_level > 0 {
        levels_read
            .checked_mul(std::mem::size_of::<i16>())
            .ok_or_else(|| Error::Argument("Repetition levels size overflow".into()))?
    } else {
        0
    };
    let total_capacity = 32usize
        .checked_add(def_bytes_len)
        .and_then(|n| n.checked_add(rep_bytes_len))
        .and_then(|n| n.checked_add(values_byte_capacity))
        .ok_or_else(|| Error::Argument("Column binary buffer size overflow".into()))?;
    let mut output = Vec::with_capacity(total_capacity);
    output.push(physical_type_code);
    output.push(flags);
    output.extend_from_slice(&0u16.to_le_bytes());
    output.extend_from_slice(&fixed_len.to_le_bytes());
    output.extend_from_slice(&(levels_read as u64).to_le_bytes());
    output.extend_from_slice(&(values_read as u64).to_le_bytes());
    output.extend_from_slice(&(byte_payload_len as u64).to_le_bytes());
    if max_definition_level > 0 {
        // SAFETY: `definition_levels` has at least `levels_read` initialized `i16` elements,
        // and `[i16]` on little-endian targets (`x86_64`) has the exact `i16` byte layout.
        let bytes = unsafe {
            std::slice::from_raw_parts(
                definition_levels[..levels_read].as_ptr().cast::<u8>(),
                def_bytes_len,
            )
        };
        output.extend_from_slice(bytes);
    }
    if max_repetition_level > 0 {
        // SAFETY: `repetition_levels` has at least `levels_read` initialized `i16` elements,
        // and `[i16]` on little-endian targets (`x86_64`) has the exact `i16` byte layout.
        let bytes = unsafe {
            std::slice::from_raw_parts(
                repetition_levels[..levels_read].as_ptr().cast::<u8>(),
                rep_bytes_len,
            )
        };
        output.extend_from_slice(bytes);
    }
    Ok(output)
}

#[allow(clippy::type_complexity)]
fn read_column_records<T>(
    reader: ColumnReaderImpl<T>,
    row_count: usize,
    max_definition_level: i16,
    max_repetition_level: i16,
) -> Result<(Vec<T::T>, usize, Vec<i16>, Vec<i16>, usize)>
where
    T: DataType,
    T::T: Default + Clone,
{
    read_column_record_batches(
        reader,
        row_count,
        max_definition_level,
        max_repetition_level,
        |_| {},
    )
}

#[allow(clippy::type_complexity)]
fn read_column_record_batches<T>(
    mut reader: ColumnReaderImpl<T>,
    row_count: usize,
    max_definition_level: i16,
    max_repetition_level: i16,
    mut process_values: impl FnMut(&mut Vec<T::T>),
) -> Result<(Vec<T::T>, usize, Vec<i16>, Vec<i16>, usize)>
where
    T: DataType,
    T::T: Default + Clone,
{
    let mut definition_levels = Vec::new();
    let mut values = Vec::new();
    let mut repetition_levels = Vec::new();
    let mut records_read = 0usize;
    let mut values_read = 0usize;
    let mut levels_read = 0usize;
    while records_read < row_count {
        let requested = (row_count - records_read).min(COLUMN_RECORD_BATCH_SIZE);
        let (records, values_in_batch, levels) = reader.read_records(
            requested,
            (max_definition_level > 0).then_some(&mut definition_levels),
            (max_repetition_level > 0).then_some(&mut repetition_levels),
            &mut values,
        )?;
        if records == 0 || records > requested || max_repetition_level == 0 && levels != records {
            return Err(Error::Argument(
                "Column decoding did not return the expected flat row count".into(),
            ));
        }
        records_read += records;
        values_read = values_read
            .checked_add(values_in_batch)
            .ok_or_else(|| Error::Argument("Column value count overflow".into()))?;
        levels_read = levels_read
            .checked_add(levels)
            .ok_or_else(|| Error::Argument("Column level count overflow".into()))?;
        // Snapshot encoders can drain the values here and reuse the decoder buffer.
        process_values(&mut values);
    }
    if max_repetition_level == 0 && levels_read != row_count {
        return Err(Error::Argument(
            "Column decoding did not return the expected flat row count".into(),
        ));
    }
    Ok((
        values,
        values_read,
        definition_levels,
        repetition_levels,
        levels_read,
    ))
}

fn encode_primitive_column_binary<T>(
    reader: ColumnReaderImpl<T>,
    row_count: usize,
    max_definition_level: i16,
    max_repetition_level: i16,
    physical_type_code: u8,
) -> Result<Vec<u8>>
where
    T: DataType,
    T::T: Default + Clone + Copy,
{
    let (values, values_read, definition_levels, repetition_levels, levels_read) =
        read_column_records(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
        )?;
    let elem_size = std::mem::size_of::<T::T>();
    let values_byte_len = values_read
        .checked_mul(elem_size)
        .ok_or_else(|| Error::Argument("Column values byte size overflow".into()))?;
    let mut output = write_binary_column_header_and_levels(
        physical_type_code,
        0,
        levels_read,
        values_read,
        0,
        max_definition_level,
        max_repetition_level,
        &definition_levels,
        &repetition_levels,
        values_byte_len,
    )?;
    // SAFETY: `values` has at least `values_read` initialized `T::T` elements of plain old data
    // (`bool`, `i32`, `i64`, `f32`, `f64`), so viewing `values[..values_read]` as `values_byte_len` bytes is sound.
    let value_bytes = unsafe {
        std::slice::from_raw_parts(values[..values_read].as_ptr().cast::<u8>(), values_byte_len)
    };
    output.extend_from_slice(value_bytes);
    Ok(output)
}

fn encode_column_binary(
    reader: ColumnReader,
    row_count: usize,
    max_definition_level: i16,
    max_repetition_level: i16,
    type_length: i32,
) -> Result<Vec<u8>> {
    match reader {
        ColumnReader::BoolColumnReader(reader) => {
            encode_primitive_column_binary::<parquet::data_type::BoolType>(
                reader,
                row_count,
                max_definition_level,
                max_repetition_level,
                0,
            )
        }
        ColumnReader::Int32ColumnReader(reader) => encode_primitive_column_binary::<Int32Type>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            1,
        ),
        ColumnReader::Int64ColumnReader(reader) => encode_primitive_column_binary::<Int64Type>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            2,
        ),
        ColumnReader::Int96ColumnReader(reader) => {
            let (values, values_read, definition_levels, repetition_levels, levels_read) =
                read_column_records(
                    reader,
                    row_count,
                    max_definition_level,
                    max_repetition_level,
                )?;
            let values_byte_len = values_read
                .checked_mul(12)
                .ok_or_else(|| Error::Argument("Column INT96 values byte size overflow".into()))?;
            let mut output = write_binary_column_header_and_levels(
                3,
                0,
                levels_read,
                values_read,
                0,
                max_definition_level,
                max_repetition_level,
                &definition_levels,
                &repetition_levels,
                values_byte_len,
            )?;
            for value in values.iter().take(values_read) {
                let data = value.data();
                output.extend_from_slice(&data[0].to_le_bytes());
                output.extend_from_slice(&data[1].to_le_bytes());
                output.extend_from_slice(&data[2].to_le_bytes());
            }
            Ok(output)
        }
        ColumnReader::FloatColumnReader(reader) => encode_primitive_column_binary::<FloatType>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            4,
        ),
        ColumnReader::DoubleColumnReader(reader) => encode_primitive_column_binary::<DoubleType>(
            reader,
            row_count,
            max_definition_level,
            max_repetition_level,
            5,
        ),
        ColumnReader::ByteArrayColumnReader(reader) => {
            const STAGING_LIMIT: usize = 2 * 1024 * 1024;
            const OFFSET_SIZE: usize = std::mem::size_of::<i32>();
            let mut offsets = 0i32.to_le_bytes().to_vec();
            let mut payload = Vec::new();
            let mut remaining = STAGING_LIMIT - OFFSET_SIZE;
            let (tail, values_read, definition_levels, repetition_levels, levels_read) =
                read_column_record_batches(
                    reader,
                    row_count,
                    max_definition_level,
                    max_repetition_level,
                    |values| {
                        // Keep the rest as decoded values once staging is full, so a large
                        // dictionary expansion is copied only into the final snapshot.
                        let mut packed = 0;
                        for value in values.iter() {
                            let bytes = value.data();
                            if remaining < OFFSET_SIZE || bytes.len() > remaining - OFFSET_SIZE {
                                remaining = 0;
                                break;
                            }
                            payload.extend_from_slice(bytes);
                            offsets.extend_from_slice(&(payload.len() as i32).to_le_bytes());
                            remaining -= bytes.len() + OFFSET_SIZE;
                            packed += 1;
                        }
                        if packed != 0 {
                            drop(values.drain(..packed));
                        }
                    },
                )?;
            let total_bytes = tail.iter().try_fold(payload.len(), |total, value| {
                total
                    .checked_add(value.data().len())
                    .ok_or_else(|| Error::Argument("ByteArray column payload overflow".into()))
            })?;
            i32::try_from(total_bytes).map_err(|_| {
                Error::Argument("ByteArray column payload exceeds i32 offset range".into())
            })?;
            let offsets_byte_len = values_read
                .checked_add(1)
                .and_then(|n| n.checked_mul(OFFSET_SIZE))
                .ok_or_else(|| Error::Argument("ByteArray offsets size overflow".into()))?;
            let values_section_len = offsets_byte_len
                .checked_add(total_bytes)
                .ok_or_else(|| Error::Argument("ByteArray section size overflow".into()))?;
            let mut output = write_binary_column_header_and_levels(
                6,
                0,
                levels_read,
                values_read,
                total_bytes,
                max_definition_level,
                max_repetition_level,
                &definition_levels,
                &repetition_levels,
                values_section_len,
            )?;
            output.extend_from_slice(&offsets);
            let mut end = payload.len() as i32;
            for value in &tail {
                end += value.data().len() as i32;
                output.extend_from_slice(&end.to_le_bytes());
            }
            output.extend_from_slice(&payload);
            drop(payload);
            for value in tail {
                output.extend_from_slice(value.data());
            }
            Ok(output)
        }
        ColumnReader::FixedLenByteArrayColumnReader(reader) => {
            let (values, values_read, definition_levels, repetition_levels, levels_read) =
                read_column_records(
                    reader,
                    row_count,
                    max_definition_level,
                    max_repetition_level,
                )?;
            let fixed_len = if type_length > 0 {
                type_length as usize
            } else {
                values.first().map(|v| v.data().len()).unwrap_or(0)
            };
            let total_bytes = values_read.checked_mul(fixed_len).ok_or_else(|| {
                Error::Argument("FixedLenByteArray column payload overflow".into())
            })?;
            let mut output = write_binary_column_header_and_levels(
                7,
                fixed_len as u32,
                levels_read,
                values_read,
                total_bytes,
                max_definition_level,
                max_repetition_level,
                &definition_levels,
                &repetition_levels,
                total_bytes,
            )?;
            for value in values.iter().take(values_read) {
                output.extend_from_slice(value.data());
            }
            Ok(output)
        }
    }
}

fn read_thrift_zigzag_i64(bytes: &[u8], pos: &mut usize) -> Result<i64> {
    let mut val = 0u64;
    let mut shift = 0u32;
    loop {
        if *pos >= bytes.len() {
            return Err(Error::Parquet(parquet::errors::ParquetError::General(
                "truncated Thrift page header".into(),
            )));
        }
        let b = bytes[*pos];
        *pos += 1;
        if shift == 63 && b & 0x7f > 1 {
            return Err(Error::Parquet(parquet::errors::ParquetError::General(
                "Thrift varint overflow".into(),
            )));
        }
        val |= ((b & 0x7F) as u64) << shift;
        if (b & 0x80) == 0 {
            break;
        }
        shift += 7;
        if shift > 63 {
            return Err(Error::Parquet(parquet::errors::ParquetError::General(
                "Thrift varint overflow in page header".into(),
            )));
        }
    }
    Ok(((val >> 1) as i64) ^ -((val & 1) as i64))
}

fn read_thrift_vlq_u64(bytes: &[u8], pos: &mut usize) -> Result<u64> {
    let mut val = 0u64;
    let mut shift = 0u32;
    loop {
        if *pos >= bytes.len() {
            return Err(Error::Parquet(parquet::errors::ParquetError::General(
                "truncated Thrift page header".into(),
            )));
        }
        let b = bytes[*pos];
        *pos += 1;
        if shift == 63 && b & 0x7f > 1 {
            return Err(Error::Parquet(parquet::errors::ParquetError::General(
                "Thrift varint overflow".into(),
            )));
        }
        val |= ((b & 0x7F) as u64) << shift;
        if (b & 0x80) == 0 {
            break;
        }
        shift += 7;
        if shift > 63 {
            return Err(Error::Parquet(parquet::errors::ParquetError::General(
                "Thrift varint overflow in page header".into(),
            )));
        }
    }
    Ok(val)
}

fn skip_thrift_value(bytes: &[u8], pos: &mut usize, field_type: u8, depth: usize) -> Result<()> {
    skip_thrift_value_with_limits(bytes, pos, field_type, depth, 0, 0)
}

fn skip_thrift_value_with_limits(
    bytes: &[u8],
    pos: &mut usize,
    field_type: u8,
    depth: usize,
    container_limit: usize,
    string_limit: usize,
) -> Result<()> {
    if depth > 64 {
        return Err(Error::Parquet(parquet::errors::ParquetError::General(
            "Thrift struct nesting depth exceeded in page header".into(),
        )));
    }
    match field_type {
        1 | 2 => Ok(()), // BooleanTrue / BooleanFalse
        3 => {
            // Byte
            if *pos >= bytes.len() {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "truncated Thrift page header".into(),
                )));
            }
            *pos += 1;
            Ok(())
        }
        4..=6 => {
            // I16, I32, I64
            let _ = read_thrift_vlq_u64(bytes, pos)?;
            Ok(())
        }
        7 => {
            // Double
            if bytes.len().saturating_sub(*pos) < 8 {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "truncated Thrift page header".into(),
                )));
            }
            *pos += 8;
            Ok(())
        }
        8 => {
            // Binary
            let len = usize::try_from(read_thrift_vlq_u64(bytes, pos)?).map_err(|_| {
                Error::Parquet(parquet::errors::ParquetError::General(
                    "Thrift binary length overflow in page header".into(),
                ))
            })?;
            check_thrift_string_limit(len, string_limit)?;
            if bytes.len().saturating_sub(*pos) < len {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "truncated Thrift page header".into(),
                )));
            }
            *pos += len;
            Ok(())
        }
        9 | 10 => {
            // List / Set
            if *pos >= bytes.len() {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "truncated Thrift page header".into(),
                )));
            }
            let header = bytes[*pos];
            *pos += 1;
            let elem_type = header & 0x0F;
            let count = if (header >> 4) == 0x0F {
                usize::try_from(read_thrift_vlq_u64(bytes, pos)?).map_err(|_| {
                    Error::Parquet(parquet::errors::ParquetError::General(
                        "Thrift list size overflow in page header".into(),
                    ))
                })?
            } else {
                (header >> 4) as usize
            };
            check_thrift_container_limit(count, container_limit)?;
            if elem_type == 1 || elem_type == 2 {
                if bytes.len().saturating_sub(*pos) < count {
                    return Err(Error::Parquet(parquet::errors::ParquetError::General(
                        "truncated Thrift boolean collection".into(),
                    )));
                }
                if bytes[*pos..*pos + count].iter().any(|v| *v > 2) {
                    return Err(Error::Parquet(parquet::errors::ParquetError::General(
                        "invalid Thrift boolean collection element".into(),
                    )));
                }
                *pos += count;
                return Ok(());
            }
            if count > bytes.len().saturating_sub(*pos) {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "Thrift collection exceeds remaining input".into(),
                )));
            }
            for index in 0..count {
                if index % 1024 == 0 {
                    crate::cancellation::check()?;
                }
                skip_thrift_value_with_limits(
                    bytes,
                    pos,
                    elem_type,
                    depth + 1,
                    container_limit,
                    string_limit,
                )?;
            }
            Ok(())
        }
        11 => {
            // Map
            let count = usize::try_from(read_thrift_vlq_u64(bytes, pos)?).map_err(|_| {
                Error::Parquet(parquet::errors::ParquetError::General(
                    "Thrift map size overflow in page header".into(),
                ))
            })?;
            check_thrift_container_limit(count, container_limit)?;
            if count == 0 {
                return Ok(());
            }
            if *pos >= bytes.len() {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "truncated Thrift page header".into(),
                )));
            }
            let types = bytes[*pos];
            *pos += 1;
            let key_type = types >> 4;
            let val_type = types & 0x0F;
            if count > bytes.len().saturating_sub(*pos) / 2 {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "Thrift map exceeds remaining input".into(),
                )));
            }
            for index in 0..count {
                if index % 1024 == 0 {
                    crate::cancellation::check()?;
                }
                if key_type == 1 || key_type == 2 {
                    // Compact maps use a single byte for each boolean key/value.
                    if *pos >= bytes.len() || bytes[*pos] > 2 {
                        return Err(Error::Parquet(parquet::errors::ParquetError::General(
                            "truncated Thrift map boolean".into(),
                        )));
                    }
                    *pos += 1;
                } else {
                    skip_thrift_value_with_limits(
                        bytes,
                        pos,
                        key_type,
                        depth + 1,
                        container_limit,
                        string_limit,
                    )?;
                }
                if val_type == 1 || val_type == 2 {
                    if *pos >= bytes.len() || bytes[*pos] > 2 {
                        return Err(Error::Parquet(parquet::errors::ParquetError::General(
                            "truncated Thrift map boolean".into(),
                        )));
                    }
                    *pos += 1;
                } else {
                    skip_thrift_value_with_limits(
                        bytes,
                        pos,
                        val_type,
                        depth + 1,
                        container_limit,
                        string_limit,
                    )?;
                }
            }
            Ok(())
        }
        12 => {
            // Struct
            loop {
                if *pos >= bytes.len() {
                    return Err(Error::Parquet(parquet::errors::ParquetError::General(
                        "truncated Thrift page header".into(),
                    )));
                }
                let b = bytes[*pos];
                *pos += 1;
                let ft = b & 0x0F;
                if ft == 0 {
                    break;
                }
                if (b >> 4) == 0 {
                    let _ = read_thrift_vlq_u64(bytes, pos)?;
                }
                skip_thrift_value_with_limits(
                    bytes,
                    pos,
                    ft,
                    depth + 1,
                    container_limit,
                    string_limit,
                )?;
            }

            Ok(())
        }
        13 => {
            // UUID
            if bytes.len().saturating_sub(*pos) < 16 {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "truncated Thrift page header".into(),
                )));
            }
            *pos += 16;
            Ok(())
        }
        _ => Err(Error::Parquet(parquet::errors::ParquetError::General(
            format!("invalid Thrift field type {field_type} in page header"),
        ))),
    }
}

fn check_thrift_container_limit(count: usize, limit: usize) -> Result<()> {
    if limit != 0 && count > limit {
        return Err(Error::Argument(format!(
            "Thrift container size {count} exceeds configured limit {limit}"
        )));
    }
    Ok(())
}

fn check_thrift_string_limit(length: usize, limit: usize) -> Result<()> {
    if limit != 0 && length > limit {
        return Err(Error::Argument(format!(
            "Thrift string size {length} exceeds configured limit {limit}"
        )));
    }
    Ok(())
}

fn validate_thrift_metadata(
    bytes: &[u8],
    container_limit: usize,
    string_limit: usize,
) -> Result<()> {
    let mut position = 0usize;
    let mut last_id = 0i16;
    loop {
        let (field_type, field_id) = read_thrift_field_header(bytes, &mut position, last_id)?;
        if field_type == 0 {
            return Ok(());
        }
        skip_thrift_value_with_limits(
            bytes,
            &mut position,
            field_type,
            0,
            container_limit,
            string_limit,
        )?;
        last_id = field_id;
    }
}

fn validate_parsed_metadata_limits(
    metadata: &ParquetMetaData,
    container_limit: usize,
    string_limit: usize,
) -> Result<()> {
    fn validate_type(node: &Type, container_limit: usize, string_limit: usize) -> Result<()> {
        check_thrift_string_limit(node.name().len(), string_limit)?;
        if !node.is_group() {
            return Ok(());
        }
        let fields = node.get_fields();
        check_thrift_container_limit(fields.len(), container_limit)?;
        for field in fields {
            validate_type(field, container_limit, string_limit)?;
        }
        Ok(())
    }
    let file = metadata.file_metadata();
    if let Some(created_by) = file.created_by() {
        check_thrift_string_limit(created_by.len(), string_limit)?;
    }
    if let Some(values) = file.key_value_metadata() {
        check_thrift_container_limit(values.len(), container_limit)?;
        for value in values {
            check_thrift_string_limit(value.key.len(), string_limit)?;
            if let Some(value) = &value.value {
                check_thrift_string_limit(value.len(), string_limit)?;
            }
        }
    }
    validate_type(file.schema(), container_limit, string_limit)?;
    check_thrift_container_limit(metadata.num_row_groups(), container_limit)?;
    for group in metadata.row_groups() {
        check_thrift_container_limit(group.num_columns(), container_limit)?;
    }
    Ok(())
}

fn read_thrift_string(bytes: &[u8], pos: &mut usize) -> Result<String> {
    let len = usize::try_from(read_thrift_vlq_u64(bytes, pos)?).map_err(|_| {
        Error::Parquet(parquet::errors::ParquetError::General(
            "Thrift string length overflow".into(),
        ))
    })?;
    if bytes.len().saturating_sub(*pos) < len {
        return Err(Error::Parquet(parquet::errors::ParquetError::General(
            "truncated Thrift string".into(),
        )));
    }
    let slice = &bytes[*pos..*pos + len];
    *pos += len;
    Ok(String::from_utf8_lossy(slice).into_owned())
}

fn read_thrift_field_header(
    bytes: &[u8],
    pos: &mut usize,
    last_field_id: i16,
) -> Result<(u8, i16)> {
    if *pos >= bytes.len() {
        return Err(Error::Parquet(parquet::errors::ParquetError::General(
            "truncated Thrift struct".into(),
        )));
    }
    let b = bytes[*pos];
    *pos += 1;
    let field_type = b & 0x0F;
    if field_type == 0 {
        return Ok((0, last_field_id));
    }
    let delta = (b >> 4) as i16;
    let field_id = if delta == 0 {
        i16::try_from(read_thrift_zigzag_i64(bytes, pos)?).map_err(|_| {
            Error::Parquet(parquet::errors::ParquetError::General(
                "Thrift field id overflow".into(),
            ))
        })?
    } else {
        last_field_id.checked_add(delta).ok_or_else(|| {
            Error::Parquet(parquet::errors::ParquetError::General(
                "Thrift field delta overflow".into(),
            ))
        })?
    };
    Ok((field_type, field_id))
}

fn read_thrift_list_header(bytes: &[u8], pos: &mut usize) -> Result<(u8, usize)> {
    if *pos >= bytes.len() {
        return Err(Error::Parquet(parquet::errors::ParquetError::General(
            "truncated Thrift list header".into(),
        )));
    }
    let header = bytes[*pos];
    *pos += 1;
    let elem_type = header & 0x0F;
    let count = if (header >> 4) == 0x0F {
        usize::try_from(read_thrift_vlq_u64(bytes, pos)?).map_err(|_| {
            Error::Parquet(parquet::errors::ParquetError::General(
                "Thrift list size overflow".into(),
            ))
        })?
    } else {
        (header >> 4) as usize
    };
    Ok((elem_type, count))
}

fn read_thrift_key_value_list(
    bytes: &[u8],
    pos: &mut usize,
) -> Result<Vec<(String, Option<String>)>> {
    let (elem_type, count) = read_thrift_list_header(bytes, pos)?;
    if count > bytes.len().saturating_sub(*pos) {
        return Err(Error::Parquet(parquet::errors::ParquetError::General(
            "Thrift key/value list exceeds remaining input".into(),
        )));
    }
    if elem_type != 12 {
        for _ in 0..count {
            skip_thrift_value(bytes, pos, elem_type, 0)?;
        }
        return Ok(Vec::new());
    }
    let mut result = Vec::new();
    for _ in 0..count {
        let mut last_id = 0i16;
        let mut key: Option<String> = None;
        let mut value: Option<String> = None;
        loop {
            let (ft, fid) = read_thrift_field_header(bytes, pos, last_id)?;
            if ft == 0 {
                break;
            }
            match (fid, ft) {
                (1, 8) => key = Some(read_thrift_string(bytes, pos)?),
                (2, 8) => value = Some(read_thrift_string(bytes, pos)?),
                _ => skip_thrift_value(bytes, pos, ft, 0)?,
            }
            last_id = fid;
        }
        if let Some(k) = key {
            result.push((k, value));
        }
    }
    Ok(result)
}

fn parse_column_chunk_key_value_metadata(data: &[u8]) -> Option<Vec<RowGroupColumnKeyValues>> {
    if data.len() < 8 || &data[data.len() - 4..] != b"PAR1" {
        return None;
    }
    let footer_len =
        u32::from_le_bytes(data[data.len() - 8..data.len() - 4].try_into().ok()?) as usize;
    let footer_end = data.len() - 8;
    if footer_len > footer_end {
        return None;
    }
    let footer = &data[footer_end - footer_len..footer_end];
    parse_column_chunk_key_value_metadata_from_footer(footer)
}

fn parse_column_chunk_key_value_metadata_from_source<R: ChunkReader>(
    source: &R,
) -> Option<Vec<RowGroupColumnKeyValues>> {
    let file_len = source.len();
    if file_len < 8 {
        return None;
    }
    let trailer = source.get_bytes(file_len - 8, 8).ok()?;
    if &trailer[4..8] != b"PAR1" {
        return None;
    }
    let footer_len = u32::from_le_bytes(trailer[0..4].try_into().ok()?) as usize;
    let footer_end = file_len - 8;
    if (footer_len as u64) > footer_end {
        return None;
    }
    let footer = source
        .get_bytes(footer_end - footer_len as u64, footer_len)
        .ok()?;
    parse_column_chunk_key_value_metadata_from_footer(&footer)
}

fn parse_column_chunk_key_value_metadata_from_footer(
    footer: &[u8],
) -> Option<Vec<RowGroupColumnKeyValues>> {
    let mut pos = 0usize;
    let mut last_file_id = 0i16;
    let mut groups = Vec::new();
    loop {
        let (ft, fid) = read_thrift_field_header(footer, &mut pos, last_file_id).ok()?;
        if ft == 0 {
            break;
        }
        if fid == 4 && ft == 9 {
            let (rg_elem_type, rg_count) = read_thrift_list_header(footer, &mut pos).ok()?;
            if rg_elem_type != 12 {
                return None;
            }
            if rg_count > footer.len().saturating_sub(pos) {
                return None;
            }
            for _ in 0..rg_count {
                let mut last_rg_id = 0i16;
                let mut cols = Vec::new();
                loop {
                    let (rg_ft, rg_fid) =
                        read_thrift_field_header(footer, &mut pos, last_rg_id).ok()?;
                    if rg_ft == 0 {
                        break;
                    }
                    if rg_fid == 1 && rg_ft == 9 {
                        let (col_elem_type, col_count) =
                            read_thrift_list_header(footer, &mut pos).ok()?;
                        if col_elem_type != 12 {
                            return None;
                        }
                        if col_count > footer.len().saturating_sub(pos) {
                            return None;
                        }
                        for _ in 0..col_count {
                            let mut last_cc_id = 0i16;
                            let mut col_kv = Vec::new();
                            loop {
                                let (cc_ft, cc_fid) =
                                    read_thrift_field_header(footer, &mut pos, last_cc_id).ok()?;
                                if cc_ft == 0 {
                                    break;
                                }
                                if cc_fid == 3 && cc_ft == 12 {
                                    let mut last_cm_id = 0i16;
                                    loop {
                                        let (cm_ft, cm_fid) =
                                            read_thrift_field_header(footer, &mut pos, last_cm_id)
                                                .ok()?;
                                        if cm_ft == 0 {
                                            break;
                                        }
                                        if cm_fid == 8 && cm_ft == 9 {
                                            col_kv = read_thrift_key_value_list(footer, &mut pos)
                                                .ok()?;
                                        } else {
                                            skip_thrift_value(footer, &mut pos, cm_ft, 0).ok()?;
                                        }
                                        last_cm_id = cm_fid;
                                    }
                                } else {
                                    skip_thrift_value(footer, &mut pos, cc_ft, 0).ok()?;
                                }
                                last_cc_id = cc_fid;
                            }
                            cols.push(col_kv);
                        }
                    } else {
                        skip_thrift_value(footer, &mut pos, rg_ft, 0).ok()?;
                    }
                    last_rg_id = rg_fid;
                }
                groups.push(cols);
            }
        } else {
            skip_thrift_value(footer, &mut pos, ft, 0).ok()?;
        }
        last_file_id = fid;
    }
    Some(groups)
}

pub(crate) fn verify_column_chunk_page_crcs(
    data: &[u8],
    metadata: &ParquetMetaData,
    row_group_index: usize,
    column_index: usize,
) -> Result<()> {
    let source = BytesSource(Bytes::copy_from_slice(data));
    verify_column_chunk_page_crcs_from_source(
        &ReaderSource::Bytes(source),
        metadata,
        row_group_index,
        column_index,
    )
}

pub(crate) fn verify_column_chunk_page_crcs_from_source<R: ChunkReader>(
    source: &R,
    metadata: &ParquetMetaData,
    row_group_index: usize,
    column_index: usize,
) -> Result<()> {
    verify_column_chunk_page_crcs_with_limits(source, metadata, row_group_index, column_index, 0, 0)
}

pub(crate) fn verify_column_chunk_page_crcs_with_limits<R: ChunkReader>(
    source: &R,
    metadata: &ParquetMetaData,
    row_group_index: usize,
    column_index: usize,
    container_limit: u32,
    string_limit: u32,
) -> Result<()> {
    if row_group_index >= metadata.num_row_groups() {
        return Ok(());
    }
    let rg = metadata.row_group(row_group_index);
    if column_index >= rg.num_columns() {
        return Ok(());
    }
    let col = rg.column(column_index);
    if col.crypto_metadata().is_some() {
        return Ok(());
    }
    let (start, len) = col.byte_range();
    let len = usize::try_from(len).map_err(|_| {
        Error::Parquet(parquet::errors::ParquetError::General(
            "column chunk length overflow".into(),
        ))
    })?;
    let end = start.checked_add(len as u64).ok_or_else(|| {
        Error::Parquet(parquet::errors::ParquetError::General(
            "column chunk range overflow".into(),
        ))
    })?;
    if end > source.len() {
        return Err(Error::Parquet(parquet::errors::ParquetError::EOF(
            "column chunk extends past end of file".into(),
        )));
    }

    let chunk_bytes_buf = source.get_bytes(start, len)?;
    let chunk_bytes = chunk_bytes_buf.as_ref();
    let mut pos = 0usize;
    while pos < chunk_bytes.len() {
        crate::cancellation::check()?;
        let mut last_field_id = 0i16;
        let mut compressed_page_size: Option<i32> = None;
        let mut crc: Option<i32> = None;
        loop {
            if pos >= chunk_bytes.len() {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "truncated Thrift page header".into(),
                )));
            }
            let b = chunk_bytes[pos];
            pos += 1;
            let field_type = b & 0x0F;
            if field_type == 0 {
                break;
            }
            let delta = (b >> 4) as i16;
            let field_id = if delta == 0 {
                i16::try_from(read_thrift_zigzag_i64(chunk_bytes, &mut pos)?).map_err(|_| {
                    Error::Parquet(parquet::errors::ParquetError::General(
                        "Thrift field id overflow in page header".into(),
                    ))
                })?
            } else {
                last_field_id.checked_add(delta).ok_or_else(|| {
                    Error::Parquet(parquet::errors::ParquetError::General(
                        "Thrift field delta overflow in page header".into(),
                    ))
                })?
            };
            match (field_id, field_type) {
                (3, 5) => {
                    let val = i32::try_from(read_thrift_zigzag_i64(chunk_bytes, &mut pos)?)
                        .map_err(|_| {
                            Error::Parquet(parquet::errors::ParquetError::General(
                                "compressed_page_size overflow in page header".into(),
                            ))
                        })?;
                    compressed_page_size = Some(val);
                }
                (4, 5) => {
                    let val = i32::try_from(read_thrift_zigzag_i64(chunk_bytes, &mut pos)?)
                        .map_err(|_| {
                            Error::Parquet(parquet::errors::ParquetError::General(
                                "crc overflow in page header".into(),
                            ))
                        })?;
                    crc = Some(val);
                }
                _ => {
                    skip_thrift_value_with_limits(
                        chunk_bytes,
                        &mut pos,
                        field_type,
                        0,
                        container_limit as usize,
                        string_limit as usize,
                    )?;
                }
            }
            last_field_id = field_id;
        }

        let page_size = compressed_page_size.ok_or_else(|| {
            Error::Parquet(parquet::errors::ParquetError::General(
                "Required field compressed_page_size is missing".into(),
            ))
        })?;
        if page_size < 0 || chunk_bytes.len().saturating_sub(pos) < page_size as usize {
            return Err(Error::Parquet(parquet::errors::ParquetError::EOF(
                "Invalid page header".into(),
            )));
        }
        let page_data = &chunk_bytes[pos..pos + page_size as usize];
        pos += page_size as usize;

        if let Some(expected_crc) = crc {
            let actual_crc = crate::column_writer::crc32_ieee(page_data);
            if actual_crc != expected_crc as u32 {
                return Err(Error::Parquet(parquet::errors::ParquetError::General(
                    "Page CRC checksum mismatch".into(),
                )));
            }
        }
    }
    Ok(())
}

#[cfg(test)]
pub(crate) fn column_json(
    data: &[u8],
    row_group_index: usize,
    column_index: usize,
    decryption: Option<Arc<FileDecryptionProperties>>,
) -> Result<Vec<u8>> {
    column_json_with_options(data, row_group_index, column_index, decryption, false)
}

pub(crate) fn column_json_with_options(
    data: &[u8],
    row_group_index: usize,
    column_index: usize,
    decryption: Option<Arc<FileDecryptionProperties>>,
    verify_checksums: bool,
) -> Result<Vec<u8>> {
    if let Some(decryption) = decryption {
        return encrypted_column_json(
            data,
            row_group_index,
            column_index,
            decryption,
            verify_checksums,
        );
    }
    let reader = SerializedFileReader::new(Bytes::copy_from_slice(data))?;
    let row_group = reader.get_row_group(row_group_index)?;
    let row_count = usize::try_from(row_group.metadata().num_rows())
        .map_err(|_| Error::Argument("Row group is too large for this process".into()))?;
    let schema = row_group.metadata().schema_descr();
    crate::schema::validate_value_column(schema, column_index)?;
    if verify_checksums {
        verify_column_chunk_page_crcs(data, reader.metadata(), row_group_index, column_index)?;
    }
    let column = schema.column(column_index);
    let reader = row_group.get_column_reader(column_index)?;
    let max_definition_level = column.max_def_level();
    encode_column(
        reader,
        row_count,
        max_definition_level,
        column.max_rep_level(),
    )
}

#[derive(Clone, Copy)]
enum AncestorStep {
    Group { optional: bool, def_level: i16 },
    Repeated { def_level: i16, rep_level: i16 },
}

#[allow(clippy::too_many_arguments)]
fn walk_encrypted_array(
    array: &dyn Array,
    index: usize,
    steps: &[AncestorStep],
    leaf_optional: bool,
    max_definition_level: i16,
    max_repetition_level: i16,
    physical_type: parquet::basic::Type,
    type_length: i32,
    current_rep: i16,
    first_value: &mut bool,
    definition_levels: &mut Vec<i16>,
    repetition_levels: &mut Vec<i16>,
    output: &mut String,
) -> Result<()> {
    let Some((first, rest)) = steps.split_first() else {
        let is_null = leaf_optional && array.is_null(index);
        if max_definition_level > 0 {
            definition_levels.push(if is_null {
                max_definition_level - 1
            } else {
                max_definition_level
            });
        }
        if max_repetition_level > 0 {
            repetition_levels.push(current_rep);
        }
        if !is_null {
            if !*first_value {
                output.push(',');
            }
            *first_value = false;
            append_arrow_value(array, index, physical_type, type_length, output)?;
        }
        return Ok(());
    };

    match *first {
        AncestorStep::Group {
            optional,
            def_level,
        } => {
            if optional && array.is_null(index) {
                if max_definition_level > 0 {
                    definition_levels.push(def_level - 1);
                }
                if max_repetition_level > 0 {
                    repetition_levels.push(current_rep);
                }
                return Ok(());
            }
            let child = if let Some(group) = array.as_any().downcast_ref::<StructArray>() {
                if group.num_columns() != 1 {
                    return Err(Error::Argument(
                        "projected nested group must contain one leaf".into(),
                    ));
                }
                group.column(0).as_ref()
            } else {
                array
            };
            walk_encrypted_array(
                child,
                index,
                rest,
                leaf_optional,
                max_definition_level,
                max_repetition_level,
                physical_type,
                type_length,
                current_rep,
                first_value,
                definition_levels,
                repetition_levels,
                output,
            )
        }
        AncestorStep::Repeated {
            def_level,
            rep_level,
        } => {
            let list = array.as_any().downcast_ref::<ListArray>().ok_or_else(|| {
                Error::Argument("expected a list array for repeated group".into())
            })?;
            let offsets = list.value_offsets();
            let start = offsets[index] as usize;
            let end = offsets[index + 1] as usize;
            if start == end {
                if max_definition_level > 0 {
                    definition_levels.push(def_level - 1);
                }
                if max_repetition_level > 0 {
                    repetition_levels.push(current_rep);
                }
                return Ok(());
            }
            let values = list.values();
            let child = if matches!(rest.first(), Some(AncestorStep::Group { .. })) {
                values.as_ref()
            } else if let Some(group) = values.as_any().downcast_ref::<StructArray>() {
                if group.num_columns() != 1 {
                    return Err(Error::Argument(
                        "projected repeated group must contain one leaf".into(),
                    ));
                }
                group.column(0).as_ref()
            } else {
                values.as_ref()
            };
            for item_idx in start..end {
                let item_rep = if item_idx == start {
                    current_rep
                } else {
                    rep_level
                };
                walk_encrypted_array(
                    child,
                    item_idx,
                    rest,
                    leaf_optional,
                    max_definition_level,
                    max_repetition_level,
                    physical_type,
                    type_length,
                    item_rep,
                    first_value,
                    definition_levels,
                    repetition_levels,
                    output,
                )?;
            }
            Ok(())
        }
    }
}

fn encrypted_column_json(
    data: &[u8],
    row_group_index: usize,
    column_index: usize,
    decryption: Arc<FileDecryptionProperties>,
    verify_checksums: bool,
) -> Result<Vec<u8>> {
    let bytes = Bytes::copy_from_slice(data);
    let metadata = ParquetMetaDataReader::new()
        .with_decryption_properties(Some(Arc::clone(&decryption)))
        .parse_and_finish(&bytes)?;
    encrypted_column_json_from_source(
        ReaderSource::Bytes(BytesSource(bytes)),
        &metadata,
        row_group_index,
        column_index,
        decryption,
        verify_checksums,
        0,
        0,
    )
}

#[allow(clippy::too_many_arguments)]
fn encrypted_column_json_from_source(
    source: ReaderSource,
    metadata: &ParquetMetaData,
    row_group_index: usize,
    column_index: usize,
    decryption: Arc<FileDecryptionProperties>,
    verify_checksums: bool,
    container_limit: u32,
    string_limit: u32,
) -> Result<Vec<u8>> {
    if row_group_index >= metadata.num_row_groups() {
        return Err(Error::Argument("row group index is out of range".into()));
    }
    let schema = metadata.file_metadata().schema_descr();
    if column_index >= schema.num_columns() {
        return Err(Error::Argument("column index is out of range".into()));
    }
    crate::schema::validate_value_column(schema, column_index)?;
    if verify_checksums {
        verify_column_chunk_page_crcs_with_limits(
            &source,
            metadata,
            row_group_index,
            column_index,
            container_limit,
            string_limit,
        )?;
    }
    let column = schema.column(column_index).clone();
    let max_definition_level = column.max_def_level();
    let max_repetition_level = column.max_rep_level();
    let mut steps = Vec::new();
    let mut current_def = 0i16;
    let mut current_rep = 0i16;
    let mut leaf_optional = false;
    let mut node = schema.root_schema();
    for name in column.path().parts() {
        node = node
            .get_fields()
            .iter()
            .find(|field| field.name() == name)
            .ok_or_else(|| Error::Argument("column path is not present in schema".into()))?;
        let rep = node.get_basic_info().repetition();
        if node.is_group() {
            match rep {
                Repetition::REQUIRED => {
                    steps.push(AncestorStep::Group {
                        optional: false,
                        def_level: current_def,
                    });
                }
                Repetition::OPTIONAL => {
                    current_def += 1;
                    steps.push(AncestorStep::Group {
                        optional: true,
                        def_level: current_def,
                    });
                }
                Repetition::REPEATED => {
                    current_def += 1;
                    current_rep += 1;
                    steps.push(AncestorStep::Repeated {
                        def_level: current_def,
                        rep_level: current_rep,
                    });
                }
            }
        } else {
            leaf_optional = rep == Repetition::OPTIONAL;
        }
    }
    let stripped = crate::schema::strip_non_arrow_leaf_annotations(&schema.root_schema_ptr())?;
    let reader_schema = Arc::new(parquet::schema::types::SchemaDescriptor::new(
        crate::schema::strip_map_annotations(&stripped)?,
    ));
    let options = ArrowReaderOptions::new()
        .with_skip_arrow_metadata(true)
        .with_parquet_schema(Arc::clone(&reader_schema))
        .with_file_decryption_properties(decryption);
    let builder = ParquetRecordBatchReaderBuilder::try_new_with_options(source, options)?;
    let projection = ProjectionMask::leaves(&reader_schema, [column_index]);
    let reader = builder
        .with_row_groups(vec![row_group_index])
        .with_projection(projection)
        .build()?;

    let mut output = String::from("{\"recordCount\":");
    let mut first_value = true;
    let mut definition_levels = Vec::new();
    let mut repetition_levels = Vec::new();
    let mut record_count = 0usize;
    output.push_str("0,\"values\":[");
    for batch in reader {
        let batch = batch.map_err(|error| Error::Parquet(error.into()))?;
        let array = batch.column(0).as_ref();
        for row in 0..batch.num_rows() {
            walk_encrypted_array(
                array,
                row,
                &steps,
                leaf_optional,
                max_definition_level,
                max_repetition_level,
                column.physical_type(),
                column.type_length(),
                0,
                &mut first_value,
                &mut definition_levels,
                &mut repetition_levels,
                &mut output,
            )?;
        }
        if max_definition_level == 0 && max_repetition_level == 0 {
            record_count = record_count
                .checked_add(batch.num_rows())
                .ok_or_else(|| Error::Argument("Row group is too large for this process".into()))?;
        }
    }
    if max_definition_level > 0 {
        record_count = definition_levels.len();
    } else if max_repetition_level > 0 {
        record_count = repetition_levels.len();
    }
    output.replace_range(
        "{\"recordCount\":0".len() - 1.."{\"recordCount\":0".len(),
        &record_count.to_string(),
    );
    output.push_str("],\"definitionLevels\":");
    if max_definition_level > 0 {
        append_levels(&definition_levels, &mut output);
    } else {
        output.push_str("null");
    }
    output.push_str(",\"repetitionLevels\":");
    if max_repetition_level > 0 {
        append_levels(&repetition_levels, &mut output);
    } else {
        output.push_str("null");
    }
    output.push('}');
    Ok(output.into_bytes())
}

fn append_arrow_value(
    array: &dyn Array,
    index: usize,
    physical_type: parquet::basic::Type,
    type_length: i32,
    output: &mut String,
) -> Result<()> {
    let decimal = if let Some(values) = array.as_any().downcast_ref::<Decimal128Array>() {
        Some(values.value(index))
    } else if let Some(values) = array.as_any().downcast_ref::<Decimal64Array>() {
        Some(i128::from(values.value(index)))
    } else {
        array
            .as_any()
            .downcast_ref::<Decimal32Array>()
            .map(|values| i128::from(values.value(index)))
    };
    if let Some(value) = decimal {
        match physical_type {
            parquet::basic::Type::INT32 => {
                let value = i32::try_from(value)
                    .map_err(|_| Error::Argument("Decimal exceeds physical INT32 range".into()))?;
                output.push_str(&value.to_string());
            }
            parquet::basic::Type::INT64 => {
                let value = i64::try_from(value)
                    .map_err(|_| Error::Argument("Decimal exceeds physical INT64 range".into()))?;
                output.push_str(&value.to_string());
            }
            parquet::basic::Type::FIXED_LEN_BYTE_ARRAY if (1..=16).contains(&type_length) => {
                let bytes = value.to_be_bytes();
                append_byte_values(&bytes[16 - type_length as usize..], output);
            }
            parquet::basic::Type::BYTE_ARRAY => append_byte_values(&value.to_be_bytes(), output),
            _ => {
                return Err(Error::Argument(
                    "Unsupported decimal physical representation".into(),
                ));
            }
        }
        return Ok(());
    }
    let data = array.to_data();
    let buffers = data.buffers();
    let offset = data.offset() + index;
    match physical_type {
        parquet::basic::Type::BOOLEAN => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow boolean values are missing".into()))?
                .as_slice();
            let value = values[offset / 8] & (1 << (offset % 8)) != 0;
            output.push_str(if value { "true" } else { "false" });
        }
        parquet::basic::Type::INT32 => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow INT32 values are missing".into()))?
                .as_slice();
            let value = i32::from_ne_bytes(read_element(values, offset)?);
            output.push_str(&value.to_string());
        }
        parquet::basic::Type::INT64 => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow INT64 values are missing".into()))?
                .as_slice();
            let value = i64::from_ne_bytes(read_element(values, offset)?);
            output.push_str(&value.to_string());
        }
        parquet::basic::Type::FLOAT => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow FLOAT values are missing".into()))?
                .as_slice();
            let value = f32::from_ne_bytes(read_element(values, offset)?);
            append_float(value as f64, output);
        }
        parquet::basic::Type::DOUBLE => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow DOUBLE values are missing".into()))?
                .as_slice();
            let value = f64::from_ne_bytes(read_element(values, offset)?);
            append_float(value, output);
        }
        parquet::basic::Type::BYTE_ARRAY => {
            if let Some(values) = array.as_any().downcast_ref::<StringArray>() {
                append_byte_values(values.value(index).as_bytes(), output);
            } else if let Some(values) = array.as_any().downcast_ref::<LargeStringArray>() {
                append_byte_values(values.value(index).as_bytes(), output);
            } else if let Some(values) = array.as_any().downcast_ref::<BinaryArray>() {
                append_byte_values(values.value(index), output);
            } else if let Some(values) = array.as_any().downcast_ref::<LargeBinaryArray>() {
                append_byte_values(values.value(index), output);
            } else {
                return Err(Error::Argument(
                    "Unsupported Arrow representation for Parquet BYTE_ARRAY".into(),
                ));
            }
        }
        parquet::basic::Type::FIXED_LEN_BYTE_ARRAY => {
            let values = array
                .as_any()
                .downcast_ref::<FixedSizeBinaryArray>()
                .ok_or_else(|| {
                    Error::Argument(
                        "Unsupported Arrow representation for Parquet FIXED_LEN_BYTE_ARRAY".into(),
                    )
                })?;
            let value = values.value(index);
            if type_length >= 0 && value.len() != type_length as usize {
                return Err(Error::Argument(
                    "Arrow fixed-size binary length does not match the Parquet schema".into(),
                ));
            }
            append_byte_values(value, output);
        }
        parquet::basic::Type::INT96 => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow INT96 values are missing".into()))?
                .as_slice();
            let nanos = i64::from_ne_bytes(read_element(values, offset)?);
            let days = nanos.div_euclid(86_400_000_000_000);
            let time_nanos = nanos.rem_euclid(86_400_000_000_000) as u64;
            let a = (time_nanos & 0xFFFF_FFFF) as u32 as i32;
            let b = (time_nanos >> 32) as u32 as i32;
            let c = (days + 2_440_588) as i32;
            output.push('[');
            output.push_str(&a.to_string());
            output.push(',');
            output.push_str(&b.to_string());
            output.push(',');
            output.push_str(&c.to_string());
            output.push(']');
        }
    }
    Ok(())
}

#[allow(clippy::too_many_arguments)]
fn walk_encrypted_array_binary(
    array: &dyn Array,
    index: usize,
    steps: &[AncestorStep],
    leaf_optional: bool,
    max_definition_level: i16,
    max_repetition_level: i16,
    physical_type: parquet::basic::Type,
    type_length: i32,
    current_rep: i16,
    values_count: &mut usize,
    definition_levels: &mut Vec<i16>,
    repetition_levels: &mut Vec<i16>,
    byte_array_offsets: &mut Vec<i32>,
    values_payload: &mut Vec<u8>,
) -> Result<()> {
    let Some((first, rest)) = steps.split_first() else {
        let is_null = leaf_optional && array.is_null(index);
        if max_definition_level > 0 {
            definition_levels.push(if is_null {
                max_definition_level - 1
            } else {
                max_definition_level
            });
        }
        if max_repetition_level > 0 {
            repetition_levels.push(current_rep);
        }
        if !is_null {
            *values_count += 1;
            append_arrow_value_binary(
                array,
                index,
                physical_type,
                type_length,
                byte_array_offsets,
                values_payload,
            )?;
        }
        return Ok(());
    };

    match *first {
        AncestorStep::Group {
            optional,
            def_level,
        } => {
            if optional && array.is_null(index) {
                if max_definition_level > 0 {
                    definition_levels.push(def_level - 1);
                }
                if max_repetition_level > 0 {
                    repetition_levels.push(current_rep);
                }
                return Ok(());
            }
            let child = if let Some(group) = array.as_any().downcast_ref::<StructArray>() {
                if group.num_columns() != 1 {
                    return Err(Error::Argument(
                        "projected nested group must contain one leaf".into(),
                    ));
                }
                group.column(0).as_ref()
            } else {
                array
            };
            walk_encrypted_array_binary(
                child,
                index,
                rest,
                leaf_optional,
                max_definition_level,
                max_repetition_level,
                physical_type,
                type_length,
                current_rep,
                values_count,
                definition_levels,
                repetition_levels,
                byte_array_offsets,
                values_payload,
            )
        }
        AncestorStep::Repeated {
            def_level,
            rep_level,
        } => {
            let list = array.as_any().downcast_ref::<ListArray>().ok_or_else(|| {
                Error::Argument("expected a list array for repeated group".into())
            })?;
            let offsets = list.value_offsets();
            let start = offsets[index] as usize;
            let end = offsets[index + 1] as usize;
            if start == end {
                if max_definition_level > 0 {
                    definition_levels.push(def_level - 1);
                }
                if max_repetition_level > 0 {
                    repetition_levels.push(current_rep);
                }
                return Ok(());
            }
            let values = list.values();
            let child = if matches!(rest.first(), Some(AncestorStep::Group { .. })) {
                values.as_ref()
            } else if let Some(group) = values.as_any().downcast_ref::<StructArray>() {
                if group.num_columns() != 1 {
                    return Err(Error::Argument(
                        "projected repeated group must contain one leaf".into(),
                    ));
                }
                group.column(0).as_ref()
            } else {
                values.as_ref()
            };
            for item_idx in start..end {
                let item_rep = if item_idx == start {
                    current_rep
                } else {
                    rep_level
                };
                walk_encrypted_array_binary(
                    child,
                    item_idx,
                    rest,
                    leaf_optional,
                    max_definition_level,
                    max_repetition_level,
                    physical_type,
                    type_length,
                    item_rep,
                    values_count,
                    definition_levels,
                    repetition_levels,
                    byte_array_offsets,
                    values_payload,
                )?;
            }
            Ok(())
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn encrypted_column_binary_from_source(
    source: ReaderSource,
    metadata: &ParquetMetaData,
    row_group_index: usize,
    column_index: usize,
    decryption: Arc<FileDecryptionProperties>,
    verify_checksums: bool,
    container_limit: u32,
    string_limit: u32,
) -> Result<Vec<u8>> {
    if row_group_index >= metadata.num_row_groups() {
        return Err(Error::Argument("row group index is out of range".into()));
    }
    let schema = metadata.file_metadata().schema_descr();
    if column_index >= schema.num_columns() {
        return Err(Error::Argument("column index is out of range".into()));
    }
    crate::schema::validate_value_column(schema, column_index)?;
    if verify_checksums {
        verify_column_chunk_page_crcs_with_limits(
            &source,
            metadata,
            row_group_index,
            column_index,
            container_limit,
            string_limit,
        )?;
    }
    let column = schema.column(column_index).clone();
    let max_definition_level = column.max_def_level();
    let max_repetition_level = column.max_rep_level();
    let mut steps = Vec::new();
    let mut current_def = 0i16;
    let mut current_rep = 0i16;
    let mut leaf_optional = false;
    let mut node = schema.root_schema();
    for name in column.path().parts() {
        node = node
            .get_fields()
            .iter()
            .find(|field| field.name() == name)
            .ok_or_else(|| Error::Argument("column path is not present in schema".into()))?;
        let rep = node.get_basic_info().repetition();
        if node.is_group() {
            match rep {
                Repetition::REQUIRED => {
                    steps.push(AncestorStep::Group {
                        optional: false,
                        def_level: current_def,
                    });
                }
                Repetition::OPTIONAL => {
                    current_def += 1;
                    steps.push(AncestorStep::Group {
                        optional: true,
                        def_level: current_def,
                    });
                }
                Repetition::REPEATED => {
                    current_def += 1;
                    current_rep += 1;
                    steps.push(AncestorStep::Repeated {
                        def_level: current_def,
                        rep_level: current_rep,
                    });
                }
            }
        } else {
            leaf_optional = rep == Repetition::OPTIONAL;
        }
    }
    let stripped = crate::schema::strip_non_arrow_leaf_annotations(&schema.root_schema_ptr())?;
    let reader_schema = Arc::new(parquet::schema::types::SchemaDescriptor::new(
        crate::schema::strip_map_annotations(&stripped)?,
    ));
    let options = ArrowReaderOptions::new()
        .with_skip_arrow_metadata(true)
        .with_parquet_schema(Arc::clone(&reader_schema))
        .with_file_decryption_properties(decryption);
    let builder = ParquetRecordBatchReaderBuilder::try_new_with_options(source, options)?;
    let projection = ProjectionMask::leaves(&reader_schema, [column_index]);
    let reader = builder
        .with_row_groups(vec![row_group_index])
        .with_projection(projection)
        .build()?;

    let mut values_count = 0usize;
    let mut definition_levels = Vec::new();
    let mut repetition_levels = Vec::new();
    let mut byte_array_offsets = if column.physical_type() == parquet::basic::Type::BYTE_ARRAY {
        vec![0i32]
    } else {
        Vec::new()
    };
    let mut values_payload = Vec::new();
    let mut record_count = 0usize;
    for batch in reader {
        let batch = batch.map_err(|error| Error::Parquet(error.into()))?;
        let array = batch.column(0).as_ref();
        for row in 0..batch.num_rows() {
            walk_encrypted_array_binary(
                array,
                row,
                &steps,
                leaf_optional,
                max_definition_level,
                max_repetition_level,
                column.physical_type(),
                column.type_length(),
                0,
                &mut values_count,
                &mut definition_levels,
                &mut repetition_levels,
                &mut byte_array_offsets,
                &mut values_payload,
            )?;
        }
        if max_definition_level == 0 && max_repetition_level == 0 {
            record_count = record_count
                .checked_add(batch.num_rows())
                .ok_or_else(|| Error::Argument("Row group is too large for this process".into()))?;
        }
    }
    if max_definition_level > 0 {
        record_count = definition_levels.len();
    } else if max_repetition_level > 0 {
        record_count = repetition_levels.len();
    }
    let (physical_type_code, fixed_len, byte_payload_len, extra_capacity) =
        match column.physical_type() {
            parquet::basic::Type::BOOLEAN => (0u8, 0u32, 0usize, values_payload.len()),
            parquet::basic::Type::INT32 => (1u8, 0u32, 0usize, values_payload.len()),
            parquet::basic::Type::INT64 => (2u8, 0u32, 0usize, values_payload.len()),
            parquet::basic::Type::INT96 => (3u8, 0u32, 0usize, values_payload.len()),
            parquet::basic::Type::FLOAT => (4u8, 0u32, 0usize, values_payload.len()),
            parquet::basic::Type::DOUBLE => (5u8, 0u32, 0usize, values_payload.len()),
            parquet::basic::Type::BYTE_ARRAY => (
                6u8,
                0u32,
                values_payload.len(),
                byte_array_offsets.len() * std::mem::size_of::<i32>() + values_payload.len(),
            ),
            parquet::basic::Type::FIXED_LEN_BYTE_ARRAY => {
                let fl = if column.type_length() > 0 {
                    column.type_length() as u32
                } else {
                    values_payload.len().checked_div(values_count).unwrap_or(0) as u32
                };
                (7u8, fl, values_payload.len(), values_payload.len())
            }
        };
    let mut output = write_binary_column_header_and_levels(
        physical_type_code,
        fixed_len,
        record_count,
        values_count,
        byte_payload_len,
        max_definition_level,
        max_repetition_level,
        &definition_levels,
        &repetition_levels,
        extra_capacity,
    )?;
    if column.physical_type() == parquet::basic::Type::BYTE_ARRAY {
        // SAFETY: `byte_array_offsets` is a valid `[i32]` slice on a little-endian target.
        let offsets_bytes = unsafe {
            std::slice::from_raw_parts(
                byte_array_offsets.as_ptr().cast::<u8>(),
                byte_array_offsets.len() * std::mem::size_of::<i32>(),
            )
        };
        output.extend_from_slice(offsets_bytes);
    }
    output.extend_from_slice(&values_payload);
    Ok(output)
}

fn append_arrow_value_binary(
    array: &dyn Array,
    index: usize,
    physical_type: parquet::basic::Type,
    type_length: i32,
    byte_array_offsets: &mut Vec<i32>,
    values_payload: &mut Vec<u8>,
) -> Result<()> {
    let decimal = if let Some(values) = array.as_any().downcast_ref::<Decimal128Array>() {
        Some(values.value(index))
    } else if let Some(values) = array.as_any().downcast_ref::<Decimal64Array>() {
        Some(i128::from(values.value(index)))
    } else {
        array
            .as_any()
            .downcast_ref::<Decimal32Array>()
            .map(|values| i128::from(values.value(index)))
    };
    if let Some(value) = decimal {
        match physical_type {
            parquet::basic::Type::INT32 => {
                let value = i32::try_from(value)
                    .map_err(|_| Error::Argument("Decimal exceeds physical INT32 range".into()))?;
                values_payload.extend_from_slice(&value.to_le_bytes());
            }
            parquet::basic::Type::INT64 => {
                let value = i64::try_from(value)
                    .map_err(|_| Error::Argument("Decimal exceeds physical INT64 range".into()))?;
                values_payload.extend_from_slice(&value.to_le_bytes());
            }
            parquet::basic::Type::FIXED_LEN_BYTE_ARRAY if (1..=16).contains(&type_length) => {
                let bytes = value.to_be_bytes();
                values_payload.extend_from_slice(&bytes[16 - type_length as usize..]);
            }
            parquet::basic::Type::BYTE_ARRAY => {
                let bytes = value.to_be_bytes();
                values_payload.extend_from_slice(&bytes);
                let next_offset = i32::try_from(values_payload.len()).map_err(|_| {
                    Error::Argument("ByteArray column payload exceeds i32 offset range".into())
                })?;
                byte_array_offsets.push(next_offset);
            }
            _ => {
                return Err(Error::Argument(
                    "Unsupported decimal physical representation".into(),
                ));
            }
        }
        return Ok(());
    }
    let data = array.to_data();
    let buffers = data.buffers();
    let offset = data.offset() + index;
    match physical_type {
        parquet::basic::Type::BOOLEAN => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow boolean values are missing".into()))?
                .as_slice();
            let value = values[offset / 8] & (1 << (offset % 8)) != 0;
            values_payload.push(u8::from(value));
        }
        parquet::basic::Type::INT32 | parquet::basic::Type::FLOAT => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow 32-bit values are missing".into()))?
                .as_slice();
            values_payload.extend_from_slice(&read_element::<4>(values, offset)?);
        }
        parquet::basic::Type::INT64 | parquet::basic::Type::DOUBLE => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow 64-bit values are missing".into()))?
                .as_slice();
            values_payload.extend_from_slice(&read_element::<8>(values, offset)?);
        }
        parquet::basic::Type::BYTE_ARRAY => {
            let slice = if let Some(values) = array.as_any().downcast_ref::<StringArray>() {
                values.value(index).as_bytes()
            } else if let Some(values) = array.as_any().downcast_ref::<LargeStringArray>() {
                values.value(index).as_bytes()
            } else if let Some(values) = array.as_any().downcast_ref::<BinaryArray>() {
                values.value(index)
            } else if let Some(values) = array.as_any().downcast_ref::<LargeBinaryArray>() {
                values.value(index)
            } else {
                return Err(Error::Argument(
                    "Unsupported Arrow representation for Parquet BYTE_ARRAY".into(),
                ));
            };
            values_payload.extend_from_slice(slice);
            let next_offset = i32::try_from(values_payload.len()).map_err(|_| {
                Error::Argument("ByteArray column payload exceeds i32 offset range".into())
            })?;
            byte_array_offsets.push(next_offset);
        }
        parquet::basic::Type::FIXED_LEN_BYTE_ARRAY => {
            let values = array
                .as_any()
                .downcast_ref::<FixedSizeBinaryArray>()
                .ok_or_else(|| {
                    Error::Argument(
                        "Unsupported Arrow representation for Parquet FIXED_LEN_BYTE_ARRAY".into(),
                    )
                })?;
            let value = values.value(index);
            if type_length >= 0 && value.len() != type_length as usize {
                return Err(Error::Argument(
                    "Arrow fixed-size binary length does not match the Parquet schema".into(),
                ));
            }
            values_payload.extend_from_slice(value);
        }
        parquet::basic::Type::INT96 => {
            let values = buffers
                .first()
                .ok_or_else(|| Error::Argument("Arrow INT96 values are missing".into()))?
                .as_slice();
            let nanos = i64::from_ne_bytes(read_element(values, offset)?);
            let days = nanos.div_euclid(86_400_000_000_000);
            let time_nanos = nanos.rem_euclid(86_400_000_000_000) as u64;
            let a = (time_nanos & 0xFFFF_FFFF) as u32;
            let b = (time_nanos >> 32) as u32;
            let c = (days + 2_440_588) as i32 as u32;
            values_payload.extend_from_slice(&a.to_le_bytes());
            values_payload.extend_from_slice(&b.to_le_bytes());
            values_payload.extend_from_slice(&c.to_le_bytes());
        }
    }
    Ok(())
}

fn read_element<const N: usize>(bytes: &[u8], index: usize) -> Result<[u8; N]> {
    let start = index
        .checked_mul(N)
        .ok_or_else(|| Error::Argument("Arrow value offset overflow".into()))?;
    let end = start
        .checked_add(N)
        .ok_or_else(|| Error::Argument("Arrow value offset overflow".into()))?;
    bytes
        .get(start..end)
        .and_then(|value| value.try_into().ok())
        .ok_or_else(|| Error::Argument("Arrow primitive values are truncated".into()))
}

fn append_float(value: f64, output: &mut String) {
    if value.is_finite() {
        output.push_str(&value.to_string());
    } else if value.is_nan() {
        string("NaN", output);
    } else if value.is_sign_positive() {
        string("Infinity", output);
    } else {
        string("-Infinity", output);
    }
}

pub(crate) fn bloom_filter_bytes(
    data: &[u8],
    row_group_index: usize,
    column_index: usize,
    decryption: Option<Arc<FileDecryptionProperties>>,
) -> Result<Vec<u8>> {
    validate_input(data)?;
    let bytes = Bytes::copy_from_slice(data);
    let metadata = ParquetMetaDataReader::new()
        .with_decryption_properties(decryption)
        .parse_and_finish(&bytes)?;
    if row_group_index >= metadata.num_row_groups() {
        return Err(Error::Argument("row group index is out of range".into()));
    }
    let row_group = metadata.row_group(row_group_index);
    if column_index >= row_group.num_columns() {
        return Err(Error::Argument("column index is out of range".into()));
    }
    let column = row_group.column(column_index);
    match Sbbf::read_from_column_chunk(column, &bytes)? {
        Some(sbbf) => {
            let mut bitset = Vec::new();
            sbbf.write_bitset(&mut bitset)?;
            Ok(bitset)
        }
        None => Ok(Vec::new()),
    }
}

pub(crate) fn bloom_filter_hash(value: &[u8]) -> u64 {
    let (chunks, mut rem) = value.as_chunks::<32>();
    let mut h64 = if !chunks.is_empty() {
        let mut v1 = PRIME64_1.wrapping_add(PRIME64_2);
        let mut v2 = PRIME64_2;
        let mut v3 = 0u64;
        let mut v4 = 0u64.wrapping_sub(PRIME64_1);
        for chunk in chunks {
            v1 = xxh64_round(v1, u64::from_le_bytes(chunk[0..8].try_into().unwrap()));
            v2 = xxh64_round(v2, u64::from_le_bytes(chunk[8..16].try_into().unwrap()));
            v3 = xxh64_round(v3, u64::from_le_bytes(chunk[16..24].try_into().unwrap()));
            v4 = xxh64_round(v4, u64::from_le_bytes(chunk[24..32].try_into().unwrap()));
        }
        let mut h64 = v1
            .rotate_left(1)
            .wrapping_add(v2.rotate_left(7))
            .wrapping_add(v3.rotate_left(12))
            .wrapping_add(v4.rotate_left(18));
        h64 = xxh64_merge_round(h64, v1);
        h64 = xxh64_merge_round(h64, v2);
        h64 = xxh64_merge_round(h64, v3);
        h64 = xxh64_merge_round(h64, v4);
        h64
    } else {
        PRIME64_5
    };

    h64 = h64.wrapping_add(value.len() as u64);
    while rem.len() >= 8 {
        let k = xxh64_round(0, u64::from_le_bytes(rem[0..8].try_into().unwrap()));
        h64 ^= k;
        h64 = h64
            .rotate_left(27)
            .wrapping_mul(PRIME64_1)
            .wrapping_add(PRIME64_4);
        rem = &rem[8..];
    }
    if rem.len() >= 4 {
        let k = (u32::from_le_bytes(rem[0..4].try_into().unwrap()) as u64).wrapping_mul(PRIME64_1);
        h64 ^= k;
        h64 = h64
            .rotate_left(23)
            .wrapping_mul(PRIME64_2)
            .wrapping_add(PRIME64_3);
        rem = &rem[4..];
    }
    for &b in rem {
        let k = (b as u64).wrapping_mul(PRIME64_5);
        h64 ^= k;
        h64 = h64.rotate_left(11).wrapping_mul(PRIME64_1);
    }

    h64 ^= h64 >> 33;
    h64 = h64.wrapping_mul(PRIME64_2);
    h64 ^= h64 >> 29;
    h64 = h64.wrapping_mul(PRIME64_3);
    h64 ^= h64 >> 32;
    h64
}

const PRIME64_1: u64 = 0x9E3779B185EBCA87;
const PRIME64_2: u64 = 0xC2B2AE3D27D4EB4F;
const PRIME64_3: u64 = 0x165667B19E3779F9;
const PRIME64_4: u64 = 0x85EBCA77C2B2AE63;
const PRIME64_5: u64 = 0x27D4EB2F165667C5;

#[inline]
fn xxh64_round(acc: u64, input: u64) -> u64 {
    acc.wrapping_add(input.wrapping_mul(PRIME64_2))
        .rotate_left(31)
        .wrapping_mul(PRIME64_1)
}

#[inline]
fn xxh64_merge_round(mut acc: u64, val: u64) -> u64 {
    let val = xxh64_round(0, val);
    acc ^= val;
    acc.wrapping_mul(PRIME64_1).wrapping_add(PRIME64_4)
}

pub(crate) fn bloom_filter_check(bitset: &[u8], value: &[u8]) -> Result<bool> {
    validate_bloom_filter_bitset(bitset)?;
    let sbbf = Sbbf::new(bitset);
    Ok(sbbf.check(value))
}

pub(crate) fn bloom_filter_find_hash(bitset: &[u8], hash: u64) -> Result<bool> {
    validate_bloom_filter_bitset(bitset)?;
    let num_blocks = bitset.len() / 32;
    let block_index = (((hash >> 32).saturating_mul(num_blocks as u64)) >> 32) as usize;
    let block_offset = block_index * 32;
    let x = hash as u32;
    const SALT: [u32; 8] = [
        0x47b6137b_u32,
        0x44974d91_u32,
        0x8824ad5b_u32,
        0xa2b7289d_u32,
        0x705495c7_u32,
        0x2df1424b_u32,
        0x9efc4947_u32,
        0x5c6bfb31_u32,
    ];
    for (i, &salt) in SALT.iter().enumerate() {
        let word_offset = block_offset + i * 4;
        let word = u32::from_le_bytes(
            bitset[word_offset..word_offset + 4]
                .try_into()
                .expect("4-byte word slice"),
        );
        let y = x.wrapping_mul(salt) >> 27;
        let mask = 1u32 << y;
        if (word & mask) == 0 {
            return Ok(false);
        }
    }
    Ok(true)
}

fn validate_bloom_filter_bitset(bitset: &[u8]) -> Result<()> {
    if bitset.len() < 32
        || !bitset.len().is_multiple_of(32)
        || !(bitset.len() / 32).is_power_of_two()
    {
        return Err(Error::Argument(
            "Bloom filter bitset length must be a power-of-two multiple of 32 bytes".into(),
        ));
    }
    Ok(())
}

#[cfg(test)]
mod thrift_tests {
    use super::*;

    #[test]
    fn boolean_collections_consume_one_byte_per_value_and_reject_truncation() {
        for element_type in [1, 2] {
            let bytes = [0x30 | element_type, 0, 1];
            let mut position = 0;
            assert!(skip_thrift_value(&bytes, &mut position, 9, 0).is_err());
            let bytes = [0x30 | element_type, 0, 1, 2];
            let mut position = 0;
            skip_thrift_value(&bytes, &mut position, 9, 0).unwrap();
            assert_eq!(position, 4);
            let bytes = [0x30 | element_type, 0, 3, 2];
            assert!(skip_thrift_value(&bytes, &mut 0, 9, 0).is_err());
        }
        let bytes = [0xf2, 0x80, 0x80, 0x80, 0x01, 0];
        assert!(skip_thrift_value(&bytes, &mut 0, 9, 0).is_err());
    }

    #[test]
    fn column_key_values_are_under_row_groups_field_four() {
        let footer = [
            0x49, 0x1c, // field 4, list of one row group
            0x19, 0x1c, // field 1, list of one column chunk
            0x3c, // field 3, ColumnMetaData
            0x89, 0x1c, // field 8, list of one key/value
            0x18, 1, b'k', 0x18, 1, b'v', 0, 0, 0, 0, 0,
        ];
        assert_eq!(
            parse_column_chunk_key_value_metadata_from_footer(&footer).unwrap(),
            vec![vec![vec![("k".to_owned(), Some("v".to_owned()))]]]
        );
        let wrong_field = [0x39, 0x1c, 0, 0];
        assert!(
            parse_column_chunk_key_value_metadata_from_footer(&wrong_field)
                .unwrap()
                .is_empty()
        );
    }

    #[test]
    fn thrift_metadata_limits_apply_to_nested_lists_and_strings() {
        let footer = [0x19, 0x1c, 0x18, 4, b't', b'e', b's', b't', 0, 0];
        assert!(validate_thrift_metadata(&footer, 1, 4).is_ok());
        assert!(
            validate_thrift_metadata(&footer, 1, 3)
                .unwrap_err()
                .to_string()
                .contains("string size")
        );
        assert!(
            validate_thrift_metadata(&[0x19, 0x2c, 0, 0, 0], 1, 100)
                .unwrap_err()
                .to_string()
                .contains("container size")
        );
    }
}
