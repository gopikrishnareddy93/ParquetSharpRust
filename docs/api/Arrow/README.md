# Arrow bridge

`ParquetSharpRust.Arrow` provides a managed Apache.Arrow bridge over the Rust-backed reader and writer.

The API matrices in this directory document **signature availability** and implementation status. Supported data mappings and execution behavior are described below.

## Supported data

The reader and writer support Null, Boolean, signed/unsigned 8/16/32/64-bit integers,
HalfFloat, Float, Double, String, LargeString, StringView, Binary, LargeBinary, BinaryView,
FixedSizeBinary, Date32/Date64, Decimal32/64/128/256, Time32 (seconds/milliseconds),
Time64 (microseconds/nanoseconds), Duration, Timestamp (seconds/milliseconds/microseconds/nanoseconds,
plus `INT96` coercion on read), DictionaryArray, extension field metadata, and nested
List, LargeList, FixedSizeList, Struct, and Map arrays.
Nulls, sliced arrays, and independently chunked table columns are supported.

| Arrow type | Exact supported mapping and limits |
|---|---|
| Null | Optional Parquet NULL (`LogicalType.Null()` on `INT32`). Arrow `Null` fields must be nullable; required `Null` fields are rejected. |
| HalfFloat | Parquet FLOAT16 (`LogicalType.Float16()` on 2-byte `FIXED_LEN_BYTE_ARRAY`). |
| Decimal32/64/128/256 | Parquet DECIMAL with unchanged precision/scale; precision 1..29, scale 0..min(precision, 28), and each unscaled magnitude at most `2^96 - 1`. Narrow Arrow decimal types retain their own precision limits. Out-of-precision or out-of-range values fail, never truncate. |
| Date64 | Parquet DATE. Raw millisecond values must be exact whole days, including negative/pre-epoch values; sub-day values fail. |
| Time32 second/millisecond | Parquet TIME(MILLIS), with exact seconds-to-milliseconds expansion. Values must be nonnegative and less than one day. |
| Time64 microsecond/nanosecond | Parquet TIME(MICROS) or TIME(NANOS), with the same single-day range check. |
| Timestamp (s/ms/us/ns) & INT96 | Parquet TIMESTAMP(MILLIS/MICROS/NANOS) on write/read, with optional `CoerceTimestamps` (`Second` coerced to `MILLIS`, or `Millisecond`/`Microsecond`/`Nanosecond`). Physical `INT96` columns are coerced on read to `TimestampArray` using `ArrowReaderProperties.CoerceInt96TimestampUnit`. |
| Duration, all four units | Unannotated Parquet INT64 containing the unchanged signed count, including both `long` extremes. Requires `StoreSchema` to preserve the unit. |
| String / LargeString / StringView | Parquet UTF8 (`LogicalType.String()` on `BYTE_ARRAY`). Read representation can be overridden via `ArrowReaderProperties.BinaryType` or restored from `ARROW:schema`. |
| Binary / LargeBinary / BinaryView | Unannotated Parquet `BYTE_ARRAY`. Read representation can be overridden via `ArrowReaderProperties.BinaryType` or restored from `ARROW:schema`. |
| FixedSizeBinary / UUID | Unannotated Parquet `FIXED_LEN_BYTE_ARRAY` on write and read; Parquet UUID is also read as `FixedSizeBinaryArray` with network/big-endian byte order preserved. |
| DictionaryArray | Dictionary-encoded Arrow columns (`Int8`/`UInt8`/`Int16`/`UInt16`/`Int32`/`UInt32`/`Int64` indices) on write and read (`SetReadDictionary(columnIndex, true)` or `StoreSchema`). |
| List / LargeList / FixedSizeList / Struct / Map | Recursive Dremel definition/repetition level encoding and decoding across multi-leaf Parquet schemas. `CompliantNestedTypes` controls whether list element nodes are named `element` (default) or preserve the Arrow item field name, and `ArrowReaderProperties.ListType` can override inferred list columns to `LargeList`. |

Decimal storage follows `WriterProperties.EnableStoreDecimalAsInteger`: precision
at most 9 uses INT32, precision at most 18 uses INT64, and larger precision uses
fixed-length bytes. With integer storage disabled, decimals use the core's minimal
precision-compatible fixed byte width. Reading supports integer, fixed-byte, and
byte-array decimal storage within the same managed limits.

Flat and compatible `RecordBatch` columns use an Apache Arrow C Data Interface (`FFI_ArrowArray` / `FFI_ArrowSchema`) zero-copy bridge (`psr_writer_write_arrow_column` and `psr_reader_read_arrow_batch` with stack-pinned `CArrowArray` / `CArrowSchema` export for 2-buffer and 3-buffer flat arrays), falling back to the managed column bridge only for specialized logical/nested conversions.

## Writing

```csharp
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Types;
using ParquetSharpRust.Arrow;

var schema = new Apache.Arrow.Schema(
    new[] { new Field("id", Int32Type.Default, false) }, null);
using var batch = new RecordBatch(schema,
    new[] { new Int32Array.Builder().Append(1).Append(2).Build() }, 2);
using var properties = new ArrowWriterPropertiesBuilder().StoreSchema().Build();
using var output = File.Create("example.parquet");
using var writer = new FileWriter(output, schema, arrowProperties: properties);
writer.WriteRecordBatch(batch, chunkSize: 1024);
writer.Close();
```

`WriteRecordBatch` and `WriteTable` split each call into independent row groups of
at most `chunkSize` rows (default 1,048,576). An empty batch/table adds no row group.
`NewRowGroup` starts sequential, complete-column writing through
`WriteColumnChunk`; all columns must have equal row counts and be supplied before
another group or `Close`. The `NewRowGroup(long)` overload sets an upper
row-count limit for the column chunks in that group.

`NewBufferedRowGroup` and `WriteBufferedRecordBatch` accumulate deep-cloned batches
until another group, a non-buffered write, or `Close`. The batches become one
physical row group; memory grows with the whole buffered group. Disposing the
caller's batches before flushing is safe. No buffered group is written if no
batches were supplied.

`StoreSchema` writes the standard `ARROW:schema` IPC metadata, preserving field and
schema metadata, timestamp timezone names, decimal bit widths, Date64, Time32 seconds,
duration units, large/view string and binary types, dictionary encoding, FixedSizeList,
and nested field names.

`CoerceTimestamps` supports `Second`, `Millisecond`, `Microsecond`, and `Nanosecond`
(default unit when not enabled is `Second`, matching ParquetSharp). Lossy downcasts
fail unless `AllowTruncatedTimestamps` was selected; truncation is toward zero,
including pre-epoch values.

Call `Close` explicitly to observe finalization errors. Disposal follows the core
writer's trace-and-cleanup policy if finalization fails. Writers and batch streams
must not be used concurrently or reentrantly.

## Reading

`FileReader` accepts paths, streams, and `IO.RandomAccessFile`. It exposes its
`ParquetReader`, Arrow `Schema`, and a hierarchical `SchemaManifest`. Leaf manifest
fields carry their physical Parquet `ColumnIndex` (`0 .. NumColumns - 1`), while
nested container fields (`List`, `LargeList`, `FixedSizeList`, `Struct`, `Map`) have
`ColumnIndex == -1` and populate `Children` and `GetParent`.

`GetRecordBatchReader(rowGroups, columns)` preserves selection order, snapshots
the supplied index arrays, and accepts empty selections. Null selections mean all.
It returns an `IArrowArrayStream`; each returned batch belongs to the caller.
`ArrowReaderProperties.BatchSize` controls the maximum rows per returned batch
(default 65,536; valid range 1 through `int.MaxValue`). Batches do not cross row-group
boundaries. `ReadNextRecordBatchAsync` checks cancellation before reading and
passes the token to native decoding. Canceling a read does not consume the batch.
Streams depend on the parent reader's lifetime, but disposing a batch stream does
not dispose its parent.

`ArrowReaderProperties` supports `BatchSize`, `UseThreads`, `PreBuffer`,
`ArrowExtensionEnabled`, `BinaryType` (`Binary`, `LargeBinary`, `BinaryView`,
`String`, `LargeString`, `StringView`), `ListType` (`List`, `LargeList`),
`CoerceInt96TimestampUnit` (`Second`, `Millisecond`, `Microsecond`, `Nanosecond`),
`CacheOptions`, and per-column dictionary reading via `GetReadDictionary` / `SetReadDictionary`.
