using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace ParquetSharpRust.Test.Compatibility;

public sealed class TestNativeLayout
{
    [Fact]
    public void GeneratedStructsMatchTheVersioned64BitAbi()
    {
        Assert.Equal(8, IntPtr.Size);
        AssertLayout("PsrType", 36, "unit", 28);
        AssertLayout("PsrOptions", 80, "page_checksum", 10);
        AssertLayout("PsrOptions", 80, "bloom_filter_enabled", 11);
        AssertLayout("PsrOptions", 80, "size_statistics_level", 12);
        AssertLayout("PsrOptions", 80, "max_statistics_size", 48);
        AssertLayout("PsrOptions", 80, "writer_version", 56);
        AssertLayout("PsrOptions", 80, "bloom_filter_fpp", 64);
        AssertLayout("PsrOptions", 80, "bloom_filter_ndv", 72);
        AssertLayout("PsrColumn", 80, "data_type", 24);
        AssertLayout("PsrColumn", 80, "schema_json", 64);
        AssertLayout("PsrColumnOptions", 48, "dictionary", 24);
        AssertLayout("PsrColumnOptions", 48, "write_page_index", 26);
        AssertLayout("PsrColumnOptions", 48, "bloom_filter", 27);
        AssertLayout("PsrColumnOptions", 48, "bloom_filter_fpp", 32);
        AssertLayout("PsrColumnOptions", 48, "bloom_filter_ndv", 40);
        AssertLayout("PsrColumnEncoding", 24, "encoding", 16);
        AssertLayout("PsrSortingColumn", 8, "descending", 4);
        AssertLayout("PsrColumnKey", 48, "metadata_length", 40);
        AssertLayout("PsrEncryptionOptions", 72, "columns", 56);
        AssertLayout("PsrDecryptionOptions", 72, "check_footer_integrity", 64);

        var methods = Assembly.Load("ParquetSharpRust").GetType("ParquetSharpRust.Interop.Generated.Methods", throwOnError: true)!;
        Assert.NotNull(methods.GetMethod("psr_writer_live_metrics", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_writer_row_group_live_metrics", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_create_from_path", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_create_from_bytes", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_create_from_callbacks", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_free", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_handle_column_json", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_handle_column_binary", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_handle_variant", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_handle_bloom_filter", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_writer_write_arrow_column", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(methods.GetMethod("psr_reader_read_arrow_batch", BindingFlags.Public | BindingFlags.Static));
        foreach (var name in new[] { "psr_reader_create_from_path", "psr_reader_create_from_bytes", "psr_reader_create_from_callbacks" })
        {
            var parameters = methods.GetMethod(name, BindingFlags.Public | BindingFlags.Static)!.GetParameters();
            var limit = System.Array.Find(parameters, parameter => parameter.Name == "thrift_container_size_limit")!;
            var stringLimit = System.Array.Find(parameters, parameter => parameter.Name == "thrift_string_size_limit")!;
            Assert.Equal(typeof(uint), limit.ParameterType);
            Assert.Equal(typeof(uint), stringLimit.ParameterType);
        }

        foreach (var name in new[]
        {
            "psr_writer_write_arrow_column", "psr_reader_read_arrow_batch", "psr_writer_close_column",
            "psr_writer_close_row_group", "psr_writer_write_batch", "psr_writer_write_batch_levels",
            "psr_writer_close", "psr_writer_close_with_metadata", "psr_reader_create_from_path",
            "psr_reader_create_from_bytes", "psr_reader_create_from_callbacks", "psr_reader_handle_column_binary"
        })
        {
            var parameter = methods.GetMethod(name, BindingFlags.Public | BindingFlags.Static)!.GetParameters()[^2];
            Assert.Equal("cancellation_flag", parameter.Name);
            Assert.Equal(typeof(byte).MakePointerType(), parameter.ParameterType);
        }
    }

    private static void AssertLayout(string name, int size, string field, int offset)
    {
        var type = Assembly.Load("ParquetSharpRust").GetType($"ParquetSharpRust.Interop.Generated.{name}", throwOnError: true)!;
        Assert.Equal(size, Marshal.SizeOf(type));
        Assert.Equal(offset, Marshal.OffsetOf(type, field).ToInt32());
    }
}
