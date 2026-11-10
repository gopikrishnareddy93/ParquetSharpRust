using System;

namespace ParquetSharpRust.Encryption;

internal sealed class Configuration
{
    internal T Get<T>(T value)
    {
        Check();
        return value;
    }

    internal void Set<T>(ref T field, T value)
    {
        Check();
        field = value;
    }

    internal void Check()
    {
        if (_disposed) throw new ObjectDisposedException("Encryption configuration");
    }

    internal void Dispose() => _disposed = true;

    internal static double Lifetime(double value)
    {
        if (!double.IsFinite(value) || value < 0 || value > TimeSpan.MaxValue.TotalSeconds)
            throw new ArgumentOutOfRangeException(nameof(value), "Cache lifetime must be finite and non-negative.");
        return value;
    }

    internal static string Text(string value) => EncryptionUtilities.ValidateMetadata(value);

    private bool _disposed;
}
