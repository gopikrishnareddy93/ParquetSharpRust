using System;
using System.Buffers;
using System.Threading;
using ParquetSharpRust.Interop;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust;

public sealed class MemoryPool
{
    private MemoryPool(string backendName)
    {
        BackendName = backendName;
    }

    public string BackendName { get; }
    public long BytesAllocated => Interlocked.Read(ref _bytesAllocated);
    public long MaxMemory => Interlocked.Read(ref _maxMemory);

    public static long NativeBytesAllocated
    {
        get
        {
            NativeAbi.Verify();
            return Methods.psr_memory_bytes_allocated();
        }
    }

    public static long NativeMaxMemory
    {
        get
        {
            NativeAbi.Verify();
            return Methods.psr_memory_max_bytes();
        }
    }

    public static void ResetNativePeakMemory()
    {
        NativeAbi.Verify();
        Methods.psr_memory_reset_peak();
    }

    public static MemoryPool GetDefaultMemoryPool() => SystemPool;
    public static MemoryPool SystemMemoryPool() => SystemPool;
    public static MemoryPool JemallocMemoryPool() =>
        throw new NotSupportedException("The native reader uses the system allocator.");
    public static MemoryPool MimallocMemoryPool() =>
        throw new NotSupportedException("The native reader uses the system allocator.");

    internal byte[] RentBuffer(int minimumLength)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(minimumLength);
        var current = Interlocked.Add(ref _bytesAllocated, buffer.Length);
        var peak = Interlocked.Read(ref _maxMemory);
        while (current > peak)
        {
            var observed = Interlocked.CompareExchange(ref _maxMemory, current, peak);
            if (observed == peak) break;
            peak = observed;
        }
        return buffer;
    }

    internal void ReturnBuffer(byte[] buffer)
    {
        Interlocked.Add(ref _bytesAllocated, -buffer.Length);
        ArrayPool<byte>.Shared.Return(buffer);
    }

    private static readonly MemoryPool SystemPool = new MemoryPool("system");
    private long _bytesAllocated;
    private long _maxMemory;
}
