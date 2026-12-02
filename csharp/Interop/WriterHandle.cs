using System;
using System.Runtime.InteropServices;
using System.Text;
using ParquetSharpRust.IO;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust.Interop;

internal sealed unsafe class WriterHandle : SafeHandle
{
    private WriterHandle(NativeManagedOutputStream output) : base(IntPtr.Zero, true)
    {
        _output = output;
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    internal static WriterHandle Create(Column[] columns, byte[][] names, WriterProperties properties,
        NativeManagedOutputStream output, SchemaDescriptor schema)
    {
        var result = new WriterHandle(output);
        var pins = new GCHandle[checked(columns.Length + properties.Columns.Count * 2)];
        try
        {
            var encryption = properties.FileEncryptionProperties;
            using var encryptionScope = new EncryptionInterop(encryption);
            var definitions = new PsrColumn[columns.Length];
            for (var index = 0; index < columns.Length; ++index)
            {
                var descriptor = schema.Column(index);
                pins[index] = GCHandle.Alloc(names[index], GCHandleType.Pinned);
                definitions[index] = new PsrColumn
                {
                    name = (byte*)pins[index].AddrOfPinnedObject(),
                    name_length = (nuint)names[index].Length,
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
                    }
                };
            }
            void* nativeHandle = null;
            sbyte* error = null;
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
            var createdBy = new UTF8Encoding(false, true).GetBytes(properties.CreatedBy);
            var schemaJson = schema.RequiresSchemaJson ? schema.ToJson() : null;
            var defaultEncoding = properties.DefaultEncoding == Encoding.Unknown
                ? Encoding.Plain
                : properties.DefaultEncoding;
            var columnOptions = new PsrColumnOptions[properties.Columns.Count];
            var columnEncodings = new PsrColumnEncoding[properties.Columns.Count];
            var sorting = properties.SortingColumns();
            var sortingColumns = new PsrSortingColumn[sorting.Length];
            for (var index = 0; index < sorting.Length; ++index)
            {
                if (sorting[index].ColumnIndex >= columns.Length)
                    throw new ArgumentOutOfRangeException(nameof(properties), "A sorting column index is outside the writer schema.");
                sortingColumns[index] = new PsrSortingColumn
                {
                    column_index = sorting[index].ColumnIndex,
                    descending = sorting[index].IsDescending ? (byte)1 : (byte)0,
                    nulls_first = sorting[index].NullsFirst ? (byte)1 : (byte)0
                };
            }
            var optionIndex = 0;
            foreach (var entry in properties.Columns)
            {
                var path = new UTF8Encoding(false, true).GetBytes(entry.Key);
                var optionPinIndex = columns.Length + optionIndex;
                var encodingPinIndex = columns.Length + properties.Columns.Count + optionIndex;
                pins[optionPinIndex] = GCHandle.Alloc(path, GCHandleType.Pinned);
                pins[encodingPinIndex] = GCHandle.Alloc(path, GCHandleType.Pinned);
                columnOptions[optionIndex++] = new PsrColumnOptions
                {
                    path = (byte*)pins[optionPinIndex].AddrOfPinnedObject(),
                    path_length = (nuint)path.Length,
                    compression = entry.Value.Codec.HasValue ? (uint)entry.Value.Codec.Value : uint.MaxValue,
                    compression_level = entry.Value.Level ?? int.MinValue,
                    dictionary = entry.Value.Dictionary switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                    statistics = entry.Value.Statistics switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                    write_page_index = entry.Value.PageIndex switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                    bloom_filter = entry.Value.BloomFilter switch { true => (byte)2, false => (byte)1, null => (byte)0 },
                    bloom_filter_fpp = entry.Value.BloomFilterFpp ?? 0.0,
                    bloom_filter_ndv = entry.Value.BloomFilterNdv ?? 0UL
                };
                columnEncodings[optionIndex - 1] = new PsrColumnEncoding
                {
                    path = (byte*)pins[encodingPinIndex].AddrOfPinnedObject(),
                    path_length = (nuint)path.Length,
                    encoding = (uint)(entry.Value.Encoding ?? defaultEncoding)
                };
            }
            fixed (PsrColumn* definitionsPointer = definitions)
            fixed (PsrColumnOptions* columnOptionsPointer = columnOptions)
            fixed (PsrColumnEncoding* columnEncodingsPointer = columnEncodings)
            fixed (PsrSortingColumn* sortingColumnsPointer = sortingColumns)
            fixed (byte* createdByPointer = createdBy)
            fixed (byte* schemaJsonPointer = schemaJson)
            {
                definitions[0].schema_json = schemaJsonPointer;
                definitions[0].schema_json_length = schemaJson == null ? 0 : (nuint)schemaJson.Length;
                var encryptionOptions = encryptionScope.Encryption;
                var encryptionOptionsPointer = encryption == null ? null : &encryptionOptions;
                var callback = (delegate* unmanaged[Cdecl]<void*, byte*, nuint, int>)
                    Marshal.GetFunctionPointerForDelegate(output.Callback);
                var status = Methods.psr_writer_create_with_encryption_options(
                    definitionsPointer, (nuint)definitions.Length, &options, createdByPointer, (nuint)createdBy.Length,
                    columnOptionsPointer, (nuint)columnOptions.Length,
                    (uint)defaultEncoding, columnEncodingsPointer, (nuint)columnEncodings.Length,
                    properties.WritePageIndex ? (byte)1 : (byte)0,
                    sortingColumnsPointer, (nuint)sortingColumns.Length,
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
            foreach (var pin in pins)
            {
                if (pin.IsAllocated)
                {
                    pin.Free();
                }
            }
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
