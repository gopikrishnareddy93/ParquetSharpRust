namespace ParquetSharpRust;

public interface ILogicalColumnReaderVisitor<out TReturn>
{
    TReturn OnLogicalColumnReader<TValue>(LogicalColumnReader<TValue> columnReader);
}
