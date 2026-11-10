using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ParquetSharpRust.Encryption;

public sealed class ReadonlyKmsConnectionConfig
{
    internal ReadonlyKmsConnectionConfig(string id, string url, string token,
        IReadOnlyDictionary<string, string> custom)
    {
        KmsInstanceId = id;
        KmsInstanceUrl = url;
        KeyAccessToken = token;
        CustomKmsConf = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(custom));
    }

    public string KmsInstanceId { get; }
    public string KmsInstanceUrl { get; }
    public string KeyAccessToken { get; }
    public IReadOnlyDictionary<string, string> CustomKmsConf { get; }

    internal ReadonlyKmsConnectionConfig WithInstance(string id, string url) =>
        new(id, url, KeyAccessToken, CustomKmsConf);

    internal ReadonlyKmsConnectionConfig WithToken(string token) =>
        new(KmsInstanceId, KmsInstanceUrl, token, CustomKmsConf);
}
