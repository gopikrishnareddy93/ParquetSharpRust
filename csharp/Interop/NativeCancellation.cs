using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace ParquetSharpRust.Interop;

internal readonly unsafe ref struct NativeCancellation
{
    // The caller supplies a stack byte and disposes the registration before leaving that stack frame.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal NativeCancellation(CancellationToken token, byte* flag)
    {
        Flag = token.CanBeCanceled ? flag : null;
        _registration = Flag == null ? default : Register(token, Flag);
    }

    internal byte* Flag { get; }

    public void Dispose()
    {
        if (Flag != null) _registration.Dispose();
    }

    private static CancellationTokenRegistration Register(CancellationToken token, byte* flag)
    {
        token.ThrowIfCancellationRequested();
        return token.UnsafeRegister(
            static state => Volatile.Write(ref *(byte*)(IntPtr)state!, (byte)1), (IntPtr)flag);
    }

    private readonly CancellationTokenRegistration _registration;
}
