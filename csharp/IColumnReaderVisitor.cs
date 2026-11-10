namespace ParquetSharpRust;

public interface IColumnReaderVisitor<TReturn>
{
    TReturn OnColumnReader<TValue>(ColumnReader<TValue> columnReader);
}

