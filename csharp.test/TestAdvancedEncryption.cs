using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ParquetSharpRust.Schema;
using Xunit;
using ArrowReaderProperties = ParquetSharpRust.Arrow.ArrowReaderProperties;

namespace ParquetSharpRust.Test;

public sealed class TestAdvancedEncryption
{
    private static readonly byte[] FooterKey = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
    private static readonly byte[] IdKey = Enumerable.Range(20, 16).Select(i => (byte)i).ToArray();
    private static readonly byte[] SecretKey = Enumerable.Range(40, 32).Select(i => (byte)i).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectiveEncryptionRoundTripsWithExplicitKeysAndReferenceReader(bool plaintextFooter)
    {
        var bytes = WriteSelective(plaintextFooter);
        using var id = new ColumnDecryptionPropertiesBuilder("id").Key(IdKey).Build();
        using var secret = new ColumnDecryptionPropertiesBuilder("secret").Key(SecretKey).Build();
        using var builder = new FileDecryptionPropertiesBuilder();
        using var decryption = builder.FooterKey(FooterKey).ColumnKeys(new[] { id, secret }).Build();
        using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(bytes), readerProperties);
        ReadValues(reader);

        using var referenceId = new ParquetSharp.ColumnDecryptionPropertiesBuilder("id").Key(IdKey).Build();
        using var referenceSecret = new ParquetSharp.ColumnDecryptionPropertiesBuilder("secret").Key(SecretKey).Build();
        using var referenceDecryption = new ParquetSharp.FileDecryptionPropertiesBuilder()
            .FooterKey(FooterKey).ColumnKeys(new[] { referenceId, referenceSecret }).Build();
        using var referenceProperties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        referenceProperties.FileDecryptionProperties = referenceDecryption;
        using var access = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(bytes));
        using var referenceReader = new ParquetSharp.ParquetFileReader(access, referenceProperties);
        using var group = referenceReader.RowGroup(0);
        using var ids = group.Column(0).LogicalReader<int>();
        using var secrets = group.Column(1).LogicalReader<string>();
        using var labels = group.Column(2).LogicalReader<string>();
        Assert.Equal(new[] { 7, 11 }, ids.ReadAll(2));
        Assert.Equal(new string?[] { "hidden", null }, secrets.ReadAll(2));
        Assert.Equal( new[] { "public-one", "public-two" }, labels.ReadAll(2));
        for (var colIndex = 0; colIndex < 3; ++colIndex)
        {
            var actualCrypto = reader.RowGroup(0).MetaData.GetColumnChunkMetaData(colIndex).CryptoMetadata;
            var expectedCrypto = group.MetaData.GetColumnChunkMetaData(colIndex).CryptoMetadata;
            if (expectedCrypto == null)
            {
                Assert.Null(actualCrypto);
            }
            else
            {
                Assert.NotNull(actualCrypto);
                Assert.Equal(expectedCrypto.EncryptedWithFooterKey, actualCrypto!.EncryptedWithFooterKey);
                Assert.Equal(expectedCrypto.KeyMetadata, actualCrypto.KeyMetadata);
                Assert.Equal(expectedCrypto.ColumnPath.ToDotVector(), actualCrypto.ColumnPath.ToDotVector());
            }
        }

        if (plaintextFooter)
        {
            using var publicAccess = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(bytes));
            using var publicReader = new ParquetSharp.ParquetFileReader(publicAccess);
            using var publicGroup = publicReader.RowGroup(0);
            using var publicLabels = publicGroup.Column(2).LogicalReader<string>();
            Assert.Equal(new[] { "public-one", "public-two" }, publicLabels.ReadAll(2));
        }
    }

    [Fact]
    public async Task ArrowChecksumVerificationChecksPlaintextColumnsWithDecryption()
    {
        foreach (var plaintextFooter in new[] { false, true })
        {
            var data = WriteSelectiveReference(plaintextFooter);
            using var id = new ColumnDecryptionPropertiesBuilder("id").Key(IdKey).Build();
            using var secret = new ColumnDecryptionPropertiesBuilder("secret").Key(SecretKey).Build();
            using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(FooterKey).ColumnKeys(new[] { id, secret }).Build();
            using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
            using var arrowProperties = new ArrowReaderProperties { BatchSize = 1 };
            properties.EnablePageChecksumVerification();
            using (var clean = new ParquetSharpRust.Arrow.FileReader(new MemoryStream(data), properties, arrowProperties))
            using (var cleanBatches = clean.GetRecordBatchReader(columns: new[] { 2 }))
            {
                using var first = await cleanBatches.ReadNextRecordBatchAsync();
                using var second = await cleanBatches.ReadNextRecordBatchAsync();
                Assert.Equal(1, first!.Length);
                Assert.Equal(1, second!.Length);
            }
            int offset;
            int size;
            using (var reader = new ParquetFileReader(new MemoryStream(data), properties))
            {
                var column = reader.RowGroup(0).MetaData.GetColumnChunkMetaData(2);
                offset = checked((int)column.DataPageOffset);
                size = checked((int)column.TotalCompressedSize);
            }
            data[offset + size - 1] ^= 1;
            using var arrow = new ParquetSharpRust.Arrow.FileReader(new MemoryStream(data), properties);
            using var batches = arrow.GetRecordBatchReader(columns: new[] { 2 });
            var error = await Assert.ThrowsAsync<ParquetException>(async () => await batches.ReadNextRecordBatchAsync());
            Assert.Contains("CRC", error.Message);
        }
    }

    [Fact]
    public void KeyMetadataRetrievalSurvivesDisposalAndGarbageCollection()
    {
        var bytes = WriteSelective(false);
        var calls = new List<string>();
        var retriever = new Retriever(metadata =>
        {
            calls.Add(metadata);
            return metadata switch
            {
                "footer-id" => FooterKey,
                "id-key" => IdKey,
                "secret-\u03bb" => SecretKey,
                _ => throw new InvalidOperationException("Unknown key metadata.")
            };
        });
        using var builder = new FileDecryptionPropertiesBuilder();
        using var decryption = builder.KeyRetriever(retriever).Build();
        using var clone = decryption.DeepClone();
        Assert.Same(retriever, clone.KeyRetriever);
        Assert.Empty(clone.FooterKey);
        using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(bytes), properties);
        decryption.Dispose();
        builder.Dispose();
        properties.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        ReadValues(reader);
        Assert.Contains("footer-id", calls);
        Assert.Contains("id-key", calls);
        Assert.Contains("secret-\u03bb", calls);
        Assert.Equal(FooterKey, retriever.GetKey("footer-id"));
    }

    [Fact]
    public void ReadsReferenceSelectiveEncryptionUsingMetadataRetriever()
    {
        using var id = new ParquetSharp.ColumnEncryptionPropertiesBuilder("id").Key(IdKey).KeyId("id-key").Build();
        using var secret = new ParquetSharp.ColumnEncryptionPropertiesBuilder("secret").Key(SecretKey).KeyMetadata("secret-key").Build();
        using var encryption = new ParquetSharp.FileEncryptionPropertiesBuilder(FooterKey)
            .EncryptedColumns(new[] { id, secret }).FooterKeyMetadata("footer-id").Build();
        using var writerProperties = new ParquetSharp.WriterPropertiesBuilder().Encryption(encryption).Build();
        using var stream = new MemoryStream();
        using (var output = new ParquetSharp.IO.ManagedOutputStream(stream, leaveOpen: true))
        using (var writer = new ParquetSharp.ParquetFileWriter(output, new ParquetSharp.Column[]
               {
                   new ParquetSharp.Column<int>("id"),
                   new ParquetSharp.Column<string>("secret"),
                   new ParquetSharp.Column<string>("public")
               }, null, writerProperties))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "hidden", (string)null! });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "public-one", "public-two" });
            writer.Close();
        }
        using var decryption = new FileDecryptionPropertiesBuilder().KeyRetriever(new Retriever(metadata => metadata switch
        {
            "footer-id" => FooterKey,
            "id-key" => IdKey,
            "secret-key" => SecretKey,
            _ => throw new InvalidOperationException("Unknown key metadata.")
        })).Build();
        using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), properties);
        ReadValues(reader);
    }

    [Fact]
    public void CallbackExceptionsPropagateWithoutUnwindingAcrossFfi()
    {
        var bytes = WriteSelective(false);
        var failure = new InvalidOperationException("Key service unavailable.");
        using var decryption = new FileDecryptionPropertiesBuilder()
            .KeyRetriever(new Retriever(_ => throw failure)).Build();
        using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            new ParquetFileReader(new MemoryStream(bytes), properties)));

        var columnFailure = new IOException("Column key unavailable.");
        using var columnsFail = new FileDecryptionPropertiesBuilder()
            .KeyRetriever(new Retriever(metadata => metadata == "footer-id" ? FooterKey : throw columnFailure)).Build();
        using var columnProperties = new ReaderProperties { FileDecryptionProperties = columnsFail };
        Assert.Same(columnFailure, Assert.Throws<IOException>(() =>
        {
            using var reader = new ParquetFileReader(new MemoryStream(bytes), columnProperties);
            ReadValues(reader);
        }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    [InlineData(33)]
    public void InvalidRetrievedKeysAreRejected(int length)
    {
        using var decryption = new FileDecryptionPropertiesBuilder()
            .KeyRetriever(new Retriever(_ => new byte[length])).Build();
        using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
        Assert.Throws<ArgumentException>(() => new ParquetFileReader(new MemoryStream(WriteSelective(false)), properties));
    }

    [Fact]
    public void RetrieverSupportsUniformKeysWithoutMetadata()
    {
        using var encryption = new FileEncryptionPropertiesBuilder(FooterKey).AadPrefix("stored-aad").Build();
        using var writerProperties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("id") }, null, writerProperties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            writer.Close();
        }
        var calls = 0;
        using var decryption = new FileDecryptionPropertiesBuilder().KeyRetriever(new Retriever(metadata =>
        {
            Assert.Equal(string.Empty, metadata);
            ++calls;
            return FooterKey;
        })).AadPrefix("stored-aad").Build();
        using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), properties);
        using var groupReader = reader.RowGroup(0);
        using var ids = groupReader.Column(0).LogicalReader<int>();
        Assert.Equal(new[] { 7, 11 }, ids.ReadAll(2));
        Assert.True(calls > 0);
        using var wrongAad = new FileDecryptionPropertiesBuilder().FooterKey(FooterKey).AadPrefix("incorrect").Build();
        using var wrongAadProperties = new ReaderProperties { FileDecryptionProperties = wrongAad };
        Assert.Throws<ParquetException>(() => new ParquetFileReader(new MemoryStream(stream.ToArray()), wrongAadProperties));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrIncorrectColumnKeyFails(bool incorrect)
    {
        using var id = new ColumnDecryptionPropertiesBuilder("id").Key(incorrect ? new byte[16] : IdKey).Build();
        using var decryption = new FileDecryptionPropertiesBuilder()
            .FooterKey(FooterKey).ColumnKeys(new[] { id }).Build();
        using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
        Assert.Throws<ParquetException>(() =>
        {
            using var reader = new ParquetFileReader(new MemoryStream(WriteSelective(false)), properties);
            ReadValues(reader);
        });
    }

    [Fact]
    public void PlaintextFooterSignatureVerificationIsOnByDefaultAndCanBeDisabled()
    {
        var bytes = WriteSelective(true);
        bytes[^9] ^= 1;
        using var id = new ColumnDecryptionPropertiesBuilder("id").Key(IdKey).Build();
        using var secret = new ColumnDecryptionPropertiesBuilder("secret").Key(SecretKey).Build();
        using var builder = new FileDecryptionPropertiesBuilder();
        builder.FooterKey(FooterKey).ColumnKeys(new[] { id, secret });
        using var verified = builder.Build();
        Assert.True(verified.CheckPlaintextFooterIntegrity);
        using var verifiedProperties = new ReaderProperties { FileDecryptionProperties = verified };
        Assert.Throws<ParquetException>(() => new ParquetFileReader(new MemoryStream(bytes), verifiedProperties));
        using var unverified = builder.DisableFooterSignatureVerification().Build();
        using var clone = unverified.DeepClone();
        Assert.False(clone.CheckPlaintextFooterIntegrity);
        using var unverifiedProperties = new ReaderProperties { FileDecryptionProperties = unverified };
        using var reader = new ParquetFileReader(new MemoryStream(bytes), unverifiedProperties);
        ReadValues(reader);
    }

    [Fact]
    public void PropertiesOwnIndependentKeysAndValidateColumnSelections()
    {
        var key = (byte[])IdKey.Clone();
        using var path = new ColumnPath(new[] { "id" });
        using var builder = new ColumnEncryptionPropertiesBuilder(path);
        using var column = builder.Key(key).KeyId("column-id").Build();
        Array.Clear(key);
        Assert.Equal(IdKey, column.Key);
        var returned = column.Key;
        Array.Clear(returned);
        Assert.Equal(IdKey, column.Key);
        using var fileBuilder = new FileEncryptionPropertiesBuilder(FooterKey);
        fileBuilder.EncryptedColumns(new[] { column }).FooterKeyId("footer-id");
        using var file = fileBuilder.Build();
        using var clone = file.DeepClone();
        column.Dispose();
        builder.Dispose();
        file.Dispose();
        using var clonedColumn = clone.ColumnEncryptionProperties("id");
        Assert.Equal(IdKey, clonedColumn.Key);
        Assert.Equal("column-id", clonedColumn.KeyMetadata);
        Assert.True(clonedColumn.IsEncrypted);
        Assert.False(clonedColumn.IsEncryptedWithFooterKey);
        using var publicColumn = clone.ColumnEncryptionProperties("public");
        Assert.False(publicColumn.IsEncrypted);
        Assert.Equal("footer-id", clone.FooterKeyMetadata);
        using var uniform = new FileEncryptionPropertiesBuilder(FooterKey).Build();
        using var uniformColumn = uniform.ColumnEncryptionProperties("id");
        Assert.True(uniformColumn.IsEncryptedWithFooterKey);

        using var decryptBuilder = new ColumnDecryptionPropertiesBuilder(path);
        Assert.Throws<InvalidOperationException>(() => decryptBuilder.Build());
        using var decryptColumn = decryptBuilder.Key(IdKey).Build();
        using var fileDecryptBuilder = new FileDecryptionPropertiesBuilder();
        fileDecryptBuilder.FooterKey(FooterKey).ColumnKeys(new[] { decryptColumn });
        using var decryptFile = fileDecryptBuilder.Build();
        decryptColumn.Dispose();
        Assert.Equal(IdKey, decryptFile.ColumnKey("id"));
        Assert.Empty(decryptFile.ColumnKey("unknown"));

        using var duplicate = new ColumnEncryptionPropertiesBuilder("id").Key(IdKey).Build();
        Assert.Throws<ArgumentException>(() => fileBuilder.EncryptedColumns(new[] { duplicate, duplicate }));
        Assert.Throws<ArgumentException>(() => fileBuilder.EncryptedColumns(Array.Empty<ColumnEncryptionProperties>()));
        Assert.Throws<ArgumentException>(() => fileBuilder.EncryptedColumns(new ColumnEncryptionProperties[] { null! }));
        using var footerColumn = new ColumnEncryptionPropertiesBuilder("id").Build();
        Assert.Throws<NotSupportedException>(() => fileBuilder.EncryptedColumns(new[] { footerColumn }));
        Assert.Throws<ArgumentException>(() => new ColumnEncryptionPropertiesBuilder(""));
        Assert.Throws<ArgumentException>(() => decryptBuilder.Key(new byte[24]));
        fileDecryptBuilder.KeyRetriever(new Retriever(_ => FooterKey));
        Assert.Throws<InvalidOperationException>(() => fileDecryptBuilder.Build());
        Assert.Throws<ObjectDisposedException>(() => column.DeepClone());
    }

    [Fact]
    public void UnknownEncryptionColumnIsRejected()
    {
        using var column = new ColumnEncryptionPropertiesBuilder("missing").Key(IdKey).Build();
        using var encryption = new FileEncryptionPropertiesBuilder(FooterKey).EncryptedColumns(new[] { column }).Build();
        using var properties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var stream = new MemoryStream();
        Assert.Throws<ParquetException>(() => new ParquetFileWriter(
            stream, new Column[] { new Column<int>("id") }, null, properties, leaveOpen: true));
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(300, true)]
    public void WideSchemaWithColumnOptionsAndSelectiveEncryptionRoundTrips(int columnCount, bool exceedStackAllocThreshold)
    {
        var columns = new Column[columnCount];
        var encColumns = new List<ColumnEncryptionProperties>();
        var decColumns = new List<ColumnDecryptionProperties>();
        using var propsBuilder = new WriterPropertiesBuilder()
            .CreatedBy("ParquetSharpRust-WideArenaTest-\u03bb")
            .SortingColumns(new[]
            {
                new WriterProperties.SortingColumn(0, isDescending: false, nullsFirst: true),
                new WriterProperties.SortingColumn(columnCount - 1, isDescending: true, nullsFirst: false)
            });

        try
        {
            var prefix = exceedStackAllocThreshold ? new string('x', 80) : "col_\u03bb";
            for (var i = 0; i < columnCount; ++i)
            {
                var name = $"{prefix}_{i:D4}";
                columns[i] = new Column<int>(name, fieldId: i + 1);
                if (i % 2 == 0)
                {
                    propsBuilder
                        .Compression(name, Compression.Snappy)
                        .EnableDictionary(name)
                        .EnableStatistics(name)
                        .Encoding(name, Encoding.DeltaBinaryPacked);
                }
                if (i % 5 == 0)
                {
                    var key = (i % 10 == 0) ? IdKey : SecretKey;
                    encColumns.Add(new ColumnEncryptionPropertiesBuilder(name).Key(key).KeyMetadata($"meta-{i}-\u03bb").Build());
                    decColumns.Add(new ColumnDecryptionPropertiesBuilder(name).Key(key).Build());
                }
            }

            using var encryption = new FileEncryptionPropertiesBuilder(FooterKey)
                .FooterKeyMetadata("wide-footer-\u03bb")
                .AadPrefix("wide-aad-\u03bb")
                .EncryptedColumns(encColumns.ToArray())
                .Build();
            propsBuilder.Encryption(encryption);
            using var writerProperties = propsBuilder.Build();

            using var stream = new MemoryStream();
            using (var writer = new ParquetFileWriter(stream, columns, null, writerProperties, leaveOpen: true))
            {
                using var group = writer.AppendRowGroup();
                for (var i = 0; i < columnCount; ++i)
                {
                    group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { i, i * 10 + 1 });
                }
                writer.Close();
            }

            using var decryption = new FileDecryptionPropertiesBuilder()
                .FooterKey(FooterKey)
                .AadPrefix("wide-aad-\u03bb")
                .ColumnKeys(decColumns.ToArray())
                .Build();
            using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
            using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), readerProperties);
            Assert.Equal(2, reader.FileMetaData.NumRows);
            Assert.Equal(columnCount, reader.FileMetaData.NumColumns);
            using var rowGroup = reader.RowGroup(0);
            for (var i = 0; i < columnCount; i += 19)
            {
                using var colReader = rowGroup.Column(i).LogicalReader<int>();
                Assert.Equal(new[] { i, i * 10 + 1 }, colReader.ReadAll(2));
            }
        }
        finally
        {
            foreach (var c in encColumns) c.Dispose();
            foreach (var c in decColumns) c.Dispose();
        }
    }

    private static byte[] WriteSelective(bool plaintextFooter)
    {
        using var id = new ColumnEncryptionPropertiesBuilder("id").Key(IdKey).KeyId("id-key").Build();
        using var secret = new ColumnEncryptionPropertiesBuilder("secret").Key(SecretKey).KeyMetadata("secret-\u03bb").Build();
        using var builder = new FileEncryptionPropertiesBuilder(FooterKey);
        builder.EncryptedColumns(new[] { id, secret }).FooterKeyMetadata("footer-id");
        if (plaintextFooter) builder.SetPlaintextFooter();
        using var encryption = builder.Build();
        using var properties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, new Column[]
               {
                   new Column<int>("id"), new Column<string?>("secret"), new Column<string>("public")
               }, null, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            group.NextColumn().LogicalWriter<string?>().WriteBatch(new string?[] { "hidden", null });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "public-one", "public-two" });
            writer.Close();
        }
        return stream.ToArray();
    }

    private static byte[] WriteSelectiveReference(bool plaintextFooter)
    {
        using var id = new ParquetSharp.ColumnEncryptionPropertiesBuilder("id").Key(IdKey).Build();
        using var secret = new ParquetSharp.ColumnEncryptionPropertiesBuilder("secret").Key(SecretKey).Build();
        using var encryptionBuilder = new ParquetSharp.FileEncryptionPropertiesBuilder(FooterKey);
        encryptionBuilder.EncryptedColumns(new[] { id, secret });
        if (plaintextFooter) encryptionBuilder.SetPlaintextFooter();
        using var encryption = encryptionBuilder.Build();
        using var properties = new ParquetSharp.WriterPropertiesBuilder().Encryption(encryption)
            .DisableDictionary().EnablePageChecksum().Build();
        using var stream = new MemoryStream();
        using (var output = new ParquetSharp.IO.ManagedOutputStream(stream, leaveOpen: true))
        using (var writer = new ParquetSharp.ParquetFileWriter(output, new ParquetSharp.Column[]
               {
                   new ParquetSharp.Column<int>("id"), new ParquetSharp.Column<string>("secret"), new ParquetSharp.Column<string>("public")
               }, null, properties))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "hidden", (string)null! });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "public-one", "public-two" });
            writer.Close();
        }
        return stream.ToArray();
    }

    private static void ReadValues(ParquetFileReader reader)
    {
        using var group = reader.RowGroup(0);
        using var ids = group.Column(0).LogicalReader<int>();
        using var secrets = group.Column(1).LogicalReader<string?>();
        using var labels = group.Column(2).LogicalReader<string>();
        Assert.Equal(new[] { 7, 11 }, ids.ReadAll(2));
        Assert.Equal(new string?[] { "hidden", null }, secrets.ReadAll(2));
        Assert.Equal(new[] { "public-one", "public-two" }, labels.ReadAll(2));
    }

    private sealed class Retriever : DecryptionKeyRetriever
    {
        internal Retriever(Func<string, byte[]> getKey) => _getKey = getKey;
        public override byte[] GetKey(string keyMetadata) => _getKey(keyMetadata);
        private readonly Func<string, byte[]> _getKey;
    }
}
