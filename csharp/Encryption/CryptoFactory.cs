using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace ParquetSharpRust.Encryption;

public sealed class CryptoFactory : IDisposable
{
    public delegate IKmsClient KmsClientFactory(ReadonlyKmsConnectionConfig config);

    public CryptoFactory(KmsClientFactory kmsClientFactory) =>
        _toolkit = new Toolkit(kmsClientFactory ?? throw new ArgumentNullException(nameof(kmsClientFactory)));

    public FileEncryptionProperties GetFileEncryptionProperties(KmsConnectionConfig connectionConfig,
        EncryptionConfiguration encryptionConfig, string? filePath = null)
    {
        Check();
        if (connectionConfig == null) throw new ArgumentNullException(nameof(connectionConfig));
        if (encryptionConfig == null) throw new ArgumentNullException(nameof(encryptionConfig));
        var config = connectionConfig.Snapshot();
        config = config.WithInstance(
            config.KmsInstanceId.Length == 0 ? "DEFAULT" : config.KmsInstanceId,
            config.KmsInstanceUrl.Length == 0 ? "DEFAULT" : config.KmsInstanceUrl);
        var footerMaster = encryptionConfig.FooterKey;
        if (string.IsNullOrWhiteSpace(footerMaster)) throw new ArgumentException("A footer master key ID is required.", nameof(encryptionConfig));
        var columns = encryptionConfig.ColumnKeys;
        if (encryptionConfig.UniformEncryption == (columns.Count != 0))
            throw new ArgumentException("Select either uniform encryption or explicit column keys.", nameof(encryptionConfig));
        var lifetime = encryptionConfig.CacheLifetimeSeconds;
        var doubleWrapping = encryptionConfig.DoubleWrapping;
        var bits = encryptionConfig.DataKeyLengthBits;
        var footer = RandomNumberGenerator.GetBytes(bits / 8);
        var columnProperties = new List<ColumnEncryptionProperties>();
        try
        {
            using var builder = new FileEncryptionPropertiesBuilder(footer);
            builder.Algorithm(encryptionConfig.EncryptionAlgorithm)
                .FooterKeyMetadata(_toolkit.Wrap(config, lifetime, doubleWrapping, footerMaster, footer, true));
            if (encryptionConfig.PlaintextFooter) builder.SetPlaintextFooter();
            foreach (var pair in columns)
            {
                foreach (var path in pair.Value)
                {
                    var key = RandomNumberGenerator.GetBytes(bits / 8);
                    try
                    {
                        using var column = new ColumnEncryptionPropertiesBuilder(path);
                        columnProperties.Add(column.Key(key).KeyMetadata(
                            _toolkit.Wrap(config, lifetime, doubleWrapping, pair.Key, key, false)).Build());
                    }
                    finally { EncryptionUtilities.Clear(key); }
                }
            }
            if (columnProperties.Count != 0) builder.EncryptedColumns(columnProperties.ToArray());
            return builder.Build();
        }
        finally
        {
            EncryptionUtilities.Clear(footer);
            foreach (var column in columnProperties) column.Dispose();
        }
    }

    public FileDecryptionProperties GetFileDecryptionProperties(KmsConnectionConfig connectionConfig,
        DecryptionConfiguration decryptionConfig, string? filePath = null)
    {
        Check();
        if (connectionConfig == null) throw new ArgumentNullException(nameof(connectionConfig));
        if (decryptionConfig == null) throw new ArgumentNullException(nameof(decryptionConfig));
        using var builder = new FileDecryptionPropertiesBuilder();
        return builder.KeyRetriever(new MaterialRetriever(_toolkit, connectionConfig.Snapshot(),
            connectionConfig.Token, decryptionConfig.CacheLifetimeSeconds)).Build();
    }

    public void RotateMasterKeys(KmsConnectionConfig connectionConfig, string parquetFilePath,
        bool doubleWrapping, double cacheLifetimeSeconds = 600) => throw new NotImplementedException();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _toolkit.DisableCaching();
    }

    private void Check()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(CryptoFactory));
    }

    private sealed class MaterialRetriever : DecryptionKeyRetriever
    {
        internal MaterialRetriever(Toolkit toolkit, ReadonlyKmsConnectionConfig config, AccessToken token, double lifetime)
        {
            _toolkit = toolkit;
            _connection = config;
            _config = config;
            _token = token;
            _lifetime = lifetime;
        }

        internal override bool ReturnsOwnedKeys => true;
        internal override DecryptionKeyRetriever CloneForFile() => new MaterialRetriever(_toolkit, _connection, _token, _lifetime);

        public override byte[] GetKey(string keyMetadata)
        {
            lock (_gate)
            {
                _config = _config.WithToken(_token.Value);
                using var document = JsonDocument.Parse(keyMetadata);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new FormatException("Key metadata must be an object.");
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in root.EnumerateObject())
                    if (!names.Add(property.Name)) throw new FormatException("Duplicate key metadata field.");
                if (Text(root, "keyMaterialType") != "PKMT1") throw new NotSupportedException("Unsupported key material type.");
                if (!root.GetProperty("internalStorage").GetBoolean())
                    throw new NotSupportedException("External key material is not supported.");
                var footer = root.GetProperty("isFooterKey").GetBoolean();
                if (footer)
                {
                    var id = Text(root, "kmsInstanceID");
                    var url = Text(root, "kmsInstanceURL");
                    _config = _config.WithInstance(
                        _connection.KmsInstanceId.Length == 0 ? id : _connection.KmsInstanceId,
                        _connection.KmsInstanceUrl.Length == 0 ? url : _connection.KmsInstanceUrl);
                }
                if (_config.KmsInstanceId.Length == 0 || _config.KmsInstanceUrl.Length == 0)
                    throw new InvalidOperationException("KMS instance ID and URL are missing from configuration and footer key material.");
                var master = Text(root, "masterKeyID");
                var wrapped = Text(root, "wrappedDEK");
                if (!root.GetProperty("doubleWrapping").GetBoolean())
                    return _toolkit.Unwrap(_config, _lifetime, master, wrapped);
                var encodedId = Text(root, "keyEncryptionKeyID");
                var idBytes = Convert.FromBase64String(encodedId);
                if (idBytes.Length != 16) throw new FormatException("Key encryption key IDs must contain 16 bytes.");
                var kek = _toolkit.ReadKek(_config, _lifetime, master, Text(root, "wrappedKEK"), encodedId);
                try { return Decrypt(wrapped, kek, idBytes); }
                finally { EncryptionUtilities.Clear(kek); }
            }
        }

        private readonly Toolkit _toolkit;
        private readonly ReadonlyKmsConnectionConfig _connection;
        private readonly AccessToken _token;
        private ReadonlyKmsConnectionConfig _config;
        private readonly double _lifetime;
        private readonly object _gate = new();
    }

    private sealed class Toolkit
    {
        internal Toolkit(KmsClientFactory factory) => _factory = factory;

        internal string Wrap(ReadonlyKmsConnectionConfig config, double lifetime, bool doubleWrapping,
            string master, byte[] key, bool footer)
        {
            lock (_gate)
            {
                Expire();
                var client = Client(config, lifetime);
                string? wrappedDek = null;
                string? kekId = null;
                string? wrappedKek = null;
                if (!doubleWrapping)
                    wrappedDek = WrapKey(client, key, master);
                else
                {
                    var cacheKey = (Identity(config), master, string.Empty);
                    var cached = Get(_writeKeys, cacheKey, lifetime);
                    var kek = cached ?? new Kek(RandomNumberGenerator.GetBytes(16),
                        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)), string.Empty, lifetime);
                    try
                    {
                        if (cached == null)
                        {
                            kek.Wrapped = WrapKey(client, kek.Bytes, master);
                            if (Cache(lifetime)) _writeKeys.Add(cacheKey, kek);
                        }
                        wrappedDek = Encrypt(key, kek.Bytes, Convert.FromBase64String(kek.Id));
                        kekId = kek.Id;
                        wrappedKek = kek.Wrapped;
                    }
                    finally
                    {
                        if (cached == null && (!_writeKeys.TryGetValue(cacheKey, out var stored) || !ReferenceEquals(stored, kek)))
                            kek.Clear();
                    }
                }
                var material = new KmsKeyMaterialDto
                {
                    IsFooterKey = footer,
                    MasterKeyId = master,
                    DoubleWrapping = doubleWrapping,
                    KmsInstanceId = footer ? config.KmsInstanceId : null,
                    KmsInstanceUrl = footer ? config.KmsInstanceUrl : null,
                    WrappedDek = wrappedDek,
                    KeyEncryptionKeyId = kekId,
                    WrappedKek = wrappedKek
                };
                return JsonSerializer.Serialize(material, ParquetJsonSerializerContext.Compact.KmsKeyMaterialDto);
            }
        }

        internal byte[] Unwrap(ReadonlyKmsConnectionConfig config, double lifetime, string master, string wrapped)
        {
            lock (_gate)
            {
                Expire();
                return UnwrapKey(Client(config, lifetime), wrapped, master);
            }
        }

        internal byte[] ReadKek(ReadonlyKmsConnectionConfig config, double lifetime, string master, string wrapped, string id)
        {
            lock (_gate)
            {
                Expire();
                var cacheKey = (Identity(config), master, id + ":" + wrapped);
                var entry = Get(_readKeys, cacheKey, lifetime);
                if (entry != null) return (byte[])entry.Bytes.Clone();
                var key = UnwrapKey(Client(config, lifetime), wrapped, master);
                try
                {
                    if (Cache(lifetime))
                        _readKeys.Add(cacheKey, new Kek((byte[])key.Clone(), id, wrapped, lifetime));
                    return key;
                }
                catch
                {
                    EncryptionUtilities.Clear(key);
                    throw;
                }
            }
        }

        internal void DisableCaching()
        {
            lock (_gate)
            {
                _caching = false;
                foreach (var key in _writeKeys.Values.Concat(_readKeys.Values)) key.Clear();
                _writeKeys.Clear();
                _readKeys.Clear();
                _clients.Clear();
            }
        }

        private bool Cache(double lifetime) => _caching && lifetime > 0;

        private IKmsClient Client(ReadonlyKmsConnectionConfig config, double lifetime)
        {
            var id = Identity(config);
            if (_clients.TryGetValue(id, out var entry))
            {
                if (!entry.Expired(lifetime)) return entry.Client;
                _clients.Remove(id);
            }
            var client = _factory(config) ?? throw new InvalidOperationException("The KMS factory returned no client.");
            if (Cache(lifetime)) _clients.Add(id, new ClientEntry(client, lifetime));
            return client;
        }

        private static Kek? Get(Dictionary<(string, string, string), Kek> cache,
            (string, string, string) key, double lifetime)
        {
            if (!cache.TryGetValue(key, out var entry)) return null;
            if (!entry.Expired(lifetime)) return entry;
            entry.Clear();
            cache.Remove(key);
            return null;
        }

        private void Expire()
        {
            foreach (var cache in new[] { _writeKeys, _readKeys })
                foreach (var pair in cache.Where(pair => pair.Value.Expired(double.MaxValue)).ToArray())
                {
                    pair.Value.Clear();
                    cache.Remove(pair.Key);
                }
            foreach (var pair in _clients.Where(pair => pair.Value.Expired(double.MaxValue)).ToArray())
                _clients.Remove(pair.Key);
        }

        private static string Identity(ReadonlyKmsConnectionConfig config) =>
            JsonSerializer.Serialize(
                new KmsIdentityDto
                {
                    KmsInstanceId = config.KmsInstanceId,
                    KmsInstanceUrl = config.KmsInstanceUrl,
                    KeyAccessToken = config.KeyAccessToken,
                    Custom = config.CustomKmsConf.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray()
                },
                ParquetJsonSerializerContext.Compact.KmsIdentityDto);

        private static string WrapKey(IKmsClient client, byte[] key, string master)
        {
            var copy = (byte[])key.Clone();
            try
            {
                var wrapped = client.WrapKey(copy, master);
                if (string.IsNullOrEmpty(wrapped)) throw new InvalidOperationException("The KMS returned an empty wrapped key.");
                return EncryptionUtilities.ValidateMetadata(wrapped);
            }
            finally { EncryptionUtilities.Clear(copy); }
        }

        private static byte[] UnwrapKey(IKmsClient client, string wrapped, string master)
        {
            var returned = client.UnwrapKey(wrapped, master);
            try { return EncryptionUtilities.CopyKey(returned); }
            finally { EncryptionUtilities.Clear(returned); }
        }

        ~Toolkit() => DisableCaching();

        private readonly KmsClientFactory _factory;
        private readonly object _gate = new();
        private readonly Dictionary<string, ClientEntry> _clients = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, string, string), Kek> _writeKeys = new();
        private readonly Dictionary<(string, string, string), Kek> _readKeys = new();
        private bool _caching = true;
    }

    private class CacheEntry
    {
        internal CacheEntry(double lifetime) => _lifetime = lifetime;
        internal bool Expired(double requestedLifetime) =>
            Stopwatch.GetElapsedTime(_created).TotalSeconds >= Math.Min(_lifetime, requestedLifetime);
        private readonly long _created = Stopwatch.GetTimestamp();
        private readonly double _lifetime;
    }

    private sealed class ClientEntry : CacheEntry
    {
        internal ClientEntry(IKmsClient client, double lifetime) : base(lifetime) => Client = client;
        internal IKmsClient Client { get; }
    }

    private sealed class Kek : CacheEntry
    {
        internal Kek(byte[] bytes, string id, string wrapped, double lifetime) : base(lifetime)
        {
            Bytes = bytes;
            Id = id;
            Wrapped = wrapped;
        }
        internal byte[] Bytes { get; }
        internal string Id { get; }
        internal string Wrapped { get; set; }
        internal void Clear() => EncryptionUtilities.Clear(Bytes);
    }

    private static string Text(JsonElement root, string field)
    {
        var value = root.GetProperty(field).GetString();
        if (string.IsNullOrEmpty(value)) throw new FormatException("Missing or empty key material field: " + field);
        return value;
    }

    private static string Encrypt(byte[] key, byte[] kek, byte[] aad)
    {
        var buffer = new byte[12 + key.Length + 16];
        RandomNumberGenerator.Fill(buffer.AsSpan(0, 12));
        using var aes = new AesGcm(kek, 16);
        aes.Encrypt(buffer.AsSpan(0, 12), key, buffer.AsSpan(12, key.Length), buffer.AsSpan(12 + key.Length), aad);
        return Convert.ToBase64String(buffer);
    }

    private static byte[] Decrypt(string wrapped, byte[] kek, byte[] aad)
    {
        var buffer = Convert.FromBase64String(wrapped);
        if (buffer.Length != 12 + 16 + 16 && buffer.Length != 12 + 32 + 16)
            throw new FormatException("Wrapped data keys must contain a nonce, a 128/256-bit ciphertext, and a tag.");
        var key = new byte[buffer.Length - 28];
        try
        {
            using var aes = new AesGcm(kek, 16);
            aes.Decrypt(buffer.AsSpan(0, 12), buffer.AsSpan(12, key.Length), buffer.AsSpan(12 + key.Length), key, aad);
            return key;
        }
        catch
        {
            EncryptionUtilities.Clear(key);
            throw;
        }
    }

    private readonly Toolkit _toolkit;
    private bool _disposed;
}
