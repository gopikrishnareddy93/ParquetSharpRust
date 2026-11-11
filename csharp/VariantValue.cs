using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TextEncoding = System.Text.Encoding;
using ParquetSharpRust.Interop;
using ParquetSharpRust.Interop.Generated;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public readonly unsafe struct VariantValue : IEquatable<VariantValue>
{
    public VariantValue(byte[] metadata, byte[] value)
    {
        if (metadata == null) throw new ArgumentNullException(nameof(metadata));
        if (value == null) throw new ArgumentNullException(nameof(value));
        ValidateBinary(metadata, value);
        _metadata = (byte[])metadata.Clone();
        _value = (byte[])value.Clone();
    }

    public VariantValue(ReadOnlySpan<byte> metadata, ReadOnlySpan<byte> value)
    {
        ValidateBinary(metadata, value);
        _metadata = metadata.ToArray();
        _value = value.ToArray();
    }

    internal VariantValue(byte[] metadata, byte[] value, bool skipValidation)
    {
        if (!skipValidation) ValidateBinary(metadata, value);
        _metadata = metadata;
        _value = value;
    }

    public byte[] Metadata => _metadata == null ? Array.Empty<byte>() : (byte[])_metadata.Clone();
    public byte[] Value => _value == null ? Array.Empty<byte>() : (byte[])_value.Clone();
    public ReadOnlyMemory<byte> MetadataMemory => _metadata ?? Array.Empty<byte>();
    public ReadOnlyMemory<byte> ValueMemory => _value ?? Array.Empty<byte>();

    internal byte[] RawMetadata => _metadata ?? Array.Empty<byte>();
    internal byte[] RawValue => _value ?? Array.Empty<byte>();
    internal bool IsInitialized => _metadata != null && _value != null;

    public static VariantValue FromJson(string json)
    {
        if (json == null) throw new ArgumentNullException(nameof(json));
        NativeAbi.Verify();
        var utf8 = TextEncoding.UTF8.GetBytes(json);
        fixed (byte* jsonPtr = utf8)
        {
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            var status = Methods.psr_variant_from_json(jsonPtr, (nuint)utf8.Length, &result, &resultLength, &error);
            try
            {
                NativeException.Check(status, error, "Convert JSON to Variant");
                if (result == null || resultLength < 8)
                    throw new ParquetException("Native Variant encoder returned an invalid buffer.");
                var span = new ReadOnlySpan<byte>(result, checked((int)resultLength));
                var metaLen = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(0, 4)));
                var meta = span.Slice(4, metaLen).ToArray();
                var valLen = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4 + metaLen, 4)));
                var val = span.Slice(8 + metaLen, valLen).ToArray();
                return new VariantValue(meta, val, skipValidation: true);
            }
            finally
            {
                Methods.psr_reader_buffer_free(result, resultLength);
            }
        }
    }

    public string ToJson()
    {
        if (!IsInitialized)
            throw new InvalidOperationException("VariantValue is not initialized.");
        NativeAbi.Verify();
        fixed (byte* metaPtr = _metadata)
        fixed (byte* valPtr = _value)
        {
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            var status = Methods.psr_variant_to_json(
                metaPtr, (nuint)_metadata!.Length, valPtr, (nuint)_value!.Length, &result, &resultLength, &error);
            try
            {
                NativeException.Check(status, error, "Convert Variant to JSON");
                if (result == null)
                    throw new ParquetException("Native Variant decoder returned no data.");
                return TextEncoding.UTF8.GetString(result, checked((int)resultLength));
            }
            finally
            {
                Methods.psr_reader_buffer_free(result, resultLength);
            }
        }
    }

    public static GroupNode CreateSchemaNode(
        string name,
        Repetition repetition = Repetition.Required,
        sbyte specificationVersion = VariantLogicalType.DefaultSpecificationVersion,
        int fieldId = -1)
    {
        if (repetition == Repetition.Repeated)
            throw new ArgumentException("Variant group cannot be repeated directly.", nameof(repetition));
        return new GroupNode(
            name,
            repetition,
            new Node[]
            {
                new PrimitiveNode("metadata", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray),
                new PrimitiveNode("value", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray)
            },
            LogicalType.Variant(specificationVersion),
            fieldId);
    }

    public static GroupNode CreateShreddedSchemaNode(
        string name,
        Node typedValue,
        bool includeValueColumn = true,
        Repetition repetition = Repetition.Required,
        sbyte specificationVersion = VariantLogicalType.DefaultSpecificationVersion,
        int fieldId = -1)
    {
        if (typedValue == null) throw new ArgumentNullException(nameof(typedValue));
        if (repetition == Repetition.Repeated)
            throw new ArgumentException("Variant group cannot be repeated directly.", nameof(repetition));
        var normalizedTypedValue = NormalizeTypedValueNode(typedValue, includeValueColumn);
        var fields = includeValueColumn
            ? new Node[]
            {
                new PrimitiveNode("metadata", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray),
                new PrimitiveNode("value", Repetition.Optional, LogicalType.None(), PhysicalType.ByteArray),
                normalizedTypedValue
            }
            : new Node[]
            {
                new PrimitiveNode("metadata", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray),
                normalizedTypedValue
            };
        var group = new GroupNode(name, repetition, fields, LogicalType.Variant(specificationVersion), fieldId);
        ColumnDescriptor.ValidateVariantGroup(group);
        return group;
    }

    public static GroupNode CreateShreddedFieldNode(
        string name,
        Node? typedValue,
        bool includeValueColumn = true,
        Repetition repetition = Repetition.Required,
        int fieldId = -1)
    {
        if (!includeValueColumn && typedValue == null)
            throw new ArgumentException("A shredded Variant field must include 'value' and/or 'typed_value'.");
        var children = new List<Node>(2);
        if (includeValueColumn)
        {
            children.Add(new PrimitiveNode("value", Repetition.Optional, LogicalType.None(), PhysicalType.ByteArray));
        }
        if (typedValue != null)
        {
            children.Add(NormalizeTypedValueNode(typedValue, includeValueColumn));
        }
        return new GroupNode(name, repetition, children, LogicalType.None(), fieldId);
    }

    public static GroupNode CreateShreddedObjectTypedValueNode(
        IReadOnlyList<GroupNode> fields,
        Repetition repetition = Repetition.Optional,
        int fieldId = -1)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        if (fields.Count == 0) throw new ArgumentException("Shredded object typed_value must contain at least one field.", nameof(fields));
        var cloned = new Node[fields.Count];
        for (var i = 0; i < fields.Count; ++i)
        {
            if (fields[i] == null) throw new ArgumentException("Shredded object fields cannot contain null.", nameof(fields));
            cloned[i] = fields[i].DeepClone();
        }
        return new GroupNode("typed_value", repetition, cloned, LogicalType.None(), fieldId);
    }

    public static GroupNode CreateShreddedArrayTypedValueNode(
        Node? elementTypedValue,
        bool includeElementValueColumn = true,
        Repetition repetition = Repetition.Optional,
        int fieldId = -1)
    {
        var elementNode = CreateShreddedFieldNode("element", elementTypedValue, includeElementValueColumn, Repetition.Required);
        var listNode = new GroupNode("list", Repetition.Repeated, new Node[] { elementNode }, LogicalType.None());
        return new GroupNode("typed_value", repetition, new Node[] { listNode }, LogicalType.List(), fieldId);
    }

    private static Node NormalizeTypedValueNode(Node typedValue, bool forceOptional)
    {
        if (typedValue.Repetition == Repetition.Repeated)
            throw new ArgumentException("Variant 'typed_value' cannot have Repeated repetition.", nameof(typedValue));
        var targetRepetition = forceOptional ? Repetition.Optional : typedValue.Repetition;
        if (typedValue is PrimitiveNode primitive)
        {
            using var logical = CloneLogicalType(primitive.LogicalType);
            return new PrimitiveNode("typed_value", targetRepetition, logical, primitive.PhysicalType, primitive.TypeLength, primitive.FieldId);
        }
        if (typedValue is GroupNode group)
        {
            var clonedChildren = new Node[group.FieldCount];
            for (var i = 0; i < group.FieldCount; ++i)
                clonedChildren[i] = group.Field(i).DeepClone();
            using var logical = CloneLogicalType(group.LogicalType);
            return new GroupNode("typed_value", targetRepetition, clonedChildren, logical, group.FieldId);
        }
        throw new NotSupportedException($"Unsupported node type {typedValue.GetType()}.");
    }

    private static LogicalType CloneLogicalType(LogicalType logicalType) => logicalType switch
    {
        DecimalLogicalType d => LogicalType.Decimal(d.Precision, d.Scale),
        IntLogicalType i => LogicalType.Int(i.BitWidth, i.IsSigned),
        TimestampLogicalType ts => LogicalType.Timestamp(ts.IsAdjustedToUtc, ts.TimeUnit, ts.ForceSetConvertedType),
        TimeLogicalType t => LogicalType.Time(t.IsAdjustedToUtc, t.TimeUnit),
        DateLogicalType => LogicalType.Date(),
        StringLogicalType => LogicalType.String(),
        UuidLogicalType => LogicalType.Uuid(),
        EnumLogicalType => LogicalType.Enum(),
        JsonLogicalType => LogicalType.Json(),
        BsonLogicalType => LogicalType.Bson(),
        Float16LogicalType => LogicalType.Float16(),
        IntervalLogicalType => LogicalType.Interval(),
        ListLogicalType => LogicalType.List(),
        MapLogicalType => LogicalType.Map(),
        NullLogicalType => LogicalType.Null(),
        VariantLogicalType v => LogicalType.Variant(v.SpecificationVersion),
        _ => LogicalType.None()
    };

    private static void ValidateBinary(ReadOnlySpan<byte> metadata, ReadOnlySpan<byte> value)
    {
        NativeAbi.Verify();
        fixed (byte* metaPtr = metadata)
        fixed (byte* valPtr = value)
        {
            sbyte* error = null;
            var status = Methods.psr_variant_validate(
                metaPtr, (nuint)metadata.Length, valPtr, (nuint)value.Length, &error);
            NativeException.Check(status, error, "Validate Variant binary");
        }
    }

    internal static byte[] PackBatch(ReadOnlySpan<VariantValue> values)
    {
        var totalBytes = 4;
        for (var i = 0; i < values.Length; ++i)
        {
            if (!values[i].IsInitialized)
                throw new ArgumentException("VariantValue at index " + i + " is not initialized.", nameof(values));
            totalBytes = checked(totalBytes + 1 + 4 + values[i].RawMetadata.Length + 4 + values[i].RawValue.Length);
        }
        var buffer = new byte[totalBytes];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(0, 4), (uint)values.Length);
        var offset = 4;
        for (var i = 0; i < values.Length; ++i)
        {
            span[offset++] = 1;
            var meta = values[i].RawMetadata;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(offset, 4), (uint)meta.Length);
            offset += 4;
            meta.CopyTo(span.Slice(offset, meta.Length));
            offset += meta.Length;
            var val = values[i].RawValue;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(offset, 4), (uint)val.Length);
            offset += 4;
            val.CopyTo(span.Slice(offset, val.Length));
            offset += val.Length;
        }
        return buffer;
    }

    internal static byte[] PackBatch(ReadOnlySpan<VariantValue?> values, bool allowNulls)
    {
        var totalBytes = 4;
        for (var i = 0; i < values.Length; ++i)
        {
            if (values[i] is { } present)
            {
                if (!present.IsInitialized)
                    throw new ArgumentException("VariantValue at index " + i + " is not initialized.", nameof(values));
                totalBytes = checked(totalBytes + 1 + 4 + present.RawMetadata.Length + 4 + present.RawValue.Length);
            }
            else
            {
                if (!allowNulls)
                    throw new ArgumentException("Null VariantValue is not valid for a required Variant group.", nameof(values));
                totalBytes = checked(totalBytes + 1);
            }
        }
        var buffer = new byte[totalBytes];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(0, 4), (uint)values.Length);
        var offset = 4;
        for (var i = 0; i < values.Length; ++i)
        {
            if (values[i] is { } present)
            {
                span[offset++] = 1;
                var meta = present.RawMetadata;
                BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(offset, 4), (uint)meta.Length);
                offset += 4;
                meta.CopyTo(span.Slice(offset, meta.Length));
                offset += meta.Length;
                var val = present.RawValue;
                BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(offset, 4), (uint)val.Length);
                offset += 4;
                val.CopyTo(span.Slice(offset, val.Length));
                offset += val.Length;
            }
            else
            {
                span[offset++] = 0;
            }
        }
        return buffer;
    }

    internal static VariantValue?[] UnpackBatch(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 4)
            throw new ParquetException("Variant batch buffer is truncated.");
        var count = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(0, 4)));
        var result = new VariantValue?[count];
        var offset = 4;
        for (var i = 0; i < count; ++i)
        {
            if (offset >= buffer.Length)
                throw new ParquetException("Variant batch buffer is truncated at row " + i + ".");
            var isValid = buffer[offset++];
            if (isValid == 0)
            {
                result[i] = null;
                continue;
            }
            if (offset + 4 > buffer.Length)
                throw new ParquetException("Variant batch buffer is truncated reading metadata length.");
            var metaLen = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset, 4)));
            offset += 4;
            if (offset + metaLen + 4 > buffer.Length)
                throw new ParquetException("Variant batch buffer is truncated reading metadata bytes.");
            var meta = buffer.Slice(offset, metaLen).ToArray();
            offset += metaLen;
            var valLen = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset, 4)));
            offset += 4;
            if (offset + valLen > buffer.Length)
                throw new ParquetException("Variant batch buffer is truncated reading value bytes.");
            var val = buffer.Slice(offset, valLen).ToArray();
            offset += valLen;
            result[i] = new VariantValue(meta, val, skipValidation: true);
        }
        return result;
    }

    public bool Equals(VariantValue other) =>
        MetadataMemory.Span.SequenceEqual(other.MetadataMemory.Span)
        && ValueMemory.Span.SequenceEqual(other.ValueMemory.Span);

    public override bool Equals(object? obj) => obj is VariantValue other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(MetadataMemory.Span);
        hash.AddBytes(ValueMemory.Span);
        return hash.ToHashCode();
    }

    public override string ToString() => IsInitialized ? ToJson() : string.Empty;

    public static bool operator ==(VariantValue left, VariantValue right) => left.Equals(right);
    public static bool operator !=(VariantValue left, VariantValue right) => !left.Equals(right);

    private readonly byte[]? _metadata;
    private readonly byte[]? _value;
}
