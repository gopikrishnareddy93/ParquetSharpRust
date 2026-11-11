using System;

namespace ParquetSharpRust.IO;

public sealed class ResizableBuffer : Buffer
{
    public ResizableBuffer(long initialSize)
        : this(initialSize, MemoryPool.GetDefaultMemoryPool())
    {
    }

    public ResizableBuffer(long initialSize = 128, MemoryPool? memoryPool = null)
        : base(initialSize, initialSize, memoryPool ?? MemoryPool.GetDefaultMemoryPool())
    {
    }

    public void Resize(long newSize)
    {
        ResizeStorage(newSize);
    }
}
