using System;

namespace ParquetSharpRust;

public sealed class ParquetException : Exception
{
    public ParquetException(string message) : base(message)
    {
    }

    public ParquetException(string type, string message) : base($"{type} (message: '{message}')")
    {
    }
}
