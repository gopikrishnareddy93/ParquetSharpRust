using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace ParquetSharpRust.IO;

internal sealed class NativeManagedOutputStream : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int WriteCallback(IntPtr context, IntPtr data, UIntPtr length);

    internal NativeManagedOutputStream(Stream stream, bool leaveOpen)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        Callback = Write;
    }

    internal readonly WriteCallback Callback;

    internal long CallbackCount => _callbackCount;

    internal long BytesWritten => _bytesWritten;

    internal void ThrowIfFailed()
    {
        _failure?.Throw();
    }

    private unsafe int Write(IntPtr context, IntPtr data, UIntPtr length)
    {
        if (_failure != null)
        {
            return -1;
        }
        try
        {
            var totalBytes = length.ToUInt64();
            ++_callbackCount;
            _bytesWritten = checked(_bytesWritten + (long)totalBytes);
            var remaining = totalBytes;
            var pointer = (byte*)data;
            while (remaining > 0)
            {
                var count = (int)Math.Min(remaining, MaxWriteChunkBytes);
                _stream.Write(new ReadOnlySpan<byte>(pointer, count));
                remaining -= (uint)count;
                pointer += count;
            }
            return 0;
        }
        catch (Exception exception)
        {
            _failure = ExceptionDispatchInfo.Capture(exception);
            return -1;
        }
    }

    internal void Flush()
    {
        ThrowIfFailed();
        if (!_leaveOpen && _stream is FileStream fileStream && fileStream.CanSeek && fileStream.Length != fileStream.Position)
        {
            fileStream.SetLength(fileStream.Position);
        }
        _stream.Flush();
    }

    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        if (!_leaveOpen)
        {
            if (_stream is FileStream fileStream && fileStream.CanSeek && fileStream.Length != fileStream.Position)
            {
                try { fileStream.SetLength(fileStream.Position); } catch { }
            }
            _stream.Dispose();
        }
    }

    private const ulong MaxWriteChunkBytes = 64UL * 1024 * 1024;
    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private int _disposed;
    private long _callbackCount;
    private long _bytesWritten;
    private ExceptionDispatchInfo? _failure;
}
