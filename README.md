# ParquetSharpRust

[![Build and package](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml/badge.svg)](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml)

## Introduction

**ParquetSharpRust** is an independent .NET library for reading and writing Apache [Parquet](https://parquet.apache.org/) files.

ParquetSharpRust connects C# to the Rust [`parquet` crate](https://crates.io/crates/parquet) through a native FFI (Foreign Function Interface) layer. It offers [ParquetSharp](https://github.com/G-Research/ParquetSharp)-style APIs backed by Rust rather than Apache Parquet C++.

The current API includes typed column reads and writes, schema and metadata inspection, explicit nested LIST/MAP schemas, non-shredded and shredded Variant columns, flat row-object and tuple mapping, a flat Arrow record-batch/table bridge, and AES-GCM encryption with explicit keys or caller-supplied KMS clients. Coverage varies across these APIs; see the [API reference](docs/api) and [planned support](#planned-support). ParquetSharpRust is independently developed. It is not an official ParquetSharp backend. Migration requires reviewing the documented API differences.

Supported platforms:

| Chip | Linux | Windows | macOS |
|:---|:---:|:---:|:---:|
| x64 | ✓ | ✓ | ✗ |
| arm64 | ✗ | ✗ | ✗ |

Managed assets target **.NET 8, .NET 10, and .NET 11**. Support for additional platforms and architectures is planned for future releases.

## Why a new Parquet library?

ParquetSharp and Parquet.Net already serve .NET users. This project brings the Rust Parquet backend to .NET while keeping a familiar ParquetSharp-style API.

Rust's growing use in data infrastructure, including projects such as [Apache DataFusion](https://datafusion.apache.org/) and [Polars](https://docs.pola.rs/), makes it a strong long-term foundation for this library. ParquetSharpRust makes the Rust Parquet engine accessible from .NET.

The Rust Parquet crate has useful building blocks: [typed column writers](https://docs.rs/parquet/60.0.0/parquet/column/writer/index.html), [row selection and filtering](https://docs.rs/parquet/60.0.0/parquet/arrow/arrow_reader/index.html), and a [push decoder](https://docs.rs/parquet/60.0.0/parquet/arrow/push_decoder/index.html) that accepts caller-supplied data. These offer ways to control encoding, decoding, and I/O without building a complete query engine.

Features also reach different implementations at different times. Some examples that make the Rust backend interesting:

- **FLOAT16:** the [Parquet implementation-status table](https://parquet.apache.org/docs/file-format/implementationstatus/#logical-types) records support in Rust 49.0.0 (November 2023), ahead of Arrow C++ 15.0.0 (January 2024).
- **ALP floating-point encoding:** the [Rust 60.0.0 release](https://arrow.apache.org/blog/2026/09/29/arrow-rs-60.0.0/) identifies the Rust Parquet implementation as the first to support it.
- **Variant and reader controls:** [Rust 57.0.0](https://arrow.apache.org/blog/2025/10/30/arrow-rs-57.0.0/) added normal and shredded Variant read/write support; 60.0.0 added public page-index decoders and APIs for supplying external or cached indexes.

These upstream capabilities underpin the roadmap for expanding ParquetSharpRust's .NET APIs. The [API reference](docs/api) tracks current implementation coverage.

Rust's ownership model and automatic cleanup manage native resource lifetimes. ParquetSharpRust exposes native resources through disposable .NET objects. Dispose readers and writers, and call `Close()` to observe write and flush failures.

Corrections to the documentation, comparisons, and implementation are welcome, along with fixes and reproducible reports of discrepancies.

## Quickstart

The examples below use the NuGet package and do not require a source checkout or Rust toolchain.

The following examples write and then read a Parquet file with three columns representing a timeseries of object-value pairs. They use the low-level API for native .NET types. A bounded [Arrow integration API](docs/api/Arrow/README.md) is also available.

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

See the [API reference](docs/api) and [major differences from ParquetSharp](#major-differences-from-parquetsharp). Type-specific pages cover [Arrow](docs/api/Arrow/README.md), [encryption](docs/api/Encryption), [I/O](docs/api/IO), [row-oriented APIs](docs/api/RowOriented), and [schemas](docs/api/Schema).

API tables compare against ParquetSharp **25.0.1**. ✓ marks implemented APIs. ✗ marks absent or unimplemented APIs, including placeholders that throw `NotImplementedException`. See [Major Differences from ParquetSharp](#major-differences-from-parquetsharp) for behavioral details.

## Performance

The [benchmark report](docs/benchmarks.md) compares timeseries, decimal, and nullable string/binary writing against ParquetSharp and Parquet.Net. It includes settings, measurements, and historical-default caveats.

Recorded results for **100,000 rows, Snappy, Windows x64 under Hyper-V, and .NET 10.0.13**. The full adaptive BenchmarkDotNet run used ParquetSharp 25.0.1, Parquet.Net 6.1.0, and Rust parquet 60.0.0. Lower values are better.

| Workload | ParquetSharpRust (ms) | ParquetSharp (ms) | Parquet.Net (ms) |
|---|---:|---:|---:|
| Float/time-series | 6.740 | 8.946 | 3.501 |
| Decimal | 11.580 | 17.416 | 19.464 |
| Nullable string/binary | 15.138 | 12.346 | 12.728 |

These are historical results, not a fresh run of the current code. Rust used explicit dictionary-disabled settings for float/decimal and enabled dictionaries for string/binary. These choices match today's type-based dictionary policy. ParquetSharp retained enabled dictionaries. Parquet.Net used different page-format, sizing, and decimal-width settings. This is an application-level comparison, not a fully format-matched comparison.

Run the benchmark project from the repository root:

```powershell
dotnet run --configuration Release --framework net10.0 --project csharp.benchmark\ParquetSharpRust.Benchmark.csproj -- --filter '*Write.*'
```

Benchmark your own workloads. Encoding, compression, and temporary-file staging affect results. The table above shows measured performance for the documented workloads and configuration.

<a name="known-limitations"></a>

## Planned Support

Support for additional platforms and architectures is planned for future releases, including ARM64, macOS, and Linux musl. Broader API coverage and minimum OS-version certification are also planned. These additions will be introduced as implementation and native-host validation are completed.

Current releases include Windows x64 and glibc-based Linux x64 native libraries with .NET 8, .NET 10, and .NET 11 managed assets. See the [API tables](docs/api) for current implementation status and areas for future API support.

## Major Differences from ParquetSharp

### Backend and API coverage

The backend is the Rust `parquet` crate, not Apache Parquet C++. Replace `using ParquetSharp;` with `using ParquetSharpRust;` only for supported APIs. Explicit schemas support required/optional groups, canonical three-level LIST/MAP values, and non-shredded or shredded Variant groups (`LogicalType.Variant()`). Flat class/struct rows and tuple arities 1–7 are supported.

### Writer defaults

Dictionaries default to enabled for string/binary and disabled for other types. Explicit builder settings override this policy. Only Data Page V2 is supported. Compression supports Uncompressed, Snappy, Gzip, and Zstd. Writer properties are independent snapshots. Encrypted output requires a uniform page-index policy.

### Buffering and ownership

Readers buffer input and materialize each requested column chunk. Unencrypted writers stage encoded column chunks in temporary files; encrypted writers buffer the active row group in memory. Neither path promises bounded-memory streaming. Call `Close()` to observe write and flush failures. Managed schema and finalized writer-metadata snapshots survive writer disposal.

### Logical types and encryption

Nanosecond wrappers preserve exact values without implicit DateTime/TimeSpan truncation. Decimal precision is limited to 29 digits; rescaling truncates toward zero. `Float16` (`Half`) and optional `Null` (`LogicalType.Null()`) follow ParquetSharp's mappings, while `IntervalLogicalType` maps directly to 12-byte `byte[]` in default logical and row/tuple APIs. `LogicalType.Variant()` and `VariantLogicalType` match ParquetSharp's Variant logical type API, and `VariantValue` plus `RowGroupWriter.WriteVariant` / `RowGroupReader.ReadVariant` provide JSON conversion and automatic shredding/unshredding in addition to direct leaf-column access. AES-GCM V1 supports explicit keys and KMS internal key material. External sidecars, master-key rotation, and AES-GCM-CTR are unsupported.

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

Packages are written under `artifacts\packages`. They include Windows x64 and Linux x64 native assets, .NET 8/10/11 assemblies, and third-party notices. Managed portable symbols are supplied in the companion `.snupkg`; native Windows PDBs remain in the native build/staging output and CI native artifacts because nuget.org's symbol server does not accept them. The package check reads the default package ID and version from the project; use `-PackagePath <nupkg>` to check a different package and its companion `.snupkg`. The [CI workflow](.github/workflows/build.yml) builds, tests, and checks package consumers on both platforms. Publishing to nuget.org is a separate, manual opt-in after those checks pass.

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
