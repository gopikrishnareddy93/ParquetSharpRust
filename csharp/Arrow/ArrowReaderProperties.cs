using System;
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
        get { Check(); return false; }
        set { Check(); if (value) throw new NotSupportedException("Parallel Arrow reads are not supported."); }
    }
    public bool PreBuffer
    {
        get { Check(); return false; }
        set { Check(); if (value) throw new NotSupportedException("Arrow pre-buffering is not supported by the snapshot reader."); }
    }
    public bool ArrowExtensionEnabled
    {
        get { Check(); return false; }
        set { Check(); if (value) throw new NotSupportedException("Arrow extension types are not supported."); }
    }
    public ArrowTypeId BinaryType
    {
        get { Check(); return ArrowTypeId.Binary; }
        set { Check(); if (value != ArrowTypeId.Binary) throw new NotSupportedException("Only standard Arrow binary offsets are supported."); }
    }
    public ArrowTypeId ListType
    {
        get { Check(); return ArrowTypeId.List; }
        set { Check(); if (value != ArrowTypeId.List) throw new NotSupportedException("Nested Arrow types are not supported."); }
    }
    public ArrowTimeUnit CoerceInt96TimestampUnit
    {
        get { Check(); return ArrowTimeUnit.Nanosecond; }
        set { Check(); if (value != ArrowTimeUnit.Nanosecond) throw new NotSupportedException("INT96 timestamp conversion is not supported."); }
    }
    public CacheOptions CacheOptions
    {
        get { Check(); return default; }
        set
        {
            Check();
            if (!value.Equals(default(CacheOptions))) throw new NotSupportedException("Arrow range caching is not supported by the snapshot reader.");
        }
    }
    public bool GetReadDictionary(int columnIndex)
    {
        Check();
        if (columnIndex < 0) throw new ArgumentOutOfRangeException(nameof(columnIndex));
        return false;
    }
    public void SetReadDictionary(int columnIndex, bool readDictionary)
    {
        _ = GetReadDictionary(columnIndex);
        if (readDictionary) throw new NotSupportedException("Dictionary Arrow arrays are not supported.");
    }
    public void Dispose() => _disposed = true;
    private void Check()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ArrowReaderProperties));
    }
    private long _batchSize = 65536;
    private bool _disposed;
}
