using System;
using System.Collections.Generic;
using Apache.Arrow.Types;
using ArrowTimeUnit = Apache.Arrow.Types.TimeUnit;

namespace ParquetSharpRust.Arrow;

public sealed class ArrowReaderProperties : IDisposable
{
    public static ArrowReaderProperties GetDefault() => new ArrowReaderProperties();

    public long BatchSize
    {
        get { Check(); return _batchSize; }
        set
        {
            Check();
            if (value <= 0 || value > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(value));
            _batchSize = value;
        }
    }

    public bool UseThreads
    {
        get { Check(); return _useThreads; }
        set { Check(); _useThreads = value; }
    }

    public bool PreBuffer
    {
        get { Check(); return _preBuffer; }
        set { Check(); _preBuffer = value; }
    }

    public bool ArrowExtensionEnabled
    {
        get { Check(); return _arrowExtensionEnabled; }
        set { Check(); _arrowExtensionEnabled = value; }
    }

    public ArrowTypeId BinaryType
    {
        get { Check(); return _binaryType; }
        set
        {
            Check();
            if (value is not (ArrowTypeId.Binary or ArrowTypeId.LargeBinary or ArrowTypeId.BinaryView
                or ArrowTypeId.String or ArrowTypeId.LargeString or ArrowTypeId.StringView))
                throw new NotSupportedException($"Unsupported Arrow binary type {value}.");
            _binaryType = value;
        }
    }

    public ArrowTypeId ListType
    {
        get { Check(); return _listType; }
        set
        {
            Check();
            if (value is not (ArrowTypeId.List or ArrowTypeId.LargeList))
                throw new NotSupportedException($"Unsupported Arrow list type {value}.");
            _listType = value;
        }
    }

    public ArrowTimeUnit CoerceInt96TimestampUnit
    {
        get { Check(); return _coerceInt96TimestampUnit; }
        set
        {
            Check();
            if (!Enum.IsDefined(typeof(ArrowTimeUnit), value))
                throw new ArgumentOutOfRangeException(nameof(value));
            _coerceInt96TimestampUnit = value;
        }
    }

    public CacheOptions CacheOptions
    {
        get { Check(); return _cacheOptions; }
        set { Check(); _cacheOptions = value; }
    }

    public bool GetReadDictionary(int columnIndex)
    {
        Check();
        if (columnIndex < 0) throw new ArgumentOutOfRangeException(nameof(columnIndex));
        return _readDictionary.Contains(columnIndex);
    }

    public void SetReadDictionary(int columnIndex, bool readDictionary)
    {
        Check();
        if (columnIndex < 0) throw new ArgumentOutOfRangeException(nameof(columnIndex));
        if (readDictionary) _readDictionary.Add(columnIndex);
        else _readDictionary.Remove(columnIndex);
    }

    internal ArrowReaderProperties Clone()
    {
        Check();
        var clone = new ArrowReaderProperties
        {
            _batchSize = _batchSize,
            _useThreads = _useThreads,
            _preBuffer = _preBuffer,
            _arrowExtensionEnabled = _arrowExtensionEnabled,
            _binaryType = _binaryType,
            _listType = _listType,
            _coerceInt96TimestampUnit = _coerceInt96TimestampUnit,
            _cacheOptions = _cacheOptions
        };
        foreach (var index in _readDictionary) clone._readDictionary.Add(index);
        return clone;
    }

    public void Dispose() => _disposed = true;

    private void Check()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ArrowReaderProperties));
    }

    private long _batchSize = 65536;
    private bool _useThreads;
    private bool _preBuffer = true;
    private bool _arrowExtensionEnabled;
    private ArrowTypeId _binaryType = ArrowTypeId.Binary;
    private ArrowTypeId _listType = ArrowTypeId.List;
    private ArrowTimeUnit _coerceInt96TimestampUnit = ArrowTimeUnit.Nanosecond;
    private CacheOptions _cacheOptions = new CacheOptions(8192, 33554432, true, 0);
    private readonly HashSet<int> _readDictionary = new();
    private bool _disposed;
}
