# ParquetSharpRust

[![Build and package](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml/badge.svg)](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml)

## Introduction

**ParquetSharpRust** brings the official Apache Arrow Rust [`parquet`](https://crates.io/crates/parquet) and [`parquet-variant`](https://crates.io/crates/parquet-variant) crates to .NET behind the familiar, ergonomic C# API design pioneered by [ParquetSharp](https://github.com/G-Research/ParquetSharp).

Under the hood, ParquetSharpRust bridges C# to a thin Rust C ABI / FFI layer, letting .NET applications tap directly into the Rust Parquet engine without pulling a C++ build toolchain into the core library. Out of the box, it supports typed physical and logical column reads and writes, buffered and sequential row groups, schema, file, row-group, column-chunk, and typed statistics inspection, global and per-column page-index writing, explicit nested `LIST`/`MAP` schemas, unshredded and shredded Parquet `Variant` columns, `Float16` (`Half`), flat row-object and tuple mapping, a full `Apache.Arrow` record-batch/table bridge (including nested `List`, `LargeList`, `FixedSizeList`, `Struct`, `Map`, `Dictionary`, `LargeString`/`LargeBinary`, `StringView`/`BinaryView`, `FixedSizeBinary`, nanosecond timestamps/times, and `INT96` timestamp coercion), and Parquet modular encryption (AES-GCM V1 with explicit keys or caller-supplied KMS clients).

At the same time, ParquetSharpRust tries to stay grounded about what it is today: an independently developed library that stands on the shoulders of ParquetSharp's API design and the Rust Arrow/Parquet community, not an official ParquetSharp backend or a universal drop-in replacement. Coverage varies across the API surface (see the [API reference](docs/api) and [planned support](#planned-support)), and migrating existing ParquetSharp code requires reviewing the [documented architectural and behavioral differences](#major-differences-from-parquetsharp).

Supported platforms in the current pre-release NuGet package (`win-x64` and glibc `linux-x64`):

| Chip | Linux | Windows | macOS |
|:---|:---:|:---:|:---:|
| x64 | ✓ | ✓ | ✗ |
| arm64 | ✗ | ✗ | ✗ |

Managed assets target **.NET 8, .NET 10, and .NET 11**. Support for additional platforms and architectures is planned for future releases.

## Why a new Parquet library?

.NET developers are already well served by two battle-tested libraries: [ParquetSharp](https://github.com/G-Research/ParquetSharp) (backed by Apache Arrow C++) and [Parquet.Net](https://github.com/aloneguid/parquet-dotnet) (pure managed C#). ParquetSharp in particular showed how clean a .NET Parquet API can be when physical and logical column readers and writers are modeled explicitly. Rather than inventing yet another C# API from scratch, ParquetSharpRust keeps that familiar ParquetSharp-style feel while exploring a different native engine underneath: Rust.

Across the broader data ecosystem, projects such as [Apache DataFusion](https://datafusion.apache.org/) and [Polars](https://docs.pola.rs/) have made the Apache Arrow Rust (`arrow-rs`) [`parquet` crate](https://crates.io/crates/parquet) one of the most active columnar storage implementations in open source. Pairing .NET with that crate is exciting for a few practical reasons:

- **Composable engine building blocks:** the Rust `parquet` crate exposes first-class [typed column writers](https://docs.rs/parquet/60.1.0/parquet/column/writer/index.html), [row selection and predicate filtering](https://docs.rs/parquet/60.1.0/parquet/arrow/arrow_reader/index.html), and a [push decoder](https://docs.rs/parquet/60.1.0/parquet/arrow/push_decoder/index.html) driven by caller-supplied buffers—making it possible to control encoding, decoding, and I/O finely without embedding an entire query engine.
- **Early access to modern Parquet specification work:** new format capabilities frequently land in the Rust implementation early:
  - **FLOAT16:** the [Parquet implementation-status table](https://parquet.apache.org/docs/file-format/implementationstatus/#logical-types) records support in Rust 49.0.0 (November 2023), ahead of Arrow C++ 15.0.0 (January 2024).
  - **ALP floating-point encoding:** the [Rust 60.0.0 release](https://arrow.apache.org/blog/2026/09/29/arrow-rs-60.0.0/) identifies the Rust Parquet implementation as the first to support it.
  - **Variant and page-index controls:** [Rust 57.0.0](https://arrow.apache.org/blog/2025/10/30/arrow-rs-57.0.0/) added unshredded and shredded `Variant` read/write support, and 60.0.0 added public page-index decoders and APIs for supplying external or cached indexes.
- **Predictable native resource management:** Rust's ownership model manages native memory lifetimes cleanly, and ParquetSharpRust wraps those handles in standard disposable .NET objects. Dispose readers and writers when finished, and call `Close()` on writers to surface any flush or footer-finalization errors deterministically.

These upstream capabilities power ParquetSharpRust today and shape its roadmap as coverage grows. The [API reference](docs/api) tracks exactly what is implemented and what is still ahead.

We want the documentation, benchmarks, and comparisons in this repository to be fair and verifiable. Corrections, critical feedback, and reproducible bug reports are always welcome.

## Quickstart

The examples below use the NuGet package and do not require a source checkout or Rust toolchain.

The following examples write and then read a Parquet file with three columns representing a timeseries of object-value pairs. They use the low-level API for native .NET types. An [Arrow integration API](docs/api/Arrow/README.md) is also available.

### 1. Initialize a new project

Create a console application in any working directory:

```shell
dotnet new console -n ParquetExample
cd ParquetExample
```

The project contains a `Program.cs` file for the examples below.

### 2. Install ParquetSharpRust

Install the package from nuget.org:

```shell
dotnet add package PackageTest.a74c9e2b
```

The package bundles the native libraries for supported platforms. Its package ID is `PackageTest.a74c9e2b`, while the assembly and namespace are `ParquetSharpRust`. See the [package README](README.NuGet.md) for platform requirements and [Building](#building) for source builds.

### 3. Write a Parquet File

This example writes three columns: `Timestamp`, `ObjectId`, and `Value`.

Update `Program.cs` with:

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

```powershell
dotnet run
```

Expected output:

```text
Parquet file written successfully!
```

### 4. Read a Parquet File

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

```powershell
dotnet run
```

Output will look like this. Timestamps and number formatting depend on the execution time and current culture.

```text
Read Parquet file:
Timestamp: 2025-01-25 10:15:25 AM, ObjectId: 1, Value: 1.23
Timestamp: 2025-01-25 10:16:25 AM, ObjectId: 2, Value: 4.56
```

## Documentation

See the [API reference](docs/api), [Apache Parquet specification compatibility matrix](docs/parquet-spec-compatibility.md), and [major differences from ParquetSharp](#major-differences-from-parquetsharp). Type-specific pages cover [Arrow](docs/api/Arrow/README.md), [encryption](docs/api/Encryption), [I/O](docs/api/IO), [row-oriented APIs](docs/api/RowOriented), and [schemas](docs/api/Schema).

API tables compare against ParquetSharp **25.0.1**. ✓ marks APIs implemented end-to-end. ✗ marks absent or unimplemented APIs, including signature-only placeholders that throw `NotImplementedException` or `NotSupportedException` and managed-only no-ops. See [Major Differences from ParquetSharp](#major-differences-from-parquetsharp) for behavioral details.

## Performance

The [benchmark report](docs/benchmarks.md) compares timeseries, decimal, and nullable string/binary writing against ParquetSharp and Parquet.Net, including full methodology, managed allocation figures, and configuration caveats.

Recorded results for **100,000 rows, Snappy, Windows x64 under Hyper-V, and .NET 10.0.13**. The full adaptive BenchmarkDotNet run used ParquetSharp 25.0.1, Parquet.Net 6.1.0, and Rust parquet 60.0.0. Lower values are better.

| Workload | ParquetSharpRust (ms) | ParquetSharp (ms) | Parquet.Net (ms) |
|---|---:|---:|---:|
| Float/time-series | 6.740 | 8.946 | 3.501 |
| Decimal | 11.580 | 17.416 | 19.464 |
| Nullable string/binary | 15.138 | 12.346 | 12.728 |

A candid reading of where things stand today:

- **Where ParquetSharpRust shines:** Pooling logical conversion buffers on `ArrayPool<T>`, pinning primitive batches, rescaling `decimal` values via `UInt128`, and defaulting to type-based dictionary encoding (enabled for string/binary, disabled for numeric/decimal unless explicitly configured) keep steady-state managed allocations around ~6 KB/op and deliver strong 100,000-row decimal and float/time-series write times.
- **Where ParquetSharp and Parquet.Net are faster today:** Parquet.Net remains substantially faster on the float/time-series write benchmark, and ParquetSharp outperforms ParquetSharpRust on nullable string/binary writes, multi-MB bulk binary/string reads, and reading paths that leverage page indexes or streaming C++ column readers directly (since ParquetSharpRust currently buffers input and materializes requested column chunks across the FFI boundary).
- **Important comparison caveats:** These are historical results from the documented benchmark run, not a fresh run of every commit. In that run, Rust used explicit dictionary-disabled settings for float/decimal and enabled dictionaries for string/binary (matching today's type-based default policy), whereas ParquetSharp retained its default of dictionaries enabled across all columns and Parquet.Net used different page-format, sizing, and decimal-width settings. Treat this as an application-level comparison rather than a strictly format-matched microbenchmark.

Run the benchmark project from the repository root (or run the weekly/on-demand [Benchmarks workflow](.github/workflows/benchmarks.yml) in GitHub Actions):

```powershell
dotnet run --configuration Release --framework net10.0 --project csharp.benchmark\ParquetSharpRust.Benchmark.csproj -- --filter '*Write.*'
```

Always benchmark with your own schemas, row counts, and hardware—encoding choices, compression codecs, FFI marshaling, and temporary-file staging all influence real-world throughput. In particular, evaluate your workloads **both with and without dictionary encoding** (`WriterPropertiesBuilder.EnableDictionary()` vs. `DisableDictionary()`, globally or per column): while `ParquetSharpRust` defaults to dictionary encoding enabled for `string`/`byte[]` and disabled for numeric, decimal, temporal, boolean, and UUID types, disabling dictionaries on high-cardinality string/binary columns avoids hash-table overhead and improves write speed, whereas enabling dictionaries on low-cardinality columns reduces output file size and native page memory.

## Planned Support

Support for additional platforms and architectures is planned for future releases, including ARM64, macOS, and Linux musl, alongside broader API parity and minimum OS-version certification. Today's pre-release NuGet packaging focuses on **Windows x64 (`win-x64`)** and **glibc-based Linux x64 (`linux-x64`)** native libraries paired with **.NET 8, .NET 10, and .NET 11** managed assemblies. Additional targets will be enabled as native-host validation is completed; see the [API tables](docs/api) for per-type implementation status.

## Major Differences from ParquetSharp

### Backend and API coverage

- **Engine and schemas:** The backend is the Rust `parquet` crate, not Apache Parquet C++. Replace `using ParquetSharp;` with `using ParquetSharpRust;` only for supported APIs. Explicit schemas (`GroupNode` / `PrimitiveNode`) support required and optional groups, canonical three-level `LIST` and `MAP` containers, 12-byte `INTERVAL` leaves, `INT96` physical leaves, and unshredded or shredded `Variant` groups (`LogicalType.Variant()`).
- **Row-oriented and Arrow APIs:** `ParquetSharpRust.RowOriented` supports flat class/struct rows (`[MapToColumn]`, `[ParquetDecimalScale]`) and tuple arities 1–7. `ParquetSharpRust.Arrow` provides a managed `Apache.Arrow` bridge supporting scalar, temporal (including nanosecond `Timestamp` and `Time64` plus `INT96` coercion), decimal, `LargeString`/`LargeBinary`, `StringView`/`BinaryView`, `FixedSizeBinary`, `DictionaryArray`, extension metadata, and nested `List`/`LargeList`/`FixedSizeList`/`Struct`/`Map` schemas, alongside `SchemaManifest` hierarchy inspection and full `ArrowReaderProperties` / `ArrowWriterProperties` configuration.
- **Metadata and reader settings:** Metadata inspection covers `FileMetaData`, `RowGroupMetaData`, `ColumnCryptoMetaData`, `ColumnChunkMetaData`, `SchemaDescriptor`, `ColumnDescriptor`, and typed `Statistics<TValue>`. Bloom-filter and page-index (`ColumnIndex` / `OffsetIndex`) reader inspection APIs are not exposed. On `ReaderProperties`, `BufferSize`, `MemoryPool`, `FileDecryptionProperties`, and `PageChecksumVerification` (`EnablePageChecksumVerification` / `DisablePageChecksumVerification`) are active; custom `SetFooterReadSize`, `SetThriftContainerSizeLimit`, and `SetThriftStringSizeLimit` values throw `NotSupportedException`, while `EnableBufferedStream`/`DisableBufferedStream` only toggle a managed flag without changing native reader behavior.
- **Memory pools and placeholders:** `MemoryPool.SystemMemoryPool()` / `GetDefaultMemoryPool()` track managed rental buffers (`ResizableBuffer`, `BufferOutputStream`, and stream/random-access read buffers), not native Rust allocations; `JemallocMemoryPool()` and `MimallocMemoryPool()` throw `NotSupportedException`. Unimplemented ParquetSharp members (`WriterPropertiesBuilder.MemoryPool`, `SetMaxStatisticsSize`, `SetSizeStatisticsLevel`, `FileEncryptionProperties.FileAad`, `FileDecryptionPropertiesBuilder.AadPrefixVerifier`, `PlaintextFilesAllowed`, `AadPrefixVerifier.Verify`, and `CryptoFactory.RotateMasterKeys`) throw `NotImplementedException`.

### Writer defaults

Dictionaries default to enabled for string/binary (`BYTE_ARRAY` with `UTF8`, `JSON`, `ENUM`, `BSON`, or no logical annotation) and disabled for other types; explicit builder settings override this policy. Only `ParquetDataPageVersion.V2` is supported (`V1` throws `NotSupportedException`). Compression supports `Uncompressed`, `Snappy`, `Gzip`, `Brotli`, `Zstd`, and `Lz4` / `Lz4Frame` (`LZ4_RAW`); `Bz2`, `Lz4Hadoop`, and `Lzo` throw `NotSupportedException`. Fallback encodings support `Plain`, `Rle`, `DeltaBinaryPacked`, `DeltaLengthByteArray`, `DeltaByteArray`, `ByteStreamSplit`, and `Alp` (`BitPacked` is rejected). Page indexes (`EnableWritePageIndex` / `DisableWritePageIndex`) are supported globally and per column on write; encrypted output requires a uniform page-index policy. Page CRC32 checksums (`EnablePageChecksum` / `DisablePageChecksum`) are supported and disabled by default.

### Buffering and ownership

Readers buffer input and materialize each requested column chunk. Unencrypted writers stage encoded column chunks in temporary files; encrypted writers buffer the active row group in memory. `ParquetFileWriter.AppendBufferedRowGroup()` sets `RowGroupWriter.Buffered = true` and supports `RowGroupWriter.Column(int i)` in any column order and across interleaved batches; `AppendRowGroup()` writes columns sequentially via `NextColumn()`. `RowGroupWriter.TotalBytesWritten` and `TotalCompressedBytes` report live and finalized column byte metrics. Neither reader nor writer paths promise bounded-memory streaming. Call `Close()` to observe write and flush failures. Managed schema and finalized writer-metadata snapshots survive writer disposal.

### Logical types and encryption

`Date`, `DateOnly`, and `DateTime` (plus nullable counterparts) are supported for `DATE` columns across logical column and row/tuple readers and writers (`Date` is the default `LogicalTypeFactory` mapping unless `DateAsDateOnly = true`). `string` and `byte[]` are supported for `UTF8`, `JSON`, `ENUM`, and `BSON` columns, and `LogicalTypeFactory`, `LogicalWriteConverterFactory`, and `LogicalReadConverterFactory` can be subclassed to customize type mappings (including `ByteArray` and `FixedLenByteArray` physical targets in `Column.CreateSchemaNode` and `LogicalColumnWriter<TElement>.WriteBatch`) and value conversion delegates. Nanosecond wrappers (`DateTimeNanos`, `TimeSpanNanos`) preserve exact values without implicit `DateTime`/`TimeSpan` truncation. Decimal precision is limited to 29 digits (`scale <= min(precision, 28)`); rescaling truncates toward zero, and opt-in `EnableStoreDecimalAsInteger()` stores precision `1..9` as `INT32` and `10..18` as `INT64`. `Float16` (`Half`) and optional `Null` (`LogicalType.Null()`) follow ParquetSharp's mappings, while `IntervalLogicalType` maps directly to 12-byte `byte[]` in default logical and row/tuple APIs. `Int96` (`PhysicalType.Int96`) is supported for physical column reads and writes and is coerced to `TimestampArray` by `Arrow.FileReader` according to `CoerceInt96TimestampUnit`. `LogicalType.Variant()` and `VariantLogicalType` match ParquetSharp's Variant logical type API, and `VariantValue` plus `RowGroupWriter.WriteVariant` / `RowGroupReader.ReadVariant` provide JSON conversion and automatic shredding/unshredding in addition to direct leaf-column access. `ParquetCipher.AesGcmV1` supports 128-bit and 256-bit keys with explicit keys or KMS internal key material (`PKMT1`). External sidecars, master-key rotation, 192-bit keys, and `AesGcmCtrV1` are unsupported.

## Building

### Build prerequisites

Use the released .NET 11 SDK selected by [global.json](global.json), which allows newer stable patch releases within the configured feature band, along with the pinned Rust toolchain and cbindgen version. Install the .NET 8, .NET 10, and .NET 11 runtimes to run all tests and examples. Windows binding generation requires a Visual Studio C++ toolchain and Windows SDK. Managed code uses explicit usings.

### Windows

From the repository root:

```powershell
.\build_windows.ps1 verify
.\build_windows.ps1 build
.\build_windows.ps1 test
```

The build scripts generate or verify bindings and copy the native release library to managed outputs. Use `generate` to refresh the committed C header and P/Invoke declarations.

Native output is under `rust\target\x86_64-pc-windows-msvc\release`.

### Linux

Linux builds require a C compiler, Clang, and binutils in addition to the pinned tools. Ubuntu under WSL2 can build and run the Linux library. CI builds on Ubuntu 22.04.

```sh
bash ./build_unix.sh verify
bash ./build_unix.sh build
bash ./build_unix.sh test
```

From Windows PowerShell, run the Linux build in the current checkout through WSL:

```powershell
wsl --cd "$PWD" bash ./build_unix.sh test
```

Native output is under `rust/target/x86_64-unknown-linux-gnu/release`. macOS scripts remain development-only.

### Packaging

Both Windows x64 and Linux x64 native assets are required. First stage Linux from Ubuntu or WSL:

```sh
bash ./build_unix.sh stage
```

Then create and check the combined package from the same checkout on Windows:

```powershell
.\build_windows.ps1 pack
.\test_package.ps1
```

With the Windows asset already staged, Linux can also assemble and check the package. PowerShell 7 is required for these package scripts:

```sh
bash ./build_unix.sh pack
pwsh -NoProfile -File ./test_package.ps1
```

Packages are written under `artifacts\packages`. They include Windows x64 and Linux x64 native assets, .NET 8/10/11 assemblies, and third-party notices. Managed portable symbols are supplied in the companion `.snupkg`; native Windows PDBs remain in the native build/staging output and CI native artifacts because nuget.org's symbol server does not accept them. The package check reads the default package ID and version from the project; use `-PackagePath <nupkg>` to check a different package and its companion `.snupkg`. The [CI workflow](.github/workflows/build.yml) builds and tests native and managed assets on both platforms on pull requests, and assembles and checks package consumers on `main` pushes and manual runs. Publishing to nuget.org is a separate, manual opt-in after those checks pass.

The package bundles the native library and compression codecs; no separate native installation is needed on supported platforms. Consumer applications can use self-contained publishing to bundle .NET.

### Publishing and GitHub Releases

Run **Build and package** from the repository's **Actions** tab using **Run workflow**. Select `main` and enable `publish_release`. This option defaults to disabled. The `release` job runs only for a manual invocation on `main`, after the native, managed, packaging, and Windows/Linux package-consumption checks pass.

The workflow follows the Parquet.Net release pattern: publish the validated package and managed symbols to nuget.org first, then use `softprops/action-gh-release@v2` to create a GitHub Release for stable versions. Prerelease versions publish to NuGet only. Duplicate NuGet versions are skipped so a failed GitHub Release step can be retried.

The package version is read from its `.nuspec` and carried in `version.txt` alongside the validated package artifacts. The first heading in [release notes](docs/release-notes.md) must match that version. Its section is exported as `release-notes.md` and used as the GitHub Release body, following Parquet.Net's curated-note flow.

GitHub tags and release titles use the package version directly, starting with `0.1.0`; new tags target the exact commit tested by the workflow run. The release includes the `.nupkg` and companion `.snupkg`. Previously uploaded release assets are kept intact.

GitHub automatically supplies source ZIP and tar.gz downloads. The `.nupkg` contains the Windows x64 and Linux x64 native libraries; the `.snupkg` contains managed portable symbols. Native Windows PDBs remain in the native CI artifacts.

Configure the GitHub `release` environment with required reviewers to require approval before publishing. Set the `NUGET_USER` repository variable to your nuget.org profile name and configure NuGet Trusted Publishing for the `PackageTest.a74c9e2b` package, this repository, `build.yml`, and the `release` environment. Update any existing Trusted Publishing policy that still names the previous `nuget` environment.

The release job uses NuGet Trusted Publishing and the workflow's `GITHUB_TOKEN`, with `id-token: write` and `contents: write` limited to that job. No stored NuGet API key or personal access token is required. Published package versions are immutable: increment `VersionPrefix` in `csharp\ParquetSharpRust.csproj` and add a matching entry at the top of the release notes for each stable release.

## License

ParquetSharpRust is licensed under the [Apache License 2.0](LICENSE.txt). Third-party dependencies retain their own licenses; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
