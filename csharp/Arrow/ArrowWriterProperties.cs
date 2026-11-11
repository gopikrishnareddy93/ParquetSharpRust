using System;
using ArrowTimeUnit = Apache.Arrow.Types.TimeUnit;

namespace ParquetSharpRust.Arrow;

public sealed class ArrowWriterProperties : IDisposable
{
    internal ArrowWriterProperties(bool coerce = false, ArrowTimeUnit unit = ArrowTimeUnit.Second,
        bool truncate = false, bool compliant = true, bool storeSchema = false,
        bool useThreads = false, WriterEngineVersion engineVersion = WriterEngineVersion.V2)
    {
        CoerceTimestampsEnabled = coerce;
        CoerceTimestampsUnit = unit;
        TruncatedTimestampsAllowed = truncate;
        CompliantNestedTypes = compliant;
        StoreSchema = storeSchema;
        UseThreads = useThreads;
        EngineVersion = engineVersion;
    }

    public enum WriterEngineVersion { V1 = 0, V2 = 1 }
    public static ArrowWriterProperties GetDefault() => new ArrowWriterProperties();
    public bool CoerceTimestampsEnabled { get; }
    public ArrowTimeUnit CoerceTimestampsUnit { get; }
    public bool TruncatedTimestampsAllowed { get; }
    public bool CompliantNestedTypes { get; }
    public bool StoreSchema { get; }
    public bool UseThreads { get; }
    public WriterEngineVersion EngineVersion { get; }
    public void Dispose() { }
}

public sealed class ArrowWriterPropertiesBuilder : IDisposable
{
    public ArrowWriterPropertiesBuilder CoerceTimestamps(ArrowTimeUnit unit)
    {
        Check();
        if (!Enum.IsDefined(typeof(ArrowTimeUnit), unit))
            throw new ArgumentOutOfRangeException(nameof(unit));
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
        _useThreads = useThreads;
        return this;
    }
    public ArrowWriterPropertiesBuilder EngineVersion(ArrowWriterProperties.WriterEngineVersion version)
    {
        Check();
        if (!Enum.IsDefined(typeof(ArrowWriterProperties.WriterEngineVersion), version))
            throw new ArgumentOutOfRangeException(nameof(version));
        _engineVersion = version;
        return this;
    }
    public ArrowWriterProperties Build()
    {
        Check();
        return new ArrowWriterProperties(_coerce, _unit, _truncate, _compliant, _storeSchema, _useThreads, _engineVersion);
    }
    public void Dispose() => _disposed = true;
    private void Check()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ArrowWriterPropertiesBuilder));
    }
    private bool _coerce;
    private ArrowTimeUnit _unit = ArrowTimeUnit.Second;
    private bool _truncate;
    private bool _compliant = true;
    private bool _storeSchema;
    private bool _useThreads;
    private ArrowWriterProperties.WriterEngineVersion _engineVersion = ArrowWriterProperties.WriterEngineVersion.V2;
    private bool _disposed;
}
