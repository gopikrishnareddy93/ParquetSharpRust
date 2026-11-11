using System;
using System.Numerics;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Types;
using ParquetSharpRust.Schema;
using ArrowTimeUnit = Apache.Arrow.Types.TimeUnit;

namespace ParquetSharpRust.Arrow;

internal abstract class ArrowColumn
{
    protected ArrowColumn(Field field) => Field = field;
    internal Field Field { get; }
    internal abstract Column Column { get; }
    internal abstract void Validate(IArrowArray array, int offset, int length);
    internal abstract void Write(ColumnWriter writer, IArrowArray array, int offset, int length);
    internal abstract IArrowArray Read(ColumnReader reader, int length);

    internal Node CreateSchemaNode(bool storeDecimalAsInteger)
    {
        var descriptor = new ColumnDescriptor(Column, storeDecimalAsInteger);
        return new PrimitiveNode(Field.Name, Field.IsNullable ? Repetition.Optional : Repetition.Required,
            descriptor.LogicalType, descriptor.PhysicalType, descriptor.TypeLength);
    }

    internal static ArrowColumn Create(Field field, ArrowWriterProperties properties)
    {
        CheckExtension(field);
        return field.DataType.TypeId switch
        {
            ArrowTypeId.Null => new NullColumn(field),
            ArrowTypeId.Boolean => Scalar<bool, BooleanArray, BooleanArray.Builder>(field, (a, i) => ((BooleanArray)a).GetValue(i)),
            ArrowTypeId.Int8 => Scalar<sbyte, Int8Array, Int8Array.Builder>(field, (a, i) => ((Int8Array)a).GetValue(i)),
            ArrowTypeId.UInt8 => Scalar<byte, UInt8Array, UInt8Array.Builder>(field, (a, i) => ((UInt8Array)a).GetValue(i)),
            ArrowTypeId.Int16 => Scalar<short, Int16Array, Int16Array.Builder>(field, (a, i) => ((Int16Array)a).GetValue(i)),
            ArrowTypeId.UInt16 => Scalar<ushort, UInt16Array, UInt16Array.Builder>(field, (a, i) => ((UInt16Array)a).GetValue(i)),
            ArrowTypeId.Int32 => Scalar<int, Int32Array, Int32Array.Builder>(field, (a, i) => ((Int32Array)a).GetValue(i)),
            ArrowTypeId.UInt32 => Scalar<uint, UInt32Array, UInt32Array.Builder>(field, (a, i) => ((UInt32Array)a).GetValue(i)),
            ArrowTypeId.Int64 => Scalar<long, Int64Array, Int64Array.Builder>(field, (a, i) => ((Int64Array)a).GetValue(i)),
            ArrowTypeId.UInt64 => Scalar<ulong, UInt64Array, UInt64Array.Builder>(field, (a, i) => ((UInt64Array)a).GetValue(i)),
            ArrowTypeId.HalfFloat => Scalar<Half, HalfFloatArray, HalfFloatArray.Builder>(field, (a, i) => ((HalfFloatArray)a).GetValue(i)),
            ArrowTypeId.Float => Scalar<float, FloatArray, FloatArray.Builder>(field, (a, i) => ((FloatArray)a).GetValue(i)),
            ArrowTypeId.Double => Scalar<double, DoubleArray, DoubleArray.Builder>(field, (a, i) => ((DoubleArray)a).GetValue(i)),
            ArrowTypeId.String => new ReferenceColumn<string>(field,
                (a, i) => ((StringArray)a).GetString(i),
                values => { var b = new StringArray.Builder(); foreach (var v in values) { if (v == null) b.AppendNull(); else b.Append(v); } return b.Build(); }),
            ArrowTypeId.Binary => new ReferenceColumn<byte[]>(field,
                (a, i) => a.IsNull(i) ? null : ((BinaryArray)a).GetBytes(i).ToArray(),
                values => { var b = new BinaryArray.Builder(); foreach (var v in values) { if (v == null) b.AppendNull(); else b.Append(v.AsSpan()); } return b.Build(); }),
            ArrowTypeId.Date32 => new ScalarColumn<DateOnly>(field,
                (a, i) => a.IsNull(i) ? null : DateOnly.FromDayNumber(checked(DateOnly.FromDateTime(DateTime.UnixEpoch).DayNumber + ((Date32Array)a).GetValue(i)!.Value)),
                values => Build<DateOnly, DateOnly, Date32Array, Date32Array.Builder>(values, new Date32Array.Builder(), v => v)),
            ArrowTypeId.Date64 => Date64(field),
            ArrowTypeId.Decimal32 or ArrowTypeId.Decimal64 or ArrowTypeId.Decimal128 or ArrowTypeId.Decimal256 => Decimal(field),
            ArrowTypeId.Time32 or ArrowTypeId.Time64 => Time(field),
            ArrowTypeId.Duration => Duration(field, properties),
            ArrowTypeId.Timestamp => Timestamp(field, properties),
            _ => throw new NotSupportedException($"Arrow field '{field.Name}' of type {field.DataType.Name} is not supported. Only supported flat scalar columns can be written.")
        };
    }

    internal static Field FromDescriptor(ColumnDescriptor descriptor)
    {
        using var path = descriptor.Path;
        if (descriptor.MaxRepetitionLevel != 0 || descriptor.MaxDefinitionLevel > 1 || path.ToDotVector().Length != 1)
            throw new NotSupportedException("Nested Parquet schemas are not supported by the Arrow bridge.");
        if (descriptor.Unit == ParquetSharpRust.TimeUnit.Nanos)
            throw new NotSupportedException("Nanosecond Parquet temporal columns are not supported by the Arrow bridge.");
        IArrowType type = descriptor.LogicalType switch
        {
            IntLogicalType integer => (integer.BitWidth, integer.IsSigned) switch
            {
                (8, true) => Int8Type.Default, (8, false) => UInt8Type.Default,
                (16, true) => Int16Type.Default, (16, false) => UInt16Type.Default,
                (32, true) => Int32Type.Default, (32, false) => UInt32Type.Default,
                (64, true) => Int64Type.Default, (64, false) => UInt64Type.Default,
                _ => throw new NotSupportedException("Unsupported integer annotation.")
            },
            StringLogicalType => StringType.Default,
            DateLogicalType => Date32Type.Default,
            NullLogicalType => NullType.Default,
            Float16LogicalType => HalfFloatType.Default,
            DecimalLogicalType number => new Decimal128Type(number.Precision, number.Scale),
            TimeLogicalType time => time.TimeUnit == ParquetSharpRust.TimeUnit.Millis
                ? new Time32Type(ArrowTimeUnit.Millisecond) : new Time64Type(ArrowTimeUnit.Microsecond),
            UuidLogicalType => new FixedSizeBinaryType(16),
            TimestampLogicalType timestamp => new TimestampType(
                timestamp.TimeUnit == ParquetSharpRust.TimeUnit.Millis ? ArrowTimeUnit.Millisecond : ArrowTimeUnit.Microsecond,
                timestamp.IsAdjustedToUtc ? "UTC" : (string?)null),
            NoneLogicalType => descriptor.PhysicalType switch
            {
                PhysicalType.Boolean => BooleanType.Default, PhysicalType.Int32 => Int32Type.Default,
                PhysicalType.Int64 => Int64Type.Default, PhysicalType.Float => FloatType.Default,
                PhysicalType.Double => DoubleType.Default, PhysicalType.ByteArray => BinaryType.Default,
                PhysicalType.FixedLenByteArray => new FixedSizeBinaryType(descriptor.TypeLength),
                _ => throw new NotSupportedException("Unsupported Arrow physical type.")
            },
            _ => throw new NotSupportedException($"Parquet logical type {descriptor.LogicalType} is not supported by the Arrow bridge.")
        };
        return new Field(descriptor.Name, type, descriptor.MaxDefinitionLevel != 0);
    }

    internal static ArrowColumn ForRead(Field field)
    {
        CheckExtension(field);
        if (field.DataType.TypeId == ArrowTypeId.FixedSizedBinary && field.DataType is FixedSizeBinaryType binary)
            return new ReferenceColumn<byte[]>(field,
                (a, i) => a.IsNull(i) ? null : ((FixedSizeBinaryArray)a).GetBytes(i).ToArray(),
                values =>
                {
                    var bytes = new ArrowBuffer.Builder<byte>();
                    var validity = new ArrowBuffer.BitmapBuilder();
                    var nulls = 0;
                    foreach (var value in values)
                    {
                        validity.Append(value != null);
                        if (value == null) ++nulls;
                        bytes.Append(value ?? new byte[binary.ByteWidth]);
                    }
                    return new FixedSizeBinaryArray(new ArrayData(binary, values.Length, nulls, 0,
                        new[] { validity.Build(), bytes.Build() }));
                });
        return Create(field, new ArrowWriterProperties(coerce: true, unit: ArrowTimeUnit.Microsecond, storeSchema: true));
    }

    private static ArrowColumn Decimal(Field field)
    {
        var (precision, scale) = DecimalParameters(field.DataType);
        if (precision < 1 || precision > 29 || scale < 0 || scale > 28 || scale > precision)
            throw new NotSupportedException("Arrow decimals require precision 1..29 and scale 0..min(precision, 28). Values must fit System.Decimal's 96-bit unscaled magnitude.");
        return new ScalarColumn<decimal>(field, (a, i) =>
        {
            if (a.IsNull(i)) return null;
            var unscaled = new BigInteger(((FixedSizeBinaryArray)a).GetBytes(i), isUnsigned: false, isBigEndian: false);
            var magnitude = BigInteger.Abs(unscaled);
            if (magnitude >= BigInteger.Pow(10, precision) || magnitude > (BigInteger.One << 96) - 1)
                throw new OverflowException("Arrow decimal exceeds its declared precision or System.Decimal's 96-bit unscaled magnitude.");
            return new decimal((int)(uint)(magnitude & uint.MaxValue),
                (int)(uint)((magnitude >> 32) & uint.MaxValue), (int)(uint)((magnitude >> 64) & uint.MaxValue),
                unscaled.Sign < 0, (byte)scale);
        }, values =>
        {
            if (field.DataType is Decimal32Type decimal32)
            {
                var builder = new Decimal32Array.Builder(decimal32);
                foreach (var value in values) { if (value.HasValue) builder.Append(value.Value); else builder.AppendNull(); }
                return builder.Build();
            }
            if (field.DataType is Decimal64Type decimal64)
            {
                var builder = new Decimal64Array.Builder(decimal64);
                foreach (var value in values) { if (value.HasValue) builder.Append(value.Value); else builder.AppendNull(); }
                return builder.Build();
            }
            if (field.DataType is Decimal128Type decimal128)
            {
                var builder = new Decimal128Array.Builder(decimal128);
                foreach (var value in values) { if (value.HasValue) builder.Append(value.Value); else builder.AppendNull(); }
                return builder.Build();
            }
            var wideBuilder = new Decimal256Array.Builder((Decimal256Type)field.DataType);
            foreach (var value in values) { if (value.HasValue) wideBuilder.Append(value.Value); else wideBuilder.AppendNull(); }
            return wideBuilder.Build();
        }, LogicalType.Decimal(precision, scale));
    }

    internal static (int Precision, int Scale) DecimalParameters(IArrowType type) => type switch
    {
        Decimal32Type number => (number.Precision, number.Scale),
        Decimal64Type number => (number.Precision, number.Scale),
        Decimal128Type number => (number.Precision, number.Scale),
        Decimal256Type number => (number.Precision, number.Scale),
        _ => throw new ArgumentException("Expected a decimal type.", nameof(type))
    };

    private static ArrowColumn Date64(Field field) => new ScalarColumn<DateOnly>(field, (a, i) =>
    {
        if (a.IsNull(i)) return null;
        var millis = ((Date64Array)a).GetValue(i)!.Value;
        if (millis % 86400000 != 0) throw new ArgumentException("Date64 values must be exact whole days; time-of-day would be lost in Parquet DATE.");
        return DateOnly.FromDayNumber(checked(new DateOnly(1970, 1, 1).DayNumber + checked((int)(millis / 86400000))));
    }, values => Build<DateOnly, DateOnly, Date64Array, Date64Array.Builder>(values, new Date64Array.Builder(), v => v));

    private static ArrowColumn Time(Field field)
    {
        var unit = ((TimeType)field.DataType).Unit;
        if (unit == ArrowTimeUnit.Nanosecond)
            throw new NotSupportedException("Nanosecond Parquet temporal columns are not supported by the Arrow bridge.");
        var perSecond = UnitsPerSecond(unit);
        return new ScalarColumn<TimeSpan>(field, (a, i) =>
        {
            if (a.IsNull(i)) return null;
            var raw = a is Time32Array time32 ? time32.GetValue(i)!.Value : ((Time64Array)a).GetValue(i)!.Value;
            if (raw < 0 || raw >= 86400 * perSecond)
                throw new ArgumentOutOfRangeException(nameof(a), "Arrow time values must be within a single day.");
            return TimeSpan.FromTicks(checked(raw * (TimeSpan.TicksPerSecond / perSecond)));
        }, values =>
        {
            long Raw(TimeSpan value)
            {
                if (value.Ticks < 0 || value.Ticks >= TimeSpan.TicksPerDay)
                    throw new ParquetException("Parquet TIME value is outside a single day.");
                var ticksPerUnit = TimeSpan.TicksPerSecond / perSecond;
                if (value.Ticks % ticksPerUnit != 0)
                    throw new ParquetException("Stored Arrow time unit would lose precision.");
                return value.Ticks / ticksPerUnit;
            }
            if (field.DataType is Time32Type time32)
            {
                var builder = new Time32Array.Builder(time32);
                foreach (var value in values) { if (value.HasValue) builder.Append(checked((int)Raw(value.Value))); else builder.AppendNull(); }
                return builder.Build();
            }
            var wideBuilder = new Time64Array.Builder((Time64Type)field.DataType);
            foreach (var value in values) { if (value.HasValue) wideBuilder.Append(Raw(value.Value)); else wideBuilder.AppendNull(); }
            return wideBuilder.Build();
        }, LogicalType.Time(false, unit == ArrowTimeUnit.Microsecond ? ParquetSharpRust.TimeUnit.Micros : ParquetSharpRust.TimeUnit.Millis));
    }

    private static ArrowColumn Duration(Field field, ArrowWriterProperties properties)
    {
        if (!properties.StoreSchema)
            throw new NotSupportedException("Duration requires StoreSchema to preserve its unit on Parquet INT64 storage.");
        var type = (DurationType)field.DataType;
        return new ScalarColumn<long>(field, (a, i) => ((DurationArray)a).GetValue(i),
            values => Build<long, long, DurationArray, DurationArray.Builder>(values, new DurationArray.Builder(type), v => v),
            LogicalType.None());
    }

    private static ArrowColumn Scalar<T, TArray, TBuilder>(Field field, Func<IArrowArray, int, T?> get)
        where T : struct
        where TArray : IArrowArray
        where TBuilder : IArrowArrayBuilder<T, TArray, TBuilder>, new()
        => new ScalarColumn<T>(field, get, values => Build<T, T, TArray, TBuilder>(values, new TBuilder(), v => v));

    private static IArrowArray Build<T, TArrow, TArray, TBuilder>(T?[] values, TBuilder builder, Func<T, TArrow> convert)
        where T : struct where TArray : IArrowArray
        where TBuilder : IArrowArrayBuilder<TArrow, TArray, TBuilder>
    {
        foreach (var value in values)
        {
            if (value.HasValue) builder.Append(convert(value.Value));
            else builder.AppendNull();
        }
        return builder.Build(null);
    }

    private static ArrowColumn Timestamp(Field field, ArrowWriterProperties properties)
    {
        var type = (TimestampType)field.DataType;
        var unit = properties.CoerceTimestampsEnabled ? properties.CoerceTimestampsUnit : type.Unit;
        if (unit != ArrowTimeUnit.Millisecond && unit != ArrowTimeUnit.Microsecond)
            throw new NotSupportedException("Timestamp output requires milliseconds or microseconds; use CoerceTimestamps for other units.");
        if (!string.IsNullOrEmpty(type.Timezone) && type.Timezone != "UTC" && !properties.StoreSchema)
            throw new NotSupportedException("Non-UTC timezone names require StoreSchema to preserve the Arrow timezone.");
        return new ScalarColumn<DateTime>(field, (a, i) =>
        {
            if (a.IsNull(i)) return null;
            var value = ((TimestampArray)a).GetValue(i)!.Value;
            var sourcePerSecond = UnitsPerSecond(type.Unit);
            var targetPerSecond = UnitsPerSecond(unit);
            long coerced;
            if (sourcePerSecond > targetPerSecond)
            {
                var divisor = sourcePerSecond / targetPerSecond;
                if (value % divisor != 0 && !properties.TruncatedTimestampsAllowed)
                    throw new ArgumentException("Timestamp coercion would lose precision. Enable AllowTruncatedTimestamps to permit truncation.");
                coerced = value / divisor;
            }
            else coerced = checked(value * (targetPerSecond / sourcePerSecond));
            return new DateTime(checked(DateTime.UnixEpoch.Ticks + coerced * (TimeSpan.TicksPerSecond / targetPerSecond)),
                string.IsNullOrEmpty(type.Timezone) ? DateTimeKind.Unspecified : DateTimeKind.Utc);
        }, values => Build<DateTime, DateTimeOffset, TimestampArray, TimestampArray.Builder>(
            values, new TimestampArray.Builder(type), value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))),
            LogicalType.Timestamp(!string.IsNullOrEmpty(type.Timezone),
                unit == ArrowTimeUnit.Millisecond ? ParquetSharpRust.TimeUnit.Millis : ParquetSharpRust.TimeUnit.Micros));
    }

    private static long UnitsPerSecond(ArrowTimeUnit unit) => unit switch
    {
        ArrowTimeUnit.Second => 1, ArrowTimeUnit.Millisecond => 1000,
        ArrowTimeUnit.Microsecond => 1000000, ArrowTimeUnit.Nanosecond => 1000000000,
        _ => throw new ArgumentOutOfRangeException(nameof(unit))
    };

    protected void CheckArray(IArrowArray array, int offset, int length)
    {
        if (array == null) throw new ArgumentNullException(nameof(array));
        if (!SameType(Field.DataType, array.Data.DataType)) throw new ArgumentException($"Array type does not match field '{Field.Name}'.");
        if (offset < 0 || length < 0 || offset > array.Length - length) throw new ArgumentOutOfRangeException(nameof(length));
        if (!Field.IsNullable)
            for (var i = offset; i < offset + length; ++i)
                if (array.IsNull(i)) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
    }

    internal static bool SameType(IArrowType left, IArrowType right)
        => left.TypeId == right.TypeId && left switch
        {
            TimestampType timestamp => right is TimestampType other && timestamp.Unit == other.Unit && timestamp.Timezone == other.Timezone,
            Decimal32Type or Decimal64Type or Decimal128Type or Decimal256Type => DecimalParameters(left) == DecimalParameters(right),
            FixedSizeBinaryType binary => right is FixedSizeBinaryType other && binary.ByteWidth == other.ByteWidth,
            TimeType time => right is TimeType other && time.Unit == other.Unit,
            DurationType duration => right is DurationType other && duration.Unit == other.Unit,
            _ => true
        };

    private static void CheckExtension(Field field)
    {
        if (field.Metadata != null && (field.Metadata.ContainsKey("ARROW:extension:name") || field.Metadata.ContainsKey("ARROW:extension:metadata")))
            throw new NotSupportedException("Arrow extension types are not supported.");
    }

    private sealed class ScalarColumn<T> : ArrowColumn where T : struct
    {
        internal ScalarColumn(Field field, Func<IArrowArray, int, T?> get, Func<T?[], IArrowArray> build, LogicalType? logical = null)
            : base(field)
        {
            _get = get;
            _build = build;
            Column = new Column(field.IsNullable ? typeof(T?) : typeof(T), field.Name, logical);
        }
        internal override Column Column { get; }
        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            for (var i = offset; i < offset + length; ++i) _ = _get(array, i);
        }
        internal override void Write(ColumnWriter writer, IArrowArray array, int offset, int length)
        {
            if (Field.IsNullable)
            {
                var values = new T?[length];
                for (var i = 0; i < length; ++i) values[i] = _get(array, offset + i);
                using var logical = writer.LogicalWriter<T?>();
                logical.WriteBatch(values);
            }
            else
            {
                var values = new T[length];
                for (var i = 0; i < length; ++i) values[i] = _get(array, offset + i)!.Value;
                using var logical = writer.LogicalWriter<T>();
                logical.WriteBatch(values);
            }
        }
        internal override IArrowArray Read(ColumnReader reader, int length)
        {
            using var logical = reader.LogicalReader<T?>();
            var values = logical.ReadAll(length);
            if (values.Length != length) throw new ParquetException("Column ended before the declared row count.");
            return _build(values);
        }
        private readonly Func<IArrowArray, int, T?> _get;
        private readonly Func<T?[], IArrowArray> _build;
    }

    private sealed class ReferenceColumn<T> : ArrowColumn where T : class
    {
        internal ReferenceColumn(Field field, Func<IArrowArray, int, T?> get, Func<T?[], IArrowArray> build) : base(field)
        { _get = get; _build = build; Column = new Column(typeof(T), field.Name); }
        internal override Column Column { get; }
        internal override void Validate(IArrowArray array, int offset, int length) => CheckArray(array, offset, length);
        internal override void Write(ColumnWriter writer, IArrowArray array, int offset, int length)
        {
            var values = new T?[length];
            for (var i = 0; i < length; ++i) values[i] = _get(array, offset + i);
            using var logical = writer.LogicalWriter<T?>();
            logical.WriteBatch(values);
        }
        internal override IArrowArray Read(ColumnReader reader, int length)
        {
            using var logical = reader.LogicalReader<T?>();
            var values = logical.ReadAll(length);
            if (values.Length != length) throw new ParquetException("Column ended before the declared row count.");
            return _build(values);
        }
        private readonly Func<IArrowArray, int, T?> _get;
        private readonly Func<T?[], IArrowArray> _build;
    }

    private sealed class NullColumn : ArrowColumn
    {
        internal NullColumn(Field field) : base(field) =>
            Column = new Column(field.IsNullable ? typeof(int?) : typeof(int), field.Name, LogicalType.Null());
        internal override Column Column { get; }
        internal override void Validate(IArrowArray array, int offset, int length) => CheckArray(array, offset, length);
        internal override void Write(ColumnWriter writer, IArrowArray array, int offset, int length)
        {
            if (Field.IsNullable)
            {
                using var logical = writer.LogicalWriter<int?>();
                logical.WriteBatch(new int?[length]);
            }
            else
            {
                using var logical = writer.LogicalWriter<int>();
                logical.WriteBatch(System.Array.Empty<int>());
            }
        }
        internal override IArrowArray Read(ColumnReader reader, int length)
        {
            if (reader.Skip(length) != length) throw new ParquetException("Column ended before the declared row count.");
            return new NullArray(length);
        }
    }
}
