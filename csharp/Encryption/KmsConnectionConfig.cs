using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ParquetSharpRust.Encryption;

public sealed class KmsConnectionConfig : IDisposable
{
    public string KmsInstanceId
    {
        get => _state.Get(_id);
        set => _state.Set(ref _id, Configuration.Text(value));
    }

    public string KmsInstanceUrl
    {
        get => _state.Get(_url);
        set => _state.Set(ref _url, Configuration.Text(value));
    }

    public string KeyAccessToken
    {
        get => _state.Get(_token.Value);
        set
        {
            _state.Check();
            _token.Value = Configuration.Text(value);
        }
    }

    public IReadOnlyDictionary<string, string> CustomKmsConf
    {
        get => _state.Get(_custom);
        set
        {
            _state.Check();
            if (value == null) throw new ArgumentNullException(nameof(value));
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in value)
                copy.Add(Configuration.Text(pair.Key), Configuration.Text(pair.Value));
            _custom = new ReadOnlyDictionary<string, string>(copy);
        }
    }

    public void RefreshKeyAccessToken(string newToken) => KeyAccessToken = newToken;

    internal ReadonlyKmsConnectionConfig Snapshot()
    {
        _state.Check();
        return new ReadonlyKmsConnectionConfig(_id, _url, _token.Value, _custom);
    }

    internal AccessToken Token
    {
        get { _state.Check(); return _token; }
    }

    public void Dispose()
    {
        _state.Dispose();
        _custom = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
    }

    private readonly Configuration _state = new();
    private string _id = string.Empty;
    private string _url = string.Empty;
    private readonly AccessToken _token = new();
    private IReadOnlyDictionary<string, string> _custom =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
}

internal sealed class AccessToken
{
    internal string Value
    {
        get => System.Threading.Volatile.Read(ref _value);
        set => System.Threading.Volatile.Write(ref _value, value);
    }

    private string _value = "DEFAULT";
}
