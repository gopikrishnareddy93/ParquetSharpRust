# Arrow bridge

`ParquetSharpRust.Arrow` provides a managed Apache.Arrow 18 bridge over the existing Rust-backed flat-column reader/writer.

The API matrices in this directory document **signature availability**. Supported data mappings and execution behavior are described below.

## Supported data

The reader and writer support Null, Boolean, signed/unsigned 8/16/32/64-bit integers,
HalfFloat, Float, Double, String, Binary, Date32/Date64, Decimal32/64/128/256,
Time32 (seconds/milliseconds), Time64 (microseconds), Duration, and
millisecond/microsecond Timestamp arrays.
Nulls, sliced arrays, and independently chunked table columns are supported.
Date32/Date64 and Timestamp values must fit `DateOnly` and `DateTime`, respectively.

String and Binary support both REQUIRED and OPTIONAL fields. Explicit Parquet
schema nodes preserve Arrow nullability; nulls in REQUIRED fields fail before
writing a row group.

| Arrow type | Exact supported mapping and limits |
|---|---|
| Null | Optional Parquet NULL (`LogicalType.Null()` on `INT32`). Arrow `Null` fields must be nullable; required `Null` fields are rejected. |
| HalfFloat | Parquet FLOAT16 (`LogicalType.Float16()` on 2-byte `FIXED_LEN_BYTE_ARRAY`). |
| Decimal32/64/128/256 | Parquet DECIMAL with unchanged precision/scale; precision 1..29, scale 0..min(precision, 28), and each unscaled magnitude at most `2^96 - 1`. Narrow Arrow decimal types retain their own precision limits. Out-of-precision or out-of-range values fail, never truncate. |
| Date64 | Parquet DATE. Raw millisecond values must be exact whole days, including negative/pre-epoch values; sub-day values fail. |
| Time32 second/millisecond | Parquet TIME(MILLIS), with exact seconds-to-milliseconds expansion. Values must be nonnegative and less than one day. |
| Time64 microsecond | Parquet TIME(MICROS), with the same single-day range check. Nanosecond TIME is rejected. |
| Duration, all four units | Unannotated Parquet INT64 containing the unchanged signed count, including both `long` extremes. Requires `StoreSchema` to preserve the unit. Nanosecond durations do not create nanosecond Parquet temporal annotations. |
| Fixed-size binary / UUID | Read-only: unannotated FIXED_LEN_BYTE_ARRAY and Parquet UUID become fixed-size binary arrays; UUID bytes retain network/big-endian order. Generic fixed-size binary writing is rejected because the core cannot create unannotated fixed-binary leaves. It is never relabeled as UUID. |

Decimal storage follows `WriterProperties.EnableStoreDecimalAsInteger`: precision
at most 9 uses INT32, precision at most 18 uses INT64, and larger precision uses
fixed-length bytes. With integer storage disabled, decimals use the core's minimal
precision-compatible fixed byte width. Reading supports integer, fixed-byte, and
byte-array decimal storage within the same managed limits.

Nested/list/map/struct, dictionary, extension, interval, large-offset, and view
arrays are rejected explicitly.
This is not a native Arrow C-data or zero-copy bridge: values are converted through
managed logical columns. It does not extend the core's schema/type support.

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
another group or `Close`. The `NewRowGroup(long)` overload sets an upper row-count
limit for the column chunks in that group.

`NewBufferedRowGroup` and `WriteBufferedRecordBatch` accumulate deep-cloned batches
until another group, a non-buffered write, or `Close`. The batches become one
physical row group; memory grows with the whole buffered group. Disposing the
caller's batches before flushing is safe. No buffered group is written if no
batches were supplied.

`StoreSchema` writes the standard `ARROW:schema` IPC metadata, preserving field and
schema metadata and timestamp timezone names. It also restores decimal bit widths,
Date64, Time32 seconds, and duration units. Without it, Parquet DECIMAL is exposed
as Decimal128, DATE as Date32, and TIME(MILLIS) as Time32 milliseconds. Stored
precision/scale must match Parquet, and restoring Time32 seconds rejects
subsecond values rather than rounding them. Schema metadata is also copied into
Parquet key/value metadata. The `ARROW:schema` key is reserved. Without stored
schema, timestamps with nonempty timezone names other than `UTC` are rejected.

`CoerceTimestamps` supports millisecond or microsecond output. Second and nanosecond
input requires explicit coercion. Lossy downcasts fail unless
`AllowTruncatedTimestamps` was selected; truncation is toward zero, including
pre-epoch values. Overflow fails rather than wrapping. Readback uses the physical
Parquet timestamp unit, including when the original Arrow schema was stored,
matching the reference Arrow reader.

Properties built from a builder are independent snapshots. Execution is
single-threaded (`UseThreads == false`); requesting threads or engine V1 throws.
The V2 engine value identifies the supported compatibility surface, not the C++
implementation. Compliant nested-type flags are retained for property
compatibility but cannot enable nested schemas, which are always rejected.

Call `Close` explicitly to observe finalization errors. Disposal follows the core
writer's trace-and-cleanup policy if finalization fails. Writers and batch streams
must not be used concurrently or reentrantly.

## Reading

`FileReader` accepts paths, streams, and `IO.RandomAccessFile`. It exposes its
`ParquetReader`, Arrow `Schema`, and a flat `SchemaManifest`. Manifest fields have
their physical column index, no children, and no parent. Foreign manifest fields
and out-of-range indices are rejected.

`GetRecordBatchReader(rowGroups, columns)` preserves selection order, snapshots
the supplied index arrays, and accepts empty selections. Null selections mean all.
It returns an `IArrowArrayStream`; each returned batch belongs to the caller.
`ArrowReaderProperties.BatchSize` controls the maximum rows per returned batch
(default 65,536; valid range 1 through `int.MaxValue`). Batches do not cross row-group
boundaries. Cancellation is checked before each synchronous read; it does not
interrupt an in-progress native call. Streams depend on the parent reader's
lifetime, but disposing a batch stream does not dispose its parent.

The underlying reader snapshots the entire file and materializes selected columns
for the active row group. `BatchSize` limits returned batches, **not total reader
memory**. Stream ownership follows the core: input is consumed synchronously and
closed during construction unless `leaveOpen` is true.

Dictionary decoding, threading, pre-buffering, range-cache settings, extension
decoding, alternate binary/list representations, and INT96 conversion are not
implemented. Properties reject requests to enable these behaviors rather than
silently ignoring them. Default representation/settings do not enable unsupported
types. `ArrowReaderProperties` is mutable until disposed; readers snapshot the
batch size at construction.

Native zero-copy transfer, nested arrays, and reader parallelism/pre-buffering require further FFI, schema, and memory/IO integration. Generic fixed-binary writing requires additional core column/schema support. The current bridge uses the existing core APIs.
