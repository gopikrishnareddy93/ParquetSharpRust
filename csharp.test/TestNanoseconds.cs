using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestNanoseconds
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NanosecondsRoundTripWithReferenceWithoutLosingBits(bool timestamp, bool adjusted)
    {
        if (timestamp)
            RoundTrip<DateTimeNanos, ParquetSharp.DateTimeNanos>(
                value => new DateTimeNanos(value), value => value.Ticks,
                value => new ParquetSharp.DateTimeNanos(value), value => value.Ticks, true, adjusted);
        else
            RoundTrip<TimeSpanNanos, ParquetSharp.TimeSpanNanos>(
                value => new TimeSpanNanos(value), value => value.Ticks,
                value => new ParquetSharp.TimeSpanNanos(value), value => value.Ticks, false, adjusted);
    }

    private static void RoundTrip<T, TReference>(
        Func<long, T> create, Func<T, long> ticks,
        Func<long, TReference> createReference, Func<TReference, long> referenceTicks,
        bool timestamp, bool adjusted)
        where T : struct
        where TReference : struct
    {
        long?[] raw = { null, long.MinValue, -1001, -101, -100, -99, -1, 0, 1, 99, 100, 101, 1001, long.MaxValue, null };
        var values = raw.Select(value => value.HasValue ? (T?)create(value.Value) : null).ToArray();
        var referenceValues = raw.Select(value => value.HasValue ? (TReference?)createReference(value.Value) : null).ToArray();
        using var annotation = timestamp ? LogicalType.Timestamp(adjusted, TimeUnit.Nanos) : LogicalType.Time(adjusted, TimeUnit.Nanos);
        using var referenceAnnotation = timestamp
            ? ParquetSharp.LogicalType.Timestamp(adjusted, ParquetSharp.TimeUnit.Nanos)
            : ParquetSharp.LogicalType.Time(adjusted, ParquetSharp.TimeUnit.Nanos);
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, new Column[]
               {
                   new Column<T?>("optional", annotation), new Column<T>("required", annotation)
               }, leaveOpen: true))
        {
            Assert.Equal(typeof(T), writer.Schema.Column(0).GetSystemTypes(LogicalTypeFactory.Default, null).Item2);
            Assert.Equal(typeof(T?), writer.Schema.Column(0).GetSystemTypes(LogicalTypeFactory.Default, null).Item3);
            using var group = writer.AppendRowGroup();
            using var optional = group.NextColumn().LogicalWriter<T?>(bufferLength: 2);
            optional.WriteBatch(values.AsSpan(0, 4));
            optional.WriteBatch(values.AsSpan(4));
            using var inferred = group.NextColumn().LogicalWriter(bufferLength: 3);
            inferred.Apply(new WriteVisitor<T>(raw.Select(value => create(value ?? 0)).ToArray()));
            writer.Close();
        }
        var bytes = stream.ToArray();
        using (var access = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(bytes)))
        using (var reader = new ParquetSharp.ParquetFileReader(access))
        using (var group = reader.RowGroup(0))
        {
            Assert.Equal(referenceValues, group.Column(0).LogicalReader<TReference?>().ReadAll(raw.Length));
            Assert.Equal(raw.Select(value => value ?? 0),
                group.Column(1).LogicalReader<TReference>().ReadAll(raw.Length).Select(referenceTicks));
        }
        CheckRead<T>(bytes, raw, ticks, timestamp, adjusted);

        using var referenceStream = new MemoryStream();
        using (var writer = new ParquetSharp.ParquetFileWriter(referenceStream, new ParquetSharp.Column[]
               {
                   new ParquetSharp.Column<TReference?>("optional", referenceAnnotation),
                   new ParquetSharp.Column<TReference>("required", referenceAnnotation)
               }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<TReference?>().WriteBatch(referenceValues);
            group.NextColumn().LogicalWriter<TReference>().WriteBatch(raw.Select(value => createReference(value ?? 0)).ToArray());
            writer.Close();
        }
        CheckRead<T>(referenceStream.ToArray(), raw, ticks, timestamp, adjusted);
    }

    private static void CheckRead<T>(byte[] bytes, long?[] raw, Func<T, long> ticks, bool timestamp, bool adjusted)
        where T : struct
    {
        using var reader = new ParquetFileReader(new MemoryStream(bytes));
        var descriptor = reader.FileMetaData.Schema.Column(0);
        Assert.Equal(PhysicalType.Int64, descriptor.PhysicalType);
        if (timestamp)
        {
            var logicalType = Assert.IsType<TimestampLogicalType>(descriptor.LogicalType);
            Assert.Equal(TimeUnit.Nanos, logicalType.TimeUnit);
            Assert.Equal(adjusted, logicalType.IsAdjustedToUtc);
        }
        else
        {
            var logicalType = Assert.IsType<TimeLogicalType>(descriptor.LogicalType);
            Assert.Equal(TimeUnit.Nanos, logicalType.TimeUnit);
            Assert.Equal(adjusted, logicalType.IsAdjustedToUtc);
        }
        var factory = new LogicalTypeFactory { TimeAsTimeOnly = true };
        Assert.Equal(typeof(T), factory.GetSystemTypes(descriptor).Item1);
        using var group = reader.RowGroup(0);
        using (var physical = (ColumnReader<long>)group.Column(0))
        {
            var levels = new short[raw.Length];
            var packed = new long[raw.Length];
            Assert.Equal(raw.Length, physical.ReadBatch(raw.Length, levels, default, packed, out var count));
            Assert.Equal(raw.Where(value => value.HasValue).Select(value => value!.Value), packed.Take((int)count));
            Assert.Equal(raw.Select(value => (short)(value.HasValue ? 1 : 0)), levels);
        }
        using (var logical = group.Column(0).LogicalReader())
            Assert.Equal(raw, logical.Apply(new ReadVisitor<T>(raw.Length)).Select(value => value.HasValue ? (long?)ticks(value.Value) : null));
        using (var logical = group.Column(0).LogicalReaderOverride<long?>())
            Assert.Equal(raw, logical.ReadAll(raw.Length));
        using (var logical = group.Column(0).LogicalReader<T?>())
        {
            Assert.Equal(2, logical.Skip(2));
            Assert.Equal(raw.Skip(2), logical.ReadAll(raw.Length).Select(value => value.HasValue ? (long?)ticks(value.Value) : null));
            Assert.False(logical.HasNext);
        }
        Assert.Throws<NotSupportedException>(() => group.Column(0).LogicalReader<DateTime?>());
        Assert.Throws<NotSupportedException>(() => group.Column(0).LogicalReader<TimeSpan?>());
        Assert.Throws<NotSupportedException>(() => group.Column(0).LogicalReader<TimeOnly?>());
        if (timestamp)
            Assert.Throws<NotSupportedException>(() => group.Column(0).LogicalReader<TimeSpanNanos?>());
        else
            Assert.Throws<NotSupportedException>(() => group.Column(0).LogicalReader<DateTimeNanos?>());
    }

    [Fact]
    public void NanosFactoriesPackNullsAndRejectWrongUnitsAndPhysicalTypes()
    {
        using var stream = new MemoryStream();
        using var writer = new ParquetFileWriter(stream,
            new Column[] { new Column<DateTimeNanos?>("timestamp"), new Column<TimeSpanNanos?>("time") }, leaveOpen: true);
        using var buffer = new ByteBuffer(256);
        var timestamp = writer.Schema.Column(0);
        var time = writer.Schema.Column(1);
        var convert = (LogicalWrite<DateTimeNanos?, long>.Converter)
            LogicalWriteConverterFactory.Default.GetConverter<DateTimeNanos?, long>(timestamp, buffer);
        var levels = new short[4];
        var physical = new long[2];
        convert(new DateTimeNanos?[] { null, new DateTimeNanos(long.MinValue), new DateTimeNanos(long.MaxValue), null },
            levels, physical, 2);
        Assert.Equal(new short[] { 2, 3, 3, 2 }, levels);
        Assert.Equal(new[] { long.MinValue, long.MaxValue }, physical);
        var timeConvert = (LogicalWrite<TimeSpanNanos?, long>.Converter)
            LogicalWriteConverterFactory.Default.GetConverter<TimeSpanNanos?, long>(time, buffer);
        timeConvert(new TimeSpanNanos?[] { new TimeSpanNanos(-1), null }, new short[2], physical, 0);
        Assert.Equal(-1, physical[0]);
        Assert.Throws<NotSupportedException>(() => LogicalWrite<DateTime?, long>.GetConverter(timestamp, buffer));
        Assert.Throws<NotSupportedException>(() => LogicalWrite<TimeSpanNanos, long>.GetConverter(timestamp, buffer));
        Assert.Throws<NotSupportedException>(() => LogicalWrite<DateTimeNanos, int>.GetConverter(timestamp, buffer));
        using var group = writer.AppendRowGroup();
        var column = group.NextColumn();
        Assert.Throws<NotSupportedException>(() => column.LogicalWriterOverride<DateTime?>());
        Assert.Throws<NotSupportedException>(() => column.LogicalWriterOverride<TimeSpanNanos?>());
        column.LogicalWriter<DateTimeNanos?>().WriteBatch(new DateTimeNanos?[] { null, new DateTimeNanos(-1) });
        group.NextColumn().LogicalWriter<TimeSpanNanos?>().WriteBatch(new TimeSpanNanos?[] { new TimeSpanNanos(1), null });
        writer.Close();
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var descriptor = reader.FileMetaData.Schema.Column(0);
        var metadata = reader.RowGroup(0).MetaData.GetColumnChunkMetaData(0);
        var read = (LogicalRead<DateTimeNanos?, long>.Converter)
            LogicalReadConverterFactory.Default.GetConverter<DateTimeNanos?, long>(descriptor, metadata);
        var destination = new DateTimeNanos?[4];
        read(new[] { long.MinValue, long.MaxValue }, levels, destination, 3);
        Assert.Equal(new DateTimeNanos?[] { null, new DateTimeNanos(long.MinValue), new DateTimeNanos(long.MaxValue), null }, destination);
        Assert.Throws<NotSupportedException>(() => LogicalRead<DateTime?, long>.GetConverter(descriptor, metadata));
        Assert.Throws<NotSupportedException>(() => LogicalRead<DateTimeNanos, int>.GetConverter(descriptor, metadata));
        var direct = (LogicalRead<DateTimeNanos?, long>.DirectReader)LogicalRead<DateTimeNanos?, long>.GetDirectReader();
        using var directColumn = (ColumnReader<long>)reader.RowGroup(0).Column(0);
        Assert.Equal(2, direct(directColumn, destination));
        Assert.Null(destination[0]);
        Assert.Equal(new DateTimeNanos(-1), destination[1]);

        Assert.Throws<NotSupportedException>(() => new Column<DateTime>("bad", LogicalType.Timestamp(true, TimeUnit.Nanos)));
        Assert.Throws<NotSupportedException>(() => new Column<TimeSpan>("bad", LogicalType.Time(true, TimeUnit.Nanos)));
        Assert.Throws<NotSupportedException>(() => new Column<DateTimeNanos>("bad", LogicalType.Timestamp(true, TimeUnit.Micros)));
        Assert.Throws<NotSupportedException>(() => new Column<TimeSpanNanos>("bad", LogicalType.Time(true, TimeUnit.Millis)));
        Assert.Throws<OverflowException>(() => new DateTimeNanos(DateTime.MaxValue));
        Assert.Throws<OverflowException>(() => new TimeSpanNanos(TimeSpan.MaxValue));
    }

    [Fact]
    public void NanosNativeHelpersPreserveBitsAndNullableValues()
    {
        var readTimestamp = (Func<long, DateTimeNanos>)LogicalRead.GetNativeConverter<DateTimeNanos, long>();
        var readTime = (Func<long, TimeSpanNanos>)LogicalRead.GetDirectReader<TimeSpanNanos, long>();
        var writeTimestamp = (Func<DateTimeNanos, long>)LogicalWrite.GetNativeConverter<DateTimeNanos, long>();
        var writeTime = (Func<TimeSpanNanos, long>)LogicalWrite.GetNativeConverter<TimeSpanNanos, long>();
        var readNullable = (Func<long, DateTimeNanos?>)LogicalRead.GetNullableNativeConverter<DateTimeNanos, long>();
        var writeNullable = (Func<DateTimeNanos?, long?>)LogicalWrite.GetNullableNativeConverter<DateTimeNanos, long>();
        foreach (var value in new[] { long.MinValue, -101, -1, 0, 1, 101, long.MaxValue })
        {
            Assert.Equal(value, writeTimestamp(readTimestamp(value)));
            Assert.Equal(value, writeTime(readTime(value)));
            Assert.Equal(value, writeNullable(readNullable(value)));
        }
        Assert.Null(writeNullable(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitNanosSchemaAndRawInt64WritesPreserveCounts(bool timestamp)
    {
        using var annotation = timestamp ? LogicalType.Timestamp(false, TimeUnit.Nanos) : LogicalType.Time(false, TimeUnit.Nanos);
        using var leaf = new Schema.PrimitiveNode("value", Repetition.Required, annotation, PhysicalType.Int64, 0);
        using var root = new Schema.GroupNode("schema", Repetition.Required, new Schema.Node[] { leaf }, LogicalType.None());
        using var output = new MemoryStream();
        var values = new[] { long.MinValue, -1, 0, 1, long.MaxValue };
        using (var writer = new ParquetFileWriter(output, root, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            Assert.Equal(timestamp ? typeof(DateTimeNanos) : typeof(TimeSpanNanos),
                writer.Schema.Column(0).GetSystemTypes(LogicalTypeFactory.Default, null).Item2);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriterOverride<long>(bufferLength: 2).WriteBatch(values);
            writer.Close();
        }
        using var access = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(output.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(access);
        using var referenceGroup = reference.RowGroup(0);
        if (timestamp)
            Assert.Equal(values, referenceGroup.Column(0).LogicalReader<ParquetSharp.DateTimeNanos>().ReadAll(values.Length).Select(value => value.Ticks));
        else
            Assert.Equal(values, referenceGroup.Column(0).LogicalReader<ParquetSharp.TimeSpanNanos>().ReadAll(values.Length).Select(value => value.Ticks));
    }

    [Fact]
    public void ScalarFieldsMatchReferenceSignaturesAndLayout()
    {
        CheckFields<ByteArray, ParquetSharp.ByteArray>("Length", "Pointer");
        CheckFields<FixedLenByteArray, ParquetSharp.FixedLenByteArray>("Pointer");
        CheckFields<Date, ParquetSharp.Date>("Days");
        CheckFields<DateTimeNanos, ParquetSharp.DateTimeNanos>("Ticks");
        CheckFields<TimeSpanNanos, ParquetSharp.TimeSpanNanos>("Ticks");
        CheckFields<Int96, ParquetSharp.Int96>("A", "B", "C");
        Assert.True(typeof(LogicalReadConverterFactory).GetField("Default")!.IsInitOnly);
        Assert.Equal(typeof(LogicalType), typeof(LogicalType).GetMethod("Decimal")!.ReturnType);
        Assert.Equal(typeof(Schema.Node), typeof(ColumnDescriptor).GetProperty("SchemaNode")!.PropertyType);
        Assert.Equal(typeof(ParquetSharp.LogicalType), typeof(ParquetSharp.LogicalType).GetMethod("Decimal")!.ReturnType);
        Assert.Equal(typeof(ParquetSharp.Schema.Node), typeof(ParquetSharp.ColumnDescriptor).GetProperty("SchemaNode")!.PropertyType);
    }

    private static void CheckFields<T, TReference>(params string[] names)
        where T : struct
        where TReference : struct
    {
        Assert.Equal(Marshal.SizeOf<TReference>(), Marshal.SizeOf<T>());
        foreach (var name in names)
        {
            var actual = typeof(T).GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
            var expected = typeof(TReference).GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
            Assert.NotNull(actual);
            Assert.NotNull(expected);
            Assert.True(actual.IsInitOnly);
            Assert.Equal(expected.FieldType, actual.FieldType);
            Assert.Equal(Marshal.OffsetOf<TReference>(name), Marshal.OffsetOf<T>(name));
        }
    }

    private sealed class WriteVisitor<T>(T[] values) : ILogicalColumnWriterVisitor<bool>
    {
        public bool OnLogicalColumnWriter<TElement>(LogicalColumnWriter<TElement> writer)
        {
            Assert.IsType<LogicalColumnWriter<T>>(writer).WriteBatch(values);
            return true;
        }
    }

    private sealed class ReadVisitor<T>(int count) : ILogicalColumnReaderVisitor<T?[]> where T : struct
    {
        public T?[] OnLogicalColumnReader<TElement>(LogicalColumnReader<TElement> reader) =>
            Assert.IsType<LogicalColumnReader<T?>>(reader).ReadAll(count);
    }
}
