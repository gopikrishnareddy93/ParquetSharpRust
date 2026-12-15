using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using ParquetSharpRust.Encryption;
using Xunit;
using Reference = ParquetSharp.Encryption;

namespace ParquetSharpRust.Test;

public sealed class TestKmsEncryption
{
    public static IEnumerable<object[]> Modes()
    {
        foreach (var doubleWrapping in new[] { false, true })
        foreach (var uniform in new[] { false, true })
        foreach (var plaintext in new[] { false, true })
        foreach (var bits in new[] { 128, 256 })
            yield return new object[] { doubleWrapping, uniform, plaintext, bits };
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void InteroperatesWithReferenceInBothDirections(bool doubleWrapping, bool uniform, bool plaintext, int bits)
    {
        var kms = new TestKms();
        using var factory = new CryptoFactory(_ => kms);
        using var connection = Connection();
        using var config = Config(doubleWrapping, uniform, plaintext, bits);
        using var encryption = factory.GetFileEncryptionProperties(connection, config);
        var bytes = Write(encryption);
        Assert.All(kms.WrapArguments, key => Assert.All(key, b => Assert.Equal(0, b)));

        using var referenceFactory = new Reference.CryptoFactory(c =>
        {
            Assert.Equal("instance", c.KmsInstanceId);
            Assert.Equal("https://test-kms", c.KmsInstanceUrl);
            return kms;
        });
        using var referenceConnection = new Reference.KmsConnectionConfig
        {
            KmsInstanceUrl = "https://test-kms"
        };
        using var referenceReadConfig = new Reference.DecryptionConfiguration();
        using var referenceDecryption = referenceFactory.GetFileDecryptionProperties(referenceConnection, referenceReadConfig);
        ReadReference(bytes, referenceDecryption);

        using var readConfig = new DecryptionConfiguration();
        using var fallbackConnection = new KmsConnectionConfig();
        using var decryption = factory.GetFileDecryptionProperties(fallbackConnection, readConfig);
        Read(bytes, decryption);

        using var referenceWriteConnection = new Reference.KmsConnectionConfig
        {
            KmsInstanceId = "instance", KmsInstanceUrl = "https://test-kms"
        };
        using var referenceWriteConfig = new Reference.EncryptionConfiguration("footer")
        {
            DoubleWrapping = doubleWrapping,
            UniformEncryption = uniform,
            PlaintextFooter = plaintext,
            DataKeyLengthBits = bits
        };
        if (!uniform) referenceWriteConfig.ColumnKeys = Columns();
        using var referenceEncryption = referenceFactory.GetFileEncryptionProperties(referenceWriteConnection, referenceWriteConfig);
        var referenceBytes = WriteReference(referenceEncryption);
        using var referenceFileDecryption = factory.GetFileDecryptionProperties(fallbackConnection, readConfig);
        Read(referenceBytes, referenceFileDecryption);
    }

    [Fact]
    public void SnapshotsConnectionsAndColumnConfigurationAndPreservesLifetimes()
    {
        var kms = new TestKms();
        ReadonlyKmsConnectionConfig? seen = null;
        var factory = new CryptoFactory(c => { seen = c; return kms; });
        var connection = Connection();
        var custom = new Dictionary<string, string> { ["tenant"] = "first" };
        connection.CustomKmsConf = custom;
        var columns = new[] { "id" };
        using var config = Config(true, false, false, 128);
        config.ColumnKeys = new Dictionary<string, IReadOnlyList<string>> { ["column"] = columns };
        custom["tenant"] = "changed";
        columns[0] = "missing";
        using var encryption = factory.GetFileEncryptionProperties(connection, config);
        Assert.Equal("first", seen!.CustomKmsConf["tenant"]);
        Assert.Equal("id", config.ColumnKeys["column"][0]);
        var bytes = Write(encryption);
        using var readConfig = new DecryptionConfiguration();
        var decryption = factory.GetFileDecryptionProperties(connection, readConfig);
        using var clone = decryption.DeepClone();
        connection.Dispose();
        readConfig.Dispose();
        decryption.Dispose();
        factory.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Read(bytes, clone);
        Assert.Throws<ObjectDisposedException>(() => factory.GetFileEncryptionProperties(connection, config));
        Assert.Throws<ObjectDisposedException>(() => _ = connection.KeyAccessToken);
        Assert.Throws<ObjectDisposedException>(() => _ = readConfig.CacheLifetimeSeconds);
        config.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = config.FooterKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachesClientsAndOnlyDoubleWrappedKeks(bool doubleWrapping)
    {
        var kms = new TestKms();
        var clients = 0;
        using var factory = new CryptoFactory(_ => { ++clients; return kms; });
        using var connection = Connection();
        using var config = Config(doubleWrapping, true, false, 128);
        using var first = factory.GetFileEncryptionProperties(connection, config);
        using var second = factory.GetFileEncryptionProperties(connection, config);
        Assert.Equal(1, clients);
        Assert.NotEqual(first.FooterKey, second.FooterKey);
        Assert.Equal(doubleWrapping ? 1 : 2, kms.WrapCalls);
        using var readConfig = new DecryptionConfiguration();
        using var decryption = factory.GetFileDecryptionProperties(connection, readConfig);
        var firstKey = decryption.KeyRetriever!.GetKey(first.FooterKeyMetadata);
        var secondKey = decryption.KeyRetriever.GetKey(second.FooterKeyMetadata);
        Assert.Equal(first.FooterKey, firstKey);
        Assert.Equal(second.FooterKey, secondKey);
        CryptographicOperations.ZeroMemory(firstKey);
        CryptographicOperations.ZeroMemory(secondKey);
        Assert.Equal(doubleWrapping ? 1 : 2, kms.UnwrapCalls);
        connection.RefreshKeyAccessToken("new-token");
        using var refreshed = factory.GetFileEncryptionProperties(connection, config);
        Assert.Equal(2, clients);
        Assert.Equal(doubleWrapping ? 2 : 3, kms.WrapCalls);
        config.CacheLifetimeSeconds = 0;
        using var noCacheOne = factory.GetFileEncryptionProperties(connection, config);
        using var noCacheTwo = factory.GetFileEncryptionProperties(connection, config);
        Assert.Equal(4, clients);
        Assert.Equal(doubleWrapping ? 4 : 5, kms.WrapCalls);
        readConfig.CacheLifetimeSeconds = 0;
        using var uncached = factory.GetFileDecryptionProperties(connection, readConfig);
        var key = uncached.KeyRetriever!.GetKey(first.FooterKeyMetadata);
        CryptographicOperations.ZeroMemory(key);
        key = uncached.KeyRetriever.GetKey(first.FooterKeyMetadata);
        CryptographicOperations.ZeroMemory(key);
        Assert.Equal(doubleWrapping ? 3 : 4, kms.UnwrapCalls);
        Assert.All(kms.UnwrapResults, returned => Assert.All(returned, b => Assert.Equal(0, b)));
    }

    [Fact]
    public void ExpiredCachesRecreateClientsAndKeks()
    {
        var kms = new TestKms();
        var clients = 0;
        using var factory = new CryptoFactory(_ => { ++clients; return kms; });
        using var connection = Connection();
        using var config = Config(true, true, false, 128);
        config.CacheLifetimeSeconds = 0.25;
        using var first = factory.GetFileEncryptionProperties(connection, config);
        Thread.Sleep(350);
        using var second = factory.GetFileEncryptionProperties(connection, config);
        Assert.Equal(2, clients);
        Assert.Equal(2, kms.WrapCalls);
        Assert.NotEqual(JsonNode.Parse(first.FooterKeyMetadata)!["keyEncryptionKeyID"]!.ToString(),
            JsonNode.Parse(second.FooterKeyMetadata)!["keyEncryptionKeyID"]!.ToString());
    }

    [Fact]
    public void ReadCacheExpiryAndConfigurationIsolationDoNotReuseUnauthorizedKeys()
    {
        var kms = new TestKms();
        var clients = new List<ReadonlyKmsConnectionConfig>();
        using var factory = new CryptoFactory(c => { clients.Add(c); return kms; });
        using var connection = Connection();
        using var config = Config(true, true, false, 128);
        using var encryption = factory.GetFileEncryptionProperties(connection, config);
        using var readConfig = new DecryptionConfiguration { CacheLifetimeSeconds = 0.5 };
        using var decryption = factory.GetFileDecryptionProperties(connection, readConfig);
        var key = decryption.KeyRetriever!.GetKey(encryption.FooterKeyMetadata);
        CryptographicOperations.ZeroMemory(key);
        Thread.Sleep(600);
        key = decryption.KeyRetriever.GetKey(encryption.FooterKeyMetadata);
        CryptographicOperations.ZeroMemory(key);
        Assert.Equal(2, kms.UnwrapCalls);
        connection.KmsInstanceUrl = "https://second-kms";
        using var otherUrl = factory.GetFileEncryptionProperties(connection, config);
        connection.CustomKmsConf = new Dictionary<string, string> { ["tenant"] = "second" };
        using var otherTenant = factory.GetFileEncryptionProperties(connection, config);
        Assert.Equal(3, kms.WrapCalls);
        Assert.Equal(4, clients.Count);
        Assert.Equal("https://second-kms", clients[^1].KmsInstanceUrl);
        Assert.Equal("second", clients[^1].CustomKmsConf["tenant"]);
    }

    [Fact]
    public void MetadataFallbackIsPerFileAndDoesNotMutateTheConnection()
    {
        var kms = new TestKms();
        var seen = new List<string>();
        using var writerFactory = new CryptoFactory(_ => kms);
        using var connection = Connection();
        using var config = Config(true, false, false, 128);
        using var first = writerFactory.GetFileEncryptionProperties(connection, config);
        connection.KmsInstanceId = "second-instance";
        connection.KmsInstanceUrl = "https://second-kms";
        using var second = writerFactory.GetFileEncryptionProperties(connection, config);
        using var factory = new CryptoFactory(c => { seen.Add(c.KmsInstanceId); return kms; });
        using var empty = new KmsConnectionConfig();
        using var readConfig = new DecryptionConfiguration();
        using var decryption = factory.GetFileDecryptionProperties(empty, readConfig);
        using var clone = decryption.DeepClone();
        Assert.NotSame(decryption.KeyRetriever, clone.KeyRetriever);
        Read(Write(first), decryption);
        Read(Write(second), decryption);
        Assert.Equal(new[] { "instance", "second-instance" }, seen);
        Assert.Equal(string.Empty, empty.KmsInstanceId);
    }

    [Fact]
    public void ExistingDecryptionClonesUseRefreshedTokensWithoutChangingCallbackSnapshots()
    {
        var kms = new TestKms();
        var seen = new List<ReadonlyKmsConnectionConfig>();
        using var factory = new CryptoFactory(c => { seen.Add(c); return kms; });
        using var connection = Connection();
        using var config = Config(true, true, false, 128);
        using var encryption = factory.GetFileEncryptionProperties(connection, config);
        using var readConfig = new DecryptionConfiguration();
        using var decryption = factory.GetFileDecryptionProperties(connection, readConfig);
        using var clone = decryption.DeepClone();
        var key = clone.KeyRetriever!.GetKey(encryption.FooterKeyMetadata);
        CryptographicOperations.ZeroMemory(key);
        Assert.Equal(1, kms.UnwrapCalls);
        connection.RefreshKeyAccessToken("refreshed");
        key = clone.KeyRetriever.GetKey(encryption.FooterKeyMetadata);
        CryptographicOperations.ZeroMemory(key);
        Assert.Equal(2, kms.UnwrapCalls);
        Assert.Equal(new[] { "DEFAULT", "refreshed" }, seen.Select(c => c.KeyAccessToken));
        connection.Dispose();
        key = clone.KeyRetriever.GetKey(encryption.FooterKeyMetadata);
        CryptographicOperations.ZeroMemory(key);
        Assert.Equal(2, kms.UnwrapCalls);
    }

    [Fact]
    public void RejectsUnsupportedSettingsAndAmbiguousSelectionsBeforeCallingKms()
    {
        using var config = new EncryptionConfiguration("footer");
        Assert.Throws<NotSupportedException>(() => config.InternalKeyMaterial = false);
        Assert.Throws<NotSupportedException>(() => config.DataKeyLengthBits = 192);
        Assert.Throws<NotSupportedException>(() => config.EncryptionAlgorithm = ParquetCipher.AesGcmCtrV1);
        Assert.Throws<ArgumentOutOfRangeException>(() => config.CacheLifetimeSeconds = double.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => config.CacheLifetimeSeconds = -1);
        using var readConfig = new DecryptionConfiguration();
        Assert.Throws<ArgumentOutOfRangeException>(() => readConfig.CacheLifetimeSeconds = double.PositiveInfinity);
        using var factory = new CryptoFactory(_ => throw new InvalidOperationException("must not call"));
        using var connection = Connection();
        Assert.Throws<ArgumentException>(() => factory.GetFileEncryptionProperties(connection, config));
        config.UniformEncryption = true;
        config.ColumnKeys = Columns();
        Assert.Throws<ArgumentException>(() => factory.GetFileEncryptionProperties(connection, config));
        Assert.Throws<ArgumentException>(() => config.ColumnKeys = new Dictionary<string, IReadOnlyList<string>>
        {
            ["one"] = new[] { "id" }, ["two"] = new[] { "id" }
        });
        Assert.Throws<NotImplementedException>(() =>
            factory.RotateMasterKeys(connection, "path", doubleWrapping: false, cacheLifetimeSeconds: 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsBadMaterialKeysAndAuthentication(bool doubleWrapping)
    {
        var kms = new TestKms();
        using var factory = new CryptoFactory(_ => kms);
        using var connection = Connection();
        using var config = Config(doubleWrapping, true, false, 128);
        using var encryption = factory.GetFileEncryptionProperties(connection, config);
        using var readConfig = new DecryptionConfiguration { CacheLifetimeSeconds = 0 };
        using var decryption = factory.GetFileDecryptionProperties(connection, readConfig);
        var retriever = decryption.KeyRetriever!;
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => retriever.GetKey("not-json"));
        var metadata = JsonNode.Parse(encryption.FooterKeyMetadata)!;
        metadata["internalStorage"] = false;
        Assert.Throws<NotSupportedException>(() => retriever.GetKey(metadata.ToJsonString()));
        metadata["internalStorage"] = true;
        metadata["keyMaterialType"] = "unknown";
        Assert.Throws<NotSupportedException>(() => retriever.GetKey(metadata.ToJsonString()));
        metadata["keyMaterialType"] = "PKMT1";
        Assert.Throws<FormatException>(() => retriever.GetKey(encryption.FooterKeyMetadata.TrimEnd('}') + ",\"internalStorage\":true}"));
        metadata["masterKeyID"] = "missing";
        Assert.Throws<KeyNotFoundException>(() => retriever.GetKey(metadata.ToJsonString()));
        metadata["masterKeyID"] = "footer";
        if (doubleWrapping)
        {
            metadata["keyEncryptionKeyID"] = Convert.ToBase64String(new byte[16]);
            Assert.Throws<AuthenticationTagMismatchException>(() => retriever.GetKey(metadata.ToJsonString()));
        }
        kms.BadKeyLength = true;
        Assert.Throws<ArgumentException>(() => retriever.GetKey(encryption.FooterKeyMetadata));
        var bytes = Write(encryption);
        Assert.Throws<ArgumentException>(() => Read(bytes, decryption));
        kms.BadKeyLength = false;
        kms.WrongKey = true;
        if (doubleWrapping)
            Assert.Throws<AuthenticationTagMismatchException>(() => Read(bytes, decryption));
        else
            Assert.Throws<ParquetException>(() => Read(bytes, decryption));
    }

    [Fact]
    public void KmsExceptionsPropagateAcrossNativeCallbackUnchanged()
    {
        using var connection = Connection();
        using var config = Config(false, true, false, 128);
        var kms = new TestKms();
        using var writerFactory = new CryptoFactory(_ => kms);
        using var encryption = writerFactory.GetFileEncryptionProperties(connection, config);
        var bytes = Write(encryption);
        var failure = new IOException("KMS is unavailable");
        using var readerFactory = new CryptoFactory(_ => throw failure);
        using var readConfig = new DecryptionConfiguration();
        using var decryption = readerFactory.GetFileDecryptionProperties(connection, readConfig);
        Assert.Same(failure, Assert.Throws<IOException>(() => Read(bytes, decryption)));
        using var wrapFactory = new CryptoFactory(_ => new FailingKms(failure));
        Assert.Same(failure, Assert.Throws<IOException>(() => wrapFactory.GetFileEncryptionProperties(connection, config)));
    }

    private static KmsConnectionConfig Connection() =>
        new() { KmsInstanceId = "instance", KmsInstanceUrl = "https://test-kms" };

    private static Dictionary<string, IReadOnlyList<string>> Columns() =>
        new() { ["column"] = new[] { "id" } };

    private static EncryptionConfiguration Config(bool doubleWrapping, bool uniform, bool plaintext, int bits)
    {
        var config = new EncryptionConfiguration("footer")
        {
            DoubleWrapping = doubleWrapping, UniformEncryption = uniform,
            PlaintextFooter = plaintext, DataKeyLengthBits = bits
        };
        if (!uniform) config.ColumnKeys = Columns();
        return config;
    }

    private static byte[] Write(FileEncryptionProperties encryption)
    {
        using var properties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("id"), new Column<string>("label") },
                   null, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "one", "two" });
            writer.Close();
        }
        return stream.ToArray();
    }

    private static byte[] WriteReference(ParquetSharp.FileEncryptionProperties encryption)
    {
        using var properties = new ParquetSharp.WriterPropertiesBuilder().Encryption(encryption).Build();
        using var stream = new MemoryStream();
        using var output = new ParquetSharp.IO.ManagedOutputStream(stream, leaveOpen: true);
        using (var writer = new ParquetSharp.ParquetFileWriter(output,
                   new ParquetSharp.Column[] { new ParquetSharp.Column<int>("id"), new ParquetSharp.Column<string>("label") },
                   null, properties))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "one", "two" });
            writer.Close();
        }
        return stream.ToArray();
    }

    private static void Read(byte[] bytes, FileDecryptionProperties decryption)
    {
        using var properties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(bytes), properties);
        using var group = reader.RowGroup(0);
        using var ids = group.Column(0).LogicalReader<int>();
        using var labels = group.Column(1).LogicalReader<string>();
        Assert.Equal(new[] { 7, 11 }, ids.ReadAll(2));
        Assert.Equal(new[] { "one", "two" }, labels.ReadAll(2));
    }

    private static void ReadReference(byte[] bytes, ParquetSharp.FileDecryptionProperties decryption)
    {
        using var properties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        properties.FileDecryptionProperties = decryption;
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(bytes));
        using var reader = new ParquetSharp.ParquetFileReader(input, properties);
        using var group = reader.RowGroup(0);
        using var ids = group.Column(0).LogicalReader<int>();
        using var labels = group.Column(1).LogicalReader<string>();
        Assert.Equal(new[] { 7, 11 }, ids.ReadAll(2));
        Assert.Equal(new[] { "one", "two" }, labels.ReadAll(2));
    }

    private sealed class TestKms : IKmsClient, Reference.IKmsClient
    {
        public string WrapKey(byte[] keyBytes, string masterKeyIdentifier)
        {
            ++WrapCalls;
            WrapArguments.Add(keyBytes);
            var master = Master(masterKeyIdentifier);
            var nonce = SHA256.HashData(keyBytes.Concat(master).ToArray()).AsSpan(0, 12).ToArray();
            var wrapped = new byte[12 + keyBytes.Length + 16];
            nonce.CopyTo(wrapped, 0);
            using var aes = new AesGcm(master, 16);
            aes.Encrypt(nonce, keyBytes, wrapped.AsSpan(12, keyBytes.Length), wrapped.AsSpan(12 + keyBytes.Length));
            return Convert.ToBase64String(wrapped);
        }

        public byte[] UnwrapKey(string wrappedKey, string masterKeyIdentifier)
        {
            ++UnwrapCalls;
            var master = Master(masterKeyIdentifier);
            if (BadKeyLength) return new byte[24];
            if (WrongKey) return new byte[16];
            var wrapped = Convert.FromBase64String(wrappedKey);
            var key = new byte[wrapped.Length - 28];
            using var aes = new AesGcm(master, 16);
            aes.Decrypt(wrapped.AsSpan(0, 12), wrapped.AsSpan(12, key.Length), wrapped.AsSpan(12 + key.Length), key);
            UnwrapResults.Add(key);
            return key;
        }

        private static byte[] Master(string id)
        {
            if (id != "footer" && id != "column") throw new KeyNotFoundException("Unknown master key.");
            return SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id));
        }

        internal int WrapCalls;
        internal int UnwrapCalls;
        internal bool BadKeyLength;
        internal bool WrongKey;
        internal readonly List<byte[]> WrapArguments = new();
        internal readonly List<byte[]> UnwrapResults = new();
    }

    private sealed class FailingKms : IKmsClient
    {
        internal FailingKms(Exception failure) => _failure = failure;
        public string WrapKey(byte[] keyBytes, string masterKeyIdentifier) => throw _failure;
        public byte[] UnwrapKey(string wrappedKey, string masterKeyIdentifier) => throw _failure;
        private readonly Exception _failure;
    }
}
