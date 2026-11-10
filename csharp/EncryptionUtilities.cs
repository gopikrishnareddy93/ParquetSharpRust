using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

internal static class EncryptionUtilities
{
    internal static readonly UTF8Encoding Utf8 = new(false, true);

    internal static byte[] CopyKey(byte[] key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (key.Length != 16 && key.Length != 32)
            throw new ArgumentException("AES-GCM keys must contain 16 or 32 bytes.", nameof(key));
        return (byte[])key.Clone();
    }

    internal static string ValidatePath(string path)
    {
        ColumnPath.Validate(path, nameof(path));
        if (path.Length == 0) throw new ArgumentException("A column path must not be empty.", nameof(path));
        return path;
    }

    internal static string ValidateMetadata(string metadata)
    {
        if (metadata == null) throw new ArgumentNullException(nameof(metadata));
        _ = Utf8.GetByteCount(metadata);
        return metadata;
    }

    internal static T[] CloneColumns<T>(T[] columns, Func<T, string> path, Func<T, T> clone)
        where T : class, IDisposable
    {
        if (columns == null) throw new ArgumentNullException(nameof(columns));
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in columns)
        {
            if (column == null) throw new ArgumentException("Column properties must not be null.", nameof(columns));
            if (!paths.Add(path(column)))
                throw new ArgumentException("Duplicate encryption column path.", nameof(columns));
        }
        var result = new T[columns.Length];
        try
        {
            for (var i = 0; i < columns.Length; ++i) result[i] = clone(columns[i]);
            return result;
        }
        catch
        {
            foreach (var column in result) column?.Dispose();
            throw;
        }
    }

    internal static void Clear(byte[]? key)
    {
        if (key != null) CryptographicOperations.ZeroMemory(key);
    }
}
