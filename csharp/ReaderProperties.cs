using System;

namespace ParquetSharpRust;

public sealed class ReaderProperties : IDisposable
{
    private ReaderProperties(MemoryPool memoryPool)
    {
        MemoryPool = memoryPool;
    }

    public ReaderProperties() : this(MemoryPool.GetDefaultMemoryPool()) { }

    public long BufferSize
    {
        get { ThrowIfDisposed(); return _bufferSize; }
        set
        {
            ThrowIfDisposed();
            if (value <= 0 || value > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(value));
            _bufferSize = value;
        }
    }

    public FileDecryptionProperties? FileDecryptionProperties
    {
        get { ThrowIfDisposed(); return _fileDecryptionProperties; }
        set
        {
            ThrowIfDisposed();
            _fileDecryptionProperties = value;
        }
    }

    public long FooterReadSize { get { ThrowIfDisposed(); return _footerReadSize; } }
    public bool IsBufferedStreamEnabled { get { ThrowIfDisposed(); return _bufferedStreamEnabled; } }
    public MemoryPool MemoryPool { get; }
    public bool PageChecksumVerification { get { ThrowIfDisposed(); return _pageChecksumVerification; } }
    public int ThriftContainerSizeLimit { get { ThrowIfDisposed(); return _thriftContainerSizeLimit; } }
    public int ThriftStringSizeLimit { get { ThrowIfDisposed(); return _thriftStringSizeLimit; } }

    public void DisableBufferedStream() { ThrowIfDisposed(); _bufferedStreamEnabled = false; }
    public void DisablePageChecksumVerification() { ThrowIfDisposed(); _pageChecksumVerification = false; }
    public void EnableBufferedStream() { ThrowIfDisposed(); _bufferedStreamEnabled = true; }
    public void EnablePageChecksumVerification() { ThrowIfDisposed(); _pageChecksumVerification = true; }
    public void SetFooterReadSize(long size)
    {
        ThrowIfDisposed();
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        _footerReadSize = size;
    }
    public void SetThriftContainerSizeLimit(int size)
    {
        ThrowIfDisposed();
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        _thriftContainerSizeLimit = size;
    }
    public void SetThriftStringSizeLimit(int size)
    {
        ThrowIfDisposed();
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        _thriftStringSizeLimit = size;
    }

    public static ReaderProperties GetDefaultReaderProperties() => new ReaderProperties();
    public static ReaderProperties WithMemoryPool(MemoryPool memoryPool)
    {
        if (memoryPool == null) throw new ArgumentNullException(nameof(memoryPool));
        return new ReaderProperties(memoryPool);
    }

    public void Dispose() => _disposed = true;

    internal void ValidateForMetadataRead()
    {
        ThrowIfDisposed();
        if (_footerReadSize != 64 * 1024 ||
            _thriftContainerSizeLimit != 1_000_000 ||
            _thriftStringSizeLimit != 100_000_000)
            throw new NotSupportedException("Custom footer and Thrift limits are not supported by the metadata reader.");
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ReaderProperties));
    }

    private long _bufferSize = 16384;
    private long _footerReadSize = 64 * 1024;
    private int _thriftContainerSizeLimit = 1_000_000;
    private int _thriftStringSizeLimit = 100_000_000;
    private bool _bufferedStreamEnabled;
    private bool _pageChecksumVerification;
    private FileDecryptionProperties? _fileDecryptionProperties;
    private bool _disposed;
}
