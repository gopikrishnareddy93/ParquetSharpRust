using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ParquetSharpRust.Encryption;

public sealed class EncryptionConfiguration : IDisposable
{
    public EncryptionConfiguration(string footerKey) => FooterKey = footerKey;

    public string FooterKey
    {
        get => _state.Get(_footerKey);
        set => _state.Set(ref _footerKey, Configuration.Text(value));
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> ColumnKeys
    {
        get => _state.Get(_columns);
        set
        {
            _state.Check();
            if (value == null) throw new ArgumentNullException(nameof(value));
            var copy = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in value)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) throw new ArgumentException("Master key IDs must not be empty.", nameof(value));
                Configuration.Text(pair.Key);
                if (pair.Value == null || pair.Value.Count == 0)
                    throw new ArgumentException("Each master key must select at least one column.", nameof(value));
                var columns = new string[pair.Value.Count];
                for (var i = 0; i < columns.Length; ++i)
                {
                    columns[i] = EncryptionUtilities.ValidatePath(pair.Value[i]);
                    if (!paths.Add(columns[i])) throw new ArgumentException("Duplicate encrypted column path.", nameof(value));
                }
                copy.Add(pair.Key, Array.AsReadOnly(columns));
            }
            _columns = new ReadOnlyDictionary<string, IReadOnlyList<string>>(copy);
        }
    }

    public bool UniformEncryption
    {
        get => _state.Get(_uniform);
        set => _state.Set(ref _uniform, value);
    }

    public ParquetCipher EncryptionAlgorithm
    {
        get => _state.Get(_algorithm);
        set
        {
            _state.Check();
            if (value != ParquetCipher.AesGcmV1) throw new NotSupportedException("Only AES-GCM V1 encryption is supported.");
            _algorithm = value;
        }
    }

    public bool PlaintextFooter
    {
        get => _state.Get(_plaintext);
        set => _state.Set(ref _plaintext, value);
    }

    public bool DoubleWrapping
    {
        get => _state.Get(_doubleWrapping);
        set => _state.Set(ref _doubleWrapping, value);
    }

    public double CacheLifetimeSeconds
    {
        get => _state.Get(_lifetime);
        set => _state.Set(ref _lifetime, Configuration.Lifetime(value));
    }

    public bool InternalKeyMaterial
    {
        get => _state.Get(true);
        set
        {
            _state.Check();
            if (!value) throw new NotSupportedException("External key material and master key rotation are not supported.");
        }
    }

    public int DataKeyLengthBits
    {
        get => _state.Get(_bits);
        set
        {
            _state.Check();
            if (value != 128 && value != 256)
                throw new NotSupportedException("The encryption backend supports only 128-bit and 256-bit data keys.");
            _bits = value;
        }
    }

    public void Dispose() => _state.Dispose();

    private readonly Configuration _state = new();
    private string _footerKey = string.Empty;
    private IReadOnlyDictionary<string, IReadOnlyList<string>> _columns =
        new ReadOnlyDictionary<string, IReadOnlyList<string>>(new Dictionary<string, IReadOnlyList<string>>());
    private bool _uniform;
    private ParquetCipher _algorithm = ParquetCipher.AesGcmV1;
    private bool _plaintext;
    private bool _doubleWrapping = true;
    private double _lifetime = 600;
    private int _bits = 128;
}
