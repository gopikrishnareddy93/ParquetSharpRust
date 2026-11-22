using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ParquetSharpRust;

public class LogicalTypeFactory
{
    public LogicalTypeFactory()
        : this(DefaultPrimitiveMapping)
    {
    }

    public LogicalTypeFactory(IReadOnlyDictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)> primitiveMapping)
    {
        if (primitiveMapping == null) throw new ArgumentNullException(nameof(primitiveMapping));
        var copy = new Dictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)>();
        foreach (var entry in primitiveMapping)
        {
            if (entry.Key == null) throw new ArgumentException("Primitive mapping keys cannot be null.", nameof(primitiveMapping));
            if (entry.Value.Item1 == null) throw new ArgumentException("Primitive mapping logical types cannot be null.", nameof(primitiveMapping));
            copy.Add(entry.Key, entry.Value);
        }
        _primitiveMapping = new ReadOnlyDictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)>(copy);
    }

    public static readonly IReadOnlyDictionary<PhysicalType, Type> DefaultPhysicalTypeMapping =
        new ReadOnlyDictionary<PhysicalType, Type>(new Dictionary<PhysicalType, Type>
        {
            [PhysicalType.Boolean] = typeof(bool),
            [PhysicalType.Int32] = typeof(int),
            [PhysicalType.Int64] = typeof(long),
            [PhysicalType.Int96] = typeof(Int96),
            [PhysicalType.Float] = typeof(float),
            [PhysicalType.Double] = typeof(double),
            [PhysicalType.ByteArray] = typeof(byte[]),
            [PhysicalType.FixedLenByteArray] = typeof(byte[])
        });

    public static readonly IReadOnlyDictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)> DefaultPrimitiveMapping =
        new ReadOnlyDictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)>(CreatePrimitiveMapping());

    public static readonly LogicalTypeFactory Default = new LogicalTypeFactory();

    public virtual bool IsSupported(Type type)
    {
        if (type == null) throw new ArgumentNullException(nameof(type));
        return TryGetParquetTypes(type, out _);
    }

    public virtual bool TryGetParquetTypes(
        Type logicalSystemType,
        out (LogicalType logicalType, Repetition repetition, PhysicalType physicalType) entry)
    {
        if (logicalSystemType == null) throw new ArgumentNullException(nameof(logicalSystemType));
        if (_primitiveMapping.TryGetValue(logicalSystemType, out entry)) return true;
        var underlying = Nullable.GetUnderlyingType(logicalSystemType);
        if (underlying != null && _primitiveMapping.TryGetValue(underlying, out var value))
        {
            entry = (value.Item1, Repetition.Optional, value.Item3);
            return true;
        }
        entry = default;
        return false;
    }

    public virtual (Type physicalType, Type logicalType) GetSystemTypes(ColumnDescriptor descriptor) =>
        GetSystemTypesCore(descriptor, null);

    public virtual (Type physicalType, Type logicalType) GetSystemTypes(ColumnDescriptor descriptor, Type? columnLogicalTypeOverride) =>
        columnLogicalTypeOverride == null
            ? GetSystemTypes(descriptor)
            : GetSystemTypesCore(descriptor, columnLogicalTypeOverride);

    private (Type, Type) GetSystemTypesCore(ColumnDescriptor descriptor, Type? columnLogicalTypeOverride)
    {
        if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
        if (descriptor.Logical == 13 && !descriptor.Nullable)
            throw new ArgumentOutOfRangeException("logicalType", "The null logical type may only be used with optional columns");
        var logicalType = columnLogicalTypeOverride ?? SystemTypeFor(descriptor);
        descriptor.ValidateTemporalType(logicalType);
        if ((logicalType == typeof(decimal) || logicalType == typeof(decimal?)) && descriptor.Logical == 3)
            return (logicalType, DefaultPhysicalTypeMapping[descriptor.PhysicalType]);
        if (columnLogicalTypeOverride == null && descriptor.Logical == 6 && descriptor.Unit != TimeUnit.Nanos && !TimeAsTimeOnly)
            return (typeof(TimeSpan), descriptor.Unit == TimeUnit.Millis ? typeof(int) : typeof(long));
        if (logicalType == typeof(ByteArray) || logicalType == typeof(ByteArray?))
            return (logicalType, typeof(ByteArray));
        if (logicalType == typeof(FixedLenByteArray) || logicalType == typeof(FixedLenByteArray?))
            return (logicalType, typeof(FixedLenByteArray));
        if (logicalType != typeof(decimal) && logicalType != typeof(decimal?) && !TryGetParquetTypes(logicalType, out _))
            throw new NotSupportedException($"Logical type {logicalType} is not supported by this factory.");
        return (logicalType, DefaultPhysicalTypeMapping[descriptor.PhysicalType]);
    }

    public virtual (LogicalType logicalType, PhysicalType physicalType) GetTypesOverride(
        LogicalType? logicalTypeOverride, LogicalType? logicalType, PhysicalType physicalType)
    {
        if (logicalTypeOverride == null || logicalTypeOverride is NoneLogicalType)
        {
            if (logicalType == null)
                throw new ArgumentNullException(nameof(logicalType), "both logicalType and logicalTypeOverride are null");
            return (logicalTypeOverride ?? logicalType, physicalType);
        }
        if (logicalTypeOverride is TimeLogicalType timeLogicalType && timeLogicalType.TimeUnit == TimeUnit.Millis)
            physicalType = PhysicalType.Int32;
        return (logicalTypeOverride, physicalType);
    }

    public bool DateAsDateOnly { get; set; }
    public bool TimeAsTimeOnly { get; set; }

    private Type SystemTypeFor(ColumnDescriptor descriptor)
    {
        if (descriptor.Logical == 7) return DateAsDateOnly ? typeof(DateOnly) : typeof(Date);
        if (descriptor.Logical == 6) return descriptor.Unit == TimeUnit.Nanos ? typeof(TimeSpanNanos)
            : TimeAsTimeOnly ? typeof(TimeOnly) : typeof(TimeSpan);
        if (descriptor.Logical == 0 && descriptor.PhysicalType == PhysicalType.ByteArray
            && descriptor.Type == typeof(byte[])
            && TryGetParquetTypes(typeof(ByteArray), out var byteArrayEntry)
            && byteArrayEntry.logicalType is NoneLogicalType
            && byteArrayEntry.physicalType == PhysicalType.ByteArray
            && (byteArrayEntry.repetition == (descriptor.Nullable ? Repetition.Optional : Repetition.Required)
                || !TryGetParquetTypes(typeof(byte[]), out _)))
            return typeof(ByteArray);
        if (descriptor.Type != typeof(object)) return descriptor.Type;
        if (descriptor.Logical == 1)
            return (descriptor.BitWidth, descriptor.Signed) switch
            {
                (8, true) => typeof(sbyte), (8, false) => typeof(byte),
                (16, true) => typeof(short), (16, false) => typeof(ushort),
                (32, true) => typeof(int), (32, false) => typeof(uint),
                (64, true) => typeof(long), (64, false) => typeof(ulong),
                _ => throw new NotSupportedException("Unsupported integer bit width.")
            };
        if (descriptor.Logical is 2 or 8 or 9) return typeof(string);
        if (descriptor.Logical == 3) return typeof(decimal);
        if (descriptor.Logical == 4) return typeof(Guid);
        if (descriptor.Logical == 5) return descriptor.Unit == TimeUnit.Nanos ? typeof(DateTimeNanos) : typeof(DateTime);
        if (descriptor.Logical == 11) return typeof(Half);
        if (descriptor.PhysicalType == PhysicalType.FixedLenByteArray)
            return descriptor.Logical == 3 ? typeof(decimal) : typeof(byte[]);
        if (descriptor.PhysicalType == PhysicalType.ByteArray) return typeof(byte[]);
        return DefaultPhysicalTypeMapping[descriptor.PhysicalType];
    }

    private static Dictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)> CreatePrimitiveMapping()
    {
        var required = Repetition.Required;
        var optional = Repetition.Optional;
        return new Dictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)>
        {
            [typeof(bool)] = (LogicalType.None(), required, PhysicalType.Boolean),
            [typeof(sbyte)] = (LogicalType.Int(8, true), required, PhysicalType.Int32),
            [typeof(byte)] = (LogicalType.Int(8, false), required, PhysicalType.Int32),
            [typeof(short)] = (LogicalType.Int(16, true), required, PhysicalType.Int32),
            [typeof(ushort)] = (LogicalType.Int(16, false), required, PhysicalType.Int32),
            [typeof(int)] = (LogicalType.Int(32, true), required, PhysicalType.Int32),
            [typeof(uint)] = (LogicalType.Int(32, false), required, PhysicalType.Int32),
            [typeof(long)] = (LogicalType.Int(64, true), required, PhysicalType.Int64),
            [typeof(ulong)] = (LogicalType.Int(64, false), required, PhysicalType.Int64),
            [typeof(Int96)] = (LogicalType.None(), required, PhysicalType.Int96),
            [typeof(float)] = (LogicalType.None(), required, PhysicalType.Float),
            [typeof(double)] = (LogicalType.None(), required, PhysicalType.Double),
            [typeof(Half)] = (LogicalType.Float16(), required, PhysicalType.FixedLenByteArray),
            [typeof(string)] = (LogicalType.String(), optional, PhysicalType.ByteArray),
            [typeof(byte[])] = (LogicalType.None(), optional, PhysicalType.ByteArray),
            [typeof(Guid)] = (LogicalType.Uuid(), required, PhysicalType.FixedLenByteArray),
            [typeof(Date)] = (LogicalType.Date(), required, PhysicalType.Int32),
            [typeof(DateTime)] = (LogicalType.Timestamp(true, TimeUnit.Micros), required, PhysicalType.Int64),
            [typeof(DateTimeNanos)] = (LogicalType.Timestamp(true, TimeUnit.Nanos), required, PhysicalType.Int64),
            [typeof(TimeSpan)] = (LogicalType.Time(true, TimeUnit.Micros), required, PhysicalType.Int64),
            [typeof(TimeSpanNanos)] = (LogicalType.Time(true, TimeUnit.Nanos), required, PhysicalType.Int64),
            [typeof(DateOnly)] = (LogicalType.Date(), required, PhysicalType.Int32),
            [typeof(TimeOnly)] = (LogicalType.Time(true, TimeUnit.Micros), required, PhysicalType.Int64)
        };
    }

    private readonly IReadOnlyDictionary<Type, (LogicalType logicalType, Repetition repetition, PhysicalType physicalType)> _primitiveMapping;
}
