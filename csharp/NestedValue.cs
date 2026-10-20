using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

internal sealed class NestedValue
{
    internal NestedValue(ColumnDescriptor descriptor, Type elementType)
    {
        _descriptor = descriptor;
        var nodes = new List<Node>();
        for (Node? node = descriptor.SchemaNode; node?.Parent != null; node = node.Parent)
            nodes.Add(node);
        nodes.Reverse();
        _nodes = nodes.ToArray();
        _elementType = elementType;
        _useNesting = ContainsNested(elementType);
        var leafType = elementType;
        for (var index = 0; index < _nodes.Length; ++index)
        {
            var node = _nodes[index];
            leafType = Nullable.GetUnderlyingType(leafType) ?? leafType;
            if (node.LogicalType is ListLogicalType or MapLogicalType)
            {
                if (!leafType.IsArray || leafType.GetArrayRank() != 1)
                    throw new InvalidCastException("LIST and MAP columns require one-dimensional arrays.");
                leafType = leafType.GetElementType()!;
                ++index;
            }
            else if (node is GroupNode && _useNesting)
            {
                if (!IsNested(leafType))
                    throw new InvalidCastException("Nested<T> must represent every unannotated group in the column path.");
                leafType = leafType.GetGenericArguments()[0];
            }
        }
        if (IsNested(Nullable.GetUnderlyingType(leafType) ?? leafType))
            throw new InvalidCastException("The element type contains more Nested<T> wrappers than the schema.");
        _writeLeaf = CreateLeafWriter(leafType);
    }

    internal object? Read(ColumnReader reader) => Read(reader, 0, 0, 0, _elementType);

    private object? Read(ColumnReader reader, int index, short level, short repetition, Type type)
    {
        var node = _nodes[index];
        if (node.Repetition == Repetition.Optional)
        {
            if (reader.PeekDefinitionLevel < ++level)
            {
                if (type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                    throw new ParquetException("A null group or leaf cannot be read as a non-nullable type.");
                reader.ReadNextValue(out _);
                return null;
            }
        }
        if (node.LogicalType is ListLogicalType or MapLogicalType)
        {
            var itemType = type.GetElementType()!;
            var items = new List<object?>();
            ++level;
            ++repetition;
            if (reader.PeekDefinitionLevel < level)
                reader.ReadNextValue(out _);
            else
            {
                do
                {
                    items.Add(Read(reader, index + 2, level, repetition, itemType));
                } while (reader.HasNext && reader.PeekRepetitionLevel >= repetition);
            }
            var array = Array.CreateInstance(itemType, items.Count);
            for (var item = 0; item < items.Count; ++item) array.SetValue(items[item], item);
            return array;
        }
        if (node is not GroupNode)
            return LogicalValueConverter.Convert(reader.ReadNextValue(out _), _descriptor, type);
        if (!_useNesting) return Read(reader, index + 1, level, repetition, type);
        var nestedType = Nullable.GetUnderlyingType(type) ?? type;
        var child = Read(reader, index + 1, level, repetition, nestedType.GetGenericArguments()[0]);
        return Activator.CreateInstance(nestedType, new[] { child });
    }

    internal void Write(ByteBuffer buffer, object? value, List<short> definitions, List<short> repetitions) =>
        Write(buffer, value, 0, 0, 0, 0, definitions, repetitions);

    private void Write(ByteBuffer buffer, object? value, int index, short level, short repetition,
        short firstRepetition, List<short> definitions, List<short> repetitions)
    {
        var node = _nodes[index];
        if (node.Repetition == Repetition.Optional)
        {
            if (value == null)
            {
                definitions.Add(level);
                repetitions.Add(firstRepetition);
                return;
            }
            ++level;
        }
        if (node.LogicalType is ListLogicalType or MapLogicalType)
        {
            if (value is not Array array) throw new ArgumentException("A required LIST or MAP cannot be null.");
            if (array.Length == 0)
            {
                definitions.Add(level);
                repetitions.Add(firstRepetition);
                return;
            }
            for (var item = 0; item < array.Length; ++item)
                Write(buffer, array.GetValue(item), index + 2, checked((short)(level + 1)),
                    checked((short)(repetition + 1)), item == 0 ? firstRepetition : checked((short)(repetition + 1)),
                    definitions, repetitions);
            return;
        }
        if (node is GroupNode)
        {
            if (_useNesting)
            {
                if (value == null) throw new ArgumentException("A required group cannot be null.");
                value = value.GetType().GetField(nameof(Nested<int>.Value))!.GetValue(value);
            }
            Write(buffer, value, index + 1, level, repetition, firstRepetition, definitions, repetitions);
            return;
        }
        if (value == null || !_writeLeaf(buffer, value, _descriptor))
            throw new ArgumentException("A required leaf cannot be null.");
        definitions.Add(level);
        repetitions.Add(firstRepetition);
    }

    private static Func<ByteBuffer, object, ColumnDescriptor, bool> CreateLeafWriter(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var buffer = Expression.Parameter(typeof(ByteBuffer));
        var value = Expression.Parameter(typeof(object));
        var descriptor = Expression.Parameter(typeof(ColumnDescriptor));
        var method = typeof(LogicalWrite<>).MakeGenericType(type).GetMethod(
            "Value", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        return Expression.Lambda<Func<ByteBuffer, object, ColumnDescriptor, bool>>(
            Expression.Call(method, buffer, Expression.Convert(value, type), descriptor),
            buffer, value, descriptor).Compile();
    }

    private static bool ContainsNested(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return IsNested(type) || type.IsArray && ContainsNested(type.GetElementType()!);
    }

    private static bool IsNested(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nested<>);

    private readonly ColumnDescriptor _descriptor;
    private readonly Node[] _nodes;
    private readonly Type _elementType;
    private readonly bool _useNesting;
    private readonly Func<ByteBuffer, object, ColumnDescriptor, bool> _writeLeaf;
}
