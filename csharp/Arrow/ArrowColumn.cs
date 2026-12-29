using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Types;
using ParquetSharpRust.Schema;
using ArrowTimeUnit = Apache.Arrow.Types.TimeUnit;

namespace ParquetSharpRust.Arrow;

internal abstract class ArrowColumn
{
    private static readonly byte[] FormatBool = { (byte)'b', 0 };
    private static readonly byte[] FormatInt8 = { (byte)'c', 0 };
    private static readonly byte[] FormatUInt8 = { (byte)'C', 0 };
    private static readonly byte[] FormatInt16 = { (byte)'s', 0 };
    private static readonly byte[] FormatUInt16 = { (byte)'S', 0 };
    private static readonly byte[] FormatInt32 = { (byte)'i', 0 };
    private static readonly byte[] FormatUInt32 = { (byte)'I', 0 };
    private static readonly byte[] FormatInt64 = { (byte)'l', 0 };
    private static readonly byte[] FormatUInt64 = { (byte)'L', 0 };
    private static readonly byte[] FormatHalfFloat = { (byte)'e', 0 };
    private static readonly byte[] FormatFloat = { (byte)'f', 0 };
    private static readonly byte[] FormatDouble = { (byte)'g', 0 };
    private static readonly byte[] FormatDate32 = { (byte)'t', (byte)'d', (byte)'D', 0 };
    private static readonly byte[] FormatString = { (byte)'u', 0 };
    private static readonly byte[] FormatLargeString = { (byte)'U', 0 };
    private static readonly byte[] FormatBinary = { (byte)'z', 0 };
    private static readonly byte[] FormatLargeBinary = { (byte)'Z', 0 };
    private static readonly byte[] FormatDurationSec = { (byte)'t', (byte)'D', (byte)'s', 0 };
    private static readonly byte[] FormatDurationMs = { (byte)'t', (byte)'D', (byte)'m', 0 };
    private static readonly byte[] FormatDurationUs = { (byte)'t', (byte)'D', (byte)'u', 0 };
    private static readonly byte[] FormatDurationNs = { (byte)'t', (byte)'D', (byte)'n', 0 };

    protected ArrowColumn(Field field)
    {
        Field = field;
        CdiNameBytes = System.Text.Encoding.UTF8.GetBytes(field.Name + "\0");
        CdiFormatBytes = GetFlatCdiFormatBytes(field.DataType);
    }

    internal Field Field { get; }
    internal virtual Field CdiField => Field;
    internal virtual byte[]? CdiFormatBytes { get; }
    internal byte[] CdiNameBytes { get; }
    internal virtual bool SupportsWriteCdi => false;
    internal virtual bool SupportsReadCdi => false;
    internal virtual bool RequiresReadValidation => false;
    internal abstract int LeafCount { get; }
    internal abstract Node CreateSchemaNode(bool storeDecimalAsInteger, ArrowWriterProperties options);

    private static byte[]? GetFlatCdiFormatBytes(IArrowType dataType) => dataType switch
    {
        BooleanType => FormatBool,
        Int8Type => FormatInt8,
        UInt8Type => FormatUInt8,
        Int16Type => FormatInt16,
        UInt16Type => FormatUInt16,
        Int32Type => FormatInt32,
        UInt32Type => FormatUInt32,
        Int64Type => FormatInt64,
        UInt64Type => FormatUInt64,
        HalfFloatType => FormatHalfFloat,
        FloatType => FormatFloat,
        DoubleType => FormatDouble,
        Date32Type => FormatDate32,
        StringType => FormatString,
        LargeStringType => FormatLargeString,
        BinaryType => FormatBinary,
        LargeBinaryType => FormatLargeBinary,
        DurationType d => d.Unit switch
        {
            ArrowTimeUnit.Second => FormatDurationSec,
            ArrowTimeUnit.Millisecond => FormatDurationMs,
            ArrowTimeUnit.Microsecond => FormatDurationUs,
            ArrowTimeUnit.Nanosecond => FormatDurationNs,
            _ => null
        },
        TimestampType ts => System.Text.Encoding.UTF8.GetBytes(
            $"ts{ts.Unit switch { ArrowTimeUnit.Second => 's', ArrowTimeUnit.Millisecond => 'm', ArrowTimeUnit.Microsecond => 'u', _ => 'n' }}:{ts.Timezone ?? string.Empty}\0"),
        FixedSizeBinaryType fsb => System.Text.Encoding.UTF8.GetBytes($"w:{fsb.ByteWidth}\0"),
        _ => null
    };

    private static Node RenameNode(Node node, string name)
    {
        if (node.Name == name) return node;
        if (node is PrimitiveNode p)
            return new PrimitiveNode(name, p.Repetition, p.LogicalType, p.PhysicalType, p.TypeLength, p.FieldId);
        var g = (GroupNode)node;
        var fields = new Node[g.FieldCount];
        for (var i = 0; i < fields.Length; ++i) fields[i] = g.Field(i);
        return new GroupNode(name, g.Repetition, fields, g.LogicalType, g.FieldId);
    }
    internal abstract void Validate(IArrowArray array, int offset, int length);
    internal virtual void ValidateRead(IArrowArray array) { }
    internal abstract void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
        CancellationToken cancellationToken = default);
    internal abstract IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length);
    internal abstract void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
        short defLevel, short repLevel, short firstRepLevel);
    internal abstract void ValidateRow(IArrowArray array, int rowIndex);
    internal abstract ArrowColumnBuilder CreateBuilder();

    protected static void AppendNullState(ReadOnlySpan<LeafWriteBuffer> buffers, short defLevel, short firstRepLevel)
    {
        for (var i = 0; i < buffers.Length; ++i)
        {
            buffers[i].DefLevels.Add(defLevel);
            buffers[i].RepLevels.Add(firstRepLevel);
        }
    }

    protected static void ConsumeNull(ReadOnlySpan<ColumnReader> readers)
    {
        for (var i = 0; i < readers.Length; ++i)
        {
            if (!readers[i].HasNext) throw new ParquetException("Column ended before the declared row count.");
            readers[i].ReadNextValue(out _);
        }
    }

    protected void WriteNested(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
        CancellationToken cancellationToken)
    {
        var buffers = new LeafWriteBuffer[LeafCount];
        for (var i = 0; i < buffers.Length; ++i)
            buffers[i] = new LeafWriteBuffer(writers[i].ColumnDescriptor);
        try
        {
            for (var r = 0; r < length; ++r)
                AppendRow(buffers, array, offset + r, 0, 0, 0);
            for (var i = 0; i < buffers.Length; ++i)
            {
                var writer = writers[i];
                var buffer = buffers[i];
                writer.BeginWrite();
                try
                {
                    writer.WriteBatch(buffer.Buffer.WrittenSpan, buffer.PhysicalCount,
                        writer.ColumnDescriptor.MaxDefinitionLevel == 0 ? default : CollectionsMarshal.AsSpan(buffer.DefLevels),
                        writer.ColumnDescriptor.MaxRepetitionLevel == 0 ? default : CollectionsMarshal.AsSpan(buffer.RepLevels),
                        cancellationToken);
                }
                catch { writer.Fault(); throw; }
                finally { writer.EndWrite(); }
            }
        }
        finally
        {
            for (var i = 0; i < buffers.Length; ++i)
                buffers[i].Buffer.Dispose();
        }
    }

    protected IArrowArray ReadNested(ReadOnlySpan<ColumnReader> readers, int length)
    {
        var builder = CreateBuilder();
        for (var r = 0; r < length; ++r)
            builder.ReadOne(readers, 0, 0);
        return builder.Build();
    }

    internal static ArrowColumn Create(Field field, ArrowWriterProperties properties, ColumnDescriptor? descriptor = null)
    {
        if (field.DataType is DictionaryType dictType)
        {
            var valueField = new Field(field.Name, dictType.ValueType, field.IsNullable, field.Metadata);
            var inner = (LeafColumn)Create(valueField, properties, descriptor);
            return new DictionaryColumn(field, dictType, inner);
        }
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
            ArrowTypeId.String => new ReferenceColumn<string>(field, "",
                (a, i) => a.IsNull(i) ? null : ((StringArray)a).GetString(i),
                values => { var b = new StringArray.Builder(); foreach (var v in values) { if (v == null) b.AppendNull(); else b.Append(v); } return b.Build(); }),
            ArrowTypeId.LargeString => new ReferenceColumn<string>(field, "",
                (a, i) => a.IsNull(i) ? null : ((LargeStringArray)a).GetString(i),
                BuildLargeString),
            ArrowTypeId.StringView => new ReferenceColumn<string>(field, "",
                (a, i) => a.IsNull(i) ? null : ((StringViewArray)a).GetString(i),
                values => { var b = new StringViewArray.Builder(); foreach (var v in values) { if (v == null) b.AppendNull(); else b.Append(v); } return b.Build(); }),
            ArrowTypeId.Binary => new ReferenceColumn<byte[]>(field, System.Array.Empty<byte>(),
                (a, i) => a.IsNull(i) ? null : CopySpan(((BinaryArray)a).GetBytes(i)),
                values => { var b = new BinaryArray.Builder(); foreach (var v in values) { if (v == null) b.AppendNull(); else b.Append(v.AsSpan()); } return b.Build(); }),
            ArrowTypeId.LargeBinary => new ReferenceColumn<byte[]>(field, System.Array.Empty<byte>(),
                (a, i) => a.IsNull(i) ? null : CopySpan(((LargeBinaryArray)a).GetBytes(i)),
                BuildLargeBinary),
            ArrowTypeId.BinaryView => new ReferenceColumn<byte[]>(field, System.Array.Empty<byte>(),
                (a, i) => a.IsNull(i) ? null : CopySpan(((BinaryViewArray)a).GetBytes(i)),
                values => { var b = new BinaryViewArray.Builder(); foreach (var v in values) { if (v == null) b.AppendNull(); else b.Append(v.AsSpan()); } return b.Build(); }),
            ArrowTypeId.FixedSizedBinary => FixedSizeBinary(field),
            ArrowTypeId.Date32 => new ScalarColumn<DateOnly>(field,
                (a, i) => a.IsNull(i) ? null : DateOnly.FromDayNumber(checked(DateOnly.FromDateTime(DateTime.UnixEpoch).DayNumber + ((Date32Array)a).GetValue(i)!.Value)),
                values => Build<DateOnly, DateOnly, Date32Array, Date32Array.Builder>(values, new Date32Array.Builder(), v => v)),
            ArrowTypeId.Date64 => Date64(field),
            ArrowTypeId.Decimal32 or ArrowTypeId.Decimal64 or ArrowTypeId.Decimal128 or ArrowTypeId.Decimal256 => Decimal(field),
            ArrowTypeId.Time32 or ArrowTypeId.Time64 => Time(field),
            ArrowTypeId.Duration => Duration(field, properties),
            ArrowTypeId.Timestamp => descriptor?.PhysicalType == PhysicalType.Int96
                ? Int96Timestamp(field)
                : Timestamp(field, properties),
            ArrowTypeId.List => new ListColumn(field, Create(((ListType)field.DataType).ValueField, properties)),
            ArrowTypeId.LargeList => new LargeListColumn(field, Create(((LargeListType)field.DataType).ValueField, properties)),
            ArrowTypeId.FixedSizeList => new FixedSizeListColumn(field, Create(((FixedSizeListType)field.DataType).ValueField, properties)),
            ArrowTypeId.Struct => CreateStruct(field, properties),
            ArrowTypeId.Map => CreateMap(field, properties),
            _ => throw new NotSupportedException($"Arrow field '{field.Name}' of type {field.DataType.Name} is not supported.")
        };
    }

    private static ArrowColumn CreateStruct(Field field, ArrowWriterProperties properties)
    {
        var structFields = ((StructType)field.DataType).Fields;
        var children = new ArrowColumn[structFields.Count];
        for (var i = 0; i < children.Length; ++i)
            children[i] = Create(structFields[i], properties);
        return new StructColumn(field, children);
    }

    private static byte[] CopySpan(ReadOnlySpan<byte> span)
    {
        if (span.IsEmpty) return System.Array.Empty<byte>();
        var copy = new byte[span.Length];
        span.CopyTo(copy);
        return copy;
    }

    internal static Field[] FromParquetSchema(SchemaDescriptor schema, ArrowReaderProperties options)
    {
        var leafIndex = 0;
        var root = schema.GroupNode;
        var fields = new Field[root.FieldCount];
        for (var i = 0; i < fields.Length; ++i)
            fields[i] = FromNode(root.Field(i), schema, options, ref leafIndex);
        return fields;
    }

    private static Field FromNode(Node node, SchemaDescriptor schema, ArrowReaderProperties options, ref int leafIndex)
    {
        if (node is PrimitiveNode primitive)
        {
            var colIdx = leafIndex++;
            var descriptor = schema.Column(colIdx);
            var type = InferLeafType(descriptor, options);
            if (options.GetReadDictionary(colIdx))
                type = new DictionaryType(Int32Type.Default, type, ordered: false);
            if (primitive.Repetition == Repetition.Repeated)
            {
                var itemField = new Field(primitive.Name, type, nullable: false);
                var listType = options.ListType == ArrowTypeId.LargeList
                    ? (IArrowType)new LargeListType(itemField)
                    : new ListType(itemField);
                return new Field(primitive.Name, listType, nullable: false);
            }
            return new Field(primitive.Name, type, primitive.Repetition == Repetition.Optional);
        }

        var group = (GroupNode)node;
        if (group.LogicalType is ListLogicalType)
        {
            if (group.FieldCount != 1 || group.Field(0) is not GroupNode repeated || repeated.Repetition != Repetition.Repeated || repeated.FieldCount != 1)
                throw new NotSupportedException($"Unsupported LIST group structure on '{group.Name}'.");
            var itemField = FromNode(repeated.Field(0), schema, options, ref leafIndex);
            var listType = options.ListType == ArrowTypeId.LargeList
                ? (IArrowType)new LargeListType(itemField)
                : new ListType(itemField);
            return new Field(group.Name, listType, group.Repetition == Repetition.Optional);
        }

        if (group.LogicalType is MapLogicalType)
        {
            if (group.FieldCount != 1 || group.Field(0) is not GroupNode kv || kv.Repetition != Repetition.Repeated || kv.FieldCount != 2)
                throw new NotSupportedException($"Unsupported MAP group structure on '{group.Name}'.");
            var keyField = FromNode(kv.Field(0), schema, options, ref leafIndex);
            var valueField = FromNode(kv.Field(1), schema, options, ref leafIndex);
            var entriesField = new Field(kv.Name, new StructType(new[] { keyField, valueField }), nullable: false);
            return new Field(group.Name, new MapType(entriesField, false), group.Repetition == Repetition.Optional);
        }

        if (group.LogicalType is NoneLogicalType)
        {
            var children = new Field[group.FieldCount];
            for (var i = 0; i < children.Length; ++i)
                children[i] = FromNode(group.Field(i), schema, options, ref leafIndex);
            var structType = new StructType(children);
            if (group.Repetition == Repetition.Repeated)
            {
                var itemField = new Field(group.Name, structType, nullable: false);
                var listType = options.ListType == ArrowTypeId.LargeList
                    ? (IArrowType)new LargeListType(itemField)
                    : new ListType(itemField);
                return new Field(group.Name, listType, nullable: false);
            }
            return new Field(group.Name, structType, group.Repetition == Repetition.Optional);
        }

        throw new NotSupportedException($"Parquet group logical type {group.LogicalType} is not supported by the Arrow bridge.");
    }

    private static IArrowType InferLeafType(ColumnDescriptor descriptor, ArrowReaderProperties options)
    {
        return descriptor.LogicalType switch
        {
            IntLogicalType integer => (integer.BitWidth, integer.IsSigned) switch
            {
                (8, true) => Int8Type.Default, (8, false) => UInt8Type.Default,
                (16, true) => Int16Type.Default, (16, false) => UInt16Type.Default,
                (32, true) => Int32Type.Default, (32, false) => UInt32Type.Default,
                (64, true) => Int64Type.Default, (64, false) => UInt64Type.Default,
                _ => throw new NotSupportedException("Unsupported integer annotation.")
            },
            StringLogicalType or JsonLogicalType or EnumLogicalType => options.BinaryType switch
            {
                ArrowTypeId.LargeBinary or ArrowTypeId.LargeString => LargeStringType.Default,
                ArrowTypeId.BinaryView or ArrowTypeId.StringView => StringViewType.Default,
                _ => StringType.Default
            },
            DateLogicalType => Date32Type.Default,
            NullLogicalType => NullType.Default,
            Float16LogicalType => HalfFloatType.Default,
            DecimalLogicalType number => new Decimal128Type(number.Precision, number.Scale),
            TimeLogicalType time => time.TimeUnit switch
            {
                ParquetSharpRust.TimeUnit.Millis => new Time32Type(ArrowTimeUnit.Millisecond),
                ParquetSharpRust.TimeUnit.Nanos => new Time64Type(ArrowTimeUnit.Nanosecond),
                _ => new Time64Type(ArrowTimeUnit.Microsecond)
            },
            UuidLogicalType => new FixedSizeBinaryType(16),
            TimestampLogicalType timestamp => new TimestampType(
                timestamp.TimeUnit switch
                {
                    ParquetSharpRust.TimeUnit.Millis => ArrowTimeUnit.Millisecond,
                    ParquetSharpRust.TimeUnit.Nanos => ArrowTimeUnit.Nanosecond,
                    _ => ArrowTimeUnit.Microsecond
                },
                timestamp.IsAdjustedToUtc ? "UTC" : (string?)null),
            BsonLogicalType or GeometryLogicalType or GeographyLogicalType => InferBinaryType(options),
            NoneLogicalType => descriptor.PhysicalType switch
            {
                PhysicalType.Boolean => BooleanType.Default,
                PhysicalType.Int32 => Int32Type.Default,
                PhysicalType.Int64 => Int64Type.Default,
                PhysicalType.Int96 => new TimestampType(options.CoerceInt96TimestampUnit, (string?)null),
                PhysicalType.Float => FloatType.Default,
                PhysicalType.Double => DoubleType.Default,
                PhysicalType.ByteArray => InferBinaryType(options),
                PhysicalType.FixedLenByteArray => new FixedSizeBinaryType(descriptor.TypeLength),
                _ => throw new NotSupportedException("Unsupported Arrow physical type.")
            },
            _ => throw new NotSupportedException($"Parquet logical type {descriptor.LogicalType} is not supported by the Arrow bridge.")
        };
    }

    private static IArrowType InferBinaryType(ArrowReaderProperties options) => options.BinaryType switch
    {
        ArrowTypeId.LargeBinary => LargeBinaryType.Default,
        ArrowTypeId.BinaryView => BinaryViewType.Default,
        ArrowTypeId.String => StringType.Default,
        ArrowTypeId.LargeString => LargeStringType.Default,
        ArrowTypeId.StringView => StringViewType.Default,
        _ => BinaryType.Default
    };

    internal static ArrowColumn[] ForReadSchema(Apache.Arrow.Schema arrowSchema, Field[] parquetFields, SchemaDescriptor parquetSchema)
    {
        var leafIndex = 0;
        var columns = new ArrowColumn[arrowSchema.FieldsList.Count];
        for (var i = 0; i < columns.Length; ++i)
            columns[i] = ForReadField(arrowSchema.FieldsList[i], parquetFields[i], parquetSchema, ref leafIndex);
        return columns;
    }

    private static Field RenameField(Field field, string name) =>
        field.Name == name ? field : new Field(name, field.DataType, field.IsNullable, field.Metadata);

    private static ArrowColumn ForReadField(Field field, Field parquetField, SchemaDescriptor parquetSchema, ref int leafIndex)
    {
        var readProps = new ArrowWriterProperties(coerce: false, storeSchema: true);
        switch (field.DataType)
        {
            case ListType list:
            {
                var pChild = parquetField.DataType is ListType pl
                    ? pl.ValueField
                    : parquetField.DataType is LargeListType pll
                        ? pll.ValueField
                        : list.ValueField;
                return new ListColumn(field, ForReadField(RenameField(list.ValueField, pChild.Name), pChild, parquetSchema, ref leafIndex));
            }
            case LargeListType largeList:
            {
                var pChild = parquetField.DataType is ListType pl
                    ? pl.ValueField
                    : parquetField.DataType is LargeListType pll
                        ? pll.ValueField
                        : largeList.ValueField;
                return new LargeListColumn(field, ForReadField(RenameField(largeList.ValueField, pChild.Name), pChild, parquetSchema, ref leafIndex));
            }
            case FixedSizeListType fixedList:
            {
                var pChild = parquetField.DataType is ListType pl
                    ? pl.ValueField
                    : parquetField.DataType is LargeListType pll
                        ? pll.ValueField
                        : fixedList.ValueField;
                return new FixedSizeListColumn(field, ForReadField(RenameField(fixedList.ValueField, pChild.Name), pChild, parquetSchema, ref leafIndex));
            }
            case StructType structType:
            {
                var pStruct = parquetField.DataType as StructType;
                var children = new ArrowColumn[structType.Fields.Count];
                for (var i = 0; i < children.Length; ++i)
                    children[i] = ForReadField(structType.Fields[i], pStruct != null ? pStruct.Fields[i] : structType.Fields[i], parquetSchema, ref leafIndex);
                return new StructColumn(field, children);
            }
            case MapType mapType:
            {
                var pMap = parquetField.DataType as MapType;
                var entriesName = pMap != null ? pMap.Fields[0].Name : mapType.Fields[0].Name;
                var pKey = pMap != null ? pMap.KeyField : mapType.KeyField;
                var pVal = pMap != null ? pMap.ValueField : mapType.ValueField;
                return new MapColumn(field, entriesName,
                    ForReadField(RenameField(mapType.KeyField, pKey.Name), pKey, parquetSchema, ref leafIndex),
                    ForReadField(RenameField(mapType.ValueField, pVal.Name), pVal, parquetSchema, ref leafIndex));
            }
            default:
                return Create(field, readProps, parquetSchema.Column(leafIndex++));
        }
    }

    private static ArrowColumn CreateMap(Field field, ArrowWriterProperties properties)
    {
        var mapType = (MapType)field.DataType;
        var keyField = mapType.KeyField.IsNullable
            ? new Field(mapType.KeyField.Name, mapType.KeyField.DataType, false, mapType.KeyField.Metadata)
            : mapType.KeyField;
        return new MapColumn(field, mapType.Fields[0].Name,
            Create(keyField, properties),
            Create(mapType.ValueField, properties));
    }

    private static ArrowColumn FixedSizeBinary(Field field)
    {
        var binary = (FixedSizeBinaryType)field.DataType;
        if (binary.ByteWidth <= 0) throw new ArgumentOutOfRangeException(nameof(field), "FixedSizeBinary byte width must be positive.");
        return new ReferenceColumn<byte[]>(field, new byte[binary.ByteWidth],
            (a, i) =>
            {
                if (a.IsNull(i)) return null;
                var bytes = ((FixedSizeBinaryArray)a).GetBytes(i);
                if (bytes.Length != binary.ByteWidth)
                    throw new ArgumentException($"FixedSizeBinary field '{field.Name}' requires {binary.ByteWidth} bytes.");
                return CopySpan(bytes);
            },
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
                    new[] { nulls == 0 ? ArrowBuffer.Empty : validity.Build(), bytes.Build() }));
            },
            length: binary.ByteWidth,
            requiresElementValidation: false);
    }

    private static IArrowArray BuildLargeString(ReadOnlySpan<string?> values)
    {
        var offsets = new ArrowBuffer.Builder<long>(values.Length + 1);
        var data = new ArrowBuffer.Builder<byte>();
        var validity = new ArrowBuffer.BitmapBuilder(values.Length);
        var nulls = 0;
        long offset = 0;
        offsets.Append(0);
        foreach (var v in values)
        {
            if (v == null) { validity.Append(false); ++nulls; }
            else
            {
                validity.Append(true);
                var bytes = System.Text.Encoding.UTF8.GetBytes(v);
                data.Append(bytes);
                offset += bytes.Length;
            }
            offsets.Append(offset);
        }
        return new LargeStringArray(values.Length, offsets.Build(), data.Build(),
            nulls == 0 ? ArrowBuffer.Empty : validity.Build(), nulls);
    }

    private static IArrowArray BuildLargeBinary(ReadOnlySpan<byte[]?> values)
    {
        var offsets = new ArrowBuffer.Builder<long>(values.Length + 1);
        var data = new ArrowBuffer.Builder<byte>();
        var validity = new ArrowBuffer.BitmapBuilder(values.Length);
        var nulls = 0;
        long offset = 0;
        offsets.Append(0);
        foreach (var v in values)
        {
            if (v == null) { validity.Append(false); ++nulls; }
            else
            {
                validity.Append(true);
                data.Append(v);
                offset += v.Length;
            }
            offsets.Append(offset);
        }
        return new LargeBinaryArray(LargeBinaryType.Default, values.Length, offsets.Build(), data.Build(),
            nulls == 0 ? ArrowBuffer.Empty : validity.Build(), nulls);
    }

    private static ArrowColumn Decimal(Field field)
    {
        var (precision, scale) = DecimalParameters(field.DataType);
        if (precision < 1 || precision > 29 || scale < 0 || scale > 28 || scale > precision)
            throw new NotSupportedException("Arrow decimals require precision 1..29 and scale 0..min(precision, 28). Values must fit System.Decimal's 96-bit unscaled magnitude.");
        Action<IArrowArray>? validateRead = precision == 29 && field.DataType is Decimal128Type or Decimal256Type
            ? ValidateDecimal96BitMagnitude
            : null;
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
        }, LogicalType.Decimal(precision, scale), requiresElementValidation: true, validateRead: validateRead);
    }

    private static void ValidateDecimal96BitMagnitude(IArrowArray array)
    {
        if (array is DictionaryArray dict)
        {
            ValidateDecimal96BitMagnitude(dict.Dictionary);
            return;
        }
        var fba = (FixedSizeBinaryArray)array;
        var length = fba.Length;
        if (length == 0) return;
        var width = ((FixedSizeBinaryType)fba.Data.DataType).ByteWidth;
        var arrayOffset = fba.Offset;
        var span = fba.ValueBuffer.Span.Slice(arrayOffset * width, length * width);
        var bitmap = fba.NullBitmapBuffer.Span;
        var hasNulls = fba.NullCount > 0 && !bitmap.IsEmpty;
        if (width == 16)
        {
            if (!hasNulls)
            {
                for (var i = 0; i < length; ++i)
                {
                    var hi = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(i * 16 + 12, 4));
                    if (hi != 0 && (hi != -1 || BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(i * 16, 8)) == 0 && BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(i * 16 + 8, 4)) == 0))
                        throw new OverflowException("Arrow decimal exceeds System.Decimal's 96-bit unscaled magnitude.");
                }
            }
            else
            {
                for (var i = 0; i < length; ++i)
                {
                    var bitIndex = arrayOffset + i;
                    if ((bitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) == 0) continue;
                    var hi = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(i * 16 + 12, 4));
                    if (hi != 0 && (hi != -1 || BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(i * 16, 8)) == 0 && BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(i * 16 + 8, 4)) == 0))
                        throw new OverflowException("Arrow decimal exceeds System.Decimal's 96-bit unscaled magnitude.");
                }
            }
            return;
        }
        for (var i = 0; i < length; ++i)
        {
            if (hasNulls)
            {
                var bitIndex = arrayOffset + i;
                if ((bitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) == 0) continue;
            }
            var unscaled = new BigInteger(span.Slice(i * width, width), isUnsigned: false, isBigEndian: false);
            if (BigInteger.Abs(unscaled) > (BigInteger.One << 96) - 1)
                throw new OverflowException("Arrow decimal exceeds System.Decimal's 96-bit unscaled magnitude.");
        }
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
    }, values => Build<DateOnly, DateOnly, Date64Array, Date64Array.Builder>(values, new Date64Array.Builder(), v => v),
        requiresElementValidation: true);

    private static ArrowColumn Time(Field field)
    {
        var unit = ((TimeType)field.DataType).Unit;
        var perSecond = UnitsPerSecond(unit);
        if (unit == ArrowTimeUnit.Nanosecond)
        {
            return new ScalarColumn<TimeSpanNanos>(field, (a, i) =>
            {
                if (a.IsNull(i)) return null;
                var raw = ((Time64Array)a).GetValue(i)!.Value;
                if (raw < 0 || raw >= 86400L * perSecond)
                    throw new ArgumentOutOfRangeException(nameof(a), "Arrow time values must be within a single day.");
                return new TimeSpanNanos(raw);
            }, values =>
            {
                var rawBuilder = new Int64Array.Builder();
                foreach (var value in values)
                {
                    if (value.HasValue)
                    {
                        if (value.Value.Ticks < 0 || value.Value.Ticks >= 86400L * perSecond)
                            throw new ParquetException("Parquet TIME value is outside a single day.");
                        rawBuilder.Append(value.Value.Ticks);
                    }
                    else rawBuilder.AppendNull();
                }
                var raw = rawBuilder.Build();
                return new Time64Array((Time64Type)field.DataType, raw.ValueBuffer, raw.NullBitmapBuffer, raw.Length, raw.NullCount, 0);
            }, LogicalType.Time(false, ParquetSharpRust.TimeUnit.Nanos), requiresElementValidation: true);
        }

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
        }, LogicalType.Time(false, unit == ArrowTimeUnit.Microsecond ? ParquetSharpRust.TimeUnit.Micros : ParquetSharpRust.TimeUnit.Millis),
            requiresElementValidation: true);
    }

    private static ArrowColumn Duration(Field field, ArrowWriterProperties properties)
    {
        if (!properties.StoreSchema)
            throw new NotSupportedException("Duration requires StoreSchema to preserve its unit on Parquet INT64 storage.");
        var type = (DurationType)field.DataType;
        return new ScalarColumn<long>(field, (a, i) => ((DurationArray)a).GetValue(i),
            values => Build<long, long, DurationArray, DurationArray.Builder>(values, new DurationArray.Builder(type), v => v),
            LogicalType.None(), requiresElementValidation: false);
    }

    private static ArrowColumn Scalar<T, TArray, TBuilder>(Field field, Func<IArrowArray, int, T?> get)
        where T : struct
        where TArray : IArrowArray
        where TBuilder : IArrowArrayBuilder<T, TArray, TBuilder>, new()
        => new ScalarColumn<T>(field, get, values => Build<T, T, TArray, TBuilder>(values, new TBuilder(), v => v));

    private static IArrowArray Build<T, TArrow, TArray, TBuilder>(ReadOnlySpan<T?> values, TBuilder builder, Func<T, TArrow> convert)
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

    private static ArrowColumn Int96Timestamp(Field field)
    {
        var type = (TimestampType)field.DataType;
        return new ScalarColumn<Int96>(field,
            (_, _) => throw new NotSupportedException("Writing INT96 from Arrow TimestampArray is not supported."),
            values =>
            {
                const long JulianEpochDay = 2440588L;
                var rawBuilder = new Int64Array.Builder();
                foreach (var value in values)
                {
                    if (!value.HasValue)
                    {
                        rawBuilder.AppendNull();
                        continue;
                    }
                    var v = value.Value;
                    var days = (long)v.C - JulianEpochDay;
                    var nanos = ((long)(uint)v.B << 32) | (uint)v.A;
                    var converted = type.Unit switch
                    {
                        ArrowTimeUnit.Nanosecond => checked(days * 86400_000_000_000L + nanos),
                        ArrowTimeUnit.Microsecond => checked(days * 86400_000_000L + nanos / 1_000L),
                        ArrowTimeUnit.Millisecond => checked(days * 86400_000L + nanos / 1_000_000L),
                        ArrowTimeUnit.Second => checked(days * 86400L + nanos / 1_000_000_000L),
                        _ => throw new ArgumentOutOfRangeException()
                    };
                    rawBuilder.Append(converted);
                }
                var raw = rawBuilder.Build();
                return new TimestampArray(type, raw.ValueBuffer, raw.NullBitmapBuffer, raw.Length, raw.NullCount, 0);
            }, requiresElementValidation: true);
    }

    private static ArrowColumn Timestamp(Field field, ArrowWriterProperties properties)
    {
        var type = (TimestampType)field.DataType;
        var unit = properties.CoerceTimestampsEnabled ? properties.CoerceTimestampsUnit : type.Unit;
        if (unit is not (ArrowTimeUnit.Millisecond or ArrowTimeUnit.Microsecond or ArrowTimeUnit.Nanosecond))
            throw new NotSupportedException("Timestamp output requires milliseconds, microseconds, or nanoseconds; use CoerceTimestamps for seconds.");
        if (!string.IsNullOrEmpty(type.Timezone) && type.Timezone != "UTC" && !properties.StoreSchema)
            throw new NotSupportedException("Non-UTC timezone names require StoreSchema to preserve the Arrow timezone.");

        long CoerceValue(long value)
        {
            var sourcePerSecond = UnitsPerSecond(type.Unit);
            var targetPerSecond = UnitsPerSecond(unit);
            if (sourcePerSecond > targetPerSecond)
            {
                var divisor = sourcePerSecond / targetPerSecond;
                if (value % divisor != 0 && !properties.TruncatedTimestampsAllowed)
                    throw new ArgumentException("Timestamp coercion would lose precision. Enable AllowTruncatedTimestamps to permit truncation.");
                return value / divisor;
            }
            return checked(value * (targetPerSecond / sourcePerSecond));
        }

        var requiresCoercion = unit != type.Unit;
        if (unit == ArrowTimeUnit.Nanosecond)
        {
            return new ScalarColumn<DateTimeNanos>(field,
                (a, i) => a.IsNull(i) ? null : new DateTimeNanos(CoerceValue(((TimestampArray)a).GetValue(i)!.Value)),
                values =>
                {
                    var rawBuilder = new Int64Array.Builder();
                    foreach (var value in values)
                    {
                        if (value.HasValue) rawBuilder.Append(value.Value.Ticks);
                        else rawBuilder.AppendNull();
                    }
                    var raw = rawBuilder.Build();
                    return new TimestampArray(type, raw.ValueBuffer, raw.NullBitmapBuffer, raw.Length, raw.NullCount, 0);
                },
                LogicalType.Timestamp(!string.IsNullOrEmpty(type.Timezone), ParquetSharpRust.TimeUnit.Nanos),
                requiresElementValidation: requiresCoercion);
        }

        return new ScalarColumn<DateTime>(field, (a, i) =>
        {
            if (a.IsNull(i)) return null;
            var coerced = CoerceValue(((TimestampArray)a).GetValue(i)!.Value);
            var targetPerSecond = UnitsPerSecond(unit);
            return new DateTime(checked(DateTime.UnixEpoch.Ticks + coerced * (TimeSpan.TicksPerSecond / targetPerSecond)),
                string.IsNullOrEmpty(type.Timezone) ? DateTimeKind.Unspecified : DateTimeKind.Utc);
        }, values => Build<DateTime, DateTimeOffset, TimestampArray, TimestampArray.Builder>(
            values, new TimestampArray.Builder(type), value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))),
            LogicalType.Timestamp(!string.IsNullOrEmpty(type.Timezone),
                unit == ArrowTimeUnit.Millisecond ? ParquetSharpRust.TimeUnit.Millis : ParquetSharpRust.TimeUnit.Micros),
            requiresElementValidation: requiresCoercion);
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
        if (!Field.IsNullable && array.NullCount > 0)
        {
            if (offset == 0 && length == array.Length)
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
            for (var i = offset; i < offset + length; ++i)
                if (array.IsNull(i)) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
        }
    }

    internal static bool SameField(Field left, Field right) =>
        left.Name == right.Name && left.IsNullable == right.IsNullable && SameType(left.DataType, right.DataType);

    internal static bool SameType(IArrowType left, IArrowType right)
        => left.TypeId == right.TypeId && left switch
        {
            TimestampType timestamp => right is TimestampType other && timestamp.Unit == other.Unit && timestamp.Timezone == other.Timezone,
            Decimal32Type or Decimal64Type or Decimal128Type or Decimal256Type => DecimalParameters(left) == DecimalParameters(right),
            FixedSizeBinaryType binary => right is FixedSizeBinaryType other && binary.ByteWidth == other.ByteWidth,
            TimeType time => right is TimeType other && time.Unit == other.Unit,
            DurationType duration => right is DurationType other && duration.Unit == other.Unit,
            DictionaryType dict => right is DictionaryType other && SameType(dict.IndexType, other.IndexType) && SameType(dict.ValueType, other.ValueType) && dict.Ordered == other.Ordered,
            ListType list => right is ListType other && SameField(list.ValueField, other.ValueField),
            LargeListType list => right is LargeListType other && SameField(list.ValueField, other.ValueField),
            FixedSizeListType list => right is FixedSizeListType other && list.ListSize == other.ListSize && SameField(list.ValueField, other.ValueField),
            StructType s => right is StructType other && s.Fields.Count == other.Fields.Count && s.Fields.Zip(other.Fields, SameField).All(x => x),
            MapType map => right is MapType other && map.KeySorted == other.KeySorted && SameField(map.KeyField, other.KeyField) && SameField(map.ValueField, other.ValueField),
            _ => true
        };

    internal static int GetDictionaryIndex(IArrowArray indices, int index) => indices switch
    {
        Int8Array a => checked((int)a.GetValue(index)!.Value),
        UInt8Array a => a.GetValue(index)!.Value,
        Int16Array a => a.GetValue(index)!.Value,
        UInt16Array a => a.GetValue(index)!.Value,
        Int32Array a => a.GetValue(index)!.Value,
        UInt32Array a => checked((int)a.GetValue(index)!.Value),
        Int64Array a => checked((int)a.GetValue(index)!.Value),
        UInt64Array a => checked((int)a.GetValue(index)!.Value),
        _ => throw new NotSupportedException($"Unsupported dictionary index type {indices.Data.DataType.Name}.")
    };

    internal static IArrowArray BuildIndexArray(IArrowType indexType, ReadOnlySpan<int?> indices) => indexType.TypeId switch
    {
        ArrowTypeId.Int8 => Build<int, sbyte, Int8Array, Int8Array.Builder>(indices, new Int8Array.Builder(), v => checked((sbyte)v)),
        ArrowTypeId.UInt8 => Build<int, byte, UInt8Array, UInt8Array.Builder>(indices, new UInt8Array.Builder(), v => checked((byte)v)),
        ArrowTypeId.Int16 => Build<int, short, Int16Array, Int16Array.Builder>(indices, new Int16Array.Builder(), v => checked((short)v)),
        ArrowTypeId.UInt16 => Build<int, ushort, UInt16Array, UInt16Array.Builder>(indices, new UInt16Array.Builder(), v => checked((ushort)v)),
        ArrowTypeId.Int32 => Build<int, int, Int32Array, Int32Array.Builder>(indices, new Int32Array.Builder(), v => v),
        ArrowTypeId.UInt32 => Build<int, uint, UInt32Array, UInt32Array.Builder>(indices, new UInt32Array.Builder(), v => checked((uint)v)),
        ArrowTypeId.Int64 => Build<int, long, Int64Array, Int64Array.Builder>(indices, new Int64Array.Builder(), v => v),
        ArrowTypeId.UInt64 => Build<int, ulong, UInt64Array, UInt64Array.Builder>(indices, new UInt64Array.Builder(), v => checked((ulong)v)),
        _ => throw new NotSupportedException($"Unsupported dictionary index type {indexType.Name}.")
    };

    internal sealed class LeafWriteBuffer
    {
        internal LeafWriteBuffer(ColumnDescriptor descriptor) => Descriptor = descriptor;
        internal ColumnDescriptor Descriptor { get; }
        internal ByteBuffer Buffer { get; } = new();
        internal List<short> DefLevels { get; } = new();
        internal List<short> RepLevels { get; } = new();
        internal int PhysicalCount { get; set; }
    }

    internal abstract class ArrowColumnBuilder
    {
        internal abstract void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel);
        internal abstract void AppendNullSlot();
        internal abstract IArrowArray Build();
    }

    internal abstract class LeafColumn : ArrowColumn
    {
        protected LeafColumn(Field field) : base(field) { }
        internal override int LeafCount => 1;
        internal abstract Column Column { get; }
        internal abstract IArrowArray EncodeDictionary(DictionaryType dictType, IArrowArray valuesArray);
        internal abstract void ValidateDictionaryEntry(DictionaryArray array, int rowIndex);

        internal override Node CreateSchemaNode(bool storeDecimalAsInteger, ArrowWriterProperties options)
        {
            var descriptor = new ColumnDescriptor(Column, storeDecimalAsInteger);
            return new PrimitiveNode(Field.Name, Field.IsNullable ? Repetition.Optional : Repetition.Required,
                descriptor.LogicalType, descriptor.PhysicalType, descriptor.TypeLength);
        }
    }

    private sealed class DictionaryColumn : LeafColumn
    {
        internal DictionaryColumn(Field field, DictionaryType dictType, LeafColumn inner) : base(field)
        {
            _dictType = dictType;
            _inner = inner;
        }
        internal override bool SupportsWriteCdi => _inner.SupportsWriteCdi;
        internal override bool SupportsReadCdi => _inner.SupportsReadCdi && _dictType.IndexType.TypeId == ArrowTypeId.Int32;
        internal override bool RequiresReadValidation => _inner.RequiresReadValidation;
        internal override Column Column => _inner.Column;
        internal override void ValidateRead(IArrowArray array) => _inner.ValidateRead(array);
        internal override IArrowArray EncodeDictionary(DictionaryType dictType, IArrowArray valuesArray) =>
            _inner.EncodeDictionary(dictType, valuesArray);
        internal override void ValidateDictionaryEntry(DictionaryArray array, int rowIndex) =>
            _inner.ValidateDictionaryEntry(array, rowIndex);

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            var dict = (DictionaryArray)array;
            for (var i = offset; i < offset + length; ++i)
                ValidateRow(dict, i);
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            _inner.ValidateDictionaryEntry((DictionaryArray)array, rowIndex);
        }

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken) => _inner.Write(writers, array, offset, length, cancellationToken);

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            _inner.EncodeDictionary(_dictType, _inner.Read(readers, length));

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel) =>
            _inner.AppendRow(buffers, array, rowIndex, defLevel, repLevel, firstRepLevel);

        internal override ArrowColumnBuilder CreateBuilder() =>
            new DictionaryColumnBuilder(_dictType, _inner.CreateBuilder(), _inner);

        private sealed class DictionaryColumnBuilder : ArrowColumnBuilder
        {
            internal DictionaryColumnBuilder(DictionaryType dictType, ArrowColumnBuilder innerBuilder, LeafColumn inner)
            {
                _dictType = dictType;
                _innerBuilder = innerBuilder;
                _inner = inner;
            }
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel) =>
                _innerBuilder.ReadOne(readers, defLevel, repLevel);
            internal override void AppendNullSlot() => _innerBuilder.AppendNullSlot();
            internal override IArrowArray Build() => _inner.EncodeDictionary(_dictType, _innerBuilder.Build());
            private readonly DictionaryType _dictType;
            private readonly ArrowColumnBuilder _innerBuilder;
            private readonly LeafColumn _inner;
        }

        private readonly DictionaryType _dictType;
        private readonly LeafColumn _inner;
    }

    private delegate IArrowArray SpanArrayBuilder<T>(ReadOnlySpan<T> values);

    private static IArrowArray ReadArrowColumn<T>(ColumnReader reader, int length, SpanArrayBuilder<T> build)
    {
        using var logical = reader.LogicalReader<T>();
        var values = logical.ReadAll(length);
        if (values.Length != length) throw new ParquetException("Column ended before the declared row count.");
        return build(values);
    }

    private sealed class ScalarColumn<T> : LeafColumn where T : struct
    {
        internal ScalarColumn(Field field, Func<IArrowArray, int, T?> get, SpanArrayBuilder<T?> build,
            LogicalType? logical = null, bool requiresElementValidation = false, Action<IArrowArray>? validateRead = null)
            : base(field)
        {
            _get = (a, i) =>
            {
                if (a is DictionaryArray dict)
                {
                    if (dict.IsNull(i)) return null;
                    var idx = GetDictionaryIndex(dict.Indices, i);
                    if ((uint)idx >= (uint)dict.Dictionary.Length) throw new ArgumentOutOfRangeException(nameof(i));
                    return get(dict.Dictionary, idx);
                }
                return get(a, i);
            };
            _build = build;
            _requiresElementValidation = requiresElementValidation;
            _validateRead = validateRead;
            Column = new Column(field.IsNullable ? typeof(T?) : typeof(T), field.Name, logical);
        }
        internal override bool SupportsWriteCdi =>
            !_requiresElementValidation && Field.DataType.TypeId is
                ArrowTypeId.Boolean or ArrowTypeId.Int8 or ArrowTypeId.UInt8 or
                ArrowTypeId.Int16 or ArrowTypeId.UInt16 or ArrowTypeId.Int32 or ArrowTypeId.UInt32 or
                ArrowTypeId.Int64 or ArrowTypeId.UInt64 or ArrowTypeId.HalfFloat or
                ArrowTypeId.Float or ArrowTypeId.Double or ArrowTypeId.Date32 or
                ArrowTypeId.Timestamp or ArrowTypeId.Duration;
        internal override bool SupportsReadCdi =>
            SupportsWriteCdi || Field.DataType.TypeId is
                ArrowTypeId.Decimal32 or ArrowTypeId.Decimal64 or
                ArrowTypeId.Decimal128 or ArrowTypeId.Decimal256;
        internal override bool RequiresReadValidation => _validateRead != null;
        internal override Column Column { get; }
        internal override void ValidateRead(IArrowArray array) => _validateRead?.Invoke(array);

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            if (_requiresElementValidation || array is DictionaryArray)
            {
                for (var i = offset; i < offset + length; ++i) _ = _get(array, i);
            }
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            var val = _get(array, rowIndex);
            if (!val.HasValue && !Field.IsNullable)
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
        }

        internal override void ValidateDictionaryEntry(DictionaryArray array, int rowIndex) =>
            ValidateRow(array, rowIndex);

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken)
        {
            var writer = writers[0];
            if (!_requiresElementValidation
                && array is not DictionaryArray
                && writer.ColumnDescriptor.SchemaNode.Parent?.Parent == null
                && writer.LogicalWriteConverterFactory == LogicalWriteConverterFactory.Default)
            {
                if (typeof(T) == typeof(bool) && array is BooleanArray b8)
                {
                    WriteBooleanSpanDirect(writer, b8, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(sbyte) && array is Int8Array i8)
                {
                    WriteWidenedInt32SpanDirect(writer, i8, offset, length, static v => v, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(byte) && array is UInt8Array u8)
                {
                    WriteWidenedInt32SpanDirect(writer, u8, offset, length, static v => v, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(short) && array is Int16Array i16)
                {
                    WriteWidenedInt32SpanDirect(writer, i16, offset, length, static v => v, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(ushort) && array is UInt16Array u16)
                {
                    WriteWidenedInt32SpanDirect(writer, u16, offset, length, static v => v, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(int) && array is Int32Array i32)
                {
                    WritePrimitiveSpanDirect(writer, i32, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(uint) && array is UInt32Array u32)
                {
                    WritePrimitiveSpanDirect(writer, u32, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(long) && array is Int64Array i64)
                {
                    WritePrimitiveSpanDirect(writer, i64, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(ulong) && array is UInt64Array u64)
                {
                    WritePrimitiveSpanDirect(writer, u64, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(Half) && array is HalfFloatArray f16)
                {
                    WritePrimitiveSpanDirect(writer, f16, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(float) && array is FloatArray f32)
                {
                    WritePrimitiveSpanDirect(writer, f32, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(double) && array is DoubleArray f64)
                {
                    WritePrimitiveSpanDirect(writer, f64, offset, length, cancellationToken);
                    return;
                }
                if ((typeof(T) == typeof(DateTime) || typeof(T) == typeof(DateTimeNanos)) && array is TimestampArray ts)
                {
                    WritePrimitiveSpanDirect(writer, ts, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(DateOnly) && array is Date32Array d32)
                {
                    WritePrimitiveSpanDirect(writer, d32, offset, length, cancellationToken);
                    return;
                }
                if (typeof(T) == typeof(long) && array is DurationArray dur)
                {
                    WritePrimitiveSpanDirect(writer, dur, offset, length, cancellationToken);
                    return;
                }
            }
            const int BatchSize = 4096;
            var batchLength = Math.Min(Math.Max(length, 1), BatchSize);
            if (Field.IsNullable)
            {
                var values = ArrayPool<T?>.Shared.Rent(batchLength);
                try
                {
                    using var logical = writer.LogicalWriter<T?>();
                    var pos = 0;
                    do
                    {
                        var chunk = Math.Min(length - pos, BatchSize);
                        for (var i = 0; i < chunk; ++i) values[i] = _get(array, offset + pos + i);
                        logical.WriteBatch(values.AsSpan(0, chunk), cancellationToken);
                        pos += chunk;
                    } while (pos < length);
                }
                finally
                {
                    ArrayPool<T?>.Shared.Return(values, clearArray: false);
                }
            }
            else
            {
                var values = ArrayPool<T>.Shared.Rent(batchLength);
                try
                {
                    using var logical = writer.LogicalWriter<T>();
                    var pos = 0;
                    do
                    {
                        var chunk = Math.Min(length - pos, BatchSize);
                        for (var i = 0; i < chunk; ++i) values[i] = _get(array, offset + pos + i)!.Value;
                        logical.WriteBatch(values.AsSpan(0, chunk), cancellationToken);
                        pos += chunk;
                    } while (pos < length);
                }
                finally
                {
                    ArrayPool<T>.Shared.Return(values, clearArray: false);
                }
            }
        }

        private void WritePrimitiveSpanDirect<TValue>(
            ColumnWriter writer, PrimitiveArray<TValue> array, int offset, int length, CancellationToken cancellationToken)
            where TValue : unmanaged, IEquatable<TValue>
        {
            const int BatchSize = 4096;
            writer.BeginWrite();
            try
            {
                if (length == 0)
                {
                    writer.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var src = array.Values.Slice(offset, length);
                if (!Field.IsNullable)
                {
                    writer.WriteBatch(MemoryMarshal.AsBytes(src), length, default, cancellationToken: cancellationToken);
                    return;
                }
                var batchLength = Math.Min(length, BatchSize);
                var levels = ArrayPool<short>.Shared.Rent(batchLength);
                try
                {
                    var bitmap = array.NullBitmapBuffer.Span;
                    if (array.NullCount == 0 || bitmap.IsEmpty)
                    {
                        levels.AsSpan(0, batchLength).Fill(1);
                        for (var pos = 0; pos < length; pos += BatchSize)
                        {
                            var chunk = Math.Min(length - pos, BatchSize);
                            writer.WriteBatch(
                                MemoryMarshal.AsBytes(src.Slice(pos, chunk)),
                                chunk,
                                levels.AsSpan(0, chunk), cancellationToken: cancellationToken);
                        }
                        return;
                    }
                    var packed = ArrayPool<TValue>.Shared.Rent(batchLength);
                    try
                    {
                        var baseBitOffset = array.Offset + offset;
                        for (var pos = 0; pos < length; pos += BatchSize)
                        {
                            var chunk = Math.Min(length - pos, BatchSize);
                            var levelSpan = levels.AsSpan(0, chunk);
                            var bitOffset = baseBitOffset + pos;
                            var physicalCount = 0;
                            for (var i = 0; i < chunk; ++i)
                            {
                                var bitIndex = bitOffset + i;
                                if ((bitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) != 0)
                                {
                                    levelSpan[i] = 1;
                                    packed[physicalCount++] = src[pos + i];
                                }
                                else
                                {
                                    levelSpan[i] = 0;
                                }
                            }
                            writer.WriteBatch(
                                MemoryMarshal.AsBytes(packed.AsSpan(0, physicalCount)),
                                physicalCount,
                                levelSpan, cancellationToken: cancellationToken);
                        }
                    }
                    finally
                    {
                        ArrayPool<TValue>.Shared.Return(packed, clearArray: false);
                    }
                }
                finally
                {
                    ArrayPool<short>.Shared.Return(levels, clearArray: false);
                }
            }
            catch
            {
                writer.Fault();
                throw;
            }
            finally
            {
                writer.EndWrite();
            }
        }

        private void WriteBooleanSpanDirect(ColumnWriter writer, BooleanArray array, int offset, int length, CancellationToken cancellationToken)
        {
            const int BatchSize = 4096;
            writer.BeginWrite();
            try
            {
                if (length == 0)
                {
                    writer.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var batchLength = Math.Min(length, BatchSize);
                var packed = ArrayPool<byte>.Shared.Rent(batchLength);
                var levels = Field.IsNullable ? ArrayPool<short>.Shared.Rent(batchLength) : System.Array.Empty<short>();
                try
                {
                    var valueBitmap = array.ValueBuffer.Span;
                    var nullBitmap = array.NullBitmapBuffer.Span;
                    var hasNulls = array.NullCount > 0 && !nullBitmap.IsEmpty;
                    var baseBitOffset = array.Offset + offset;
                    for (var pos = 0; pos < length; pos += BatchSize)
                    {
                        var chunk = Math.Min(length - pos, BatchSize);
                        var bitOffset = baseBitOffset + pos;
                        var physicalCount = 0;
                        if (!hasNulls)
                        {
                            for (var i = 0; i < chunk; ++i)
                            {
                                var bitIndex = bitOffset + i;
                                packed[i] = (byte)((valueBitmap[bitIndex >> 3] >> (bitIndex & 7)) & 1);
                            }
                            if (Field.IsNullable) levels.AsSpan(0, chunk).Fill(1);
                            physicalCount = chunk;
                        }
                        else
                        {
                            var levelSpan = levels.AsSpan(0, chunk);
                            for (var i = 0; i < chunk; ++i)
                            {
                                var bitIndex = bitOffset + i;
                                if ((nullBitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) != 0)
                                {
                                    levelSpan[i] = 1;
                                    packed[physicalCount++] = (byte)((valueBitmap[bitIndex >> 3] >> (bitIndex & 7)) & 1);
                                }
                                else
                                {
                                    levelSpan[i] = 0;
                                }
                            }
                        }
                        writer.WriteBatch(
                            packed.AsSpan(0, physicalCount),
                            physicalCount,
                            Field.IsNullable ? levels.AsSpan(0, chunk) : default, cancellationToken: cancellationToken);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(packed, clearArray: false);
                    if (levels.Length != 0)
                        ArrayPool<short>.Shared.Return(levels, clearArray: false);
                }
            }
            catch
            {
                writer.Fault();
                throw;
            }
            finally
            {
                writer.EndWrite();
            }
        }

        private void WriteWidenedInt32SpanDirect<TSource>(
            ColumnWriter writer, PrimitiveArray<TSource> array, int offset, int length, Func<TSource, int> widen,
            CancellationToken cancellationToken)
            where TSource : unmanaged, IEquatable<TSource>
        {
            const int BatchSize = 4096;
            writer.BeginWrite();
            try
            {
                if (length == 0)
                {
                    writer.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var src = array.Values.Slice(offset, length);
                var batchLength = Math.Min(length, BatchSize);
                var packed = ArrayPool<int>.Shared.Rent(batchLength);
                var levels = Field.IsNullable ? ArrayPool<short>.Shared.Rent(batchLength) : System.Array.Empty<short>();
                try
                {
                    var nullBitmap = array.NullBitmapBuffer.Span;
                    var hasNulls = array.NullCount > 0 && !nullBitmap.IsEmpty;
                    var baseBitOffset = array.Offset + offset;
                    for (var pos = 0; pos < length; pos += BatchSize)
                    {
                        var chunk = Math.Min(length - pos, BatchSize);
                        var physicalCount = 0;
                        if (!hasNulls)
                        {
                            for (var i = 0; i < chunk; ++i)
                                packed[i] = widen(src[pos + i]);
                            if (Field.IsNullable) levels.AsSpan(0, chunk).Fill(1);
                            physicalCount = chunk;
                        }
                        else
                        {
                            var levelSpan = levels.AsSpan(0, chunk);
                            var bitOffset = baseBitOffset + pos;
                            for (var i = 0; i < chunk; ++i)
                            {
                                var bitIndex = bitOffset + i;
                                if ((nullBitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) != 0)
                                {
                                    levelSpan[i] = 1;
                                    packed[physicalCount++] = widen(src[pos + i]);
                                }
                                else
                                {
                                    levelSpan[i] = 0;
                                }
                            }
                        }
                        writer.WriteBatch(
                            MemoryMarshal.AsBytes(packed.AsSpan(0, physicalCount)),
                            physicalCount,
                            Field.IsNullable ? levels.AsSpan(0, chunk) : default, cancellationToken: cancellationToken);
                    }
                }
                finally
                {
                    ArrayPool<int>.Shared.Return(packed, clearArray: false);
                    if (levels.Length != 0)
                        ArrayPool<short>.Shared.Return(levels, clearArray: false);
                }
            }
            catch
            {
                writer.Fault();
                throw;
            }
            finally
            {
                writer.EndWrite();
            }
        }

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            ReadArrowColumn(readers[0], length, _build);

        internal override IArrowArray EncodeDictionary(DictionaryType dictType, IArrowArray valuesArray)
        {
            var values = new T?[valuesArray.Length];
            for (var i = 0; i < values.Length; ++i) values[i] = _get(valuesArray, i);
            return BuildDictionaryArray(dictType, values, _build, EqualityComparer<T>.Default);
        }

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            var val = _get(array, rowIndex);
            if (Field.IsNullable)
            {
                if (!val.HasValue)
                {
                    buffers[0].DefLevels.Add(defLevel);
                    buffers[0].RepLevels.Add(firstRepLevel);
                    return;
                }
                ++defLevel;
            }
            else if (!val.HasValue)
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");

            LogicalWrite<T>.Value(buffers[0].Buffer, val.Value, buffers[0].Descriptor);
            buffers[0].DefLevels.Add(defLevel);
            buffers[0].RepLevels.Add(firstRepLevel);
            ++buffers[0].PhysicalCount;
        }

        internal override ArrowColumnBuilder CreateBuilder() => new Builder(this);

        private sealed class Builder : ArrowColumnBuilder
        {
            internal Builder(ScalarColumn<T> column) => _column = column;
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                var reader = readers[0];
                if (!reader.HasNext) throw new ParquetException("Column ended before the declared row count.");
                if (_column.Field.IsNullable)
                {
                    if (reader.PeekDefinitionLevel < defLevel + 1)
                    {
                        reader.ReadNextValue(out _);
                        _values.Add(null);
                        return;
                    }
                    ++defLevel;
                }
                var raw = reader.ReadNextValue(out var readDef);
                if (readDef < defLevel || raw == null)
                    throw new ParquetException($"Null encountered in required field '{_column.Field.Name}'.");
                _values.Add(LogicalValueConverter.Convert<T>(raw, reader.ColumnDescriptor));
            }
            internal override void AppendNullSlot() =>
                _values.Add(_column.Field.IsNullable ? null : default(T));
            internal override IArrowArray Build() => _column._build(CollectionsMarshal.AsSpan(_values));
            private readonly ScalarColumn<T> _column;
            private readonly List<T?> _values = new();
        }

        private readonly Func<IArrowArray, int, T?> _get;
        private readonly SpanArrayBuilder<T?> _build;
        private readonly bool _requiresElementValidation;
        private readonly Action<IArrowArray>? _validateRead;
    }

    private sealed class ReferenceColumn<T> : LeafColumn where T : class
    {
        internal ReferenceColumn(Field field, T emptyValue, Func<IArrowArray, int, T?> get, SpanArrayBuilder<T?> build,
            int length = -1, bool requiresElementValidation = false)
            : base(field)
        {
            _emptyValue = emptyValue;
            _get = (a, i) =>
            {
                if (a is DictionaryArray dict)
                {
                    if (dict.IsNull(i)) return null;
                    var idx = GetDictionaryIndex(dict.Indices, i);
                    if ((uint)idx >= (uint)dict.Dictionary.Length) throw new ArgumentOutOfRangeException(nameof(i));
                    return get(dict.Dictionary, idx);
                }
                return get(a, i);
            };
            _build = build;
            _requiresElementValidation = requiresElementValidation;
            Column = length > 0
                ? new Column(typeof(T), field.Name, LogicalType.None(), length)
                : new Column(typeof(T), field.Name);
        }
        internal override bool SupportsWriteCdi =>
            !_requiresElementValidation && Field.DataType.TypeId is
                ArrowTypeId.String or ArrowTypeId.LargeString or ArrowTypeId.StringView or
                ArrowTypeId.Binary or ArrowTypeId.LargeBinary or ArrowTypeId.BinaryView or
                ArrowTypeId.FixedSizedBinary;
        internal override bool SupportsReadCdi => SupportsWriteCdi;
        internal override Column Column { get; }

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            if (Field.DataType is FixedSizeBinaryType fixedBinary && array is FixedSizeBinaryArray fba)
            {
                if (length > 0 && fba.ValueBuffer.Length < (fba.Offset + offset + length) * fixedBinary.ByteWidth)
                    throw new ArgumentException($"FixedSizeBinary field '{Field.Name}' requires {fixedBinary.ByteWidth} bytes.");
                return;
            }
            if (_requiresElementValidation || array is DictionaryArray)
            {
                for (var i = offset; i < offset + length; ++i) _ = _get(array, i);
            }
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            var val = _get(array, rowIndex);
            if (val == null && !Field.IsNullable)
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
        }

        internal override void ValidateDictionaryEntry(DictionaryArray array, int rowIndex) =>
            ValidateRow(array, rowIndex);

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken)
        {
            var writer = writers[0];
            var descriptor = writer.ColumnDescriptor;
            if (descriptor.SchemaNode.Parent?.Parent == null
                && writer.LogicalWriteConverterFactory == LogicalWriteConverterFactory.Default)
            {
                if (array is BinaryArray binaryArray && descriptor.Physical != 6)
                {
                    WriteBinaryArrayDirect(writer, descriptor, binaryArray, offset, length, cancellationToken);
                    return;
                }
                if (array is LargeBinaryArray largeBinaryArray && descriptor.Physical != 6)
                {
                    WriteLargeBinaryArrayDirect(writer, descriptor, largeBinaryArray, offset, length, cancellationToken);
                    return;
                }
                if (array is BinaryViewArray binaryViewArray && descriptor.Physical != 6)
                {
                    WriteBinaryViewArrayDirect(writer, descriptor, binaryViewArray, offset, length, cancellationToken);
                    return;
                }
                if (array is FixedSizeBinaryArray fixedBinaryArray && descriptor.Physical == 6)
                {
                    WriteFixedSizeBinaryArrayDirect(writer, descriptor, fixedBinaryArray, offset, length, cancellationToken);
                    return;
                }
            }
            const int BatchSize = 4096;
            var batchLength = Math.Min(Math.Max(length, 1), BatchSize);
            var values = ArrayPool<T?>.Shared.Rent(batchLength);
            try
            {
                using var logical = writer.LogicalWriter<T?>();
                var pos = 0;
                do
                {
                    var chunk = Math.Min(length - pos, BatchSize);
                    for (var i = 0; i < chunk; ++i) values[i] = _get(array, offset + pos + i);
                    logical.WriteBatch(values.AsSpan(0, chunk), cancellationToken);
                    pos += chunk;
                } while (pos < length);
            }
            finally
            {
                ArrayPool<T?>.Shared.Return(values, clearArray: true);
            }
        }

        private static void WriteBinaryArrayDirect(
            ColumnWriter writer, ColumnDescriptor descriptor, BinaryArray array, int offset, int length, CancellationToken cancellationToken)
        {
            const int BatchSize = 4096;
            writer.BeginWrite();
            try
            {
                if (length == 0)
                {
                    writer.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var offsets = array.ValueOffsets;
                var valueBytes = array.ValueBuffer.Span;
                var bitmap = array.NullBitmapBuffer.Span;
                var arrayOffset = array.Offset;
                var hasNulls = array.NullCount > 0 && !bitmap.IsEmpty;
                var batchCapacity = Math.Min(length, BatchSize);
                var totalBytesHint = Math.Max(0, offsets[offset + batchCapacity] - offsets[offset]);
                using var buffer = new ByteBuffer(Math.Max(4096, checked(batchCapacity * 4 + totalBytesHint)));
                var nullable = descriptor.Nullable;
                var levels = nullable ? ArrayPool<short>.Shared.Rent(batchCapacity) : System.Array.Empty<short>();
                try
                {
                    var remaining = length;
                    var currentOffset = offset;
                    while (remaining > 0)
                    {
                        var count = Math.Min(remaining, BatchSize);
                        buffer.Clear();
                        var payloadCapacity = Math.Max(0, offsets[currentOffset + count] - offsets[currentOffset]);
                        var dest = buffer.ReserveSpan(checked(count * 4 + payloadCapacity));
                        var writePos = 0;
                        var physicalCount = 0;
                        if (!hasNulls)
                        {
                            for (var i = 0; i < count; ++i)
                            {
                                var row = currentOffset + i;
                                var start = offsets[row];
                                var byteLen = offsets[row + 1] - start;
                                BinaryPrimitives.WriteInt32LittleEndian(dest.Slice(writePos, 4), byteLen);
                                valueBytes.Slice(start, byteLen).CopyTo(dest.Slice(writePos + 4, byteLen));
                                writePos += 4 + byteLen;
                            }
                            if (nullable)
                            {
                                levels.AsSpan(0, count).Fill(1);
                            }
                            physicalCount = count;
                        }
                        else
                        {
                            for (var i = 0; i < count; ++i)
                            {
                                var row = currentOffset + i;
                                var bitIndex = arrayOffset + row;
                                if ((bitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) == 0)
                                {
                                    if (!nullable)
                                        throw new ArgumentException("Null supplied for a required column.");
                                    levels[i] = 0;
                                }
                                else
                                {
                                    if (nullable) levels[i] = 1;
                                    ++physicalCount;
                                    var start = offsets[row];
                                    var byteLen = offsets[row + 1] - start;
                                    BinaryPrimitives.WriteInt32LittleEndian(dest.Slice(writePos, 4), byteLen);
                                    valueBytes.Slice(start, byteLen).CopyTo(dest.Slice(writePos + 4, byteLen));
                                    writePos += 4 + byteLen;
                                }
                            }
                        }
                        buffer.Advance(writePos);
                        writer.WriteBatch(buffer.WrittenSpan, physicalCount,
                            nullable ? levels.AsSpan(0, count) : default, cancellationToken: cancellationToken);
                        currentOffset += count;
                        remaining -= count;
                    }
                }
                finally
                {
                    if (levels.Length != 0)
                        ArrayPool<short>.Shared.Return(levels, clearArray: false);
                }
            }
            catch
            {
                writer.Fault();
                throw;
            }
            finally
            {
                writer.EndWrite();
            }
        }

        private static void WriteLargeBinaryArrayDirect(
            ColumnWriter writer, ColumnDescriptor descriptor, LargeBinaryArray array, int offset, int length, CancellationToken cancellationToken)
        {
            const int BatchSize = 4096;
            writer.BeginWrite();
            try
            {
                if (length == 0)
                {
                    writer.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var offsets = array.ValueOffsets;
                var valueBytes = array.ValueBuffer.Span;
                var bitmap = array.NullBitmapBuffer.Span;
                var arrayOffset = array.Offset;
                var hasNulls = array.NullCount > 0 && !bitmap.IsEmpty;
                var batchCapacity = Math.Min(length, BatchSize);
                var totalBytesHint = checked((int)Math.Max(0L, offsets[offset + batchCapacity] - offsets[offset]));
                using var buffer = new ByteBuffer(Math.Max(4096, checked(batchCapacity * 4 + totalBytesHint)));
                var nullable = descriptor.Nullable;
                var levels = nullable ? ArrayPool<short>.Shared.Rent(batchCapacity) : System.Array.Empty<short>();
                try
                {
                    var remaining = length;
                    var currentOffset = offset;
                    while (remaining > 0)
                    {
                        var count = Math.Min(remaining, BatchSize);
                        buffer.Clear();
                        var payloadCapacity = checked((int)Math.Max(0L, offsets[currentOffset + count] - offsets[currentOffset]));
                        var dest = buffer.ReserveSpan(checked(count * 4 + payloadCapacity));
                        var writePos = 0;
                        var physicalCount = 0;
                        if (!hasNulls)
                        {
                            for (var i = 0; i < count; ++i)
                            {
                                var row = currentOffset + i;
                                var start = checked((int)offsets[row]);
                                var byteLen = checked((int)(offsets[row + 1] - offsets[row]));
                                BinaryPrimitives.WriteInt32LittleEndian(dest.Slice(writePos, 4), byteLen);
                                valueBytes.Slice(start, byteLen).CopyTo(dest.Slice(writePos + 4, byteLen));
                                writePos += 4 + byteLen;
                            }
                            if (nullable) levels.AsSpan(0, count).Fill(1);
                            physicalCount = count;
                        }
                        else
                        {
                            for (var i = 0; i < count; ++i)
                            {
                                var row = currentOffset + i;
                                var bitIndex = arrayOffset + row;
                                if ((bitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) == 0)
                                {
                                    if (!nullable) throw new ArgumentException("Null supplied for a required column.");
                                    levels[i] = 0;
                                }
                                else
                                {
                                    if (nullable) levels[i] = 1;
                                    ++physicalCount;
                                    var start = checked((int)offsets[row]);
                                    var byteLen = checked((int)(offsets[row + 1] - offsets[row]));
                                    BinaryPrimitives.WriteInt32LittleEndian(dest.Slice(writePos, 4), byteLen);
                                    valueBytes.Slice(start, byteLen).CopyTo(dest.Slice(writePos + 4, byteLen));
                                    writePos += 4 + byteLen;
                                }
                            }
                        }
                        buffer.Advance(writePos);
                        writer.WriteBatch(buffer.WrittenSpan, physicalCount,
                            nullable ? levels.AsSpan(0, count) : default, cancellationToken: cancellationToken);
                        currentOffset += count;
                        remaining -= count;
                    }
                }
                finally
                {
                    if (levels.Length != 0)
                        ArrayPool<short>.Shared.Return(levels, clearArray: false);
                }
            }
            catch
            {
                writer.Fault();
                throw;
            }
            finally
            {
                writer.EndWrite();
            }
        }

        private static void WriteBinaryViewArrayDirect(
            ColumnWriter writer, ColumnDescriptor descriptor, BinaryViewArray array, int offset, int length, CancellationToken cancellationToken)
        {
            const int BatchSize = 4096;
            writer.BeginWrite();
            try
            {
                if (length == 0)
                {
                    writer.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var bitmap = array.NullBitmapBuffer.Span;
                var arrayOffset = array.Offset;
                var hasNulls = array.NullCount > 0 && !bitmap.IsEmpty;
                var batchCapacity = Math.Min(length, BatchSize);
                using var buffer = new ByteBuffer(Math.Max(4096, batchCapacity * 16));
                var nullable = descriptor.Nullable;
                var levels = nullable ? ArrayPool<short>.Shared.Rent(batchCapacity) : System.Array.Empty<short>();
                try
                {
                    var remaining = length;
                    var currentOffset = offset;
                    while (remaining > 0)
                    {
                        var count = Math.Min(remaining, BatchSize);
                        buffer.Clear();
                        var physicalCount = 0;
                        if (!hasNulls)
                        {
                            for (var i = 0; i < count; ++i)
                            {
                                var bytes = array.GetBytes(currentOffset + i);
                                var dest = buffer.ReserveSpan(4 + bytes.Length);
                                BinaryPrimitives.WriteInt32LittleEndian(dest.Slice(0, 4), bytes.Length);
                                bytes.CopyTo(dest.Slice(4, bytes.Length));
                                buffer.Advance(4 + bytes.Length);
                            }
                            if (nullable) levels.AsSpan(0, count).Fill(1);
                            physicalCount = count;
                        }
                        else
                        {
                            for (var i = 0; i < count; ++i)
                            {
                                var row = currentOffset + i;
                                var bitIndex = arrayOffset + row;
                                if ((bitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) == 0)
                                {
                                    if (!nullable) throw new ArgumentException("Null supplied for a required column.");
                                    levels[i] = 0;
                                }
                                else
                                {
                                    if (nullable) levels[i] = 1;
                                    ++physicalCount;
                                    var bytes = array.GetBytes(row);
                                    var dest = buffer.ReserveSpan(4 + bytes.Length);
                                    BinaryPrimitives.WriteInt32LittleEndian(dest.Slice(0, 4), bytes.Length);
                                    bytes.CopyTo(dest.Slice(4, bytes.Length));
                                    buffer.Advance(4 + bytes.Length);
                                }
                            }
                        }
                        writer.WriteBatch(buffer.WrittenSpan, physicalCount,
                            nullable ? levels.AsSpan(0, count) : default, cancellationToken: cancellationToken);
                        currentOffset += count;
                        remaining -= count;
                    }
                }
                finally
                {
                    if (levels.Length != 0)
                        ArrayPool<short>.Shared.Return(levels, clearArray: false);
                }
            }
            catch
            {
                writer.Fault();
                throw;
            }
            finally
            {
                writer.EndWrite();
            }
        }

        private static void WriteFixedSizeBinaryArrayDirect(
            ColumnWriter writer, ColumnDescriptor descriptor, FixedSizeBinaryArray array, int offset, int length, CancellationToken cancellationToken)
        {
            const int BatchSize = 4096;
            writer.BeginWrite();
            try
            {
                if (length == 0)
                {
                    writer.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var width = descriptor.TypeLength;
                var valueBytes = array.ValueBuffer.Span;
                var baseByteOffset = (array.Offset + offset) * width;
                var src = valueBytes.Slice(baseByteOffset, length * width);
                var nullable = descriptor.Nullable;
                if (!nullable)
                {
                    writer.WriteBatch(src, length, default, cancellationToken: cancellationToken);
                    return;
                }
                var batchLength = Math.Min(length, BatchSize);
                var levels = ArrayPool<short>.Shared.Rent(batchLength);
                try
                {
                    var bitmap = array.NullBitmapBuffer.Span;
                    if (array.NullCount == 0 || bitmap.IsEmpty)
                    {
                        levels.AsSpan(0, batchLength).Fill(1);
                        for (var pos = 0; pos < length; pos += BatchSize)
                        {
                            var chunk = Math.Min(length - pos, BatchSize);
                            writer.WriteBatch(
                                src.Slice(pos * width, chunk * width),
                                chunk,
                                levels.AsSpan(0, chunk), cancellationToken: cancellationToken);
                        }
                        return;
                    }
                    var packed = ArrayPool<byte>.Shared.Rent(batchLength * width);
                    try
                    {
                        var baseBitOffset = array.Offset + offset;
                        for (var pos = 0; pos < length; pos += BatchSize)
                        {
                            var chunk = Math.Min(length - pos, BatchSize);
                            var levelSpan = levels.AsSpan(0, chunk);
                            var bitOffset = baseBitOffset + pos;
                            var physicalCount = 0;
                            for (var i = 0; i < chunk; ++i)
                            {
                                var bitIndex = bitOffset + i;
                                if ((bitmap[bitIndex >> 3] & (1 << (bitIndex & 7))) != 0)
                                {
                                    levelSpan[i] = 1;
                                    src.Slice((pos + i) * width, width)
                                        .CopyTo(packed.AsSpan(physicalCount * width, width));
                                    ++physicalCount;
                                }
                                else
                                {
                                    levelSpan[i] = 0;
                                }
                            }
                            writer.WriteBatch(
                                packed.AsSpan(0, physicalCount * width),
                                physicalCount,
                                levelSpan, cancellationToken: cancellationToken);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(packed, clearArray: false);
                    }
                }
                finally
                {
                    ArrayPool<short>.Shared.Return(levels, clearArray: false);
                }
            }
            catch
            {
                writer.Fault();
                throw;
            }
            finally
            {
                writer.EndWrite();
            }
        }

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            ReadArrowColumn(readers[0], length, _build);

        internal override IArrowArray EncodeDictionary(DictionaryType dictType, IArrowArray valuesArray)
        {
            var values = new T?[valuesArray.Length];
            for (var i = 0; i < values.Length; ++i) values[i] = _get(valuesArray, i);
            var comparer = typeof(T) == typeof(byte[])
                ? (IEqualityComparer<T>)(object)ByteArrayComparer.Instance
                : EqualityComparer<T>.Default;
            return BuildDictionaryArrayRef(dictType, values, _build, comparer);
        }

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            var val = _get(array, rowIndex);
            if (Field.IsNullable)
            {
                if (val == null)
                {
                    buffers[0].DefLevels.Add(defLevel);
                    buffers[0].RepLevels.Add(firstRepLevel);
                    return;
                }
                ++defLevel;
            }
            else if (val == null)
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");

            LogicalWrite<T>.Value(buffers[0].Buffer, val, buffers[0].Descriptor);
            buffers[0].DefLevels.Add(defLevel);
            buffers[0].RepLevels.Add(firstRepLevel);
            ++buffers[0].PhysicalCount;
        }

        internal override ArrowColumnBuilder CreateBuilder() => new Builder(this);

        private sealed class Builder : ArrowColumnBuilder
        {
            internal Builder(ReferenceColumn<T> column) => _column = column;
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                var reader = readers[0];
                if (!reader.HasNext) throw new ParquetException("Column ended before the declared row count.");
                if (_column.Field.IsNullable)
                {
                    if (reader.PeekDefinitionLevel < defLevel + 1)
                    {
                        reader.ReadNextValue(out _);
                        _values.Add(null);
                        return;
                    }
                    ++defLevel;
                }
                var raw = reader.ReadNextValue(out var readDef);
                if (readDef < defLevel || raw == null)
                    throw new ParquetException($"Null encountered in required field '{_column.Field.Name}'.");
                _values.Add(LogicalValueConverter.Convert<T>(raw, reader.ColumnDescriptor));
            }
            internal override void AppendNullSlot() =>
                _values.Add(_column.Field.IsNullable ? null : _column._emptyValue);
            internal override IArrowArray Build() => _column._build(CollectionsMarshal.AsSpan(_values));
            private readonly ReferenceColumn<T> _column;
            private readonly List<T?> _values = new();
        }

        private readonly T _emptyValue;
        private readonly Func<IArrowArray, int, T?> _get;
        private readonly SpanArrayBuilder<T?> _build;
        private readonly bool _requiresElementValidation;
    }

    private static IArrowArray BuildDictionaryArray<T>(DictionaryType dictType, ReadOnlySpan<T?> values, SpanArrayBuilder<T?> buildDict, IEqualityComparer<T> comparer)
        where T : struct
    {
        var map = new Dictionary<T, int>(comparer);
        var unique = new List<T?>();
        var indices = new int?[values.Length];
        for (var i = 0; i < values.Length; ++i)
        {
            if (!values[i].HasValue) continue;
            var val = values[i]!.Value;
            if (!map.TryGetValue(val, out var idx))
            {
                idx = unique.Count;
                map[val] = idx;
                unique.Add(val);
            }
            indices[i] = idx;
        }
        return new DictionaryArray(dictType, BuildIndexArray(dictType.IndexType, indices), buildDict(CollectionsMarshal.AsSpan(unique)));
    }

    private static IArrowArray BuildDictionaryArrayRef<T>(DictionaryType dictType, ReadOnlySpan<T?> values, SpanArrayBuilder<T?> buildDict, IEqualityComparer<T> comparer)
        where T : class
    {
        var map = new Dictionary<T, int>(comparer);
        var unique = new List<T?>();
        var indices = new int?[values.Length];
        for (var i = 0; i < values.Length; ++i)
        {
            var val = values[i];
            if (val == null) continue;
            if (!map.TryGetValue(val, out var idx))
            {
                idx = unique.Count;
                map[val] = idx;
                unique.Add(val);
            }
            indices[i] = idx;
        }
        return new DictionaryArray(dictType, BuildIndexArray(dictType.IndexType, indices), buildDict(CollectionsMarshal.AsSpan(unique)));
    }

    private sealed class ByteArrayComparer : IEqualityComparer<byte[]>
    {
        internal static readonly ByteArrayComparer Instance = new();
        public bool Equals(byte[]? x, byte[]? y) => ReferenceEquals(x, y) || (x != null && y != null && x.AsSpan().SequenceEqual(y));
        public int GetHashCode(byte[] obj)
        {
            var hc = new HashCode();
            hc.AddBytes(obj);
            return hc.ToHashCode();
        }
    }

    private sealed class NullColumn : LeafColumn
    {
        internal NullColumn(Field field) : base(field) =>
            Column = new Column(field.IsNullable ? typeof(int?) : typeof(int), field.Name, LogicalType.Null());
        internal override Column Column { get; }
        internal override void Validate(IArrowArray array, int offset, int length) => CheckArray(array, offset, length);
        internal override void ValidateRow(IArrowArray array, int rowIndex) { }
        internal override void ValidateDictionaryEntry(DictionaryArray array, int rowIndex) { }
        internal override IArrowArray EncodeDictionary(DictionaryType dictType, IArrowArray valuesArray) =>
            throw new NotSupportedException("Null dictionary values are not supported.");

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken)
        {
            var writer = writers[0];
            if (Field.IsNullable)
            {
                using var logical = writer.LogicalWriter<int?>();
                logical.WriteBatch(new int?[length], cancellationToken);
            }
            else
            {
                using var logical = writer.LogicalWriter<int>();
                logical.WriteBatch(System.Array.Empty<int>(), cancellationToken);
            }
        }

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length)
        {
            if (readers[0].Skip(length) != length) throw new ParquetException("Column ended before the declared row count.");
            return new NullArray(length);
        }

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            buffers[0].DefLevels.Add(defLevel);
            buffers[0].RepLevels.Add(firstRepLevel);
        }

        internal override ArrowColumnBuilder CreateBuilder() => new Builder();

        private sealed class Builder : ArrowColumnBuilder
        {
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                if (!readers[0].HasNext) throw new ParquetException("Column ended before the declared row count.");
                readers[0].ReadNextValue(out _);
                ++_length;
            }
            internal override void AppendNullSlot() => ++_length;
            internal override IArrowArray Build() => new NullArray(_length);
            private int _length;
        }
    }

    private sealed class ListColumn : ArrowColumn
    {
        internal ListColumn(Field field, ArrowColumn itemColumn) : base(field)
        {
            _itemColumn = itemColumn;
            var listValueField = ((ListType)field.DataType).ValueField;
            _cdiField = ReferenceEquals(itemColumn.CdiField, listValueField)
                ? field
                : new Field(field.Name, new ListType(itemColumn.CdiField), field.IsNullable, field.Metadata);
        }
        internal override Field CdiField => _cdiField;
        internal override bool SupportsWriteCdi => _itemColumn.SupportsWriteCdi;
        internal override bool SupportsReadCdi => _itemColumn.SupportsReadCdi;
        internal override bool RequiresReadValidation => _itemColumn.RequiresReadValidation;
        internal override int LeafCount => _itemColumn.LeafCount;
        internal override void ValidateRead(IArrowArray array) => _itemColumn.ValidateRead(((ListArray)array).Values);

        internal override Node CreateSchemaNode(bool storeDecimalAsInteger, ArrowWriterProperties options)
        {
            var elementNode = RenameNode(_itemColumn.CreateSchemaNode(storeDecimalAsInteger, options),
                options.CompliantNestedTypes ? "element" : _itemColumn.Field.Name);
            var repeated = new GroupNode("list", Repetition.Repeated, new[] { elementNode }, LogicalType.None());
            return new GroupNode(Field.Name, Field.IsNullable ? Repetition.Optional : Repetition.Required,
                new[] { repeated }, LogicalType.List());
        }

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            var list = (ListArray)array;
            if (list.NullCount == 0 && length > 0)
            {
                var offsets = list.ValueOffsets;
                var start = offsets[offset];
                var count = offsets[offset + length] - start;
                _itemColumn.Validate(list.Values, start, count);
                return;
            }
            for (var i = offset; i < offset + length; ++i) ValidateRow(array, i);
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            var list = (ListArray)array;
            var offsets = list.ValueOffsets;
            var start = offsets[rowIndex];
            var count = offsets[rowIndex + 1] - start;
            for (var i = 0; i < count; ++i)
                _itemColumn.ValidateRow(list.Values, start + i);
        }

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken) => WriteNested(writers, array, offset, length, cancellationToken);

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            ReadNested(readers, length);

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            if (Field.IsNullable)
            {
                if (array.IsNull(rowIndex)) { AppendNullState(buffers, defLevel, firstRepLevel); return; }
                ++defLevel;
            }
            else if (array.IsNull(rowIndex))
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");

            var list = (ListArray)array;
            var offsets = list.ValueOffsets;
            var start = offsets[rowIndex];
            var count = offsets[rowIndex + 1] - start;
            if (count == 0) { AppendNullState(buffers, defLevel, firstRepLevel); return; }

            var itemDef = checked((short)(defLevel + 1));
            var itemRep = checked((short)(repLevel + 1));
            for (var i = 0; i < count; ++i)
                _itemColumn.AppendRow(buffers, list.Values, start + i, itemDef, itemRep, i == 0 ? firstRepLevel : itemRep);
        }

        internal override ArrowColumnBuilder CreateBuilder() => new Builder(Field, _itemColumn.CreateBuilder());

        private sealed class Builder : ArrowColumnBuilder
        {
            internal Builder(Field field, ArrowColumnBuilder itemBuilder)
            {
                _field = field;
                _itemBuilder = itemBuilder;
                _offsets.Append(0);
            }
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                var first = readers[0];
                if (!first.HasNext) throw new ParquetException("Column ended before the declared row count.");
                if (_field.IsNullable)
                {
                    if (first.PeekDefinitionLevel < defLevel + 1)
                    {
                        ConsumeNull(readers);
                        _validity.Append(false);
                        ++_nulls;
                        ++_length;
                        _offsets.Append(_currentOffset);
                        return;
                    }
                    ++defLevel;
                }
                _validity.Append(true);
                ++_length;
                var itemDef = checked((short)(defLevel + 1));
                var itemRep = checked((short)(repLevel + 1));
                if (first.PeekDefinitionLevel < itemDef)
                {
                    ConsumeNull(readers);
                    _offsets.Append(_currentOffset);
                    return;
                }
                do
                {
                    _itemBuilder.ReadOne(readers, itemDef, itemRep);
                    ++_currentOffset;
                } while (first.HasNext && first.PeekRepetitionLevel >= itemRep);
                _offsets.Append(_currentOffset);
            }
            internal override void AppendNullSlot()
            {
                if (_field.IsNullable) { _validity.Append(false); ++_nulls; }
                else _validity.Append(true);
                ++_length;
                _offsets.Append(_currentOffset);
            }
            internal override IArrowArray Build() =>
                new ListArray(_field.DataType, _length, _offsets.Build(), _itemBuilder.Build(),
                    _nulls == 0 ? ArrowBuffer.Empty : _validity.Build(), _nulls, 0);
            private readonly Field _field;
            private readonly ArrowColumnBuilder _itemBuilder;
            private readonly ArrowBuffer.Builder<int> _offsets = new();
            private readonly ArrowBuffer.BitmapBuilder _validity = new();
            private int _currentOffset;
            private int _length;
            private int _nulls;
        }

        private readonly ArrowColumn _itemColumn;
        private readonly Field _cdiField;
    }

    private sealed class LargeListColumn : ArrowColumn
    {
        internal LargeListColumn(Field field, ArrowColumn itemColumn) : base(field)
        {
            _itemColumn = itemColumn;
            var listValueField = ((LargeListType)field.DataType).ValueField;
            _cdiField = ReferenceEquals(itemColumn.CdiField, listValueField)
                ? field
                : new Field(field.Name, new LargeListType(itemColumn.CdiField), field.IsNullable, field.Metadata);
        }
        internal override Field CdiField => _cdiField;
        internal override bool SupportsWriteCdi => _itemColumn.SupportsWriteCdi;
        internal override bool SupportsReadCdi => _itemColumn.SupportsReadCdi;
        internal override bool RequiresReadValidation => _itemColumn.RequiresReadValidation;
        internal override int LeafCount => _itemColumn.LeafCount;
        internal override void ValidateRead(IArrowArray array) => _itemColumn.ValidateRead(((LargeListArray)array).Values);

        internal override Node CreateSchemaNode(bool storeDecimalAsInteger, ArrowWriterProperties options)
        {
            var elementNode = RenameNode(_itemColumn.CreateSchemaNode(storeDecimalAsInteger, options),
                options.CompliantNestedTypes ? "element" : _itemColumn.Field.Name);
            var repeated = new GroupNode("list", Repetition.Repeated, new[] { elementNode }, LogicalType.None());
            return new GroupNode(Field.Name, Field.IsNullable ? Repetition.Optional : Repetition.Required,
                new[] { repeated }, LogicalType.List());
        }

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            var list = (LargeListArray)array;
            if (list.NullCount == 0 && length > 0)
            {
                var offsets = list.ValueOffsets;
                var start = checked((int)offsets[offset]);
                var count = checked((int)(offsets[offset + length] - offsets[offset]));
                _itemColumn.Validate(list.Values, start, count);
                return;
            }
            for (var i = offset; i < offset + length; ++i) ValidateRow(array, i);
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            var list = (LargeListArray)array;
            var offsets = list.ValueOffsets;
            var start = checked((int)offsets[rowIndex]);
            var count = checked((int)(offsets[rowIndex + 1] - offsets[rowIndex]));
            for (var i = 0; i < count; ++i)
                _itemColumn.ValidateRow(list.Values, start + i);
        }

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken) => WriteNested(writers, array, offset, length, cancellationToken);

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            ReadNested(readers, length);

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            if (Field.IsNullable)
            {
                if (array.IsNull(rowIndex)) { AppendNullState(buffers, defLevel, firstRepLevel); return; }
                ++defLevel;
            }
            else if (array.IsNull(rowIndex))
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");

            var list = (LargeListArray)array;
            var offsets = list.ValueOffsets;
            var start = checked((int)offsets[rowIndex]);
            var count = checked((int)(offsets[rowIndex + 1] - offsets[rowIndex]));
            if (count == 0) { AppendNullState(buffers, defLevel, firstRepLevel); return; }

            var itemDef = checked((short)(defLevel + 1));
            var itemRep = checked((short)(repLevel + 1));
            for (var i = 0; i < count; ++i)
                _itemColumn.AppendRow(buffers, list.Values, start + i, itemDef, itemRep, i == 0 ? firstRepLevel : itemRep);
        }

        internal override ArrowColumnBuilder CreateBuilder() => new Builder(Field, _itemColumn.CreateBuilder());

        private sealed class Builder : ArrowColumnBuilder
        {
            internal Builder(Field field, ArrowColumnBuilder itemBuilder)
            {
                _field = field;
                _itemBuilder = itemBuilder;
                _offsets.Append(0L);
            }
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                var first = readers[0];
                if (!first.HasNext) throw new ParquetException("Column ended before the declared row count.");
                if (_field.IsNullable)
                {
                    if (first.PeekDefinitionLevel < defLevel + 1)
                    {
                        ConsumeNull(readers);
                        _validity.Append(false);
                        ++_nulls;
                        ++_length;
                        _offsets.Append(_currentOffset);
                        return;
                    }
                    ++defLevel;
                }
                _validity.Append(true);
                ++_length;
                var itemDef = checked((short)(defLevel + 1));
                var itemRep = checked((short)(repLevel + 1));
                if (first.PeekDefinitionLevel < itemDef)
                {
                    ConsumeNull(readers);
                    _offsets.Append(_currentOffset);
                    return;
                }
                do
                {
                    _itemBuilder.ReadOne(readers, itemDef, itemRep);
                    ++_currentOffset;
                } while (first.HasNext && first.PeekRepetitionLevel >= itemRep);
                _offsets.Append(_currentOffset);
            }
            internal override void AppendNullSlot()
            {
                if (_field.IsNullable) { _validity.Append(false); ++_nulls; }
                else _validity.Append(true);
                ++_length;
                _offsets.Append(_currentOffset);
            }
            internal override IArrowArray Build() =>
                new LargeListArray(_field.DataType, _length, _offsets.Build(), _itemBuilder.Build(),
                    _nulls == 0 ? ArrowBuffer.Empty : _validity.Build(), _nulls, 0);
            private readonly Field _field;
            private readonly ArrowColumnBuilder _itemBuilder;
            private readonly ArrowBuffer.Builder<long> _offsets = new();
            private readonly ArrowBuffer.BitmapBuilder _validity = new();
            private long _currentOffset;
            private int _length;
            private int _nulls;
        }

        private readonly ArrowColumn _itemColumn;
        private readonly Field _cdiField;
    }

    private sealed class FixedSizeListColumn : ArrowColumn
    {
        internal FixedSizeListColumn(Field field, ArrowColumn itemColumn) : base(field)
        {
            _itemColumn = itemColumn;
            _listSize = ((FixedSizeListType)field.DataType).ListSize;
            if (_listSize <= 0) throw new ArgumentOutOfRangeException(nameof(field), "FixedSizeList size must be positive.");
            var listValueField = ((FixedSizeListType)field.DataType).ValueField;
            _cdiField = ReferenceEquals(itemColumn.CdiField, listValueField)
                ? field
                : new Field(field.Name, new FixedSizeListType(itemColumn.CdiField, _listSize), field.IsNullable, field.Metadata);
        }
        internal override Field CdiField => _cdiField;
        internal override bool SupportsWriteCdi => _itemColumn.SupportsWriteCdi;
        internal override bool SupportsReadCdi => _itemColumn.SupportsReadCdi;
        internal override bool RequiresReadValidation => _itemColumn.RequiresReadValidation;
        internal override int LeafCount => _itemColumn.LeafCount;
        internal override void ValidateRead(IArrowArray array) => _itemColumn.ValidateRead(((FixedSizeListArray)array).Values);

        internal override Node CreateSchemaNode(bool storeDecimalAsInteger, ArrowWriterProperties options)
        {
            var elementNode = RenameNode(_itemColumn.CreateSchemaNode(storeDecimalAsInteger, options),
                options.CompliantNestedTypes ? "element" : _itemColumn.Field.Name);
            var repeated = new GroupNode("list", Repetition.Repeated, new[] { elementNode }, LogicalType.None());
            return new GroupNode(Field.Name, Field.IsNullable ? Repetition.Optional : Repetition.Required,
                new[] { repeated }, LogicalType.List());
        }

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            var fsl = (FixedSizeListArray)array;
            if (fsl.Values.Length < (fsl.Offset + offset + length) * _listSize)
                throw new ArgumentException($"FixedSizeList values array is shorter than required for '{Field.Name}'.");
            if (fsl.NullCount == 0 && length > 0)
            {
                _itemColumn.Validate(fsl.Values, (fsl.Offset + offset) * _listSize, length * _listSize);
                return;
            }
            for (var i = offset; i < offset + length; ++i) ValidateRow(array, i);
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            var fsl = (FixedSizeListArray)array;
            var start = (fsl.Offset + rowIndex) * _listSize;
            for (var i = 0; i < _listSize; ++i)
                _itemColumn.ValidateRow(fsl.Values, start + i);
        }

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken) => WriteNested(writers, array, offset, length, cancellationToken);

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            ReadNested(readers, length);

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            if (Field.IsNullable)
            {
                if (array.IsNull(rowIndex)) { AppendNullState(buffers, defLevel, firstRepLevel); return; }
                ++defLevel;
            }
            else if (array.IsNull(rowIndex))
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");

            var fsl = (FixedSizeListArray)array;
            var start = (fsl.Offset + rowIndex) * _listSize;
            var itemDef = checked((short)(defLevel + 1));
            var itemRep = checked((short)(repLevel + 1));
            for (var i = 0; i < _listSize; ++i)
                _itemColumn.AppendRow(buffers, fsl.Values, start + i, itemDef, itemRep, i == 0 ? firstRepLevel : itemRep);
        }

        internal override ArrowColumnBuilder CreateBuilder() => new Builder(Field, _listSize, _itemColumn.CreateBuilder());

        private sealed class Builder : ArrowColumnBuilder
        {
            internal Builder(Field field, int listSize, ArrowColumnBuilder itemBuilder)
            {
                _field = field;
                _listSize = listSize;
                _itemBuilder = itemBuilder;
            }
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                var first = readers[0];
                if (!first.HasNext) throw new ParquetException("Column ended before the declared row count.");
                if (_field.IsNullable)
                {
                    if (first.PeekDefinitionLevel < defLevel + 1)
                    {
                        ConsumeNull(readers);
                        for (var i = 0; i < _listSize; ++i) _itemBuilder.AppendNullSlot();
                        _validity.Append(false);
                        ++_nulls;
                        ++_length;
                        return;
                    }
                    ++defLevel;
                }
                _validity.Append(true);
                ++_length;
                var itemDef = checked((short)(defLevel + 1));
                var itemRep = checked((short)(repLevel + 1));
                var count = 0;
                if (first.PeekDefinitionLevel >= itemDef)
                {
                    do
                    {
                        _itemBuilder.ReadOne(readers, itemDef, itemRep);
                        ++count;
                    } while (first.HasNext && first.PeekRepetitionLevel >= itemRep);
                }
                else ConsumeNull(readers);
                if (count != _listSize)
                    throw new ParquetException($"FixedSizeList field '{_field.Name}' expected {_listSize} items, got {count}.");
            }
            internal override void AppendNullSlot()
            {
                if (_field.IsNullable) { _validity.Append(false); ++_nulls; }
                else _validity.Append(true);
                ++_length;
                for (var i = 0; i < _listSize; ++i) _itemBuilder.AppendNullSlot();
            }
            internal override IArrowArray Build() =>
                new FixedSizeListArray(_field.DataType, _length, _itemBuilder.Build(),
                    _nulls == 0 ? ArrowBuffer.Empty : _validity.Build(), _nulls, 0);
            private readonly Field _field;
            private readonly int _listSize;
            private readonly ArrowColumnBuilder _itemBuilder;
            private readonly ArrowBuffer.BitmapBuilder _validity = new();
            private int _length;
            private int _nulls;
        }

        private readonly ArrowColumn _itemColumn;
        private readonly int _listSize;
        private readonly Field _cdiField;
    }

    private sealed class StructColumn : ArrowColumn
    {
        internal StructColumn(Field field, ArrowColumn[] children) : base(field)
        {
            if (children.Length == 0) throw new NotSupportedException("Struct columns must contain at least one child field.");
            _children = children;
            var leafCount = 0;
            var supportsWrite = true;
            var supportsRead = true;
            var requiresReadValidation = false;
            var anyChangedCdiField = false;
            for (var i = 0; i < children.Length; ++i)
            {
                leafCount += children[i].LeafCount;
                supportsWrite &= children[i].SupportsWriteCdi;
                supportsRead &= children[i].SupportsReadCdi;
                requiresReadValidation |= children[i].RequiresReadValidation;
                anyChangedCdiField |= !ReferenceEquals(children[i].CdiField, children[i].Field);
            }
            LeafCount = leafCount;
            SupportsWriteCdi = supportsWrite;
            SupportsReadCdi = supportsRead;
            RequiresReadValidation = requiresReadValidation;
            if (!anyChangedCdiField)
            {
                _cdiField = field;
            }
            else
            {
                var cdiChildren = new Field[children.Length];
                for (var i = 0; i < children.Length; ++i)
                    cdiChildren[i] = children[i].CdiField;
                _cdiField = new Field(field.Name, new StructType(cdiChildren), field.IsNullable, field.Metadata);
            }
        }
        internal override Field CdiField => _cdiField;
        internal override bool SupportsWriteCdi { get; }
        internal override bool SupportsReadCdi { get; }
        internal override bool RequiresReadValidation { get; }
        internal override int LeafCount { get; }
        internal override void ValidateRead(IArrowArray array)
        {
            var structArray = (StructArray)array;
            for (var c = 0; c < _children.Length; ++c)
                if (_children[c].RequiresReadValidation)
                    _children[c].ValidateRead(structArray.Fields[c]);
        }

        internal override Node CreateSchemaNode(bool storeDecimalAsInteger, ArrowWriterProperties options)
        {
            var nodes = new Node[_children.Length];
            for (var i = 0; i < _children.Length; ++i)
                nodes[i] = _children[i].CreateSchemaNode(storeDecimalAsInteger, options);
            return new GroupNode(Field.Name, Field.IsNullable ? Repetition.Optional : Repetition.Required,
                nodes, LogicalType.None());
        }

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            var structArray = (StructArray)array;
            for (var c = 0; c < _children.Length; ++c)
                if (!SameType(_children[c].Field.DataType, structArray.Fields[c].Data.DataType))
                    throw new ArgumentException($"Struct child field '{_children[c].Field.Name}' does not match.");
            if (structArray.NullCount == 0 && length > 0)
            {
                for (var c = 0; c < _children.Length; ++c)
                {
                    var childArr = structArray.Fields[c];
                    var childOffset = childArr.Offset == 0 && structArray.Offset != 0 && childArr.Length >= structArray.Offset + structArray.Length
                        ? structArray.Offset + offset
                        : offset;
                    _children[c].Validate(childArr, childOffset, length);
                }
                return;
            }
            for (var i = offset; i < offset + length; ++i)
                ValidateRow(structArray, i);
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            var structArray = (StructArray)array;
            for (var c = 0; c < _children.Length; ++c)
            {
                var childArr = structArray.Fields[c];
                var childRow = childArr.Offset == 0 && structArray.Offset != 0 && childArr.Length >= structArray.Offset + structArray.Length
                    ? structArray.Offset + rowIndex
                    : rowIndex;
                _children[c].ValidateRow(childArr, childRow);
            }
        }

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken) => WriteNested(writers, array, offset, length, cancellationToken);

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            ReadNested(readers, length);

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            if (Field.IsNullable)
            {
                if (array.IsNull(rowIndex)) { AppendNullState(buffers, defLevel, firstRepLevel); return; }
                ++defLevel;
            }
            else if (array.IsNull(rowIndex))
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");

            var structArray = (StructArray)array;
            var leafOffset = 0;
            for (var c = 0; c < _children.Length; ++c)
            {
                var child = _children[c];
                var childArr = structArray.Fields[c];
                var childRow = childArr.Offset == 0 && structArray.Offset != 0 && childArr.Length >= structArray.Offset + structArray.Length
                    ? structArray.Offset + rowIndex
                    : rowIndex;
                child.AppendRow(buffers.Slice(leafOffset, child.LeafCount), childArr, childRow, defLevel, repLevel, firstRepLevel);
                leafOffset += child.LeafCount;
            }
        }

        internal override ArrowColumnBuilder CreateBuilder()
        {
            var builders = new ArrowColumnBuilder[_children.Length];
            for (var i = 0; i < _children.Length; ++i)
                builders[i] = _children[i].CreateBuilder();
            return new Builder(Field, _children, builders);
        }

        private sealed class Builder : ArrowColumnBuilder
        {
            internal Builder(Field field, ArrowColumn[] children, ArrowColumnBuilder[] builders)
            {
                _field = field;
                _children = children;
                _builders = builders;
            }
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                var first = readers[0];
                if (!first.HasNext) throw new ParquetException("Column ended before the declared row count.");
                if (_field.IsNullable)
                {
                    if (first.PeekDefinitionLevel < defLevel + 1)
                    {
                        ConsumeNull(readers);
                        for (var c = 0; c < _builders.Length; ++c) _builders[c].AppendNullSlot();
                        _validity.Append(false);
                        ++_nulls;
                        ++_length;
                        return;
                    }
                    ++defLevel;
                }
                _validity.Append(true);
                ++_length;
                var leafOffset = 0;
                for (var c = 0; c < _builders.Length; ++c)
                {
                    var count = _children[c].LeafCount;
                    _builders[c].ReadOne(readers.Slice(leafOffset, count), defLevel, repLevel);
                    leafOffset += count;
                }
            }
            internal override void AppendNullSlot()
            {
                if (_field.IsNullable) { _validity.Append(false); ++_nulls; }
                else _validity.Append(true);
                ++_length;
                for (var c = 0; c < _builders.Length; ++c) _builders[c].AppendNullSlot();
            }
            internal override IArrowArray Build()
            {
                var builtChildren = new IArrowArray[_builders.Length];
                for (var i = 0; i < _builders.Length; ++i)
                    builtChildren[i] = _builders[i].Build();
                return new StructArray(_field.DataType, _length, builtChildren,
                    _nulls == 0 ? ArrowBuffer.Empty : _validity.Build(), _nulls, 0);
            }
            private readonly Field _field;
            private readonly ArrowColumn[] _children;
            private readonly ArrowColumnBuilder[] _builders;
            private readonly ArrowBuffer.BitmapBuilder _validity = new();
            private int _length;
            private int _nulls;
        }

        private readonly ArrowColumn[] _children;
        private readonly Field _cdiField;
    }

    private sealed class MapColumn : ArrowColumn
    {
        internal MapColumn(Field field, string entriesName, ArrowColumn keyColumn, ArrowColumn valueColumn) : base(field)
        {
            _entriesName = string.IsNullOrEmpty(entriesName) ? "key_value" : entriesName;
            _keyColumn = keyColumn;
            _valueColumn = valueColumn;
            LeafCount = keyColumn.LeafCount + valueColumn.LeafCount;
            var mapType = (MapType)field.DataType;
            var keyCdi = keyColumn.CdiField.IsNullable
                ? new Field(keyColumn.CdiField.Name, keyColumn.CdiField.DataType, nullable: false, keyColumn.CdiField.Metadata)
                : keyColumn.CdiField;
            var kvField = new Field(_entriesName, new StructType(new[] { keyCdi, valueColumn.CdiField }), nullable: false, mapType.Fields[0].Metadata);
            _cdiField = new Field(field.Name, new MapType(kvField, mapType.KeySorted), field.IsNullable, field.Metadata);
        }
        internal override Field CdiField => _cdiField;
        internal override bool SupportsWriteCdi => _keyColumn.SupportsWriteCdi && _valueColumn.SupportsWriteCdi;
        internal override bool SupportsReadCdi => _keyColumn.SupportsReadCdi && _valueColumn.SupportsReadCdi;
        internal override bool RequiresReadValidation => _keyColumn.RequiresReadValidation || _valueColumn.RequiresReadValidation;
        internal override int LeafCount { get; }
        internal override void ValidateRead(IArrowArray array)
        {
            var map = (MapArray)array;
            if (_keyColumn.RequiresReadValidation) _keyColumn.ValidateRead(map.Keys);
            if (_valueColumn.RequiresReadValidation) _valueColumn.ValidateRead(map.Values);
        }

        internal override Node CreateSchemaNode(bool storeDecimalAsInteger, ArrowWriterProperties options)
        {
            var keyNode = RenameNode(_keyColumn.CreateSchemaNode(storeDecimalAsInteger, options), "key", Repetition.Required);
            var valNode = RenameNode(_valueColumn.CreateSchemaNode(storeDecimalAsInteger, options), "value",
                _valueColumn.Field.IsNullable ? Repetition.Optional : Repetition.Required);
            var kvGroup = new GroupNode(_entriesName, Repetition.Repeated, new[] { keyNode, valNode }, LogicalType.None());
            return new GroupNode(Field.Name, Field.IsNullable ? Repetition.Optional : Repetition.Required,
                new[] { kvGroup }, LogicalType.Map());
        }

        private static Node RenameNode(Node node, string name, Repetition repetition)
        {
            if (node is PrimitiveNode p)
                return new PrimitiveNode(name, repetition, p.LogicalType.Clone(), p.PhysicalType, p.TypeLength > 0 ? p.TypeLength : 0, p.FieldId);
            if (node is GroupNode g)
            {
                var clonedFields = new Node[g.FieldCount];
                for (var i = 0; i < clonedFields.Length; ++i)
                    clonedFields[i] = g.Field(i).DeepClone();
                return new GroupNode(name, repetition, clonedFields, g.LogicalType.Clone(), g.FieldId);
            }
            throw new NotSupportedException();
        }

        internal override void Validate(IArrowArray array, int offset, int length)
        {
            CheckArray(array, offset, length);
            var map = (MapArray)array;
            if (map.NullCount == 0 && length > 0)
            {
                var offsets = map.ValueOffsets;
                var start = offsets[offset];
                var count = offsets[offset + length] - start;
                _keyColumn.Validate(map.Keys, start, count);
                _valueColumn.Validate(map.Values, start, count);
                return;
            }
            for (var i = offset; i < offset + length; ++i) ValidateRow(array, i);
        }

        internal override void ValidateRow(IArrowArray array, int rowIndex)
        {
            if (array.IsNull(rowIndex))
            {
                if (!Field.IsNullable) throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");
                return;
            }
            var map = (MapArray)array;
            var offsets = map.ValueOffsets;
            var start = offsets[rowIndex];
            var count = offsets[rowIndex + 1] - start;
            for (var i = 0; i < count; ++i)
            {
                _keyColumn.ValidateRow(map.Keys, start + i);
                _valueColumn.ValidateRow(map.Values, start + i);
            }
        }

        internal override void Write(ReadOnlySpan<ColumnWriter> writers, IArrowArray array, int offset, int length,
            CancellationToken cancellationToken) => WriteNested(writers, array, offset, length, cancellationToken);

        internal override IArrowArray Read(ReadOnlySpan<ColumnReader> readers, int length) =>
            ReadNested(readers, length);

        internal override void AppendRow(ReadOnlySpan<LeafWriteBuffer> buffers, IArrowArray array, int rowIndex,
            short defLevel, short repLevel, short firstRepLevel)
        {
            if (Field.IsNullable)
            {
                if (array.IsNull(rowIndex)) { AppendNullState(buffers, defLevel, firstRepLevel); return; }
                ++defLevel;
            }
            else if (array.IsNull(rowIndex))
                throw new ArgumentException($"Null supplied for required field '{Field.Name}'.");

            var map = (MapArray)array;
            var offsets = map.ValueOffsets;
            var start = offsets[rowIndex];
            var count = offsets[rowIndex + 1] - start;
            if (count == 0) { AppendNullState(buffers, defLevel, firstRepLevel); return; }

            var entryDef = checked((short)(defLevel + 1));
            var entryRep = checked((short)(repLevel + 1));
            var keyLeaves = _keyColumn.LeafCount;
            var valLeaves = _valueColumn.LeafCount;
            for (var i = 0; i < count; ++i)
            {
                var firstRep = i == 0 ? firstRepLevel : entryRep;
                _keyColumn.AppendRow(buffers.Slice(0, keyLeaves), map.Keys, start + i, entryDef, entryRep, firstRep);
                _valueColumn.AppendRow(buffers.Slice(keyLeaves, valLeaves), map.Values, start + i, entryDef, entryRep, firstRep);
            }
        }

        internal override ArrowColumnBuilder CreateBuilder() =>
            new Builder(Field, _keyColumn, _valueColumn, _keyColumn.CreateBuilder(), _valueColumn.CreateBuilder());

        private sealed class Builder : ArrowColumnBuilder
        {
            internal Builder(Field field, ArrowColumn keyCol, ArrowColumn valCol,
                ArrowColumnBuilder keyBuilder, ArrowColumnBuilder valBuilder)
            {
                _field = field;
                _keyCol = keyCol;
                _valCol = valCol;
                _keyBuilder = keyBuilder;
                _valBuilder = valBuilder;
                _offsets.Append(0);
            }
            internal override void ReadOne(ReadOnlySpan<ColumnReader> readers, short defLevel, short repLevel)
            {
                var first = readers[0];
                if (!first.HasNext) throw new ParquetException("Column ended before the declared row count.");
                if (_field.IsNullable)
                {
                    if (first.PeekDefinitionLevel < defLevel + 1)
                    {
                        ConsumeNull(readers);
                        _validity.Append(false);
                        ++_nulls;
                        ++_length;
                        _offsets.Append(_currentOffset);
                        return;
                    }
                    ++defLevel;
                }
                _validity.Append(true);
                ++_length;
                var entryDef = checked((short)(defLevel + 1));
                var entryRep = checked((short)(repLevel + 1));
                if (first.PeekDefinitionLevel < entryDef)
                {
                    ConsumeNull(readers);
                    _offsets.Append(_currentOffset);
                    return;
                }
                var keyLeaves = _keyCol.LeafCount;
                var valLeaves = _valCol.LeafCount;
                do
                {
                    _keyBuilder.ReadOne(readers.Slice(0, keyLeaves), entryDef, entryRep);
                    _valBuilder.ReadOne(readers.Slice(keyLeaves, valLeaves), entryDef, entryRep);
                    ++_currentOffset;
                } while (first.HasNext && first.PeekRepetitionLevel >= entryRep);
                _offsets.Append(_currentOffset);
            }
            internal override void AppendNullSlot()
            {
                if (_field.IsNullable) { _validity.Append(false); ++_nulls; }
                else _validity.Append(true);
                ++_length;
                _offsets.Append(_currentOffset);
            }
            internal override IArrowArray Build()
            {
                var mapType = (MapType)_field.DataType;
                var kvStruct = new StructArray(mapType.Fields[0].DataType, _currentOffset,
                    new[] { _keyBuilder.Build(), _valBuilder.Build() }, ArrowBuffer.Empty, 0, 0);
                return new MapArray(mapType, _length, _offsets.Build(), kvStruct,
                    _nulls == 0 ? ArrowBuffer.Empty : _validity.Build(), _nulls, 0);
            }
            private readonly Field _field;
            private readonly ArrowColumn _keyCol;
            private readonly ArrowColumn _valCol;
            private readonly ArrowColumnBuilder _keyBuilder;
            private readonly ArrowColumnBuilder _valBuilder;
            private readonly ArrowBuffer.Builder<int> _offsets = new();
            private readonly ArrowBuffer.BitmapBuilder _validity = new();
            private int _currentOffset;
            private int _length;
            private int _nulls;
        }

        private readonly string _entriesName;
        private readonly ArrowColumn _keyColumn;
        private readonly ArrowColumn _valueColumn;
        private readonly Field _cdiField;
    }
}
