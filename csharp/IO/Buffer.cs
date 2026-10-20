using System;
using System.Runtime.InteropServices;

namespace ParquetSharpRust.IO;

public class Buffer : IDisposable
{
    public Buffer(IntPtr data, long size)
    {
        if (size < 0) throw new ArgumentOutOfRangeException(nameof(size));
        if (size > 0 && data == IntPtr.Zero) throw new ArgumentException("A non-empty buffer must have a non-null data pointer.", nameof(data));
        _data = data;
        _size = size;
        _capacity = size;
    }

    protected Buffer(long initialSize, long initialCapacity, MemoryPool memoryPool)
    {
        if (initialSize < 0) throw new ArgumentOutOfRangeException(nameof(initialSize));
        if (initialSize > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(initialSize));
        if (initialCapacity < initialSize || initialCapacity > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(initialCapacity));

        _memoryPool = memoryPool ?? throw new ArgumentNullException(nameof(memoryPool));
        _storage = _memoryPool.RentBuffer((int)initialCapacity);
        Array.Clear(_storage, 0, (int)initialSize);
        _size = initialSize;
        _capacity = initialCapacity;
    }

    public long Capacity
    {
        get
        {
            ThrowIfDisposed();
            return _capacity;
        }
    }

    public IntPtr Data
    {
        get
        {
            ThrowIfDisposed();
            return GetDataPointer();
        }
    }

    public IntPtr MutableData => Data;

    public long Size
    {
        get
        {
            ThrowIfDisposed();
            return _size;
        }
    }

    public byte[] ToArray()
    {
        ThrowIfDisposed();
        if (_size > int.MaxValue) throw new InvalidOperationException("The buffer exceeds the managed array size limit.");

        var result = new byte[(int)_size];
        if (_size == 0) return result;

        if (_storage != null)
        {
            Array.Copy(_storage, result, result.Length);
        }
        else
        {
            Marshal.Copy(_data, result, 0, result.Length);
        }
        return result;
    }

    public virtual void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseStorage();
        GC.SuppressFinalize(this);
    }

    ~Buffer()
    {
        ReleaseStorage();
    }

    internal void ResizeStorage(long newSize)
    {
        ThrowIfDisposed();
        if (newSize < 0 || newSize > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(newSize));
        if (_storage == null) throw new InvalidOperationException("This buffer does not own resizable managed storage.");

        var requiredCapacity = Math.Max(newSize, _capacity);
        if (requiredCapacity > _capacity)
        {
            var doubled = _capacity == 0 ? 1 : Math.Min((long)int.MaxValue, _capacity * 2);
            var newCapacity = Math.Max(requiredCapacity, doubled);
            ReleasePin();
            var storage = _storage ?? throw new InvalidOperationException("The buffer storage has been released.");
            var memoryPool = _memoryPool ?? throw new InvalidOperationException("The buffer does not use managed storage.");
            var newStorage = memoryPool.RentBuffer((int)newCapacity);
            Array.Copy(storage, newStorage, (int)_size);
            _storage = newStorage;
            _capacity = newCapacity;
            memoryPool.ReturnBuffer(storage);
        }

        if (newSize > _size)
        {
            Array.Clear(_storage, (int)_size, (int)(newSize - _size));
        }
        _size = newSize;
    }

    internal void WriteAt(long position, ReadOnlySpan<byte> source)
    {
        ThrowIfDisposed();
        if (_storage == null) throw new InvalidOperationException("This buffer does not own resizable managed storage.");
        if (position < 0 || position > int.MaxValue - source.Length) throw new ArgumentOutOfRangeException(nameof(position));

        var end = position + source.Length;
        if (end > _size) ResizeStorage(end);
        source.CopyTo(_storage.AsSpan((int)position, source.Length));
    }

    internal int ReadAt(long position, Span<byte> destination)
    {
        ThrowIfDisposed();
        if (position < 0) throw new ArgumentOutOfRangeException(nameof(position));
        if (position >= _size || destination.IsEmpty) return 0;

        var count = (int)Math.Min(_size - position, destination.Length);
        if (_storage != null)
        {
            _storage.AsSpan((int)position, count).CopyTo(destination);
        }
        else
        {
            var bytes = new byte[count];
            Marshal.Copy(AddPointerOffset(_data, position), bytes, 0, count);
            bytes.AsSpan().CopyTo(destination);
        }
        return count;
    }

    protected void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
    }

    private IntPtr GetDataPointer()
    {
        if (_storage == null) return _data;
        if (_storage.Length == 0) return IntPtr.Zero;
        if (!_pin.IsAllocated) _pin = GCHandle.Alloc(_storage, GCHandleType.Pinned);
        return _pin.AddrOfPinnedObject();
    }

    private void ReleasePin()
    {
        if (_pin.IsAllocated) _pin.Free();
    }

    private void ReleaseStorage()
    {
        ReleasePin();
        if (_storage == null || _memoryPool == null) return;

        var storage = _storage;
        _storage = null;
        _memoryPool.ReturnBuffer(storage);
    }

    private static IntPtr AddPointerOffset(IntPtr pointer, long offset)
    {
        return IntPtr.Size == sizeof(long)
            ? new IntPtr(checked(pointer.ToInt64() + offset))
            : new IntPtr(checked(pointer.ToInt32() + (int)offset));
    }

    private readonly IntPtr _data;
    private readonly MemoryPool? _memoryPool;
    private byte[]? _storage;
    private GCHandle _pin;
    private long _size;
    private long _capacity;
    private bool _disposed;
}
