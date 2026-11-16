# ParquetSharpRust

**ParquetSharpRust** brings the official Apache Arrow Rust [`parquet`](https://crates.io/crates/parquet) and [`parquet-variant`](https://crates.io/crates/parquet-variant) crates to .NET behind a familiar, [ParquetSharp](https://github.com/G-Research/ParquetSharp)-compatible API surface.

It is built for .NET developers who appreciate ParquetSharp's clean separation of physical and logical column readers/writers and want access to the Rust Parquet ecosystem—including shredded and unshredded `Variant`, `Float16`, page indexes, modular encryption, `Apache.Arrow` interop, and explicit nested `LIST`/`MAP` schemas—without requiring a C++ toolchain.

ParquetSharpRust is an independent project that stands on the shoulders of G-Research's [ParquetSharp](https://github.com/G-Research/ParquetSharp) API design and the Apache Arrow Rust community; it is not an official ParquetSharp backend. Both ParquetSharp and [Parquet.Net](https://github.com/aloneguid/parquet-dotnet) are mature, battle-tested libraries, and ParquetSharp remains faster today in several workloads (such as multi-MB bulk binary/string reads and reading with page indexes). If you are migrating existing code or evaluating trade-offs, please review the [documented differences from ParquetSharp](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#major-differences-from-parquetsharp).

## Features

- Typed physical and logical column reads and writes, including nullable values, `Half` (`Float16`), decimals, timestamps (`DateTime`, `DateTimeNanos`), dates (`Date`, `DateOnly`, `DateTime`), times (`TimeSpan`, `TimeSpanNanos`, `TimeOnly`), intervals, UUIDs, strings (`UTF8`, `JSON`, `ENUM`, `BSON`), binary data (`byte[]`, `ByteArray`, `FixedLenByteArray`), and extensible `LogicalTypeFactory` / `LogicalWriteConverterFactory` / `LogicalReadConverterFactory` pipelines.
- Schema, file metadata, row-group metadata, column-chunk and crypto metadata, and typed column statistics (`Statistics<TValue>`) inspection, plus global and per-column page-index writing.
- Explicit nested `LIST`/`MAP` schemas, unshredded and shredded Parquet `Variant` columns (`LogicalType.Variant()` and `VariantValue`), flat row-object mapping, and tuple APIs.
- In-memory and stream I/O adapters (`BufferOutputStream`, `BufferReader`, `ResizableBuffer`, `RandomAccessFile`, `OutputStream`) and a full-featured [Apache Arrow record-batch/table bridge](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Arrow/README.md) supporting scalar, temporal, decimal, dictionary, large/view binary, and nested (`List`, `LargeList`, `FixedSizeList`, `Struct`, `Map`) columns.
- Parquet modular encryption (AES-GCM V1 with 128-bit or 256-bit keys) using explicit keys or caller-supplied KMS clients.
- Uncompressed, Snappy, Gzip, Brotli, Zstd, and LZ4 (`LZ4_RAW`) compression codecs bundled out of the box.

Coverage varies by API. See the [API reference](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/main/docs/api) and [compatibility notes](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#major-differences-from-parquetsharp) before choosing an API for your application.

## Installation

Run this command in your .NET project directory:

```shell
dotnet add package PackageTest.a74c9e2b
```

The pre-release package ID is `PackageTest.a74c9e2b`, while the assembly and root namespace are `ParquetSharpRust` (`using ParquetSharpRust;`).

## Supported platforms

Managed assets target **.NET 8, .NET 10, and .NET 11**. Pre-release packages currently include native libraries for **Windows x64 (`win-x64`)** and **glibc-based Linux x64 (`linux-x64`)**. Support for additional platforms and architectures (including ARM64, macOS, and Linux musl) is planned for future releases; see [planned support](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#planned-support).

The native libraries and compression codecs are self-contained inside the NuGet package—you do not need Rust, Cargo, or a C++ toolchain installed to consume it. Your application only needs a supported .NET runtime (or a self-contained deployment).

## Quickstart

### Write a Parquet File

In a console project that references the package, replace `Program.cs` with this example. It writes a Parquet file with `Timestamp`, `ObjectId`, and `Value` columns.

```csharp
using System;
using ParquetSharpRust;

class Program
{
    static void Main()
    {
        var timestamps = new DateTime[] { DateTime.Now, DateTime.Now.AddMinutes(1) };
        var objectIds = new int[] { 1, 2 };
        var values = new float[] { 1.23f, 4.56f };

        var columns = new Column[]
        {
            new Column<DateTime>("Timestamp"),
            new Column<int>("ObjectId"),
            new Column<float>("Value")
        };

        using var file = new ParquetFileWriter("float_timeseries.parquet", columns);
        using var rowGroup = file.AppendRowGroup();

        using (var timestampWriter = rowGroup.NextColumn().LogicalWriter<DateTime>())
        {
            timestampWriter.WriteBatch(timestamps);
        }
        using (var objectIdWriter = rowGroup.NextColumn().LogicalWriter<int>())
        {
            objectIdWriter.WriteBatch(objectIds);
        }
        using (var valueWriter = rowGroup.NextColumn().LogicalWriter<float>())
        {
            valueWriter.WriteBatch(values);
        }

        file.Close();
        Console.WriteLine("Parquet file written successfully!");
    }
}
```

Run the program:

```shell
dotnet run
```

Expected output:

```text
Parquet file written successfully!
```

### Read a Parquet File

After writing the file, replace `Program.cs` with:

```csharp
using System;
using ParquetSharpRust;

class Program
{
    static void Main()
    {
        using var file = new ParquetFileReader("float_timeseries.parquet");

        for (int rowGroup = 0; rowGroup < file.FileMetaData.NumRowGroups; ++rowGroup)
        {
            using var rowGroupReader = file.RowGroup(rowGroup);
            var groupNumRows = checked((int)rowGroupReader.MetaData.NumRows);

            var groupTimestamps = rowGroupReader.Column(0).LogicalReader<DateTime>().ReadAll(groupNumRows);
            var groupObjectIds = rowGroupReader.Column(1).LogicalReader<int>().ReadAll(groupNumRows);
            var groupValues = rowGroupReader.Column(2).LogicalReader<float>().ReadAll(groupNumRows);

            Console.WriteLine("Read Parquet file:");
            for (int i = 0; i < groupNumRows; ++i)
            {
                Console.WriteLine($"Timestamp: {groupTimestamps[i]}, ObjectId: {groupObjectIds[i]}, Value: {groupValues[i]}");
            }
        }

        file.Close();
    }
}
```

Run the program again:

```shell
dotnet run
```

Output will look like this. Timestamps and number formatting depend on the execution time and current culture.

```text
Read Parquet file:
Timestamp: 2025-01-25 10:15:25 AM, ObjectId: 1, Value: 1.23
Timestamp: 2025-01-25 10:16:25 AM, ObjectId: 2, Value: 4.56
```

## Documentation

The [API reference](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/main/docs/api) documents public API availability and compares implemented members against ParquetSharp 25.0.1.

See [planned support](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#planned-support) for future platform and API additions, and [major differences from ParquetSharp](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#major-differences-from-parquetsharp) for current writer defaults, buffering behavior, and API differences.

The [project README](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md) includes more examples, source build instructions, and benchmark details. Report reproducible problems in [GitHub issues](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues).

## License

Licensed under the [Apache License 2.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/LICENSE.txt). Third-party dependencies retain their own licenses; the package includes third-party notices and license files.
