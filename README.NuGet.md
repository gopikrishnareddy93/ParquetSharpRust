# ParquetSharpRust

ParquetSharpRust is a .NET library for reading and writing Apache [Parquet](https://parquet.apache.org/) files, backed by the [Apache arrow-rs Parquet implementation](https://github.com/apache/arrow-rs).

ParquetSharpRust is an independently developed library with [ParquetSharp](https://github.com/G-Research/ParquetSharp)-style APIs. It is not an official ParquetSharp backend, and migrating may require code changes.

## Features

- Typed column reads and writes, including nullable values, decimals, timestamps, UUIDs, strings, and binary data.
- Schema, file metadata, row-group metadata, and column statistics inspection.
- Explicit nested LIST/MAP schemas, flat row-object mapping, and tuple APIs.
- A flat [Apache Arrow record-batch/table bridge](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Arrow/README.md).
- AES-GCM encryption with explicit keys or caller-supplied KMS clients.
- Uncompressed, Snappy, Gzip, and Zstd output.

Coverage varies by API. See the [API reference](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/main/docs/api) and [compatibility notes](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#major-differences-from-parquetsharp) before choosing an API for your application.

## Installation

Run this command in your .NET project directory:

```shell
dotnet add package PackageTest.a74c9e2b --prerelease
```

The package ID is `PackageTest.a74c9e2b`, but C# code uses `using ParquetSharpRust;`.

## Supported platforms

Managed assets target **.NET 8, .NET 10, and .NET 11**. Native libraries are included for **Windows x64** and **glibc-based Linux x64**. Support for additional platforms and architectures is planned for future releases; see [planned support](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#planned-support).

The native libraries and compression codecs are bundled with the package. You do not need Rust, Cargo, or a C++ toolchain to use it. Your application needs a supported .NET runtime, or a self-contained deployment that includes it.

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

The [API reference](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/main/docs/api) covers the public API and compares implemented members against ParquetSharp 25.0.1. Implemented members do not imply full behavioral parity.

See [planned support](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#planned-support) for future platform and API additions, and [major differences from ParquetSharp](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#major-differences-from-parquetsharp) for current writer defaults, buffering behavior, and API differences.

The [project README](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md) includes more examples, source build instructions, and benchmark details. Report reproducible problems in [GitHub issues](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues).

## License

Licensed under the [Apache License 2.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/LICENSE.txt). Third-party dependencies retain their own licenses; the package includes third-party notices and license files.
