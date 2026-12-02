using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

[Collection("Managed memory pool")]
public sealed class TestBloomFilter
{
    [Fact]
    public void WriterPropertiesAndDefaultsConfigureBloomFilterSettings()
    {
        try
        {
            using var defaults = WriterProperties.GetDefaultWriterProperties();
            using var idPath = new ColumnPath("id");
            using var otherPath = new ColumnPath("other");
            Assert.False(defaults.DefaultBloomFilterEnabled);
            Assert.False(defaults.BloomFilterEnabled(idPath));
            Assert.False(defaults.BloomFilterEnabled("id"));
            Assert.Equal(0.05, defaults.DefaultBloomFilterFpp);
            Assert.Equal(0.05, defaults.BloomFilterFpp(idPath));
            Assert.Equal(0.05, defaults.BloomFilterFpp("id"));
            Assert.Null(defaults.DefaultBloomFilterNdv);
            Assert.Equal((ulong)defaults.MaxRowGroupLength, defaults.BloomFilterNdv(idPath));
            Assert.Equal((ulong)defaults.MaxRowGroupLength, defaults.BloomFilterNdv("id"));

            using var builder = new WriterPropertiesBuilder()
                .EnableBloomFilter()
                .BloomFilterFpp(0.01)
                .BloomFilterNdv(500UL)
                .DisableBloomFilter("other")
                .BloomFilterFpp(idPath, 0.02)
                .BloomFilterNdv("id", 1000L);
            using var properties = builder.Build();

            // Mutating builder after Build() does not affect snapshot.
            builder.DisableBloomFilter().EnableBloomFilter("other").DisableBloomFilter("id");

            Assert.True(properties.DefaultBloomFilterEnabled);
            Assert.Equal(0.01, properties.DefaultBloomFilterFpp);
            Assert.Equal(500UL, properties.DefaultBloomFilterNdv);
            Assert.True(properties.BloomFilterEnabled(idPath));
            Assert.True(properties.BloomFilterEnabled("id"));
            Assert.Equal(0.02, properties.BloomFilterFpp(idPath));
            Assert.Equal(1000UL, properties.BloomFilterNdv(idPath));
            Assert.False(properties.BloomFilterEnabled(otherPath));
            Assert.False(properties.BloomFilterEnabled("other"));
            Assert.Equal(0.01, properties.BloomFilterFpp(otherPath));
            Assert.Equal(500UL, properties.BloomFilterNdv(otherPath));

            DefaultWriterProperties.EnableBloomFilter = true;
            DefaultWriterProperties.BloomFilterFpp = 0.025;
            DefaultWriterProperties.BloomFilterNdv = 2048;

            using var fromDefaults = new WriterPropertiesBuilder().Build();
            Assert.True(fromDefaults.DefaultBloomFilterEnabled);
            Assert.Equal(0.025, fromDefaults.DefaultBloomFilterFpp);
            Assert.Equal(2048UL, fromDefaults.DefaultBloomFilterNdv);
        }
        finally
        {
            DefaultWriterProperties.EnableBloomFilter = null;
            DefaultWriterProperties.BloomFilterFpp = null;
            DefaultWriterProperties.BloomFilterNdv = null;
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.05)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void InvalidBloomFilterFppThrowsArgumentOutOfRangeException(double invalidFpp)
    {
        using var builder = new WriterPropertiesBuilder();
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterFpp(invalidFpp));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterFpp("id", invalidFpp));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterFpp(new ColumnPath("id"), invalidFpp));
    }

    [Fact]
    public void InvalidBloomFilterNdvAndArgumentsThrowExpectedExceptions()
    {
        using var builder = new WriterPropertiesBuilder();
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv(0UL));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv(0L));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv(-10L));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv("id", 0UL));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv("id", 0L));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv("id", -1L));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv(new ColumnPath("id"), 0UL));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BloomFilterNdv(new ColumnPath("id"), -5L));
        Assert.Throws<ArgumentNullException>(() => builder.EnableBloomFilter((ColumnPath)null!));
        Assert.Throws<ArgumentNullException>(() => builder.DisableBloomFilter((ColumnPath)null!));
        Assert.Throws<ArgumentNullException>(() => builder.BloomFilterFpp((ColumnPath)null!, 0.05));
        Assert.Throws<ArgumentNullException>(() => builder.BloomFilterNdv((ColumnPath)null!, 10UL));
    }

    [Fact]
    public void AllPhysicalTypesWriteMetadataAndProbeCorrectly()
    {
        var fixedBytes0 = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var fixedBytes1 = new byte[] { 0x0A, 0x0B, 0x0C, 0x0D };
        var fixedBytesAbsent = new byte[] { 0xFF, 0xEE, 0xDD, 0xCC };
        var int96Val0 = new Int96(11, 22, 2450000);
        var int96Val1 = new Int96(33, 44, 2450001);
        var int96Absent = new Int96(99, 88, 2459999);

        using var properties = new WriterPropertiesBuilder()
            .BloomFilterFpp(0.001)
            .BloomFilterNdv(128UL)
            .DisableBloomFilter("unfiltered")
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<int>("int32_col"),
                new Column<uint>("uint32_col"),
                new Column<long>("int64_col"),
                new Column<ulong>("uint64_col"),
                new Column<float>("float_col"),
                new Column<double>("double_col"),
                new Column<string>("string_col"),
                new Column<byte[]>("bytes_col"),
                new Column(typeof(byte[]), "fixed_col", LogicalType.None(), length: 4),
                new Column<Int96>("int96_col"),
                new Column<int>("unfiltered")
            },
            logicalTypeFactory: null,
            properties,
            leaveOpen: true))
        {
            using var rowGroup = writer.AppendRowGroup();
            rowGroup.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 10, 20, -30 });
            rowGroup.NextColumn().LogicalWriter<uint>().WriteBatch(new uint[] { 100u, 200u, 3_000_000_000u });
            rowGroup.NextColumn().LogicalWriter<long>().WriteBatch(new[] { 1000L, -2000L, 3000L });
            rowGroup.NextColumn().LogicalWriter<ulong>().WriteBatch(new ulong[] { 10000UL, 20000UL, 9_000_000_000_000_000_000UL });
            rowGroup.NextColumn().LogicalWriter<float>().WriteBatch(new[] { 1.5f, -2.25f, 3.75f });
            rowGroup.NextColumn().LogicalWriter<double>().WriteBatch(new[] { 10.125, -20.5, 30.875 });
            rowGroup.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "alpha", "beta", "gamma_with_more_than_32_bytes_to_hash_properly" });
            rowGroup.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { new byte[] { 1, 2, 3 }, new byte[] { 4, 5, 6, 7 }, Array.Empty<byte>() });
            rowGroup.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { fixedBytes0, fixedBytes1, fixedBytes0 });
            rowGroup.NextColumn().LogicalWriter<Int96>().WriteBatch(new[] { int96Val0, int96Val1, int96Val0 });
            rowGroup.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        using var rg = reader.RowGroup(0);

        for (var col = 0; col < 10; ++col)
        {
            using var meta = rg.MetaData.GetColumnChunkMetaData(col);
            Assert.NotNull(meta.BloomFilterOffset);
            Assert.True(meta.BloomFilterOffset.Value > 0);
            Assert.NotNull(meta.BloomFilterLength);
            Assert.True(meta.BloomFilterLength.Value > 0);
        }

        using (var unfilteredMeta = rg.MetaData.GetColumnChunkMetaData(10))
        {
            Assert.Null(unfilteredMeta.BloomFilterOffset);
            Assert.Null(unfilteredMeta.BloomFilterLength);
            Assert.Null(rg.GetBloomFilter(10));
        }

        using (var bfInt = rg.GetBloomFilter(0)!)
        {
            Assert.NotNull(bfInt);
            Assert.True(bfInt.ByteSize >= 32);
            Assert.Equal(bfInt.ByteSize / 32, bfInt.BlockCount);
            Assert.Equal(bfInt.ByteSize, bfInt.GetBitsetBytes().Length);
            Assert.True(bfInt.Contains(10));
            Assert.True(bfInt.Contains(-30));
            Assert.True(bfInt.Contains<int>(20));
            Assert.True(bfInt.FindHash(bfInt.ComputeHash(10)));
            Assert.True(bfInt.FindHash(BloomFilter.HashBytes(20)));
            Assert.False(bfInt.Contains(99999));
            Assert.False(bfInt.FindHash(bfInt.ComputeHash(99999)));
        }

        using (var bfUInt = rg.GetBloomFilter(1)!)
        {
            Assert.True(bfUInt.Contains(3_000_000_000u));
            Assert.True(bfUInt.Contains<uint>(100u));
            Assert.True(bfUInt.FindHash(bfUInt.ComputeHash(200u)));
            Assert.False(bfUInt.Contains(99999u));
        }

        using (var bfLong = rg.GetBloomFilter(2)!)
        {
            Assert.True(bfLong.Contains(-2000L));
            Assert.True(bfLong.Contains<long>(3000L));
            Assert.True(bfLong.FindHash(bfLong.ComputeHash(1000L)));
            Assert.False(bfLong.Contains(888888L));
        }

        using (var bfULong = rg.GetBloomFilter(3)!)
        {
            Assert.True(bfULong.Contains(9_000_000_000_000_000_000UL));
            Assert.True(bfULong.Contains<ulong>(10000UL));
            Assert.True(bfULong.FindHash(bfULong.ComputeHash(20000UL)));
            Assert.False(bfULong.Contains(777777UL));
        }

        using (var bfFloat = rg.GetBloomFilter(4)!)
        {
            Assert.True(bfFloat.Contains(1.5f));
            Assert.True(bfFloat.Contains<float>(-2.25f));
            Assert.True(bfFloat.FindHash(bfFloat.ComputeHash(3.75f)));
            Assert.False(bfFloat.Contains(42.5f));
        }

        using (var bfDouble = rg.GetBloomFilter(5)!)
        {
            Assert.True(bfDouble.Contains(10.125));
            Assert.True(bfDouble.Contains<double>(-20.5));
            Assert.True(bfDouble.FindHash(bfDouble.ComputeHash(30.875)));
            Assert.False(bfDouble.Contains(99.99));
        }

        using (var bfString = rg.GetBloomFilter(6)!)
        {
            Assert.True(bfString.Contains("alpha"));
            Assert.True(bfString.Contains<string>("gamma_with_more_than_32_bytes_to_hash_properly"));
            Assert.True(bfString.FindHash(bfString.ComputeHash("beta")));
            Assert.False(bfString.Contains("missing_string"));
        }

        using (var bfBytes = rg.GetBloomFilter(7)!)
        {
            var present = new byte[] { 4, 5, 6, 7 };
            var absent = new byte[] { 9, 9, 9 };
            Assert.True(bfBytes.Contains(present));
            Assert.True(bfBytes.Contains(Array.Empty<byte>()));
            Assert.True(bfBytes.Contains(present.AsSpan()));
            Assert.False(bfBytes.Contains(absent));

            var handlePresent = GCHandle.Alloc(present, GCHandleType.Pinned);
            var handleAbsent = GCHandle.Alloc(absent, GCHandleType.Pinned);
            try
            {
                var baPresent = new ByteArray(handlePresent.AddrOfPinnedObject(), present.Length);
                var baAbsent = new ByteArray(handleAbsent.AddrOfPinnedObject(), absent.Length);
                Assert.True(bfBytes.Contains(baPresent));
                Assert.True(bfBytes.Contains<ByteArray>(baPresent));
                Assert.True(bfBytes.FindHash(bfBytes.ComputeHash(baPresent)));
                Assert.False(bfBytes.Contains(baAbsent));
            }
            finally
            {
                handlePresent.Free();
                handleAbsent.Free();
            }
        }

        using (var bfFixed = rg.GetBloomFilter(8)!)
        {
            var handle0 = GCHandle.Alloc(fixedBytes0, GCHandleType.Pinned);
            var handleAbsent = GCHandle.Alloc(fixedBytesAbsent, GCHandleType.Pinned);
            try
            {
                var flba0 = new FixedLenByteArray(handle0.AddrOfPinnedObject());
                var flbaAbsent = new FixedLenByteArray(handleAbsent.AddrOfPinnedObject());
                Assert.True(bfFixed.Contains(flba0));
                Assert.True(bfFixed.Contains<FixedLenByteArray>(flba0));
                Assert.True(bfFixed.Contains(flba0, 4));
                Assert.True(bfFixed.FindHash(bfFixed.ComputeHash(flba0)));
                Assert.True(bfFixed.FindHash(bfFixed.ComputeHash(flba0, 4)));
                Assert.False(bfFixed.Contains(flbaAbsent));
                Assert.False(bfFixed.Contains(flbaAbsent, 4));
            }
            finally
            {
                handle0.Free();
                handleAbsent.Free();
            }
        }

        using (var bfInt96 = rg.GetBloomFilter(9)!)
        {
            Assert.True(bfInt96.Contains(int96Val0));
            Assert.True(bfInt96.Contains<Int96>(int96Val1));
            Assert.True(bfInt96.FindHash(bfInt96.ComputeHash(int96Val0)));
            Assert.False(bfInt96.Contains(int96Absent));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => rg.GetBloomFilter(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rg.GetBloomFilter(11));

        var disposedFilter = rg.GetBloomFilter(0)!;
        disposedFilter.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = disposedFilter.ByteSize);
        Assert.Throws<ObjectDisposedException>(() => disposedFilter.Contains(10));
        Assert.Throws<ObjectDisposedException>(() => disposedFilter.FindHash(0));
    }

    [Fact]
    public void EncryptedParquetFileSupportsBloomFilterInspectionAndProbing()
    {
        var footerKey = System.Text.Encoding.ASCII.GetBytes("0123456789abcdef");
        var columnKey = System.Text.Encoding.ASCII.GetBytes("fedcba9876543210");

        using var encryption = new FileEncryptionPropertiesBuilder(footerKey)
            .EncryptedColumns(new[] { new ColumnEncryptionPropertiesBuilder("secret").Key(columnKey).Build() })
            .Build();

        // parquet 60.2.0+ rejects enabling Bloom filters on encrypted columns (since encrypted Bloom
        // filters are not yet implemented upstream and must not be written in plaintext).
        using (var encryptedBloomProps = new WriterPropertiesBuilder()
            .Encryption(encryption)
            .EnableBloomFilter("secret")
            .Build())
        using (var rejectedStream = new MemoryStream())
        {
            var ex = Assert.Throws<ParquetException>(() => new ParquetFileWriter(
                rejectedStream,
                new Column[]
                {
                    new Column<string>("secret"),
                    new Column<string>("plain")
                },
                logicalTypeFactory: null,
                encryptedBloomProps,
                leaveOpen: true));
            Assert.Contains("Encryption is not currently supported with bloom filters", ex.Message);
        }

        // Bloom filters on unencrypted columns inside an encrypted file (with an encrypted footer)
        // are written, inspected, and probed normally.
        using var writerProps = new WriterPropertiesBuilder()
            .Encryption(encryption)
            .EnableBloomFilter("plain")
            .BloomFilterFpp("plain", 0.001)
            .BloomFilterNdv("plain", 64UL)
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<string>("secret"),
                new Column<string>("plain")
            },
            logicalTypeFactory: null,
            writerProps,
            leaveOpen: true))
        {
            using var rowGroup = writer.AppendRowGroup();
            rowGroup.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "classified-alpha", "classified-beta" });
            rowGroup.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "public-alpha", "public-beta" });
            writer.Close();
        }

        using var decryption = new FileDecryptionPropertiesBuilder()
            .FooterKey(footerKey)
            .ColumnKeys(new[] { new ColumnDecryptionPropertiesBuilder("secret").Key(columnKey).Build() })
            .Build();
        using var readerProps = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), readerProps);
        using var rg = reader.RowGroup(0);

        using var secretMeta = rg.MetaData.GetColumnChunkMetaData(0);
        Assert.Null(secretMeta.BloomFilterOffset);
        Assert.Null(secretMeta.BloomFilterLength);
        Assert.Null(rg.GetBloomFilter(0));

        using var plainMeta = rg.MetaData.GetColumnChunkMetaData(1);
        Assert.NotNull(plainMeta.BloomFilterOffset);
        Assert.NotNull(plainMeta.BloomFilterLength);

        using var bf = rg.GetBloomFilter(1)!;
        Assert.NotNull(bf);
        Assert.True(bf.Contains("public-alpha"));
        Assert.True(bf.Contains("public-beta"));
        Assert.False(bf.Contains("unclassified"));
    }
}
