namespace ParquetSharpRust;

public readonly record struct PageEncodingStats(PageType PageType, Encoding Encoding, int Count);
