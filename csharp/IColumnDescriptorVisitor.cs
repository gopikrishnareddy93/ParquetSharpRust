namespace ParquetSharpRust;

public interface IColumnDescriptorVisitor<TReturn>
{
    TReturn OnColumnDescriptor<TPhysical, TLogical, TElement>();
}
