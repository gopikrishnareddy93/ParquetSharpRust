using System;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust.Interop;

internal static class NativeAbi
{
    private const uint ExpectedVersion = 10;

    internal static void Verify()
    {
        var version = Methods.psr_abi_version();
        if (version != ExpectedVersion)
        {
            throw new InvalidOperationException(
                $"Native ABI version {version} is incompatible with managed ABI version {ExpectedVersion}.");
        }
    }
}
