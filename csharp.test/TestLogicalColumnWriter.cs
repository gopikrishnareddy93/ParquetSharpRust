using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestLogicalColumnWriter
{
    public static IEnumerable<object[]> RuntimeTypes()
    {
        var cases = new[] {
            Values(false, true), Values(sbyte.MinValue, sbyte.MaxValue), Values(byte.MinValue, byte.MaxValue),
            Values(short.MinValue, short.MaxValue), Values(ushort.MinValue, ushort.MaxValue),
            Values(int.MinValue, int.MaxValue), Values(uint.MinValue, uint.MaxValue),
            Values(long.MinValue, long.MaxValue), Values(ulong.MinValue, ulong.MaxValue),
            Values((Half)(-1.5f), (Half)2.5f), Values(-1.5f, 2.5f), Values(-1.5, 2.5),
            Values(Guid.Empty, new Guid("01234567-89ab-cdef-0123-456789abcdef")),
            Values(-123.45m, 678.90m), Values(DateTime.UnixEpoch.AddDays(-1), DateTime.UnixEpoch.AddDays(1)),
            Values(TimeSpan.Zero, TimeSpan.FromHours(12)), Values(new DateOnly(1969, 1, 1), new DateOnly(2026, 1, 1)),
            Values(TimeOnly.MinValue, new TimeOnly(12, 34, 56))
        };
        foreach (var pair in cases)
        {
            yield return new object[] { pair.Required };
            yield return new object[] { pair.Optional };
        }
        yield return new object[] { new string?[] { "caf\u00e9", null, "\u03bb" } };
        yield return new object[] { new byte[]?[] { new byte[] { 1, 2 }, null, Array.Empty<byte>() } };
    }

    private static (Array Required, Array Optional) Values<T>(T first, T second) where T : struct =>
        (new[] { first, default, second }, new T?[] { first, null, second });

    [Theory]
    [MemberData(nameof(RuntimeTypes))]
    public void RuntimeTypedWritersDispatchEverySupportedMapping(Array values)
    {
        var type = values.GetType().GetElementType()!;
        var isDecimal = (Nullable.GetUnderlyingType(type) ?? type) == typeof(decimal);
        using var output = new MemoryStream();
        using var referenceOutput = new MemoryStream();
        using var file = new ParquetFileWriter(output,
            new[] { new Column(type, "value", isDecimal ? LogicalType.Decimal(18, 2) : null) }, leaveOpen: true);
        using var referenceFile = new ParquetSharp.ParquetFileWriter(referenceOutput,
            new[] { new ParquetSharp.Column(type, "value", isDecimal ? ParquetSharp.LogicalType.Decimal(18, 2) : null) });
        using var group = file.AppendRowGroup();
        using var referenceGroup = referenceFile.AppendRowGroup();
        using var column = group.NextColumn();
        using var referenceColumn = referenceGroup.NextColumn();
        using var logical = column.LogicalWriter(bufferLength: 2);
        using var referenceLogical = referenceColumn.LogicalWriter(bufferLength: 2);
        LogicalColumnStream<ColumnWriter> stream = logical;
        Assert.Same(column, stream.Source);
        Assert.Same(column.ColumnDescriptor, stream.ColumnDescriptor);
        Assert.Equal(referenceLogical.BufferLength, stream.BufferLength);
        Assert.Equal(referenceLogical.LogicalType.ToString(), stream.LogicalType.ToString());
        Assert.Equal((int)referenceColumn.Type, (int)column.Type);
        Assert.Equal(type, logical.Apply(new WriteVisitor(values)));
        Assert.Equal(type, referenceLogical.Apply(new ReferenceWriteVisitor(values)));
        Assert.Equal(3, column.RowWritten);
        file.Close();
        Assert.True(logical.Apply(new ReadVisitor(values, output.ToArray())));
    }

    [Fact]
    public void TypedAndRuntimeWritersShareValidationAndWrapperLifetimes()
    {
        using var output = new MemoryStream();
        using var file = new ParquetFileWriter(output, new Column[] { new Column<int?>("value") });
        using var group = file.AppendRowGroup();
        using var column = group.NextColumn();
        Assert.Throws<ArgumentOutOfRangeException>(() => column.LogicalWriter(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => column.LogicalWriter(-1));
        Assert.Throws<InvalidCastException>(() => column.LogicalWriter<int>());
        using var logical = column.LogicalWriter<int?>(2);
        Assert.Throws<ArgumentNullException>(() => logical.Apply<Type>(null!));
        var sentinel = new InvalidOperationException("visitor failure");
        Assert.Same(sentinel, Assert.Throws<InvalidOperationException>(() => logical.Apply(new ThrowingVisitor(sentinel))));
        logical.WriteBatch(new int?[] { 1 });
        LogicalColumnWriter untyped = logical;
        untyped.Dispose();
        untyped.Dispose();
        Assert.Throws<ObjectDisposedException>(() => logical.WriteBatch(new int?[] { 2 }));
        Assert.Throws<ObjectDisposedException>(() => untyped.Apply(new WriteVisitor(new int?[] { 2 })));
        // Disposing a logical wrapper does not close or dispose its source.
        using var another = column.LogicalWriter();
        Assert.Equal(typeof(int?), another.Apply(new WriteVisitor(new int?[] { null, 3 })));
        Assert.Equal(3, column.RowWritten);
        column.Close();
        Assert.Throws<InvalidOperationException>(() => column.LogicalWriter());
        Assert.Throws<InvalidOperationException>(() => column.LogicalWriter<int?>());
        file.Close();
        column.Dispose();
        Assert.Throws<ObjectDisposedException>(() => column.LogicalWriter());
    }

    [Fact]
    public void WriterPropertiesAreSharedImmutableSnapshotsForPathAndStreamWriters()
    {
        using var builder = new WriterPropertiesBuilder().Compression(Compression.Gzip).CompressionLevel(3)
            .Compression("value", Compression.Zstd).CompressionLevel("value", 7);
        using var properties = builder.Build();
        builder.CompressionLevel("value", 9);
        var path = Path.GetTempFileName();
        try
        {
            using var output = new MemoryStream();
            foreach (var file in new[] {
                new ParquetFileWriter(path, new Column[] { new Column<int>("value") }, properties),
                new ParquetFileWriter(output, new Column[] { new Column<int>("value") }, null, properties, leaveOpen: true)
            })
            {
                using (file)
                {
                    Assert.Same(properties, file.WriterProperties);
                    using var group = file.AppendRowGroup();
                    using var column = group.NextColumn();
                    Assert.Same(file.WriterProperties, column.WriterProperties);
                    using var columnPath = column.ColumnDescriptor.Path;
                    Assert.Equal(7, column.WriterProperties.CompressionLevel(columnPath));
                    properties.Dispose();
                    column.LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
                    file.Close();
                    Assert.Same(properties, file.WriterProperties);
                    file.Dispose();
                    Assert.Throws<ObjectDisposedException>(() => file.WriterProperties);
                    Assert.Equal(7, properties.CompressionLevel(columnPath));
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class WriteVisitor : ILogicalColumnWriterVisitor<Type>
    {
        public WriteVisitor(Array values) { _values = values; }

        public Type OnLogicalColumnWriter<TValue>(LogicalColumnWriter<TValue> columnWriter)
        {
            columnWriter.WriteBatch((TValue[])_values);
            return typeof(TValue);
        }

        private readonly Array _values;
    }

    private sealed class ReferenceWriteVisitor : ParquetSharp.ILogicalColumnWriterVisitor<Type>
    {
        public ReferenceWriteVisitor(Array values) { _values = values; }

        public Type OnLogicalColumnWriter<TValue>(ParquetSharp.LogicalColumnWriter<TValue> columnWriter)
        {
            columnWriter.WriteBatch((TValue[])_values);
            return typeof(TValue);
        }

        private readonly Array _values;
    }

    private sealed class ReadVisitor : ILogicalColumnWriterVisitor<bool>
    {
        public ReadVisitor(Array values, byte[] bytes)
        {
            _values = values;
            _bytes = bytes;
        }

        public bool OnLogicalColumnWriter<TValue>(LogicalColumnWriter<TValue> columnWriter)
        {
            using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(_bytes));
            using var reader = new ParquetSharp.ParquetFileReader(input);
            using var group = reader.RowGroup(0);
            using var columnReader = group.Column(0).LogicalReaderOverride<TValue>();
            Assert.Equal((TValue[])_values, columnReader.ReadAll(_values.Length));
            return true;
        }

        private readonly Array _values;
        private readonly byte[] _bytes;
    }

    private sealed class ThrowingVisitor : ILogicalColumnWriterVisitor<Type>
    {
        public ThrowingVisitor(Exception exception) { _exception = exception; }
        public Type OnLogicalColumnWriter<TValue>(LogicalColumnWriter<TValue> columnWriter) => throw _exception;
        private readonly Exception _exception;
    }
}
