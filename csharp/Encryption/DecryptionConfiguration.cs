using System;

namespace ParquetSharpRust.Encryption;

public sealed class DecryptionConfiguration : IDisposable
{
    public double CacheLifetimeSeconds
    {
        get => _state.Get(_lifetime);
        set => _state.Set(ref _lifetime, Configuration.Lifetime(value));
    }

    public void Dispose() => _state.Dispose();

    private readonly Configuration _state = new();
    private double _lifetime = 600;
}
