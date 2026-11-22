using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestLogicalType
{
    [Fact]
    public void TypeDescriptionsAndEqualityMatchReference()
    {
        var values = new List<LogicalType>
        {
            LogicalType.None(), LogicalType.String(), LogicalType.Uuid(), LogicalType.Date(),
            LogicalType.Interval(), LogicalType.Null(), LogicalType.Float16()
        };
        var reference = new List<ParquetSharp.LogicalType> {
            ParquetSharp.LogicalType.None(), ParquetSharp.LogicalType.String(), ParquetSharp.LogicalType.Uuid(), ParquetSharp.LogicalType.Date(),
            ParquetSharp.LogicalType.Interval(), ParquetSharp.LogicalType.Null(), ParquetSharp.LogicalType.Float16()
        };
        foreach (var width in new[] { 8, 16, 32, 64 })
        {
            foreach (var signed in new[] { false, true })
            {
                values.Add(LogicalType.Int(width, signed));
                reference.Add(ParquetSharp.LogicalType.Int(width, signed));
            }
        }
        foreach (var precision in new[] { 1, 18, 29 })
        {
            foreach (var scale in new[] { 0, 1 })
            {
                values.Add(LogicalType.Decimal(precision, scale));
                reference.Add(ParquetSharp.LogicalType.Decimal(precision, scale));
            }
        }
        foreach (var adjusted in new[] { false, true })
        {
            foreach (var unit in new[] { TimeUnit.Millis, TimeUnit.Micros })
            {
                values.Add(LogicalType.Time(adjusted, unit));
                reference.Add(ParquetSharp.LogicalType.Time(adjusted, (ParquetSharp.TimeUnit)unit));
                values.Add(LogicalType.Timestamp(adjusted, unit));
                reference.Add(ParquetSharp.LogicalType.Timestamp(adjusted, (ParquetSharp.TimeUnit)unit));
            }
        }
        values.Add(LogicalType.Decimal(18));
        reference.Add(ParquetSharp.LogicalType.Decimal(18));
        values.Add(LogicalType.Timestamp(true, TimeUnit.Micros));
        reference.Add(ParquetSharp.LogicalType.Timestamp(true, ParquetSharp.TimeUnit.Micros));
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            for (var index = 0; index < values.Count; ++index)
            {
                var ours = values[index];
                Assert.Equal((int)reference[index].Type, (int)ours.Type);
                Assert.Equal(reference[index].ToString(), ours.ToString());
                Assert.False(ours.Equals((LogicalType?)null));
                for (var other = 0; other < values.Count; ++other)
                {
                    var expected = reference[index].Equals(reference[other]);
                    Assert.Equal(expected, ours.Equals(values[other]));
                    Assert.Equal(expected, EqualityComparer<LogicalType>.Default.Equals(ours, values[other]));
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            foreach (var value in values) value.Dispose();
            foreach (var value in reference) value.Dispose();
        }
    }

    [Fact]
    public void LogicalTypeEnumValuesMatchReference()
    {
        foreach (var name in Enum.GetNames<ParquetSharp.LogicalTypeEnum>())
            Assert.Equal((int)Enum.Parse<ParquetSharp.LogicalTypeEnum>(name), (int)Enum.Parse<LogicalTypeEnum>(name));
        Assert.Equal(20, (int)LogicalTypeEnum.File);
    }

    [Fact]
    public void ByteArrayAnnotationFactoriesMatchReference()
    {
        using var oursEnum = LogicalType.Enum();
        using var oursJson = LogicalType.Json();
        using var oursBson = LogicalType.Bson();
        using var referenceEnum = ParquetSharp.LogicalType.Enum();
        using var referenceJson = ParquetSharp.LogicalType.Json();
        using var referenceBson = ParquetSharp.LogicalType.Bson();
        Assert.Equal(referenceEnum.Type.ToString(), oursEnum.Type.ToString());
        Assert.Equal(referenceJson.Type.ToString(), oursJson.Type.ToString());
        Assert.Equal(referenceBson.Type.ToString(), oursBson.Type.ToString());
        Assert.Equal(referenceEnum.ToString(), oursEnum.ToString());
        Assert.Equal(referenceJson.ToString(), oursJson.ToString());
        Assert.Equal(referenceBson.ToString(), oursBson.ToString());
    }

    [Theory]
    [InlineData(false, ParquetSharpRust.TimeUnit.Millis, false)]
    [InlineData(true, ParquetSharpRust.TimeUnit.Micros, true)]
    public void TimestampForceConvertedTypeMatchesReference(
        bool adjustedToUtc,
        ParquetSharpRust.TimeUnit timeUnit,
        bool forceSetConvertedType)
    {
        using var actual = LogicalType.Timestamp(adjustedToUtc, timeUnit, forceSetConvertedType);
        using var expected = ParquetSharp.LogicalType.Timestamp(
            adjustedToUtc, (ParquetSharp.TimeUnit)timeUnit, forceSetConvertedType);
        var actualTimestamp = Assert.IsType<TimestampLogicalType>(actual);
        var expectedTimestamp = Assert.IsType<ParquetSharp.TimestampLogicalType>(expected);
        Assert.Equal(expectedTimestamp.ForceSetConvertedType, actualTimestamp.ForceSetConvertedType);
        Assert.Equal(expectedTimestamp.IsFromConvertedType, actualTimestamp.IsFromConvertedType);
        Assert.Equal(expected.ToString(), actual.ToString());
    }

    [Fact]
    public void DefaultPrimitiveMappingsMatchReferenceForSupportedTypes()
    {
        var types = new[]
        {
            typeof(bool), typeof(sbyte), typeof(byte), typeof(short), typeof(ushort),
            typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(Half), typeof(float),
            typeof(double), typeof(string), typeof(byte[]), typeof(Guid),
            typeof(DateTime), typeof(TimeSpan)
        };
        var ours = new LogicalTypeFactory();
        foreach (var type in types)
        {
            Assert.True(ours.IsSupported(type));
            Assert.True(ours.TryGetParquetTypes(type, out var actual));
            Assert.True(ParquetSharp.LogicalTypeFactory.Default.TryGetParquetTypes(type, out var expected));
            Assert.Equal((int)expected.Item2, (int)actual.Item2);
            Assert.Equal((int)expected.Item3, (int)actual.Item3);
            Assert.Equal((int)expected.Item1!.Type, (int)actual.Item1!.Type);
        }
        Assert.True(ours.IsSupported(typeof(int?)));
        Assert.True(ours.TryGetParquetTypes(typeof(int?), out var nullable));
        Assert.Equal(Repetition.Optional, nullable.Item2);
        Assert.False(ours.IsSupported(typeof(decimal)));
        Assert.False(ours.TryGetParquetTypes(typeof(decimal), out _));
        Assert.Throws<ArgumentNullException>(() => ours.IsSupported(null!));
    }

    [Fact]
    public void DescriptorLogicalTypesHaveValueSemanticsAndIndependentLifetimes()
    {
        using var stream = new System.IO.MemoryStream();
        using var writer = new ParquetFileWriter(stream,
            new Column[] { new Column<decimal>("amount", LogicalType.Decimal(18, 2)) });
        var descriptor = writer.Schema.Column(0);
        using var first = descriptor.LogicalType;
        using var second = descriptor.LogicalType;
        Assert.NotSame(first, second);
        Assert.True(first.Equals(second));
        Assert.Equal(LogicalTypeEnum.Decimal, first.Type);
        first.Dispose();
        Assert.Equal("Decimal(precision=18, scale=2)", second.ToString());
        writer.Close();
        writer.Dispose();
        using var afterDisposal = descriptor.LogicalType;
        Assert.True(second.Equals(afterDisposal));
    }

    [Fact]
    public void VariantLogicalTypeMatchesReference()
    {
        using var defaultVariant = LogicalType.Variant();
        var typedDefault = Assert.IsType<VariantLogicalType>(defaultVariant);
        Assert.Equal(1, VariantLogicalType.DefaultSpecificationVersion);
        Assert.Equal(1, typedDefault.SpecificationVersion);
        Assert.Equal(LogicalTypeEnum.Variant, defaultVariant.Type);
        Assert.Equal("Variant(1)", defaultVariant.ToString());
        Assert.True(defaultVariant.Equals(LogicalType.Variant(1)));

        using var customVariant = LogicalType.Variant(2);
        var typedCustom = Assert.IsType<VariantLogicalType>(customVariant);
        Assert.Equal(2, typedCustom.SpecificationVersion);
        Assert.Equal("Variant(2)", customVariant.ToString());
        Assert.False(defaultVariant.Equals(customVariant));

        var exZero = Assert.Throws<ParquetException>(() => LogicalType.Variant(0));
        Assert.Contains("Specification version must be positive", exZero.Message);
        var exNegative = Assert.Throws<ParquetException>(() => LogicalType.Variant(-1));
        Assert.Contains("Specification version must be positive", exNegative.Message);
    }

    [Fact]
    public void FileLogicalTypePropertiesAndEquality()
    {
        using var file = LogicalType.File();
        Assert.IsType<FileLogicalType>(file);
        Assert.Equal(LogicalTypeEnum.File, file.Type);
        Assert.Equal("File", file.ToString());
        Assert.True(file.Equals(LogicalType.File()));
        Assert.False(file.Equals(LogicalType.None()));
        Assert.False(file.Equals(LogicalType.Variant()));
        Assert.False(file.Equals(null));
    }
}
