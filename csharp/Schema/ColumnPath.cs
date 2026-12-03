using System;
using System.Text;

namespace ParquetSharpRust.Schema;

public sealed class ColumnPath : IDisposable
{
    public ColumnPath(string dotString)
    {
        Validate(dotString, nameof(dotString));
        if (dotString.Length == 0) _parts = Array.Empty<string>();
        else
        {
            var parts = dotString.Split('.');
            if (dotString.EndsWith(".", StringComparison.Ordinal)) Array.Resize(ref parts, parts.Length - 1);
            _parts = parts;
        }
    }

    public ColumnPath(string[] dotVector)
    {
        if (dotVector == null) throw new ArgumentNullException(nameof(dotVector));
        _parts = (string[])dotVector.Clone();
        foreach (var part in _parts) Validate(part, nameof(dotVector));
    }

    public ColumnPath(params ReadOnlySpan<string> dotVector)
    {
        _parts = dotVector.ToArray();
        foreach (var part in _parts) Validate(part, nameof(dotVector));
    }

    public ColumnPath(Node node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        using var path = node.Path;
        _parts = path.ToDotVector();
    }

    public string ToDotString() => string.Join(".", Parts);
    public string[] ToDotVector() => (string[])Parts.Clone();
    public override string ToString() => ToDotString();

    public ColumnPath Extend(string nodeName)
    {
        var parts = Parts;
        Validate(nodeName, nameof(nodeName));
        var extended = new string[parts.Length + 1];
        Array.Copy(parts, extended, parts.Length);
        extended[parts.Length] = nodeName;
        return new ColumnPath(extended);
    }

    public void Dispose() => _parts = null;

    internal static string Validate(string value, string parameterName)
    {
        if (value == null) throw new ArgumentNullException(parameterName);
        if (value.IndexOf('\0') >= 0) throw new ArgumentException("Paths cannot contain NUL characters.", parameterName);
        _ = new UTF8Encoding(false, true).GetByteCount(value);
        return value;
    }

    private string[] Parts => _parts ?? throw new ObjectDisposedException(nameof(ColumnPath));
    private string[]? _parts;
}
