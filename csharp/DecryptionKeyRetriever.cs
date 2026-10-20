namespace ParquetSharpRust;

public abstract class DecryptionKeyRetriever
{
    public abstract byte[] GetKey(string keyMetadata);
    internal virtual bool ReturnsOwnedKeys => false;
    internal virtual DecryptionKeyRetriever CloneForFile() => this;
}
