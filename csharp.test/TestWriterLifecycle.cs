using System;
using System.IO;
using ParquetSharpRust;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestWriterLifecycle
{
    [Fact]
    public void ReferenceColumnCloseAndProgressPropertiesAreCharacterized()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var file = new ParquetSharp.ParquetFileWriter(
                path, new ParquetSharp.Column[] { new ParquetSharp.Column<int>("first"), new ParquetSharp.Column<int>("second") });
            var group = file.AppendRowGroup();
            Assert.Equal(-1, group.CurrentColumn);
            Assert.Equal(2, group.NumColumns);
            Assert.Equal(0, group.NumRows);
            Assert.False(group.Buffered);

            var column = group.NextColumn();
            Assert.Equal(0, group.CurrentColumn);
            column.LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
            Assert.Equal(3, column.RowWritten);
            Assert.Equal(3, group.NumRows);
            var bytesWritten = column.Close();
            Assert.True(bytesWritten > 0);
            Assert.NotEqual(column.RowWritten, bytesWritten);
            Assert.Equal(bytesWritten, column.Close());
            Assert.Equal(3, column.RowWritten);
            Assert.Equal(3, group.NumRows);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReferenceRowGroupCloseIsIdempotentAndAllowsProgression()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var file = new ParquetSharp.ParquetFileWriter(
                path, new ParquetSharp.Column[] { new ParquetSharp.Column<int>("first"), new ParquetSharp.Column<int>("second") });
            var group = file.AppendRowGroup();
            var first = group.NextColumn();
            first.LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
            var second = group.NextColumn();
            Assert.Equal(1, group.CurrentColumn);
            Assert.Throws<ParquetSharp.ParquetException>(() => group.NumRows);
            second.LogicalWriter<int>().WriteBatch(new[] { 4, 5, 6 });
            Assert.Equal(3, group.NumRows);

            group.Close();
            group.Close();
            using var next = file.AppendRowGroup();
            Assert.Equal(-1, next.CurrentColumn);
            Assert.Equal(0, next.NumRows);
            next.NextColumn().LogicalWriter<int>().WriteBatch(Array.Empty<int>());
            next.NextColumn().LogicalWriter<int>().WriteBatch(Array.Empty<int>());
            file.Close();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ExplicitColumnAndRowGroupCloseRoundTripAndKeepRowCountMismatchRecoverable()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var file = new ParquetFileWriter(
                path, new Column[] { new Column<int>("first"), new Column<int?>("second") }))
            {
                var group = file.AppendRowGroup();
                Assert.Equal(-1, group.CurrentColumn);
                Assert.Equal(2, group.NumColumns);
                Assert.Equal(0, group.NumRows);
                Assert.False(group.Buffered);

                var first = group.NextColumn();
                first.LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
                Assert.Equal(3, first.RowWritten);
                Assert.Equal(3, group.NumRows);
                var bytesWritten = first.Close();
                Assert.True(bytesWritten > 0);
                Assert.NotEqual(first.RowWritten, bytesWritten);
                Assert.Equal(bytesWritten, first.Close());

                var second = group.NextColumn();
                Assert.Equal(1, group.CurrentColumn);
                Assert.Throws<InvalidOperationException>(() => group.NumRows);
                second.LogicalWriter<int?>().WriteBatch(new int?[] { 4, null, 6 });
                Assert.Equal(3, second.RowWritten);
                Assert.Equal(3, group.NumRows);
                var secondBytes = second.Close();
                Assert.True(secondBytes > 0);
                Assert.NotEqual(second.RowWritten, secondBytes);

                group.Close();
                group.Close();
                Assert.Throws<InvalidOperationException>(() => group.NextColumn());
                using var emptyGroup = file.AppendRowGroup();
                emptyGroup.NextColumn().LogicalWriter<int>().WriteBatch(Array.Empty<int>());
                emptyGroup.NextColumn().LogicalWriter<int?>().WriteBatch(Array.Empty<int?>());
                file.Close();
                file.Close();
            }

            using var reader = new ParquetSharp.ParquetFileReader(path);
            Assert.Equal(2, reader.FileMetaData.NumRowGroups);
            Assert.Equal(3, reader.FileMetaData.NumRows);
            using (var group = reader.RowGroup(0))
            {
                using var first = group.Column(0).LogicalReader<int>();
                using var second = group.Column(1).LogicalReader<int?>();
                Assert.Equal(new[] { 1, 2, 3 }, first.ReadAll(3));
                Assert.Equal(new int?[] { 4, null, 6 }, second.ReadAll(3));
            }
            using (var group = reader.RowGroup(1))
            {
                using var first = group.Column(0).LogicalReader<int>();
                using var second = group.Column(1).LogicalReader<int?>();
                Assert.Empty(first.ReadAll(0));
                Assert.Empty(second.ReadAll(0));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
