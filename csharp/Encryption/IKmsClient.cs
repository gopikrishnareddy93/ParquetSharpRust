namespace ParquetSharpRust.Encryption;

public interface IKmsClient
{
    /// <summary>The input is a temporary copy and is erased when this call returns.</summary>
    string WrapKey(byte[] keyBytes, string masterKeyIdentifier);
    /// <summary>Returns a newly allocated key, transferring ownership to the caller for erasure.</summary>
    byte[] UnwrapKey(string wrappedKey, string masterKeyIdentifier);
}
