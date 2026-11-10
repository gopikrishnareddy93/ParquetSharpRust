namespace ParquetSharpRust;

public interface IColumnWriterVisitor<out TReturn>
{
    TReturn OnColumnWriter<TValue>(ColumnWriter<TValue> columnWriter);
}
