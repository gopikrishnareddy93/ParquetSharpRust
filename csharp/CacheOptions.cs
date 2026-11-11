namespace ParquetSharpRust;

public struct CacheOptions
{
    public CacheOptions(long hole_size_limit, long range_size_limit, bool lazy, long prefetch_limit = 0)
    {
        this.hole_size_limit = hole_size_limit;
        this.range_size_limit = range_size_limit;
        this.lazy = lazy;
        this.prefetch_limit = prefetch_limit;
    }

    public long hole_size_limit;
    public long range_size_limit;
    public bool lazy;
    public long prefetch_limit;
}
