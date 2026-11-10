namespace ParquetSharpRust;

public interface ILogicalColumnWriterVisitor<out TReturn>
{
    TReturn OnLogicalColumnWriter<TValue>(LogicalColumnWriter<TValue> columnWriter);
}
