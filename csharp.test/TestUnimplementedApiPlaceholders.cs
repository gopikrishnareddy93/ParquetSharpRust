using System;
using System.IO;
using ParquetSharpRust.Encryption;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestUnimplementedApiPlaceholders
{
    [Fact]
    public void EncryptionPlaceholdersExposeSignaturesAndFailExplicitly()
    {
        using var decryptionBuilder = new FileDecryptionPropertiesBuilder();
        Assert.Throws<NotImplementedException>(() => decryptionBuilder.AadPrefixVerifier(null!));
        Assert.Throws<NotImplementedException>(() => decryptionBuilder.PlaintextFilesAllowed());

        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(new byte[16]).Build();
        Assert.Throws<NotImplementedException>(() => decryption.AadPrefixVerifier);
        Assert.Throws<NotImplementedException>(() => decryption.PlaintextFilesAllowed);
        var verifier = (AadPrefixVerifier)Activator.CreateInstance(typeof(AadPrefixVerifier), nonPublic: true)!;
        Assert.Throws<NotImplementedException>(() => verifier.Verify(string.Empty));

        using var encryption = new FileEncryptionPropertiesBuilder(new byte[16]).Build();
        Assert.Throws<NotImplementedException>(() => encryption.FileAad);

        using var factory = new CryptoFactory(_ => throw new InvalidOperationException());
        Assert.Throws<NotImplementedException>(() =>
            factory.RotateMasterKeys(null!, null!, false, 0));
    }

    [Fact]
    public void WriterPropertyPlaceholdersExposeSignaturesAndFailExplicitly()
    {
        using var builder = new WriterPropertiesBuilder();
        Assert.Throws<NotImplementedException>(() => builder.MemoryPool(null!));
        Assert.Throws<NotImplementedException>(() => builder.SetMaxStatisticsSize(1024));
        Assert.Throws<NotImplementedException>(() => builder.SetSizeStatisticsLevel(SizeStatisticsLevel.None));

        using var properties = builder.Build();
        using var path = new ColumnPath("value");
        Assert.Throws<NotImplementedException>(() => properties.MaxStatisticsSize(path));
        Assert.Throws<NotImplementedException>(() => properties.MemoryPool);
        Assert.Throws<NotImplementedException>(() => properties.SizeStatisticsLevel);
    }

    [Fact]
    public void RowGroupCounterPlaceholdersFailExplicitly()
    {
        using var output = new MemoryStream();
        using var writer = new ParquetFileWriter(output, new[] { new Column<int>("value") }, leaveOpen: true);
        using var group = writer.AppendRowGroup();
        Assert.Throws<NotImplementedException>(() => group.TotalBytesWritten);
        Assert.Throws<NotImplementedException>(() => group.TotalCompressedBytes);
    }
}
