using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using ParquetSharpRust.IO;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust.Interop;

internal sealed unsafe class WriterHandle : SafeHandle
{
    private const int MaxStackAllocBytes = 16 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private WriterHandle(NativeManagedOutputStream output) : base(IntPtr.Zero, true)
    {
        _output = output;
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    internal static WriterHandle Create(Column[] columns, WriterProperties properties,
        NativeManagedOutputStream output, SchemaDescriptor schema) =>
        Create(columns, null, properties, output, schema);

    internal static WriterHandle Create(Column[] columns, byte[][]? names, WriterProperties properties,
        NativeManagedOutputStream output, SchemaDescriptor schema)
    {
        _ = names;
        var result = new WriterHandle(output);
        byte[]? rentedArena = null;
        PsrColumn[]? rentedDefinitions = null;
        PsrColumnOptions[]? rentedColumnOptions = null;
        PsrColumnEncoding[]? rentedColumnEncodings = null;
        PsrSortingColumn[]? rentedSortingColumns = null;
        try
        {
            var sorting = properties.SortingColumns();
            var sortingCount = sorting.Length;
            for (var index = 0; index < sortingCount; ++index)
            {
                if (sorting[index].ColumnIndex >= columns.Length)
                    throw new ArgumentOutOfRangeException(nameof(properties), "A sorting column index is outside the writer schema.");
            }

            var encryption = properties.FileEncryptionProperties;
            using var encryptionScope = encryption == null ? null : new EncryptionInterop(encryption);

            var columnCount = columns.Length;
            var optionCount = properties.Columns.Count;
            var createdByByteCount = Utf8.GetByteCount(properties.CreatedBy.AsSpan());
            var schemaJson = schema.RequiresSchemaJson ? schema.ToJson() : null;
            var schemaJsonByteCount = schemaJson?.Length ?? 0;

            var totalUtf8Bytes = checked(createdByByteCount + schemaJsonByteCount);
            for (var index = 0; index < columnCount; ++index)
            {
                totalUtf8Bytes = checked(totalUtf8Bytes + Utf8.GetByteCount(columns[index].Name.AsSpan()));
            }
            foreach (var entry in properties.Columns)
            {
                totalUtf8Bytes = checked(totalUtf8Bytes + Utf8.GetByteCount(entry.Key.AsSpan()));
            }

            Span<byte> arena = totalUtf8Bytes <= MaxStackAllocBytes
                ? stackalloc byte[Math.Max(1, totalUtf8Bytes)]
                : (rentedArena = ArrayPool<byte>.Shared.Rent(totalUtf8Bytes)).AsSpan(0, totalUtf8Bytes);

            Span<PsrColumn> definitions = columnCount * sizeof(PsrColumn) <= MaxStackAllocBytes
                ? stackalloc PsrColumn[columnCount]
                : (rentedDefinitions = ArrayPool<PsrColumn>.Shared.Rent(columnCount)).AsSpan(0, columnCount);

            Span<PsrColumnOptions> columnOptions = optionCount == 0
                ? Span<PsrColumnOptions>.Empty
                : optionCount * sizeof(PsrColumnOptions) <= MaxStackAllocBytes
                    ? stackalloc PsrColumnOptions[optionCount]
                    : (rentedColumnOptions = ArrayPool<PsrColumnOptions>.Shared.Rent(optionCount)).AsSpan(0, optionCount);

            Span<PsrColumnEncoding> columnEncodings = optionCount == 0
                ? Span<PsrColumnEncoding>.Empty
                : optionCount * sizeof(PsrColumnEncoding) <= MaxStackAllocBytes
                    ? stackalloc PsrColumnEncoding[optionCount]
                    : (rentedColumnEncodings = ArrayPool<PsrColumnEncoding>.Shared.Rent(optionCount)).AsSpan(0, optionCount);

            Span<PsrSortingColumn> sortingColumns = sortingCount == 0
                ? Span<PsrSortingColumn>.Empty
                : sortingCount * sizeof(PsrSortingColumn) <= MaxStackAllocBytes
                    ? stackalloc PsrSortingColumn[sortingCount]
                    : (rentedSortingColumns = ArrayPool<PsrSortingColumn>.Shared.Rent(sortingCount)).AsSpan(0, sortingCount);

            for (var index = 0; index < sortingCount; ++index)
            {
                sortingColumns[index] = new PsrSortingColumn
                {
                    column_index = sorting[index].ColumnIndex,
                    descending = sorting[index].IsDescending ? (byte)1 : (byte)0,
                    nulls_first = sorting[index].NullsFirst ? (byte)1 : (byte)0
                };
            }

            var options = new PsrOptions
            {
                compression = (uint)properties.Codec,
                compression_level = properties.Level ?? int.MinValue,
                dictionary = properties.DefaultDictionaryEnabled switch { true => (byte)1, false => (byte)0, null => (byte)2 },
                statistics = properties.DefaultStatisticsEnabled ? (byte)1 : (byte)0,
                page_checksum = properties.PageChecksumEnabled ? (byte)1 : (byte)0,
                bloom_filter_enabled = properties.DefaultBloomFilterEnabled ? (byte)1 : (byte)0,
                size_statistics_level = (byte)properties.SizeStatisticsLevel,
                page_size = (ulong)properties.DataPageSize,
                dictionary_size = (ulong)properties.DictionaryPagesizeLimit,
                batch_size = (ulong)properties.WriteBatchSize,
                row_group_length = (ulong)properties.MaxRowGroupLength,
                max_statistics_size = properties.DefaultMaxStatisticsSize,
                writer_version = (uint)properties.Version,
                bloom_filter_fpp = properties.DefaultBloomFilterFpp,
                bloom_filter_ndv = properties.DefaultBloomFilterNdv ?? 0UL
            };

            var defaultEncoding = properties.DefaultEncoding == Encoding.Unknown
                ? Encoding.Plain
                : properties.DefaultEncoding;

            void* nativeHandle = null;
            sbyte* error = null;

            fixed (byte* arenaPtr = arena)
            fixed (PsrColumn* definitionsPointer = definitions)
            fixed (PsrColumnOptions* columnOptionsPointer = columnOptions)
            fixed (PsrColumnEncoding* columnEncodingsPointer = columnEncodings)
            fixed (PsrSortingColumn* sortingColumnsPointer = sortingColumns)
            {
                var offset = 0;

                var createdByPointer = arenaPtr + offset;
                if (createdByByteCount > 0)
                {
                    offset += Utf8.GetBytes(properties.CreatedBy.AsSpan(), arena.Slice(offset, createdByByteCount));
                }

                byte* schemaJsonPointer = null;
                if (schemaJson != null && schemaJsonByteCount > 0)
                {
                    schemaJsonPointer = arenaPtr + offset;
                    schemaJson.AsSpan().CopyTo(arena.Slice(offset, schemaJsonByteCount));
                    offset += schemaJsonByteCount;
                }

                for (var index = 0; index < columnCount; ++index)
                {
                    var descriptor = schema.Column(index);
                    var nameSpan = columns[index].Name.AsSpan();
                    var namePointer = arenaPtr + offset;
                    var nameByteCount = nameSpan.IsEmpty ? 0 : Utf8.GetBytes(nameSpan, arena.Slice(offset));
                    offset += nameByteCount;

                    definitions[index] = new PsrColumn
                    {
                        name = namePointer,
                        name_length = (nuint)nameByteCount,
                        nullable = descriptor.Nullable ? (byte)1 : (byte)0,
                        field_id = columns[index].FieldId,
                        data_type = new PsrType
                        {
                            physical = descriptor.Physical,
                            logical = descriptor.Logical,
                            length = descriptor.Length,
                            precision = descriptor.Precision,
                            scale = descriptor.Scale,
                            bit_width = descriptor.BitWidth,
                            signed_ = descriptor.Signed ? (byte)1 : (byte)0,
                            unit = descriptor.Logical == 15
                                ? (uint)descriptor.Algorithm
                                : descriptor.Unit switch
                                {
                                    TimeUnit.Micros => 1u,
                                    TimeUnit.Nanos => 2u,
                                    _ => 0u
                                },
                            adjusted = descriptor.Adjusted ? (byte)1 : (byte)0
                        },
                        schema_json = index == 0 ? schemaJsonPointer : null,
                        schema_json_length = index == 0 ? (nuint)schemaJsonByteCount : 0
                    };
                }

                var optionIndex = 0;
                foreach (var entry in properties.Columns)
                {
                    var pathSpan = entry.Key.AsSpan();
                    var pathPointer = arenaPtr + offset;
                    var pathByteCount = pathSpan.IsEmpty ? 0 : Utf8.GetBytes(pathSpan, arena.Slice(offset));
                    offset += pathByteCount;

                    columnOptions[optionIndex] = new PsrColumnOptions
                    {
                        path = pathPointer,
                        path_length = (nuint)pathByteCount,
                        compression = entry.Value.Codec.HasValue ? (uint)entry.Value.Codec.Value : uint.MaxValue,
                        compression_level = entry.Value.Level ?? int.MinValue,
                        dictionary = entry.Value.Dictionary switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                        statistics = entry.Value.Statistics switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                        write_page_index = entry.Value.PageIndex switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                        bloom_filter = entry.Value.BloomFilter switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                        bloom_filter_fpp = entry.Value.BloomFilterFpp ?? 0.0,
                        bloom_filter_ndv = entry.Value.BloomFilterNdv ?? 0UL
                    };
                    columnEncodings[optionIndex] = new PsrColumnEncoding
                    {
                        path = pathPointer,
                        path_length = (nuint)pathByteCount,
                        encoding = (uint)(entry.Value.Encoding ?? defaultEncoding)
                    };
                    ++optionIndex;
                }

                PsrEncryptionOptions encryptionOptions = default;
                PsrEncryptionOptions* encryptionOptionsPointer = null;
                if (encryptionScope != null)
                {
                    encryptionOptions = encryptionScope.Encryption;
                    encryptionOptionsPointer = &encryptionOptions;
                }

                var callback = (delegate* unmanaged[Cdecl]<void*, byte*, nuint, int>)
                    Marshal.GetFunctionPointerForDelegate(output.Callback);
                var status = Methods.psr_writer_create_with_encryption_options(
                    definitionsPointer, (nuint)columnCount, &options, createdByPointer, (nuint)createdByByteCount,
                    columnOptionsPointer, (nuint)optionCount,
                    (uint)defaultEncoding, columnEncodingsPointer, (nuint)optionCount,
                    properties.WritePageIndex ? (byte)1 : (byte)0,
                    sortingColumnsPointer, (nuint)sortingCount,
                    encryptionOptionsPointer,
                    null, callback, &nativeHandle, &error);
                ParquetSharpRustTelemetry.RecordFfiCall();
                result.SetHandle((IntPtr)nativeHandle);
                NativeException.Check(status, error, output, "Create writer");
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
        finally
        {
            if (rentedArena != null) ArrayPool<byte>.Shared.Return(rentedArena);
            if (rentedDefinitions != null) ArrayPool<PsrColumn>.Shared.Return(rentedDefinitions);
            if (rentedColumnOptions != null) ArrayPool<PsrColumnOptions>.Shared.Return(rentedColumnOptions);
            if (rentedColumnEncodings != null) ArrayPool<PsrColumnEncoding>.Shared.Return(rentedColumnEncodings);
            if (rentedSortingColumns != null) ArrayPool<PsrSortingColumn>.Shared.Return(rentedSortingColumns);
            GC.KeepAlive(output.Callback);
            GC.KeepAlive(output);
        }
    }

    protected override bool ReleaseHandle()
    {
        _memoryPressure.ReleaseAll();
        Methods.psr_writer_free((void*)handle);
        GC.KeepAlive(_output.Callback);
        GC.KeepAlive(_output);
        return true;
    }

    internal long RegisteredMemoryPressureBytes => _memoryPressure.RegisteredMemoryPressureBytes;

    internal long CurrentRowGroupMemoryPressureBytes => _memoryPressure.CurrentRowGroupBytes;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void RecordRowGroupBytes(long bytes) => _memoryPressure.RecordBytes(bytes);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void ResetRowGroupBytes() => _memoryPressure.ResetRowGroup();

    internal void ReleaseMemoryPressure() => _memoryPressure.ReleaseAll();

    private readonly NativeManagedOutputStream _output;
    private NativeMemoryPressure _memoryPressure;
}
