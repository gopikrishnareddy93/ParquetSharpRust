using System;
using ArrowTimeUnit = Apache.Arrow.Types.TimeUnit;

namespace ParquetSharpRust.Arrow;

public sealed class ArrowWriterProperties : IDisposable
{
    internal ArrowWriterProperties(bool coerce = false, ArrowTimeUnit unit = ArrowTimeUnit.Millisecond,
        bool truncate = false, bool compliant = true, bool storeSchema = false)
    {
        CoerceTimestampsEnabled = coerce;
        CoerceTimestampsUnit = unit;
        TruncatedTimestampsAllowed = truncate;
        CompliantNestedTypes = compliant;
        StoreSchema = storeSchema;
    }

    public enum WriterEngineVersion { V1 = 0, V2 = 1 }
    public static ArrowWriterProperties GetDefault() => new ArrowWriterProperties();
    public bool CoerceTimestampsEnabled { get; }
    public ArrowTimeUnit CoerceTimestampsUnit { get; }
    public bool TruncatedTimestampsAllowed { get; }
    public bool CompliantNestedTypes { get; }
    public bool StoreSchema { get; }
    public bool UseThreads => false;
    public WriterEngineVersion EngineVersion => WriterEngineVersion.V2;
    public void Dispose() { }
}

public sealed class ArrowWriterPropertiesBuilder : IDisposable
{
    public ArrowWriterPropertiesBuilder CoerceTimestamps(ArrowTimeUnit unit)
    {
        Check();
        if (unit != ArrowTimeUnit.Millisecond && unit != ArrowTimeUnit.Microsecond)
            throw new NotSupportedException("The Rust-backed Arrow bridge supports millisecond or microsecond timestamp output.");
        _coerce = true;
        _unit = unit;
        return this;
    }

    public ArrowWriterPropertiesBuilder AllowTruncatedTimestamps() { Check(); _truncate = true; return this; }
    public ArrowWriterPropertiesBuilder DisallowTruncatedTimestamps() { Check(); _truncate = false; return this; }
    public ArrowWriterPropertiesBuilder EnableCompliantNestedTypes() { Check(); _compliant = true; return this; }
    public ArrowWriterPropertiesBuilder DisableCompliantNestedTypes() { Check(); _compliant = false; return this; }
    public ArrowWriterPropertiesBuilder StoreSchema() { Check(); _storeSchema = true; return this; }
    public ArrowWriterPropertiesBuilder UseThreads(bool useThreads)
    {
        Check();
        if (useThreads) throw new NotSupportedException("Parallel Arrow column conversion is not supported.");
        return this;
    }
    public ArrowWriterPropertiesBuilder EngineVersion(ArrowWriterProperties.WriterEngineVersion version)
    {
        Check();
        if (version != ArrowWriterProperties.WriterEngineVersion.V2)
            throw new NotSupportedException("Only the V2 flat-column Arrow bridge is supported.");
        return this;
    }
    public ArrowWriterProperties Build()
    {
        Check();
        return new ArrowWriterProperties(_coerce, _unit, _truncate, _compliant, _storeSchema);
    }
    public void Dispose() => _disposed = true;
    private void Check()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ArrowWriterPropertiesBuilder));
    }
    private bool _coerce;
    private ArrowTimeUnit _unit = ArrowTimeUnit.Millisecond;
    private bool _truncate;
    private bool _compliant = true;
    private bool _storeSchema;
    private bool _disposed;
}
