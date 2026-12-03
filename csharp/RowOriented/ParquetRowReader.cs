using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace ParquetSharpRust.RowOriented;

/// <summary>
/// Reads flat scalar columns into tuple, class, or struct rows.
/// </summary>
[RequiresDynamicCode("ParquetRowReader<TTuple> compiles row materialization expressions at runtime.")]
public sealed class ParquetRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple> : IDisposable
{
    internal ParquetRowReader(ParquetFileReader reader)
        : this(reader, leaveOpen: false) { }

    /// <summary>
    /// Wraps a file reader, taking ownership unless <paramref name="leaveOpen"/> is true.
    /// </summary>
    public ParquetRowReader(ParquetFileReader fileReader, bool leaveOpen = false)
    {
        if (fileReader == null) throw new ArgumentNullException(nameof(fileReader));
        var members = TupleRowSchema.GetMembers(typeof(TTuple));
        var fieldTypes = members.Select(TupleRowSchema.GetMemberType).ToArray();
        foreach (var type in fieldTypes) TupleRowSchema.ValidateScalar(type);
        using var metadata = fileReader.FileMetaData;
        var schema = metadata.Schema;
        _columnIndices = TupleRowSchema.GetReadColumnIndices(members, schema);
        _readColumns = new Func<RowGroupReader, int, int, Array>[fieldTypes.Length];
        for (var index = 0; index < fieldTypes.Length; ++index)
        {
            var descriptor = schema.Column(_columnIndices[index]);
            if (descriptor.MaxRepetitionLevel != 0 || descriptor.Path.ToDotVector().Length != 1)
                throw new NotSupportedException("Row reading supports only flat scalar columns, not nested or repeated schemas.");
            ValidateColumnType(fieldTypes[index], descriptor);
            _readColumns[index] = typeof(ParquetRowReader<TTuple>)
                .GetMethod(nameof(ReadColumn), BindingFlags.Static | BindingFlags.NonPublic)!
                .MakeGenericMethod(fieldTypes[index])
                .CreateDelegate<Func<RowGroupReader, int, int, Array>>();
        }

        _createRow = CreateRowFactory(members, fieldTypes);
        _fileReader = fileReader;
        _leaveOpen = leaveOpen;
    }

    public ParquetFileReader FileReader
    {
        get { ThrowIfDisposed(); return _fileReader; }
    }

    public FileMetaData FileMetaData => FileReader.FileMetaData;

    public ReaderMetricsSnapshot GetMetricsSnapshot()
    {
        ThrowIfDisposed();
        return _fileReader.GetMetricsSnapshot();
    }

    /// <summary>
    /// Reads all rows in the selected row group. Repeated calls read the group again.
    /// </summary>
    public TTuple[] ReadRows(int rowGroup)
    {
        ThrowIfDisposed();
        using var group = _fileReader.RowGroup(rowGroup);
        var metadata = group.MetaData;
        var count = GetArrayLength(metadata.NumRows);
        var columns = new Array[_readColumns.Length];
        for (var index = 0; index < columns.Length; ++index)
            columns[index] = _readColumns[index](group, _columnIndices[index], count);

        var rows = new TTuple[count];
        for (var index = 0; index < rows.Length; ++index)
            rows[index] = _createRow(columns, index);
        return rows;
    }

    /// <summary>
    /// Reads all row groups in file order into a single array.
    /// </summary>
    public TTuple[] ReadRows()
    {
        ThrowIfDisposed();
        using var metadata = _fileReader.FileMetaData;
        var rows = new TTuple[GetArrayLength(metadata.NumRows)];
        var offset = 0;
        for (var index = 0; index < metadata.NumRowGroups; ++index)
        {
            var group = ReadRows(index);
            group.CopyTo(rows, offset);
            offset += group.Length;
        }
        return rows;
    }

    public void Close() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_leaveOpen) _fileReader.Dispose();
    }

    private static void ValidateColumnType(Type fieldType, ColumnDescriptor descriptor)
    {
        var scalar = Nullable.GetUnderlyingType(fieldType) ?? fieldType;
        var compatible = descriptor.Logical switch
        {
            1 => descriptor.BitWidth switch
            {
                8 => scalar == (descriptor.Signed ? typeof(sbyte) : typeof(byte)),
                16 => scalar == (descriptor.Signed ? typeof(short) : typeof(ushort)),
                32 => scalar == (descriptor.Signed ? typeof(int) : typeof(uint)),
                64 => scalar == (descriptor.Signed ? typeof(long) : typeof(ulong)),
                _ => false
            },
            2 => scalar == typeof(string),
            3 => scalar == typeof(decimal),
            4 => scalar == typeof(Guid),
            5 => scalar == typeof(DateTime),
            6 => scalar == typeof(TimeSpan) || scalar == typeof(TimeOnly),
            7 => scalar == typeof(DateOnly) || scalar == typeof(Date) || scalar == typeof(DateTime),
            8 or 9 or 10 => scalar == typeof(string) || scalar == typeof(byte[]),
            12 => scalar == typeof(byte[]),
            11 => scalar == typeof(Half),
            0 or 13 => descriptor.PhysicalType switch
            {
                PhysicalType.Boolean => scalar == typeof(bool),
                PhysicalType.Int32 => scalar == typeof(int),
                PhysicalType.Int64 => scalar == typeof(long),
                PhysicalType.Float => scalar == typeof(float),
                PhysicalType.Double => scalar == typeof(double),
                PhysicalType.ByteArray => scalar == typeof(byte[]) || (descriptor.Logical == 0 && scalar == typeof(string)),
                PhysicalType.FixedLenByteArray => scalar == typeof(byte[]),
                _ => false
            },
            _ => false
        };
        if (!compatible)
            throw new NotSupportedException(
                $"Column '{descriptor.Name}' cannot be read as row member type {fieldType}.");
    }

    private static Func<Array[], int, TTuple> CreateRowFactory(MemberInfo[] members, Type[] fieldTypes)
    {
        var columns = Expression.Parameter(typeof(Array[]), "columns");
        var rowIndex = Expression.Parameter(typeof(int), "rowIndex");
        var fields = new Expression[fieldTypes.Length];
        for (var index = 0; index < fields.Length; ++index)
        {
            var column = Expression.Convert(
                Expression.ArrayIndex(columns, Expression.Constant(index)), fieldTypes[index].MakeArrayType());
            fields[index] = Expression.ArrayIndex(column, rowIndex);
        }
        var expression = Expression.Lambda<Func<Array[], int, TTuple>>(
            TupleRowSchema.CreateRow(typeof(TTuple), members, fields), columns, rowIndex);
        ParquetFile.OnReadExpressionCreated?.Invoke(expression);
        return expression.Compile();
    }

    private static Array ReadColumn<TElement>(RowGroupReader group, int columnIndex, int count)
    {
        using var column = group.Column(columnIndex);
        using var reader = column.LogicalReader<TElement>();
        var values = reader.ReadAll(count);
        if (values.Length != count || reader.HasNext)
            throw new InvalidDataException($"Column {columnIndex} does not match the row group's row count.");
        return values;
    }

    private static int GetArrayLength(long count)
    {
        if (count > int.MaxValue)
            throw new NotSupportedException("ReadRows cannot return more than Int32.MaxValue rows in an array. Read individual row groups instead.");
        return checked((int)count);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ParquetRowReader<TTuple>));
    }

    private readonly ParquetFileReader _fileReader;
    private readonly bool _leaveOpen;
    private readonly Func<RowGroupReader, int, int, Array>[] _readColumns;
    private readonly int[] _columnIndices;
    private readonly Func<Array[], int, TTuple> _createRow;
    private bool _disposed;
}
