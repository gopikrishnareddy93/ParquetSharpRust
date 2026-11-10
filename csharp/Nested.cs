namespace ParquetSharpRust;

public struct Nested<T>
{
    public Nested(T value)
    {
        Value = value;
    }

    public readonly T Value;
}
