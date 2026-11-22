using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using ParquetSharpRust.Interop;
using ParquetSharpRust.Interop.Generated;
using TextEncoding = System.Text.Encoding;

namespace ParquetSharpRust;

public sealed unsafe class BloomFilter : IDisposable
{
    internal BloomFilter(byte[] bitset, int typeLength = -1)
    {
        if (bitset == null) throw new ArgumentNullException(nameof(bitset));
        if (bitset.Length < 32 || (bitset.Length & 31) != 0 || ((bitset.Length / 32) & ((bitset.Length / 32) - 1)) != 0)
            throw new ArgumentException("Bloom filter bitset length must be a power-of-two multiple of 32 bytes.", nameof(bitset));
        _bitset = bitset;
        _typeLength = typeLength;
    }

    public int ByteSize
    {
        get
        {
            ThrowIfDisposed();
            return _bitset!.Length;
        }
    }

    public int BlockCount
    {
        get
        {
            ThrowIfDisposed();
            return _bitset!.Length / 32;
        }
    }

    public byte[] GetBitsetBytes()
    {
        ThrowIfDisposed();
        return (byte[])_bitset!.Clone();
    }

    public bool FindHash(ulong hash)
    {
        ThrowIfDisposed();
        var bitset = _bitset!;
        fixed (byte* bitsetPointer = bitset)
        {
            byte found = 0;
            sbyte* error = null;
            var status = Methods.psr_bloom_filter_find_hash(
                bitsetPointer, (nuint)bitset.Length, hash, &found, &error);
            NativeException.Check(status, error, "Check Bloom filter hash");
            return found != 0;
        }
    }

    public ulong ComputeHash(int value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(uint value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(long value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(ulong value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(float value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(double value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(Int96 value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(string value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(byte[] value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(ReadOnlySpan<byte> value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(ByteArray value)
    {
        ThrowIfDisposed();
        return HashBytes(value);
    }

    public ulong ComputeHash(FixedLenByteArray value)
    {
        ThrowIfDisposed();
        if (_typeLength < 0)
            throw new InvalidOperationException("FixedLenByteArray length is unknown; use ComputeHash(FixedLenByteArray, int).");
        return HashBytes(value, _typeLength);
    }

    public ulong ComputeHash(FixedLenByteArray value, int length)
    {
        ThrowIfDisposed();
        return HashBytes(value, length);
    }

    public static ulong HashBytes(int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return HashBytes(bytes);
    }

    public static ulong HashBytes(uint value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return HashBytes(bytes);
    }

    public static ulong HashBytes(long value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        return HashBytes(bytes);
    }

    public static ulong HashBytes(ulong value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return HashBytes(bytes);
    }

    public static ulong HashBytes(float value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(float)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));
        return HashBytes(bytes);
    }

    public static ulong HashBytes(double value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(double)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, BitConverter.DoubleToInt64Bits(value));
        return HashBytes(bytes);
    }

    public static ulong HashBytes(Int96 value)
    {
        Span<byte> bytes = stackalloc byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(0, 4), value.A);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(4, 4), value.B);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(8, 4), value.C);
        return HashBytes(bytes);
    }

    public static ulong HashBytes(string value)
    {
        if (value == null) throw new ArgumentNullException(nameof(value));
        return HashBytes(TextEncoding.UTF8.GetBytes(value).AsSpan());
    }

    public static ulong HashBytes(byte[] value)
    {
        if (value == null) throw new ArgumentNullException(nameof(value));
        return HashBytes(value.AsSpan());
    }

    public static ulong HashBytes(ByteArray value)
    {
        if (value.Length == 0) return HashBytes(ReadOnlySpan<byte>.Empty);
        if (value.Pointer == IntPtr.Zero) throw new ArgumentNullException(nameof(value));
        return HashBytes(new ReadOnlySpan<byte>((void*)value.Pointer, value.Length));
    }

    public static ulong HashBytes(FixedLenByteArray value, int length)
    {
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        if (length == 0) return HashBytes(ReadOnlySpan<byte>.Empty);
        if (value.Pointer == IntPtr.Zero) throw new ArgumentNullException(nameof(value));
        return HashBytes(new ReadOnlySpan<byte>((void*)value.Pointer, length));
    }

    public static ulong HashBytes(ReadOnlySpan<byte> value)
    {
        NativeAbi.Verify();
        fixed (byte* valuePointer = value)
        {
            ulong hash = 0;
            sbyte* error = null;
            var pointer = value.IsEmpty ? (byte*)1 : valuePointer;
            var status = Methods.psr_bloom_filter_hash(pointer, (nuint)value.Length, &hash, &error);
            NativeException.Check(status, error, "Compute Bloom filter hash");
            return hash;
        }
    }

    public bool Contains(int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return CheckBytes(bytes);
    }

    public bool Contains(uint value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return CheckBytes(bytes);
    }

    public bool Contains(long value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        return CheckBytes(bytes);
    }

    public bool Contains(ulong value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return CheckBytes(bytes);
    }

    public bool Contains(float value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(float)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));
        return CheckBytes(bytes);
    }

    public bool Contains(double value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(double)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, BitConverter.DoubleToInt64Bits(value));
        return CheckBytes(bytes);
    }

    public bool Contains(Int96 value)
    {
        Span<byte> bytes = stackalloc byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(0, 4), value.A);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(4, 4), value.B);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(8, 4), value.C);
        return CheckBytes(bytes);
    }

    public bool Contains(string value)
    {
        if (value == null) throw new ArgumentNullException(nameof(value));
        return CheckBytes(TextEncoding.UTF8.GetBytes(value).AsSpan());
    }

    public bool Contains(byte[] value)
    {
        if (value == null) throw new ArgumentNullException(nameof(value));
        return CheckBytes(value.AsSpan());
    }

    public bool Contains(ReadOnlySpan<byte> value) => CheckBytes(value);

    public bool Contains(ByteArray value)
    {
        if (value.Length == 0) return CheckBytes(ReadOnlySpan<byte>.Empty);
        if (value.Pointer == IntPtr.Zero) throw new ArgumentNullException(nameof(value));
        return CheckBytes(new ReadOnlySpan<byte>((void*)value.Pointer, value.Length));
    }

    public bool Contains(FixedLenByteArray value)
    {
        ThrowIfDisposed();
        if (_typeLength < 0)
            throw new InvalidOperationException("FixedLenByteArray length is unknown; use Contains(FixedLenByteArray, int).");
        return Contains(value, _typeLength);
    }

    public bool Contains(FixedLenByteArray value, int length)
    {
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        if (length == 0) return CheckBytes(ReadOnlySpan<byte>.Empty);
        if (value.Pointer == IntPtr.Zero) throw new ArgumentNullException(nameof(value));
        return CheckBytes(new ReadOnlySpan<byte>((void*)value.Pointer, length));
    }

    public bool Contains<T>(T value)
    {
        ThrowIfDisposed();
        if (value is null) throw new ArgumentNullException(nameof(value));
        return value switch
        {
            int v => Contains(v),
            uint v => Contains(v),
            long v => Contains(v),
            ulong v => Contains(v),
            float v => Contains(v),
            double v => Contains(v),
            Int96 v => Contains(v),
            string v => Contains(v),
            byte[] v => Contains(v),
            ByteArray v => Contains(v),
            FixedLenByteArray v => Contains(v),
            _ => throw new NotSupportedException($"Type '{typeof(T)}' is not supported for direct physical Bloom filter probing.")
        };
    }

    public void Dispose()
    {
        _bitset = null;
    }

    private bool CheckBytes(ReadOnlySpan<byte> value)
    {
        ThrowIfDisposed();
        var bitset = _bitset!;
        fixed (byte* bitsetPointer = bitset)
        fixed (byte* valuePointer = value)
        {
            byte found = 0;
            sbyte* error = null;
            var pointer = value.IsEmpty ? (byte*)1 : valuePointer;
            var status = Methods.psr_bloom_filter_check(
                bitsetPointer, (nuint)bitset.Length, pointer, (nuint)value.Length, &found, &error);
            NativeException.Check(status, error, "Check Bloom filter value");
            return found != 0;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_bitset == null)
            throw new ObjectDisposedException(nameof(BloomFilter));
    }

    private byte[]? _bitset;
    private readonly int _typeLength;
}
