using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using TextEncoding = System.Text.Encoding;

namespace ParquetSharpRust;

public sealed class ByteBuffer : IDisposable
{
    public ByteBuffer(int blockSize)
    {
        if (blockSize <= 0) throw new ArgumentOutOfRangeException(nameof(blockSize));
        _blockSize = blockSize;
    }

    internal ByteBuffer() : this(DefaultNativeBlockSize)
    {
    }

    internal ReadOnlySpan<byte> WrittenSpan => _bytes.AsSpan(0, _length);

    public ByteArray Allocate(int length)
    {
        ThrowIfDisposed();
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        var allocations = _allocations ??= new List<(IntPtr Pointer, int Capacity)>();
        while (_allocationIndex < allocations.Count &&
            allocations[_allocationIndex].Capacity - _allocationOffset < length)
        {
            ++_allocationIndex;
            _allocationOffset = 0;
        }
        if (_allocationIndex == allocations.Count)
        {
            var capacity = Math.Max(_blockSize, length);
            IntPtr pointer;
            if (allocations.Count == 0 && capacity == DefaultNativeBlockSize)
            {
                pointer = System.Threading.Interlocked.Exchange(ref _pooledNativeBlock, IntPtr.Zero);
                if (pointer == IntPtr.Zero)
                    pointer = Marshal.AllocHGlobal(capacity);
            }
            else
            {
                pointer = Marshal.AllocHGlobal(capacity);
            }
            allocations.Add((pointer, capacity));
            _allocationIndex = allocations.Count - 1;
            _allocationOffset = 0;
        }

        var allocation = allocations[_allocationIndex];
        var result = IntPtr.Add(allocation.Pointer, _allocationOffset);
        _allocationOffset = checked(_allocationOffset + length);
        return new ByteArray(result, length);
    }

    internal Span<byte> Append(int length)
    {
        ThrowIfDisposed();
        var destination = GetSpan(length);
        _length += length;
        return destination;
    }

    internal Span<byte> ReserveSpan(int length)
    {
        ThrowIfDisposed();
        return GetSpan(length);
    }

    internal void Advance(int length)
    {
        _length = checked(_length + length);
    }

    internal void AppendUtf8(string text)
    {
        ThrowIfDisposed();
        // Avoid scanning short strings twice, but bound spare capacity for large values.
        var capacity = text.Length <= 1024 ? TextEncoding.UTF8.GetMaxByteCount(text.Length) : TextEncoding.UTF8.GetByteCount(text);
        var destination = GetSpan(checked(4 + capacity));
        var length = TextEncoding.UTF8.GetBytes(text.AsSpan(), destination.Slice(4));
        BinaryPrimitives.WriteInt32LittleEndian(destination, length);
        _length += checked(4 + length);
    }

    private Span<byte> GetSpan(int length)
    {
        var required = checked(_length + length);
        if (required > _bytes.Length)
        {
            var replacement = ArrayPool<byte>.Shared.Rent(
                Math.Max(required, Math.Max(_blockSize, (int)Math.Min((long)_bytes.Length * 2, int.MaxValue))));
            _bytes.AsSpan(0, _length).CopyTo(replacement);
            Return();
            _bytes = replacement;
        }
        return _bytes.AsSpan(_length, length);
    }

    public void Clear()
    {
        ThrowIfDisposed();
        _length = 0;
        _allocationIndex = 0;
        _allocationOffset = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Return();
        _bytes = Array.Empty<byte>();
        _length = 0;
        if (_allocations != null)
        {
            for (var i = 0; i < _allocations.Count; ++i)
            {
                var allocation = _allocations[i];
                if (i == 0 && allocation.Capacity == DefaultNativeBlockSize &&
                    System.Threading.Interlocked.CompareExchange(ref _pooledNativeBlock, allocation.Pointer, IntPtr.Zero) == IntPtr.Zero)
                {
                    continue;
                }
                Marshal.FreeHGlobal(allocation.Pointer);
            }
            _allocations.Clear();
        }
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ByteBuffer));
    }

    private void Return()
    {
        if (_bytes.Length != 0) ArrayPool<byte>.Shared.Return(_bytes, clearArray: false);
    }

    private const int DefaultNativeBlockSize = 131072;
    private static IntPtr _pooledNativeBlock;
    private byte[] _bytes = Array.Empty<byte>();
    private int _length;
    private readonly int _blockSize;
    private List<(IntPtr Pointer, int Capacity)>? _allocations;
    private int _allocationIndex;
    private int _allocationOffset;
    private bool _disposed;
}
