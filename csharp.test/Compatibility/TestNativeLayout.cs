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
        AssertLayout("PsrOptions", 64, "page_checksum", 10);
        AssertLayout("PsrOptions", 64, "size_statistics_level", 11);
        AssertLayout("PsrOptions", 64, "max_statistics_size", 48);
        AssertLayout("PsrOptions", 64, "writer_version", 56);
        AssertLayout("PsrColumn", 80, "data_type", 24);
        AssertLayout("PsrColumn", 80, "schema_json", 64);
        AssertLayout("PsrColumnOptions", 32, "dictionary", 24);
        AssertLayout("PsrColumnOptions", 32, "write_page_index", 26);
        AssertLayout("PsrColumnEncoding", 24, "encoding", 16);
        AssertLayout("PsrSortingColumn", 8, "descending", 4);
        AssertLayout("PsrColumnKey", 48, "metadata_length", 40);
        AssertLayout("PsrEncryptionOptions", 72, "columns", 56);
        AssertLayout("PsrDecryptionOptions", 72, "check_footer_integrity", 64);
    }

    private static void AssertLayout(string name, int size, string field, int offset)
    {
        var type = Assembly.Load("ParquetSharpRust").GetType($"ParquetSharpRust.Interop.Generated.{name}", throwOnError: true)!;
        Assert.Equal(size, Marshal.SizeOf(type));
        Assert.Equal(offset, Marshal.OffsetOf(type, field).ToInt32());
    }
}
