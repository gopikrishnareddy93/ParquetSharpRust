using System;

namespace ParquetSharpRust.IO;

public sealed class ResizableBuffer : Buffer
{
    public ResizableBuffer(long initialSize)
        : this(initialSize, MemoryPool.GetDefaultMemoryPool())
    {
    }

    public ResizableBuffer(long initialSize, MemoryPool memoryPool)
        : base(initialSize, initialSize, memoryPool)
    {
    }

    public void Resize(long newSize)
    {
        ResizeStorage(newSize);
    }
}
