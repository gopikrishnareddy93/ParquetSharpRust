using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: GeneratedCode("ClangSharp", "23.1.5.0")]
[assembly: DisableRuntimeMarshalling]

namespace ParquetSharpRust.Interop.Generated
{
    internal partial struct PsrType
    {
        [NativeTypeName("uint32_t")]
        public uint physical;

        [NativeTypeName("uint32_t")]
        public uint logical;

        [NativeTypeName("int32_t")]
        public int length;

        [NativeTypeName("int32_t")]
        public int precision;

        [NativeTypeName("int32_t")]
        public int scale;

        [NativeTypeName("int32_t")]
        public int bit_width;

        [NativeTypeName("uint8_t")]
        public byte signed_;

        [NativeTypeName("uint32_t")]
        public uint unit;

        [NativeTypeName("uint8_t")]
        public byte adjusted;
    }

    internal unsafe partial struct PsrColumn
    {
        [NativeTypeName("const uint8_t *")]
        public byte* name;

        [NativeTypeName("size_t")]
        public nuint name_length;

        [NativeTypeName("uint8_t")]
        public byte nullable;

        [NativeTypeName("int32_t")]
        public int field_id;

        [NativeTypeName("struct PsrType")]
        public PsrType data_type;

        [NativeTypeName("const uint8_t *")]
        public byte* schema_json;

        [NativeTypeName("size_t")]
        public nuint schema_json_length;
    }

    internal partial struct PsrOptions
    {
        [NativeTypeName("uint32_t")]
        public uint compression;

        [NativeTypeName("int32_t")]
        public int compression_level;

        [NativeTypeName("uint8_t")]
        public byte dictionary;

        [NativeTypeName("uint8_t")]
        public byte statistics;

        [NativeTypeName("uint8_t")]
        public byte page_checksum;

        [NativeTypeName("uint8_t")]
        public byte bloom_filter_enabled;

        [NativeTypeName("uint8_t")]
        public byte size_statistics_level;

        [NativeTypeName("uint64_t")]
        public ulong page_size;

        [NativeTypeName("uint64_t")]
        public ulong dictionary_size;

        [NativeTypeName("uint64_t")]
        public ulong batch_size;

        [NativeTypeName("uint64_t")]
        public ulong row_group_length;

        [NativeTypeName("uint64_t")]
        public ulong max_statistics_size;

        [NativeTypeName("uint32_t")]
        public uint writer_version;

        public double bloom_filter_fpp;

        [NativeTypeName("uint64_t")]
        public ulong bloom_filter_ndv;
    }

    internal unsafe partial struct PsrColumnOptions
    {
        [NativeTypeName("const uint8_t *")]
        public byte* path;

        [NativeTypeName("size_t")]
        public nuint path_length;

        [NativeTypeName("uint32_t")]
        public uint compression;

        [NativeTypeName("int32_t")]
        public int compression_level;

        [NativeTypeName("uint8_t")]
        public byte dictionary;

        [NativeTypeName("uint8_t")]
        public byte statistics;

        [NativeTypeName("uint8_t")]
        public byte write_page_index;

        [NativeTypeName("uint8_t")]
        public byte bloom_filter;

        public double bloom_filter_fpp;

        [NativeTypeName("uint64_t")]
        public ulong bloom_filter_ndv;
    }

    internal unsafe partial struct PsrColumnEncoding
    {
        [NativeTypeName("const uint8_t *")]
        public byte* path;

        [NativeTypeName("size_t")]
        public nuint path_length;

        [NativeTypeName("uint32_t")]
        public uint encoding;
    }

    internal partial struct PsrSortingColumn
    {
        [NativeTypeName("int32_t")]
        public int column_index;

        [NativeTypeName("uint8_t")]
        public byte descending;

        [NativeTypeName("uint8_t")]
        public byte nulls_first;
    }

    internal unsafe partial struct PsrColumnKey
    {
        [NativeTypeName("const uint8_t *")]
        public byte* path;

        [NativeTypeName("size_t")]
        public nuint path_length;

        [NativeTypeName("const uint8_t *")]
        public byte* key;

        [NativeTypeName("size_t")]
        public nuint key_length;

        [NativeTypeName("const uint8_t *")]
        public byte* metadata;

        [NativeTypeName("size_t")]
        public nuint metadata_length;
    }

    internal unsafe partial struct PsrEncryptionOptions
    {
        [NativeTypeName("const uint8_t *")]
        public byte* footer_key;

        [NativeTypeName("size_t")]
        public nuint footer_key_length;

        [NativeTypeName("const uint8_t *")]
        public byte* aad_prefix;

        [NativeTypeName("size_t")]
        public nuint aad_prefix_length;

        [NativeTypeName("uint8_t")]
        public byte plaintext_footer;

        [NativeTypeName("uint8_t")]
        public byte store_aad_prefix;

        [NativeTypeName("const uint8_t *")]
        public byte* footer_key_metadata;

        [NativeTypeName("size_t")]
        public nuint footer_key_metadata_length;

        [NativeTypeName("const struct PsrColumnKey *")]
        public PsrColumnKey* columns;

        [NativeTypeName("size_t")]
        public nuint column_count;
    }

    internal unsafe partial struct PsrDecryptionOptions
    {
        [NativeTypeName("const uint8_t *")]
        public byte* footer_key;

        [NativeTypeName("size_t")]
        public nuint footer_key_length;

        [NativeTypeName("const uint8_t *")]
        public byte* aad_prefix;

        [NativeTypeName("size_t")]
        public nuint aad_prefix_length;

        [NativeTypeName("const struct PsrColumnKey *")]
        public PsrColumnKey* columns;

        [NativeTypeName("size_t")]
        public nuint column_count;

        [NativeTypeName("KeyRetrievalCallback")]
        public delegate* unmanaged[Cdecl]<void*, byte*, nuint, byte*, nuint, nuint*, int> key_retriever;

        public void* key_retriever_context;

        [NativeTypeName("uint8_t")]
        public byte check_footer_integrity;
    }

    internal static unsafe partial class Methods
    {
        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("uint32_t")]
        [SuppressGCTransition]
        public static partial uint psr_abi_version();

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int64_t")]
        [SuppressGCTransition]
        public static partial long psr_memory_bytes_allocated();

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int64_t")]
        [SuppressGCTransition]
        public static partial long psr_memory_max_bytes();

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        public static partial void psr_memory_reset_peak();

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_create([NativeTypeName("const struct PsrColumn *")] PsrColumn* columns, [NativeTypeName("size_t")] nuint count, [NativeTypeName("const struct PsrOptions *")] PsrOptions* options, [NativeTypeName("const uint8_t *")] byte* created_by, [NativeTypeName("size_t")] nuint created_by_length, void* context, [NativeTypeName("WriteCallback")] delegate* unmanaged[Cdecl]<void*, byte*, nuint, int> callback, void** handle, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_create_with_column_options([NativeTypeName("const struct PsrColumn *")] PsrColumn* columns, [NativeTypeName("size_t")] nuint count, [NativeTypeName("const struct PsrOptions *")] PsrOptions* options, [NativeTypeName("const uint8_t *")] byte* created_by, [NativeTypeName("size_t")] nuint created_by_length, [NativeTypeName("const struct PsrColumnOptions *")] PsrColumnOptions* column_options, [NativeTypeName("size_t")] nuint column_options_count, void* context, [NativeTypeName("WriteCallback")] delegate* unmanaged[Cdecl]<void*, byte*, nuint, int> callback, void** handle, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_create_with_encoding_options([NativeTypeName("const struct PsrColumn *")] PsrColumn* columns, [NativeTypeName("size_t")] nuint count, [NativeTypeName("const struct PsrOptions *")] PsrOptions* options, [NativeTypeName("const uint8_t *")] byte* created_by, [NativeTypeName("size_t")] nuint created_by_length, [NativeTypeName("const struct PsrColumnOptions *")] PsrColumnOptions* column_options, [NativeTypeName("size_t")] nuint column_options_count, [NativeTypeName("uint32_t")] uint default_encoding, [NativeTypeName("const struct PsrColumnEncoding *")] PsrColumnEncoding* column_encodings, [NativeTypeName("size_t")] nuint column_encoding_count, void* context, [NativeTypeName("WriteCallback")] delegate* unmanaged[Cdecl]<void*, byte*, nuint, int> callback, void** handle, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_create_with_advanced_options([NativeTypeName("const struct PsrColumn *")] PsrColumn* columns, [NativeTypeName("size_t")] nuint count, [NativeTypeName("const struct PsrOptions *")] PsrOptions* options, [NativeTypeName("const uint8_t *")] byte* created_by, [NativeTypeName("size_t")] nuint created_by_length, [NativeTypeName("const struct PsrColumnOptions *")] PsrColumnOptions* column_options, [NativeTypeName("size_t")] nuint column_options_count, [NativeTypeName("uint32_t")] uint default_encoding, [NativeTypeName("const struct PsrColumnEncoding *")] PsrColumnEncoding* column_encodings, [NativeTypeName("size_t")] nuint column_encoding_count, [NativeTypeName("uint8_t")] byte write_page_index, [NativeTypeName("const struct PsrSortingColumn *")] PsrSortingColumn* sorting_columns, [NativeTypeName("size_t")] nuint sorting_column_count, void* context, [NativeTypeName("WriteCallback")] delegate* unmanaged[Cdecl]<void*, byte*, nuint, int> callback, void** handle, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_create_with_encryption_options([NativeTypeName("const struct PsrColumn *")] PsrColumn* columns, [NativeTypeName("size_t")] nuint count, [NativeTypeName("const struct PsrOptions *")] PsrOptions* options, [NativeTypeName("const uint8_t *")] byte* created_by, [NativeTypeName("size_t")] nuint created_by_length, [NativeTypeName("const struct PsrColumnOptions *")] PsrColumnOptions* column_options, [NativeTypeName("size_t")] nuint column_options_count, [NativeTypeName("uint32_t")] uint default_encoding, [NativeTypeName("const struct PsrColumnEncoding *")] PsrColumnEncoding* column_encodings, [NativeTypeName("size_t")] nuint column_encoding_count, [NativeTypeName("uint8_t")] byte write_page_index, [NativeTypeName("const struct PsrSortingColumn *")] PsrSortingColumn* sorting_columns, [NativeTypeName("size_t")] nuint sorting_column_count, [NativeTypeName("const struct PsrEncryptionOptions *")] PsrEncryptionOptions* encryption_options, void* context, [NativeTypeName("WriteCallback")] delegate* unmanaged[Cdecl]<void*, byte*, nuint, int> callback, void** handle, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_write_arrow_column(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint32_t")] uint first_column_index, void* c_array, void* c_schema, [NativeTypeName("uint32_t *")] uint* out_leaf_count, [NativeTypeName("uint64_t *")] ulong* out_bytes_written, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        public static partial void psr_arrow_release(void* c_array, void* c_schema);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_read_arrow_batch(void* reader, [NativeTypeName("size_t")] nuint row_group_index, [NativeTypeName("size_t")] nuint row_offset, [NativeTypeName("size_t")] nuint max_rows, [NativeTypeName("const size_t *")] nuint* leaf_indices, [NativeTypeName("size_t")] nuint leaf_count, void* c_target_schema, void* out_array, void* out_schema, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_append_row_group(void* handle, [NativeTypeName("uint64_t *")] ulong* generation, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_next_column(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint32_t *")] uint* index, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_open_column(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint32_t")] uint index, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_row_group_metrics(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint8_t")] byte buffered, [NativeTypeName("uint64_t *")] ulong* bytes_written, [NativeTypeName("uint64_t *")] ulong* compressed_bytes, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        [SuppressGCTransition]
        public static partial int psr_writer_live_metrics(void* handle, [NativeTypeName("uint64_t *")] ulong* in_progress_rows, [NativeTypeName("uint64_t *")] ulong* estimated_in_progress_bytes, [NativeTypeName("uint64_t *")] ulong* estimated_memory_bytes, [NativeTypeName("uint64_t *")] ulong* total_rows_written, [NativeTypeName("uint64_t *")] ulong* row_groups_flushed, [NativeTypeName("uint64_t *")] ulong* total_uncompressed_bytes, [NativeTypeName("uint64_t *")] ulong* total_compressed_bytes, [NativeTypeName("uint64_t *")] ulong* peak_estimated_memory_bytes, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        [SuppressGCTransition]
        public static partial int psr_writer_row_group_live_metrics(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint64_t *")] ulong* in_progress_rows, [NativeTypeName("uint64_t *")] ulong* estimated_in_progress_bytes, [NativeTypeName("uint64_t *")] ulong* estimated_memory_bytes, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_close_column(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint32_t")] uint index, [NativeTypeName("uint64_t *")] ulong* bytes_written, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_close_row_group(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_write_batch(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint32_t")] uint index, [NativeTypeName("const uint8_t *")] byte* bytes, [NativeTypeName("size_t")] nuint byte_count, [NativeTypeName("size_t")] nuint count, [NativeTypeName("const int16_t *")] short* levels, [NativeTypeName("size_t")] nuint level_count, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_write_batch_levels(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("uint32_t")] uint index, [NativeTypeName("const uint8_t *")] byte* bytes, [NativeTypeName("size_t")] nuint byte_count, [NativeTypeName("size_t")] nuint count, [NativeTypeName("const int16_t *")] short* definitions, [NativeTypeName("const int16_t *")] short* repetitions, [NativeTypeName("size_t")] nuint level_count, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_metadata(void* handle, [NativeTypeName("const uint8_t *")] byte* key, [NativeTypeName("size_t")] nuint key_length, [NativeTypeName("const uint8_t *")] byte* value, [NativeTypeName("size_t")] nuint value_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_close(void* handle, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_close_with_metadata(void* handle, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        public static partial void psr_writer_free(void* handle);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        public static partial void psr_error_free([NativeTypeName("char *")] sbyte* error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_create_from_path([NativeTypeName("const uint8_t *")] byte* path, [NativeTypeName("size_t")] nuint path_length, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption, [NativeTypeName("uint32_t")] uint thrift_container_size_limit, [NativeTypeName("uint32_t")] uint thrift_string_size_limit, void** out_reader, [NativeTypeName("uint8_t **")] byte** out_metadata_ptr, [NativeTypeName("size_t *")] nuint* out_metadata_len, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_create_from_bytes([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption, [NativeTypeName("uint32_t")] uint thrift_container_size_limit, [NativeTypeName("uint32_t")] uint thrift_string_size_limit, void** out_reader, [NativeTypeName("uint8_t **")] byte** out_metadata_ptr, [NativeTypeName("size_t *")] nuint* out_metadata_len, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_create_from_callbacks(void* context, [NativeTypeName("ReadAtCallback")] delegate* unmanaged[Cdecl]<void*, ulong, byte*, nuint, nuint*, int> read_at, [NativeTypeName("uint64_t")] ulong file_length, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption, [NativeTypeName("uint32_t")] uint thrift_container_size_limit, [NativeTypeName("uint32_t")] uint thrift_string_size_limit, void** out_reader, [NativeTypeName("uint8_t **")] byte** out_metadata_ptr, [NativeTypeName("size_t *")] nuint* out_metadata_len, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        public static partial void psr_reader_free(void* reader);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_set_verify_checksums(void* reader, [NativeTypeName("uint8_t")] byte verify_checksums, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("uint32_t")]
        public static partial uint psr_reader_footer_size([NativeTypeName("const void *")] void* reader);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_handle_column_json(void* reader, [NativeTypeName("size_t")] nuint row_group_index, [NativeTypeName("size_t")] nuint column_index, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_handle_column_binary(void* reader, [NativeTypeName("size_t")] nuint row_group_index, [NativeTypeName("size_t")] nuint column_index, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("const uint8_t *")] byte* cancellation_flag, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_handle_variant(void* reader, [NativeTypeName("size_t")] nuint row_group_index, [NativeTypeName("const uint8_t *")] byte* column_path, [NativeTypeName("size_t")] nuint column_path_length, [NativeTypeName("int32_t")] int mode, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_handle_bloom_filter(void* reader, [NativeTypeName("size_t")] nuint row_group_index, [NativeTypeName("size_t")] nuint column_index, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_metadata_json([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_metadata_json_with_decryption([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption_options, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_column_json([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint column_index, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_column_json_with_decryption([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint column_index, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption_options, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_column_json_with_options([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint column_index, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption_options, [NativeTypeName("uint8_t")] byte verify_checksums, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_writer_write_variant(void* handle, [NativeTypeName("uint64_t")] ulong generation, [NativeTypeName("const uint8_t *")] byte* bytes, [NativeTypeName("size_t")] nuint byte_count, [NativeTypeName("uint32_t *")] uint* columns_written, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_variant([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint first_column_index, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_variant_with_decryption([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint first_column_index, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption_options, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_variant_with_options([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint first_column_index, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption_options, [NativeTypeName("uint8_t")] byte verify_checksums, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_variant_from_json([NativeTypeName("const uint8_t *")] byte* json, [NativeTypeName("size_t")] nuint json_length, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_variant_to_json([NativeTypeName("const uint8_t *")] byte* metadata, [NativeTypeName("size_t")] nuint metadata_length, [NativeTypeName("const uint8_t *")] byte* value, [NativeTypeName("size_t")] nuint value_length, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_variant_validate([NativeTypeName("const uint8_t *")] byte* metadata, [NativeTypeName("size_t")] nuint metadata_length, [NativeTypeName("const uint8_t *")] byte* value, [NativeTypeName("size_t")] nuint value_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_bloom_filter([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint column_index, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_reader_bloom_filter_with_decryption([NativeTypeName("const uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length, [NativeTypeName("uint32_t")] uint row_group_index, [NativeTypeName("uint32_t")] uint column_index, [NativeTypeName("const struct PsrDecryptionOptions *")] PsrDecryptionOptions* decryption_options, [NativeTypeName("uint8_t **")] byte** result, [NativeTypeName("size_t *")] nuint* result_length, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_bloom_filter_hash([NativeTypeName("const uint8_t *")] byte* value, [NativeTypeName("size_t")] nuint value_length, [NativeTypeName("uint64_t *")] ulong* hash, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_bloom_filter_find_hash([NativeTypeName("const uint8_t *")] byte* bitset, [NativeTypeName("size_t")] nuint bitset_length, [NativeTypeName("uint64_t")] ulong hash, [NativeTypeName("uint8_t *")] byte* found, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        [return: NativeTypeName("int32_t")]
        public static partial int psr_bloom_filter_check([NativeTypeName("const uint8_t *")] byte* bitset, [NativeTypeName("size_t")] nuint bitset_length, [NativeTypeName("const uint8_t *")] byte* value, [NativeTypeName("size_t")] nuint value_length, [NativeTypeName("uint8_t *")] byte* found, [NativeTypeName("char **")] sbyte** error);

        [LibraryImport("parquet_sharp_rust_ffi")]
        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
        public static partial void psr_reader_buffer_free([NativeTypeName("uint8_t *")] byte* data, [NativeTypeName("size_t")] nuint data_length);
    }

    /// <summary>Defines the type of a member as it was used in the native signature.</summary>
    [AttributeUsage(AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = false, Inherited = true)]
    [Conditional("DEBUG")]
    internal sealed partial class NativeTypeNameAttribute : Attribute
    {
        private readonly string _name;

        /// <summary>Initializes a new instance of the <see cref="NativeTypeNameAttribute" /> class.</summary>
        /// <param name="name">The name of the type that was used in the native signature.</param>
        public NativeTypeNameAttribute(string name)
        {
            _name = name;
        }

        /// <summary>Gets the name of the type that was used in the native signature.</summary>
        public string Name => _name;
    }

    /// <summary>Defines the annotation found in a native declaration.</summary>
    [AttributeUsage(AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true, Inherited = false)]
    [Conditional("DEBUG")]
    internal sealed partial class NativeAnnotationAttribute : Attribute
    {
        private readonly string _annotation;

        /// <summary>Initializes a new instance of the <see cref="NativeAnnotationAttribute" /> class.</summary>
        /// <param name="annotation">The annotation that was used in the native declaration.</param>
        public NativeAnnotationAttribute(string annotation)
        {
            _annotation = annotation;
        }

        /// <summary>Gets the annotation that was used in the native declaration.</summary>
        public string Annotation => _annotation;
    }
}
