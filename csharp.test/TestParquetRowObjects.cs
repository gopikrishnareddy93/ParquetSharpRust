using System;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using ParquetSharpRust.IO;
using ParquetSharpRust.RowOriented;
using Xunit;
using ReferenceFile = ParquetSharp.RowOriented.ParquetFile;

namespace ParquetSharpRust.Test;

[CollectionDefinition("Row expressions", DisableParallelization = true)]
public sealed class RowExpressionCollection { }

[Collection("Row expressions")]
public sealed class TestParquetRowObjects
{
    [Fact]
    public void ClassRowsInteroperateWithParquetSharpInBothDirections()
    {
        WithPath(path =>
        {
            var rows = new[]
            {
                new MutableRow { Id = 7, Name = "seven", Amount = 12.34m },
                new MutableRow { Id = 8, Name = null, Amount = null }
            };
            using (var writer = ParquetFile.CreateRowWriter<MutableRow>(path))
            {
                writer.WriteRow(rows[0]);
                writer.StartNewRowGroup();
                writer.WriteRow(rows[1]);
                writer.Close();
                Assert.Equal("identifier", writer.Schema.Column(0).Name);
                Assert.Equal(29, writer.Schema.Column(2).TypePrecision);
                Assert.Equal(2, writer.Schema.Column(2).TypeScale);
            }
            using (var reader = ReferenceFile.CreateRowReader<ReferenceRow>(path))
            {
                AssertRow(rows[0], Assert.Single(reader.ReadRows(0)));
                AssertRow(rows[1], Assert.Single(reader.ReadRows(1)));
            }
            using (var writer = ReferenceFile.CreateRowWriter<ReferenceRow>(path))
                writer.WriteRows(rows.Select(row => new ReferenceRow
                {
                    Id = row.Id, Name = row.Name, Amount = row.Amount
                }));
            using var rustReader = ParquetFile.CreateRowReader<MutableRow>(path);
            var actual = rustReader.ReadRows();
            Assert.Equal(2, actual.Length);
            for (var index = 0; index < rows.Length; ++index)
            {
                Assert.Equal(rows[index].Id, actual[index].Id);
                Assert.Equal(rows[index].Name, actual[index].Name);
                Assert.Equal(rows[index].Amount, actual[index].Amount);
            }
        });
    }

    [Fact]
    public void MutableStructsAndImmutableClassesAndStructsRoundTrip()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<MutableStruct>(path))
                writer.WriteRows(new[] { new MutableStruct { Id = 4, Label = "four" } });
            using (var reader = ParquetFile.CreateRowReader<MutableStruct>(path))
            {
                var row = Assert.Single(reader.ReadRows());
                Assert.Equal(4, row.Id);
                Assert.Equal("four", row.Label);
            }
            using (var reader = ParquetFile.CreateRowReader<ImmutableRow>(path))
            {
                var row = Assert.Single(reader.ReadRows());
                Assert.Equal(4, row.Id);
                Assert.Equal("four", row.Label);
            }
            using (var reader = ParquetFile.CreateRowReader<ImmutableStruct>(path))
                Assert.Equal(4, Assert.Single(reader.ReadRows()).Id);
            using (var writer = ParquetFile.CreateRowWriter<ImmutableRow>(path))
                writer.WriteRow(new ImmutableRow("five", 5));
            using var finalReader = ParquetFile.CreateRowReader<ImmutableRow>(path);
            Assert.Equal(5, Assert.Single(finalReader.ReadRows()).Id);
        });
    }

    [Fact]
    public void AnnotatedPrivateMembersUseMatchingPrivateConstructor()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<PrivateRow>(path))
                writer.WriteRow(PrivateRow.Create(123));
            using var reader = ParquetFile.CreateRowReader<PrivateRow>(path);
            Assert.Equal(123, Assert.Single(reader.ReadRows()).GetId());
        });
    }

    [Fact]
    public void ExplicitMappingsReorderAndProjectColumns()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<(string, double, int)>(
                       path, new[] { "text", "ignored", "number" }))
                writer.WriteRow(("hello", 2.5, 42));
            using var reader = ParquetFile.CreateRowReader<MappedRow>(path);
            var row = Assert.Single(reader.ReadRows());
            Assert.Equal(42, row.Id);
            Assert.Equal("hello", row.Name);
            using var reference = ReferenceFile.CreateRowReader<ReferenceMappedRow>(path);
            Assert.Equal(42, Assert.Single(reference.ReadRows(0)).Id);
        });
    }

    [Fact]
    public void NamesOverrideMappingsAndColumnsOverrideNamesAndDecimalScale()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<MutableRow>(
                       path, new[] { "id", "label", "price" }))
            {
                writer.WriteRow(new MutableRow { Id = 1, Name = "a", Amount = 1.25m });
                Assert.Equal("id", writer.Schema.Column(0).Name);
                Assert.Equal(2, writer.Schema.Column(2).TypeScale);
            }
            using (var reader = ParquetFile.CreateRowReader<(int, string, decimal?)>(path))
                Assert.Equal((1, "a", (decimal?)1.25m), Assert.Single(reader.ReadRows()));
            using (var writer = ParquetFile.CreateRowWriter<MutableRow>(path, new Column[]
                   {
                       new Column<int>("x"), new Column<string>("y"),
                       new Column<decimal?>("z", LogicalType.Decimal(12, 3))
                   }, Compression.Snappy))
            {
                writer.WriteRow(new MutableRow { Id = 2, Amount = 1.234m });
                Assert.Equal("z", writer.Schema.Column(2).Name);
                Assert.Equal(3, writer.Schema.Column(2).TypeScale);
            }
            using var reference = ReferenceFile.CreateRowReader<Tuple<int, string?, decimal?>>(path);
            Assert.Equal(1.234m, Assert.Single(reference.ReadRows(0)).Item3);
        });
    }

    [Fact]
    public void ExplicitColumnsBypassMissingOrInapplicableDecimalAnnotations()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<UnannotatedDecimal>(path,
                       new Column[] { new Column<decimal>("value", LogicalType.Decimal(12, 2)) },
                       Compression.Snappy))
                writer.WriteRow(new UnannotatedDecimal { Value = 1.23m });
            using (var reader = ParquetFile.CreateRowReader<UnannotatedDecimal>(path))
                Assert.Equal(1.23m, Assert.Single(reader.ReadRows()).Value);
            using var invalidAnnotation = ParquetFile.CreateRowWriter<InvalidScaleType>(path,
                new Column[] { new Column<int>("id") }, Compression.Snappy);
            invalidAnnotation.WriteRow(new InvalidScaleType { Id = 1 });
        });
    }

    [Fact]
    public void HooksReceiveExecutableExpressionsUsedForMemberAccessAndConstruction()
    {
        WithPath(path =>
        {
            Expression<Func<MutableStruct, object?[]>>? writeExpression = null;
            Expression<Func<Array[], int, MutableStruct>>? readExpression = null;
            ParquetFile.OnWriteExpressionCreated = expression =>
                writeExpression = Assert.IsType<Expression<Func<MutableStruct, object?[]>>>(expression, exactMatch: false);
            ParquetFile.OnReadExpressionCreated = expression =>
                readExpression = Assert.IsType<Expression<Func<Array[], int, MutableStruct>>>(expression, exactMatch: false);
            try
            {
                var row = new MutableStruct { Id = 17, Label = "seventeen" };
                using (var writer = ParquetFile.CreateRowWriter<MutableStruct>(path))
                    writer.WriteRow(row);
                using var reader = ParquetFile.CreateRowReader<MutableStruct>(path);
                Assert.Equal(17, Assert.Single(reader.ReadRows()).Id);
                Assert.NotNull(writeExpression);
                Assert.NotNull(readExpression);
                Assert.Equal(new object?[] { 17, "seventeen" }, writeExpression.Compile()(row));
                var fromExpression = readExpression.Compile()(
                    new Array[] { new[] { 17 }, new[] { "seventeen" } }, 0);
                Assert.Equal(row.Id, fromExpression.Id);
                Assert.Equal(row.Label, fromExpression.Label);
            }
            finally
            {
                ParquetFile.OnReadExpressionCreated = null;
                ParquetFile.OnWriteExpressionCreated = null;
            }
        });
    }

    [Fact]
    public void HookFailuresPropagateWithoutCreatingOutput()
    {
        using var output = new MemoryStream();
        using var stream = new OutputStream(output, leaveOpen: true);
        ParquetFile.OnWriteExpressionCreated = _ => throw new ApplicationException("hook failed");
        try
        {
            Assert.Equal("hook failed", Assert.Throws<ApplicationException>(() =>
                ParquetFile.CreateRowWriter<MutableStruct>(stream)).Message);
            Assert.Equal(0, output.Length);
        }
        finally
        {
            ParquetFile.OnWriteExpressionCreated = null;
        }
    }

    [Fact]
    public void ReadHookFailuresLeaveBorrowedFileOpen()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<MutableStruct>(path))
                writer.WriteRow(new MutableStruct { Id = 1 });
            using var file = new ParquetFileReader(path);
            ParquetFile.OnReadExpressionCreated = _ => throw new ApplicationException("read hook failed");
            try
            {
                Assert.Throws<ApplicationException>(() => new ParquetRowReader<MutableStruct>(file, leaveOpen: true));
                Assert.Equal(1, file.FileMetaData.NumRows);
            }
            finally
            {
                ParquetFile.OnReadExpressionCreated = null;
            }
        });
    }

    [Fact]
    public void InvalidShapesAndAnnotationsFailBeforeOutputIsCreated()
    {
        RejectWriter<IndexedRow, NotSupportedException>();
        RejectWriter<NestedRow, NotSupportedException>();
        RejectWriter<WriteOnlyRow, NotSupportedException>();
        RejectWriter<EmptyRow, NotSupportedException>();
        RejectWriter<UnannotatedDecimal, ArgumentException>();
        RejectWriter<InvalidScaleType, ArgumentException>();
        RejectWriter<InvalidScale, ArgumentOutOfRangeException>();
        RejectWriter<EmptyMapping, ArgumentException>();
    }

    [Fact]
    public void InvalidReadMappingsAndReadonlyShapesAreRejected()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<(int, string)>(path, new[] { "number", "text" }))
                writer.WriteRow((1, "one"));
            Assert.Throws<ArgumentException>(() => ParquetFile.CreateRowReader<PartialMapping>(path));
            Assert.Throws<ArgumentException>(() => ParquetFile.CreateRowReader<DuplicateMapping>(path));
            Assert.Throws<ArgumentException>(() => ParquetFile.CreateRowReader<MissingMapping>(path));
            Assert.Throws<NotSupportedException>(() => ParquetFile.CreateRowReader<ReadonlyWithoutConstructor>(path));
            Assert.Throws<NotSupportedException>(() => ParquetFile.CreateRowReader<WrongConstructor>(path));
            Assert.Throws<NotSupportedException>(() => ParquetFile.CreateRowReader<WrongTypes>(path));
            Assert.Throws<NotSupportedException>(() => ParquetFile.CreateRowReader<AmbiguousConstructor>(path));
        });
    }

    [Fact]
    public void InheritedMembersAndMixedFieldsUseDeterministicReferenceOrder()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<DerivedRow>(path))
            {
                writer.WriteRow(new DerivedRow { Id = 9, Label = "nine", Value = 2.5 });
                Assert.Equal(new[] { "Id", "Value", "Label" },
                    Enumerable.Range(0, writer.Schema.NumColumns).Select(index => writer.Schema.Column(index).Name));
            }
            using var reader = ParquetFile.CreateRowReader<DerivedRow>(path);
            var row = Assert.Single(reader.ReadRows());
            Assert.Equal(9, row.Id);
            Assert.Equal("nine", row.Label);
            Assert.Equal(2.5, row.Value);
        });
    }

    [Fact]
    public void StreamAndWriterPropertiesFactoriesInferMembers()
    {
        using var output = new MemoryStream();
        using var stream = new OutputStream(output, leaveOpen: true);
        using var properties = new WriterPropertiesBuilder().Build();
        using (var writer = ParquetFile.CreateRowWriter<MutableStruct>(stream, properties))
        {
            writer.WriteRow(new MutableStruct { Id = 5, Label = "five" });
            writer.Close();
        }
        using var file = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var reader = new ParquetRowReader<MutableStruct>(file, leaveOpen: true);
        Assert.Equal(5, Assert.Single(reader.ReadRows()).Id);
    }

    [Fact]
    public void NullRowsAreRejectedAndConstructorFailuresPropagate()
    {
        WithPath(path =>
        {
            using (var writer = ParquetFile.CreateRowWriter<MutableRow>(path))
            {
                Assert.Throws<ArgumentException>(() => writer.WriteRow(null!));
                Assert.Throws<ArgumentException>(() => writer.WriteRows(new[] { new MutableRow(), null! }));
                writer.WriteRow(new MutableRow { Id = 6 });
            }
            using (var reader = ParquetFile.CreateRowReader<MutableRow>(path))
                Assert.Single(reader.ReadRows());
            using (var writer = ParquetFile.CreateRowWriter<MutableStruct>(path))
                writer.WriteRow(new MutableStruct { Id = 6 });
            using var throwingReader = ParquetFile.CreateRowReader<ThrowingConstructor>(path);
            Assert.Equal("constructor failed",
                Assert.Throws<ApplicationException>(() => throwingReader.ReadRows()).Message);
        });
    }

    [Fact]
    public void ExplicitInvalidColumnsAndNamesFailBeforeOutput()
    {
        using var output = new MemoryStream();
        using var stream = new OutputStream(output, leaveOpen: true);
        Assert.Throws<ArgumentException>(() =>
            ParquetFile.CreateRowWriter<MutableStruct>(stream, new[] { "only_one" }));
        Assert.Throws<ArgumentNullException>(() =>
            ParquetFile.CreateRowWriter<MutableStruct>(stream, new[] { "id", null! }));
        Assert.Throws<InvalidCastException>(() => ParquetFile.CreateRowWriter<MutableStruct>(stream,
            new Column[] { new Column<string>("id"), new Column<string>("label") }));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void DuplicateColumnNamesAreRejectedBeforeCreatingOutput()
    {
        using var output = new MemoryStream();
        using var stream = new OutputStream(output, leaveOpen: true);
        Assert.Throws<ArgumentException>(() =>
            ParquetFile.CreateRowWriter<(int, int)>(stream, new[] { "number", "number" }));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void GetterExceptionsPropagateAndFailTheWriter()
    {
        WithPath(path =>
        {
            using var writer = ParquetFile.CreateRowWriter<ThrowingGetter>(path);
            writer.WriteRow(new ThrowingGetter());
            Assert.Equal("getter failed", Assert.Throws<ApplicationException>(() => writer.Close()).Message);
            Assert.Throws<InvalidOperationException>(() => writer.WriteRow(new ThrowingGetter()));
        });
    }

    private static void RejectWriter<TRow, TException>() where TException : Exception
    {
        using var output = new MemoryStream();
        using var stream = new OutputStream(output, leaveOpen: true);
        Assert.Throws<TException>(() => ParquetFile.CreateRowWriter<TRow>(stream));
        Assert.Equal(0, output.Length);
    }

    private static void WithPath(Action<string> action)
    {
        var path = Path.GetTempFileName();
        try { action(path); }
        finally { File.Delete(path); }
    }

    private static void AssertRow(MutableRow expected, ReferenceRow actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Amount, actual.Amount);
    }

    public sealed class MutableRow
    {
        [MapToColumn("identifier")] public int Id { get; set; }
        [MapToColumn("label")] public string? Name { get; set; }
        [MapToColumn("price"), ParquetDecimalScale(2)] public decimal? Amount { get; set; }
    }

    public sealed class ReferenceRow
    {
        [ParquetSharp.RowOriented.MapToColumn("identifier")] public int Id { get; set; }
        [ParquetSharp.RowOriented.MapToColumn("label")] public string? Name { get; set; }
        [ParquetSharp.RowOriented.MapToColumn("price"), ParquetSharp.RowOriented.ParquetDecimalScale(2)]
        public decimal? Amount { get; set; }
    }

    public struct MutableStruct
    {
        public int Id;
        public string? Label { get; set; }
    }

    public sealed class ImmutableRow
    {
        public ImmutableRow(string? label, int id) { Id = id; Label = label; }
        public int Id { get; }
        public string? Label { get; }
    }

    public readonly struct ImmutableStruct
    {
        public ImmutableStruct(int id, string? label) { Id = id; Label = label; }
        public readonly int Id;
        public string? Label { get; }
    }

    public sealed class PrivateRow
    {
        private PrivateRow(int id) { Id = id; }
        [MapToColumn("number")] private int Id { get; }
        public static PrivateRow Create(int id) => new(id);
        public int GetId() => Id;
    }

    public sealed class MappedRow
    {
        [MapToColumn("number")] public int Id { get; set; }
        [MapToColumn("text")] public string? Name { get; set; }
    }

    public sealed class ReferenceMappedRow
    {
        [ParquetSharp.RowOriented.MapToColumn("number")] public int Id { get; set; }
        [ParquetSharp.RowOriented.MapToColumn("text")] public string? Name { get; set; }
    }

    public sealed class IndexedRow { public int this[int index] => index; }
    public sealed class NestedRow { public MutableRow? Child { get; set; } }
    public sealed class WriteOnlyRow { [MapToColumn("x")] public int Value { set { } } }
    public sealed class EmptyRow { }
    public sealed class UnannotatedDecimal { public decimal Value { get; set; } }
    public sealed class InvalidScaleType { [ParquetDecimalScale(2)] public int Id { get; set; } }
    public sealed class InvalidScale { [ParquetDecimalScale(30)] public decimal Value { get; set; } }
    public sealed class EmptyMapping { [MapToColumn("")] public int Id { get; set; } }
    public sealed class PartialMapping
    {
        [MapToColumn("number")] public int Id { get; set; }
        public string? Label { get; set; }
    }
    public sealed class DuplicateMapping
    {
        [MapToColumn("number")] public int Id { get; set; }
        [MapToColumn("number")] public string? Label { get; set; }
    }
    public sealed class MissingMapping { [MapToColumn("absent")] public int Id { get; set; } }
    public sealed class ReadonlyWithoutConstructor
    {
        public int Id { get; }
        public string? Label { get; }
    }
    public sealed class WrongConstructor
    {
        public WrongConstructor(int other, string text) { Id = other; Label = text; }
        public int Id { get; }
        public string? Label { get; }
    }
    public sealed class WrongTypes
    {
        public string? Id { get; set; }
        public string? Label { get; set; }
    }
    public sealed class AmbiguousConstructor
    {
        public AmbiguousConstructor(int id, string? label) { Id = id; Label = label; }
        public AmbiguousConstructor(string? label, int id) { Id = id; Label = label; }
        public int Id { get; }
        public string? Label { get; }
    }
    public class BaseRow { public int Id; }
    public sealed class DerivedRow : BaseRow
    {
        public string? Label { get; set; }
        public double Value;
    }
    public sealed class ThrowingConstructor
    {
        public ThrowingConstructor(int id, string? label) => throw new ApplicationException("constructor failed");
        public int Id { get; }
        public string? Label { get; }
    }
    public sealed class ThrowingGetter { public int Id => throw new ApplicationException("getter failed"); }
}
