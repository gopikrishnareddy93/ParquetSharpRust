using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestLogicalWrite
{
    [Fact]
    public void PublicLogicalWriteConvertersCoverScalarAndNullableValues()
    {
        Span<int> intValues = stackalloc int[3];
        LogicalWrite.ConvertInt8(new sbyte[] { -128, 0, 127 }, intValues);
        Assert.Equal(new[] { -128, 0, 127 }, intValues.ToArray());
        LogicalWrite.ConvertInt16(new short[] { short.MinValue, 12, short.MaxValue }, intValues);
        Assert.Equal(new[] { (int)short.MinValue, 12, (int)short.MaxValue }, intValues.ToArray());
        LogicalWrite.ConvertUInt8(new byte[] { 0, 127, 255 }, intValues);
        Assert.Equal(new[] { 0, 127, 255 }, intValues.ToArray());
        LogicalWrite.ConvertUInt16(new ushort[] { 0, 32768, ushort.MaxValue }, intValues);
        Assert.Equal(new[] { 0, 32768, 65535 }, intValues.ToArray());

        var definitions = new short[4];
        Span<long> longValues = stackalloc long[4];
        LogicalWrite.ConvertNative(new int?[] { 9, null, -4, null }, definitions, intValues, 2);
        Assert.Equal(new short[] { 3, 2, 3, 2 }, definitions);
        Assert.Equal(new[] { 9, -4, 65535 }, intValues.ToArray()[..3]);
        LogicalWrite.ConvertDateOnly(new DateOnly?[] { new DateOnly(1969, 12, 31), null, new DateOnly(1970, 1, 2), null },
            definitions, intValues, 0);
        Assert.Equal(new short[] { 1, 0, 1, 0 }, definitions);
        Assert.Equal(new[] { -1, 1 }, intValues.ToArray()[..2]);

        var dates = new[] { DateTime.UnixEpoch.AddTicks(-19), DateTime.UnixEpoch.AddTicks(19999) };
        LogicalWrite.ConvertDateTimeMicros(dates, longValues);
        Assert.Equal(new long[] { -1, 1999 }, longValues[..2].ToArray());
        LogicalWrite.ConvertDateTimeMillis(dates, longValues);
        Assert.Equal(new long[] { 0, 1 }, longValues[..2].ToArray());

        var times = new[] { TimeOnly.MinValue, new TimeOnly(23, 59, 59, 999) };
        LogicalWrite.ConvertTimeOnlyMicros(times, longValues);
        Assert.Equal(new long[] { 0, 86399999000 }, longValues[..2].ToArray());
        LogicalWrite.ConvertTimeOnlyMillis(times, intValues);
        Assert.Equal(new[] { 0, 86399999 }, intValues[..2].ToArray());
        LogicalWrite.ConvertTimeSpanMicros(new TimeSpan?[] { TimeSpan.FromTicks(-19), null, TimeSpan.FromTicks(123) }, definitions, longValues, 4);
        Assert.Equal(new short[] { 5, 4, 5 }, definitions[..3]);
        Assert.Equal(new long[] { -1, 12 }, longValues[..2].ToArray());
        LogicalWrite.ConvertTimeSpanMillis(new[] { TimeSpan.FromMilliseconds(-2), TimeSpan.FromMilliseconds(3) }, intValues);
        Assert.Equal(new[] { -2, 3 }, intValues[..2].ToArray());
    }

    [Fact]
    public void PublicLogicalWriteConvertersAllocateStableBinaryValues()
    {
        using var buffer = new ByteBuffer(8);
        var text = LogicalWrite.FromString("parquet \u6f22", buffer);
        var bytes = LogicalWrite.FromByteArray(new byte[] { 0, 127, 255 }, buffer);
        Assert.Equal("parquet \u6f22", LogicalRead.ToString(text));
        Assert.Equal(new byte[] { 0, 127, 255 }, LogicalRead.ToByteArray(bytes));

        var strings = new string?[] { "one", null, "", "\u00e9" };
        var definitions = new short[strings.Length];
        var converted = new ByteArray[strings.Length];
        LogicalWrite.ConvertString(strings, definitions, converted, 0, buffer);
        Assert.Equal(new short[] { 1, 0, 1, 1 }, definitions);
        Assert.Equal(new[] { "one", "", "\u00e9" }, new[]
        {
            LogicalRead.ToString(converted[0]), LogicalRead.ToString(converted[1]), LogicalRead.ToString(converted[2])
        });

        var binaries = new byte[]?[] { new byte[] { 1, 2 }, null, Array.Empty<byte>() };
        var binaryLevels = new short[binaries.Length];
        var convertedBinaries = new ByteArray[binaries.Length];
        LogicalWrite.ConvertByteArray(binaries, binaryLevels, convertedBinaries, 0, buffer);
        Assert.Equal(new short[] { 1, 0, 1 }, binaryLevels);
        Assert.Equal(new byte[] { 1, 2 }, LogicalRead.ToByteArray(convertedBinaries[0]));
        Assert.Empty(LogicalRead.ToByteArray(convertedBinaries[1]));

        var uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var fixedValues = new FixedLenByteArray[2];
        LogicalWrite.ConvertUuid(new Guid?[] { uuid, null }, new short[2], fixedValues, 0, buffer);
        Assert.Equal(uuid, LogicalRead.ToUuid(fixedValues[0]));
        Assert.Equal(uuid, LogicalRead.ToUuid(LogicalWrite.FromUuid(uuid, buffer)));

        var halfValues = new FixedLenByteArray[1];
        LogicalWrite.ConvertHalf(new Half[] { (Half)1.5 }, halfValues, buffer);
        Assert.Equal((Half)1.5, LogicalRead.ToHalf(halfValues[0]));

        var decimalValues = new FixedLenByteArray[2];
        LogicalWrite.ConvertDecimal(new[] { -123.45m, 12.34m }, decimalValues, 100m, buffer, 4);
        Assert.Equal(-123.45m, LogicalRead.ToDecimal(decimalValues[0], 0.01m, 4));
        Assert.Equal(12.34m, LogicalRead.ToDecimal(decimalValues[1], 0.01m, 4));
        Assert.Equal(123.45m, LogicalRead.ToDecimal(LogicalWrite.FromDecimal(123.45m, 100m, buffer), 0.01m));

        var integer = 0x12345678;
        var fixedInteger = LogicalWrite.FromFixedLength(in integer, buffer);
        var integerBytes = new byte[sizeof(int)];
        Marshal.Copy(fixedInteger.Pointer, integerBytes, 0, integerBytes.Length);
        Assert.Equal(integer, BinaryPrimitives.ReadInt32LittleEndian(integerBytes));

        using var reuseBuffer = new ByteBuffer(8);
        var firstAllocation = reuseBuffer.Allocate(8);
        reuseBuffer.Allocate(8);
        reuseBuffer.Clear();
        Assert.Equal(firstAllocation.Pointer, reuseBuffer.Allocate(8).Pointer);
    }

    [Fact]
    public void PublicLogicalWriteConvertersValidateBuffersAndNativeDelegates()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ByteBuffer(0));
        using var buffer = new ByteBuffer(4);
        Assert.Throws<ArgumentException>(() => LogicalWrite.ConvertUInt8(new byte[] { 1, 2 }, new int[1]));
        Assert.Throws<ArgumentException>(() => LogicalWrite.ConvertDateOnly(new DateOnly?[] { null }, Array.Empty<short>(), new int[1], 0));
        Assert.Throws<OverflowException>(() => LogicalWrite.ConvertDateOnly(new DateOnly?[] { DateOnly.MinValue },
            new short[1], new int[1], short.MaxValue));
        var converter = (Func<int, long>)LogicalWrite.GetNativeConverter<int, long>();
        Assert.Equal(42L, converter(42));
        var nullableConverter = (Func<int?, long?>)LogicalWrite.GetNullableNativeConverter<int, long>();
        Assert.Equal(42L, nullableConverter(42));
        Assert.Null(nullableConverter(null));
        buffer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => buffer.Allocate(1));
    }

    [Fact]
    public void LogicalWriteConverterFactoryBindsDescriptorAndBuffer()
    {
        using var output = new MemoryStream();
        using var file = new ParquetFileWriter(output, new Column[] { new Column<DateTime?>("timestamp") });
        var descriptor = file.ColumnDescriptor(0);
        using var buffer = new ByteBuffer(16);
        var factory = LogicalWriteConverterFactory.Default;
        var converter = (LogicalWrite<DateTime?, long>.Converter)factory.GetConverter<DateTime?, long>(descriptor, buffer);
        var values = new DateTime?[] { DateTime.UnixEpoch.AddTicks(-19), null, DateTime.UnixEpoch.AddTicks(19999) };
        var definitions = new short[values.Length];
        var physical = new long[values.Length];

        converter.Invoke(values, definitions, physical, 0);

        Assert.Equal(new short[] { 1, 0, 1 }, definitions);
        Assert.Equal(new long[] { -1, 1999 }, physical[..2]);
    }

    [Fact]
    public void NullableAndVariableWidthBatchesDoNotAllocatePerValue()
    {
        AssertBatchAllocation(new int?[] { null, int.MinValue, int.MaxValue });
        AssertBatchAllocation(new Guid?[] { null, Guid.Empty, Guid.Parse("00112233-4455-6677-8899-aabbccddeeff") });
        AssertBatchAllocation(new string?[] { null, "", "\u00e9\u6f22\U0001f600" });
        AssertBatchAllocation(new byte[]?[] { null, Array.Empty<byte>(), new byte[] { 1, 2, 255 } });
    }

    [Fact]
    public void PooledBuffersGrowAndResetWithoutLeakingPreviousValues()
    {
        var text = new string?[] { new string('x', 200000), null, "", "short", "\ud800", null, "last" };
        Assert.Equal(new string?[] { text[0], null, "", "short", "\ufffd", null, "last" }, WriteAndRead(text));
        RoundTrip(new byte[]?[] { new byte[200000], null, Array.Empty<byte>(), new byte[] { 255 }, null });
        RoundTrip(Array.Empty<decimal>(), LogicalType.Decimal(29, 3));
        RoundTrip(Array.Empty<DateTime?>());
        RoundTrip(new decimal?[] { null, null, -1m, null, 1m, null }, LogicalType.Decimal(29, 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    [InlineData(16384)]
    public void Utf8EncodingMatchesReferenceAcrossCapacityBoundaries(int length)
    {
        var values = new string?[]
        {
            new string('a', length), null, "",
            new string('\u6f22', length), "after-unicode",
            new string('\ud800', length), "\udc00",
            new string('x', length) + "\U0001f600\0\u00e9", null,
            new string('\u00e9', length), "last"
        };
        Assert.Equal(WriteReferenceAndRead(values), WriteAndRead(values));
    }

    private static void AssertBatchAllocation<T>(T[] pattern)
    {
        var path = Path.GetTempFileName();
        try
        {
            var values = new T[100000];
            for (var index = 0; index < values.Length; ++index) values[index] = pattern[index % pattern.Length];
            using var file = new ParquetFileWriter(path, new Column[] { new Column<T>("value") });
            using var group = file.AppendRowGroup();
            using var writer = group.NextColumn().LogicalWriter<T>();
            writer.WriteBatch(values);
            var allocated = long.MaxValue;
            for (var attempt = 0; attempt < 3; ++attempt)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                writer.WriteBatch(values);
                allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Assert.InRange(allocated, 0, 256 * 1024);
            file.Close();
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConvertedBatchesDoNotAllocatePerValue(bool useDecimal)
    {
        var path = Path.GetTempFileName();
        try
        {
            using var file = new ParquetFileWriter(path, new Column[] {
                useDecimal ? new Column<decimal>("value", LogicalType.Decimal(29, 3)) : new Column<DateTime>("value")
            });
            using var group = file.AppendRowGroup();
            long allocated = long.MaxValue;
            if (useDecimal)
            {
                var values = new decimal[100000];
                Array.Fill(values, -123.456m);
                using var writer = group.NextColumn().LogicalWriter<decimal>();
                writer.WriteBatch(values);
                for (var attempt = 0; attempt < 3; ++attempt)
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    writer.WriteBatch(values);
                    allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
                }
            }
            else
            {
                var values = new DateTime[100000];
                Array.Fill(values, DateTime.UnixEpoch.AddTicks(-123456));
                using var writer = group.NextColumn().LogicalWriter<DateTime>();
                writer.WriteBatch(values);
                for (var attempt = 0; attempt < 3; ++attempt)
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    writer.WriteBatch(values);
                    allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
                }
            }
            Assert.InRange(allocated, 0, 256 * 1024);
            file.Close();
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DecimalRescalingCoversEveryScaleAndReusedNullableBuffers()
    {
        var random = new Random(987);
        for (var scale = 0; scale <= 28; ++scale)
        {
            var values = new decimal?[40];
            var expected = new decimal?[values.Length];
            var multiplier = 1m;
            for (var digit = 0; digit < scale; ++digit) multiplier *= 10m;
            for (var index = 0; index < values.Length; ++index)
            {
                if (index % 5 == 0) continue;
                var sourceScale = (byte)random.Next(scale, 29);
                var value = new decimal(random.Next(), 0, 0, index % 2 == 0, sourceScale);
                values[index] = value;
                expected[index] = decimal.Truncate(value * multiplier) / multiplier;
            }
            values[1] = expected[1] = -1m;
            values[2] = expected[2] = 1m;
            using var logical = LogicalType.Decimal(29, scale);
            Assert.Equal(expected, WriteAndRead(values, logical));
            RoundTrip(new decimal?[] { null, null, null }, logical);
        }
        RoundTrip(new[] { new decimal(0, 0, 0, true, 28), 0m }, LogicalType.Decimal(1, 0));
    }

    [Fact]
    public void DecimalScaledOverflowStillFaultsTheWriter()
    {
        using var stream = new MemoryStream();
        using var file = new ParquetFileWriter(stream, new Column[] { new Column<decimal>("value", LogicalType.Decimal(29, 1)) });
        using var group = file.AppendRowGroup();
        using var writer = group.NextColumn().LogicalWriter<decimal>(1);
        writer.WriteBatch(new[] { 1m });
        Assert.Throws<OverflowException>(() => writer.WriteBatch(new[] { decimal.MaxValue }));
        Assert.Throws<InvalidOperationException>(() => file.Close());
    }

    [Fact]
    public void SchemaAnnotationsMatchReference()
    {
        AssertSchema<bool>();
        AssertSchema<sbyte>();
        AssertSchema<byte?>();
        AssertSchema<short>();
        AssertSchema<ushort?>();
        AssertSchema<int>();
        AssertSchema<uint?>();
        AssertSchema<long>();
        AssertSchema<ulong?>();
        AssertSchema<float>();
        AssertSchema<double?>();
        AssertSchema<string>();
        AssertSchema<byte[]>();
        AssertSchema<Guid>();
        AssertSchema<DateTime?>();
        AssertSchema<TimeSpan>();
        AssertSchema<DateOnly>();
        AssertSchema<TimeOnly?>();
        foreach (var precision in new[] { 1, 4, 9, 18, 28, 29 })
            AssertSchema<decimal>(LogicalType.Decimal(precision, 0), ParquetSharp.LogicalType.Decimal(precision, 0));
    }

    [Fact]
    public void RequiredScalarsRoundTrip()
    {
        RoundTrip(new[] { false, true });
        RoundTrip(new[] { sbyte.MinValue, (sbyte)0, sbyte.MaxValue });
        RoundTrip(new[] { byte.MinValue, byte.MaxValue });
        RoundTrip(new[] { short.MinValue, short.MaxValue });
        RoundTrip(new[] { ushort.MinValue, ushort.MaxValue });
        RoundTrip(new[] { int.MinValue, int.MaxValue });
        RoundTrip(new[] { uint.MinValue, uint.MaxValue });
        RoundTrip(new[] { long.MinValue, long.MaxValue });
        RoundTrip(new[] { ulong.MinValue, ulong.MaxValue });
        RoundTrip(new[] { float.MinValue, float.MaxValue, float.NaN, float.PositiveInfinity, -0.0f });
        RoundTrip(new[] { double.MinValue, double.MaxValue, double.NaN, double.NegativeInfinity, -0.0 });
        RoundTrip(new[] { Guid.Empty, Guid.Parse("00112233-4455-6677-8899-aabbccddeeff") });
        RoundTrip(new[] { DateTime.UnixEpoch, DateTime.UnixEpoch.AddTicks(-10), DateTime.MaxValue.AddTicks(-9) });
        RoundTrip(new[] { TimeSpan.Zero, TimeSpan.FromDays(-2), TimeSpan.FromDays(2), TimeSpan.FromTicks(-10) });
        RoundTrip(new[] { DateOnly.MinValue, new DateOnly(1970, 1, 1), DateOnly.MaxValue });
        RoundTrip(new[] { TimeOnly.MinValue, new TimeOnly(23, 59, 59, 999) });
    }

    [Fact]
    public void NullableScalarsAndVariableDataRoundTrip()
    {
        RoundTrip(new bool?[] { null, false, true, null });
        RoundTrip(new sbyte?[] { null, sbyte.MinValue, sbyte.MaxValue });
        RoundTrip(new byte?[] { byte.MaxValue, null });
        RoundTrip(new short?[] { short.MinValue, null, short.MaxValue });
        RoundTrip(new ushort?[] { null, ushort.MaxValue });
        RoundTrip(new int?[] { null, int.MinValue, int.MaxValue });
        RoundTrip(new uint?[] { null, uint.MaxValue });
        RoundTrip(new long?[] { long.MinValue, null, long.MaxValue });
        RoundTrip(new ulong?[] { null, ulong.MaxValue });
        RoundTrip(new float?[] { null, float.NaN, float.MinValue });
        RoundTrip(new double?[] { double.MaxValue, null, double.NaN });
        RoundTrip(new Guid?[] { null, Guid.Parse("00112233-4455-6677-8899-aabbccddeeff") });
        RoundTrip(new DateTime?[] { null, DateTime.UnixEpoch.AddDays(-1) });
        RoundTrip(new TimeSpan?[] { null, TimeSpan.FromHours(3) });
        RoundTrip(new DateOnly?[] { null, DateOnly.MinValue });
        RoundTrip(new TimeOnly?[] { null, TimeOnly.MinValue });
        RoundTrip(new string?[] { null, "", "English", "\u00e9\u6f22\U0001f600", "\0", null });
        RoundTrip(new byte[]?[] { null, Array.Empty<byte>(), new byte[] { 0, 255, 1 }, null });
    }

    [Theory]
    [InlineData(4, 2)]
    [InlineData(18, 4)]
    [InlineData(29, 0)]
    [InlineData(29, 28)]
    public void DecimalFixedWidthAndNulls(int precision, int scale)
    {
        var values = scale == 0 ? new[] { decimal.MinValue, 0m, decimal.MaxValue }
            : scale == 28 ? new[] { -0.0000000000000000000000000001m, 0m, 1m }
            : new[] { -1.25m, 0m, 1.50m };
        using var logical = LogicalType.Decimal(precision, scale);
        RoundTrip(values, logical);
        RoundTrip(new decimal?[] { values[0], null, values[2] }, logical);
    }

    [Fact]
    public void ExplicitDecimalWidthAndPrecisionAreChecked()
    {
        Assert.Throws<ArgumentException>(() => new Column<decimal>("number"));
        Assert.Throws<ArgumentException>(() => new Column(typeof(decimal), "number", LogicalType.Decimal(20, 0), length: 1));
        Assert.Throws<ArgumentException>(() => new Column(typeof(Guid), "id", length: 8));
        using var output = new MemoryStream();
        using var file = new ParquetFileWriter(output, new Column[] { new Column<decimal>("number", LogicalType.Decimal(4, 2)) });
        using var group = file.AppendRowGroup();
        using var writer = group.NextColumn().LogicalWriter<decimal>(1);
        writer.WriteBatch(new[] { 99.99m });
        Assert.Throws<OverflowException>(() => writer.WriteBatch(new[] { 100m }));
        Assert.Throws<InvalidOperationException>(() => file.Close());
    }

    [Theory]
    [InlineData(TimeUnit.Millis, false)]
    [InlineData(TimeUnit.Micros, false)]
    [InlineData(TimeUnit.Millis, true)]
    [InlineData(TimeUnit.Micros, true)]
    public void TemporalConversionsMatchReference(TimeUnit unit, bool adjusted)
    {
        var quantum = unit == TimeUnit.Millis ? 10000 : 10;
        foreach (var kind in new[] { DateTimeKind.Local, DateTimeKind.Utc, DateTimeKind.Unspecified })
        {
            var values = new[] {
                DateTime.SpecifyKind(DateTime.UnixEpoch.AddTicks(-quantum - 1), kind),
                DateTime.SpecifyKind(DateTime.UnixEpoch.AddTicks(quantum + 1), kind)
            };
            using var logical = LogicalType.Timestamp(adjusted, unit);
            var actual = WriteAndRead(values, logical);
            var reference = WriteReferenceAndRead(values, ParquetSharp.LogicalType.Timestamp(adjusted, (ParquetSharp.TimeUnit)unit));
            Assert.Equal(reference, actual);
            for (var index = 0; index < actual.Length; ++index) Assert.Equal(reference[index].Kind, actual[index].Kind);
        }
        var times = new[] { TimeSpan.FromTicks(-quantum - 1), TimeSpan.FromDays(2).Add(TimeSpan.FromTicks(1)),
            TimeSpan.MinValue, TimeSpan.MaxValue };
        Assert.Equal(
            WriteReferenceAndRead(times, ParquetSharp.LogicalType.Time(true, (ParquetSharp.TimeUnit)unit)),
            WriteAndRead(times, LogicalType.Time(true, unit)));
    }

    [Fact]
    public void TruncationAndInvalidUtf16MatchReference()
    {
        var decimals = new[] { -1.239m, 1.239m, 0.009m };
        Assert.Equal(WriteReferenceAndRead(decimals, ParquetSharp.LogicalType.Decimal(6, 2)),
            WriteAndRead(decimals, LogicalType.Decimal(6, 2)));
        var strings = new[] { "\ud800", "\udc00", "a\ud800b" };
        Assert.Equal(WriteReferenceAndRead(strings), WriteAndRead(strings));
    }

    private static void RoundTrip<T>(T[] values, LogicalType? logical = null)
    {
        var actual = WriteAndRead(values, logical);
        Assert.Equal(values.Length, actual.Length);
        for (var index = 0; index < values.Length; ++index)
        {
            if (values[index] is byte[] bytes) Assert.Equal(bytes, (byte[])(object)actual[index]!);
            else Assert.Equal(values[index], actual[index]);
        }
    }

    private static T[] WriteAndRead<T>(T[] values, LogicalType? logical = null)
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var file = new ParquetFileWriter(path, new Column[] { new Column<T>("value", logical) }))
            {
                using var group = file.AppendRowGroup();
                using var writer = group.NextColumn().LogicalWriter<T>(bufferLength: 2);
                writer.WriteBatch(values, 0, Math.Min(1, values.Length));
                writer.WriteBatch(values.AsSpan(Math.Min(1, values.Length)));
                file.Close();
            }
            return Read<T>(path, values.Length);
        }
        finally { File.Delete(path); }
    }

    private static T[] WriteReferenceAndRead<T>(T[] values, ParquetSharp.LogicalType? logical = null)
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var file = new ParquetSharp.ParquetFileWriter(path, new ParquetSharp.Column[] { new ParquetSharp.Column<T>("value", logical) }))
            {
                using var group = file.AppendRowGroup();
                using var writer = group.NextColumn().LogicalWriter<T>();
                writer.WriteBatch(values);
                file.Close();
            }
            return Read<T>(path, values.Length);
        }
        finally { logical?.Dispose(); File.Delete(path); }
    }

    private static T[] Read<T>(string path, int count)
    {
        using var reader = new ParquetSharp.ParquetFileReader(path);
        reader.LogicalReadConverterFactory = new ExactDecimalReadConverterFactory();
        reader.LogicalTypeFactory = new ParquetSharp.LogicalTypeFactory
        {
            DateAsDateOnly = true,
            TimeAsTimeOnly = typeof(T) == typeof(TimeOnly) || typeof(T) == typeof(TimeOnly?)
        };
        using var group = reader.RowGroup(0);
        using var logical = group.Column(0).LogicalReader<T>();
        return logical.ReadAll(count);
    }

    private sealed class ExactDecimalReadConverterFactory : ParquetSharp.LogicalReadConverterFactory
    {
        public override Delegate GetConverter<TLogical, TPhysical>(
            ParquetSharp.ColumnDescriptor descriptor, ParquetSharp.ColumnChunkMetaData metadata)
        {
            if (typeof(TPhysical) != typeof(ParquetSharp.FixedLenByteArray) || descriptor.TypeScale < 23
                || (typeof(TLogical) != typeof(decimal) && typeof(TLogical) != typeof(decimal?)))
                return base.GetConverter<TLogical, TPhysical>(descriptor, metadata);

            // ParquetSharp 25's double-based scale multiplier loses precision on .NET 11.
            var multiplier = 1m;
            for (var scale = 0; scale < descriptor.TypeScale; ++scale) multiplier *= 10m;
            var typeLength = descriptor.TypeLength;
            if (typeof(TLogical) == typeof(decimal))
                return (ParquetSharp.LogicalRead<decimal, ParquetSharp.FixedLenByteArray>.Converter)
                    ((source, _, destination, _) => ParquetSharp.LogicalRead.ConvertDecimal(source, destination, multiplier, typeLength));
            return (ParquetSharp.LogicalRead<decimal?, ParquetSharp.FixedLenByteArray>.Converter)
                ((source, definitions, destination, definedLevel) =>
                    ParquetSharp.LogicalRead.ConvertDecimal(source, definitions, destination, multiplier, typeLength, definedLevel));
        }
    }

    private static void AssertSchema<T>(LogicalType? logical = null, ParquetSharp.LogicalType? referenceLogical = null)
    {
        var path = Path.GetTempFileName();
        var referencePath = Path.GetTempFileName();
        try
        {
            using (var file = new ParquetFileWriter(path, new Column[] { new Column<T>("value", logical) })) file.Close();
            using (var file = new ParquetSharp.ParquetFileWriter(referencePath,
                new ParquetSharp.Column[] { new ParquetSharp.Column<T>("value", referenceLogical) })) file.Close();
            using var actualFile = new ParquetSharp.ParquetFileReader(path);
            using var expectedFile = new ParquetSharp.ParquetFileReader(referencePath);
            Assert.Equal(expectedFile.FileMetaData.Version, actualFile.FileMetaData.Version);
            var actual = actualFile.FileMetaData.Schema.Column(0);
            var expected = expectedFile.FileMetaData.Schema.Column(0);
            Assert.Equal(expected.PhysicalType, actual.PhysicalType);
            Assert.Equal(expected.TypeLength, actual.TypeLength);
            Assert.Equal(expected.TypePrecision, actual.TypePrecision);
            Assert.Equal(expected.TypeScale, actual.TypeScale);
            Assert.Equal(expected.MaxDefinitionLevel, actual.MaxDefinitionLevel);
            using var actualLogical = actual.LogicalType;
            using var expectedLogical = expected.LogicalType;
            Assert.Equal(expectedLogical.ToString(), actualLogical.ToString());
        }
        finally
        {
            logical?.Dispose();
            referenceLogical?.Dispose();
            File.Delete(path);
            File.Delete(referencePath);
        }
    }
}
