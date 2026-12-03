using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using ParquetSharpRust.IO;

namespace ParquetSharpRust.RowOriented;

[RequiresDynamicCode("ParquetFile row-oriented APIs compile expression trees at runtime.")]
public static class ParquetFile
{
    public static Action<Expression>? OnReadExpressionCreated;
    public static Action<Expression>? OnWriteExpressionCreated;

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(RandomAccessFile randomAccessFile) =>
        CreateRowReader<TTuple>(randomAccessFile, ReaderProperties.GetDefaultReaderProperties());

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        RandomAccessFile randomAccessFile,
        LogicalTypeFactory logicalTypeFactory,
        LogicalReadConverterFactory logicalReadConverterFactory) =>
        CreateRowReader<TTuple>(
            randomAccessFile, ReaderProperties.GetDefaultReaderProperties(),
            logicalTypeFactory, logicalReadConverterFactory);

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        RandomAccessFile randomAccessFile,
        ReaderProperties readerProperties) =>
        CreateRowReader<TTuple>(
            randomAccessFile, readerProperties,
            LogicalTypeFactory.Default, LogicalReadConverterFactory.Default);

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        RandomAccessFile randomAccessFile,
        ReaderProperties readerProperties,
        LogicalTypeFactory logicalTypeFactory,
        LogicalReadConverterFactory logicalReadConverterFactory)
    {
        if (randomAccessFile == null) throw new ArgumentNullException(nameof(randomAccessFile));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (logicalReadConverterFactory == null) throw new ArgumentNullException(nameof(logicalReadConverterFactory));
        TupleRowSchema.ValidateLogicalTypeFactory(logicalTypeFactory);
        var reader = new ParquetFileReader(randomAccessFile, readerProperties)
        {
            LogicalTypeFactory = logicalTypeFactory,
            LogicalReadConverterFactory = logicalReadConverterFactory
        };
        return WrapRowReader<TTuple>(reader);
    }

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(string path) =>
        CreateRowReader<TTuple>(path, ReaderProperties.GetDefaultReaderProperties());

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        LogicalTypeFactory logicalTypeFactory,
        LogicalReadConverterFactory logicalReadConverterFactory) =>
        CreateRowReader<TTuple>(
            path, ReaderProperties.GetDefaultReaderProperties(),
            logicalTypeFactory, logicalReadConverterFactory);

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        ReaderProperties readerProperties) =>
        CreateRowReader<TTuple>(
            path, readerProperties,
            LogicalTypeFactory.Default, LogicalReadConverterFactory.Default);

    public static ParquetRowReader<TTuple> CreateRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        ReaderProperties readerProperties,
        LogicalTypeFactory logicalTypeFactory,
        LogicalReadConverterFactory logicalReadConverterFactory)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (logicalReadConverterFactory == null) throw new ArgumentNullException(nameof(logicalReadConverterFactory));
        TupleRowSchema.ValidateLogicalTypeFactory(logicalTypeFactory);
        var reader = new ParquetFileReader(path, readerProperties)
        {
            LogicalTypeFactory = logicalTypeFactory,
            LogicalReadConverterFactory = logicalReadConverterFactory
        };
        return WrapRowReader<TTuple>(reader);
    }

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        Column[] columns,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithCompression<TTuple>(
            outputStream, columns, null, null, compression, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        Column[] columns,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
    {
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (logicalWriteConverterFactory == null) throw new ArgumentNullException(nameof(logicalWriteConverterFactory));
        return CreateRowWriterWithCompression<TTuple>(
            outputStream, columns, logicalTypeFactory, logicalWriteConverterFactory,
            compression, keyValueMetadata);
    }

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        string[]? columnNames = null,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriter<TTuple>(
            outputStream, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames),
            logicalTypeFactory, logicalWriteConverterFactory, compression, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        WriterProperties writerProperties,
        Column[] columns,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            outputStream, columns, writerProperties, logicalTypeFactory,
            logicalWriteConverterFactory, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        WriterProperties writerProperties,
        Column[] columns,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            outputStream, columns, writerProperties,
            LogicalTypeFactory.Default, LogicalWriteConverterFactory.Default, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        WriterProperties writerProperties,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        string[]? columnNames = null,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            outputStream, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames),
            writerProperties, logicalTypeFactory, logicalWriteConverterFactory, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        WriterProperties writerProperties,
        string[]? columnNames = null,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            outputStream, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames), writerProperties,
            LogicalTypeFactory.Default,
            LogicalWriteConverterFactory.Default, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        string[]? columnNames = null,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriter<TTuple>(
            outputStream, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames),
            compression, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        Column[] columns,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithCompression<TTuple>(path, columns, null, null, compression, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        Column[] columns,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
    {
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (logicalWriteConverterFactory == null) throw new ArgumentNullException(nameof(logicalWriteConverterFactory));
        return CreateRowWriterWithCompression<TTuple>(
            path, columns, logicalTypeFactory, logicalWriteConverterFactory,
            compression, keyValueMetadata);
    }

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        string[]? columnNames = null,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriter<TTuple>(
            path, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames),
            logicalTypeFactory, logicalWriteConverterFactory, compression, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        WriterProperties writerProperties,
        Column[] columns,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            path, columns, writerProperties, logicalTypeFactory,
            logicalWriteConverterFactory, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        WriterProperties writerProperties,
        Column[] columns,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            path, columns, writerProperties,
            LogicalTypeFactory.Default, LogicalWriteConverterFactory.Default, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        WriterProperties writerProperties,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        string[]? columnNames = null,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            path, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames),
            writerProperties, logicalTypeFactory, logicalWriteConverterFactory, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        WriterProperties writerProperties,
        string[]? columnNames = null,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriterWithProperties<TTuple>(
            path, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames), writerProperties,
            LogicalTypeFactory.Default,
            LogicalWriteConverterFactory.Default, keyValueMetadata);

    public static ParquetRowWriter<TTuple> CreateRowWriter<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        string[]? columnNames = null,
        Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null) =>
        CreateRowWriter<TTuple>(
            path, TupleRowSchema.CreateColumns(typeof(TTuple), columnNames),
            compression, keyValueMetadata);

    private static ParquetRowWriter<TTuple> CreateRowWriterWithCompression<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        Column[] columns,
        LogicalTypeFactory? logicalTypeFactory,
        LogicalWriteConverterFactory? logicalWriteConverterFactory,
        Compression compression,
        IReadOnlyDictionary<string, string>? keyValueMetadata)
    {
        if (outputStream == null) throw new ArgumentNullException(nameof(outputStream));
        if (logicalTypeFactory != null) TupleRowSchema.ValidateLogicalTypeFactory(logicalTypeFactory);
        var getValues = ValidateTupleColumns<TTuple>(columns);
        var writer = new ParquetFileWriter(
            outputStream, columns, logicalTypeFactory, compression, keyValueMetadata);
        if (logicalWriteConverterFactory != null)
            writer.LogicalWriteConverterFactory = logicalWriteConverterFactory;
        return new ParquetRowWriter<TTuple>(writer, getValues);
    }

    private static ParquetRowWriter<TTuple> CreateRowWriterWithProperties<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        OutputStream outputStream,
        Column[] columns,
        WriterProperties writerProperties,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        IReadOnlyDictionary<string, string>? keyValueMetadata)
    {
        if (outputStream == null) throw new ArgumentNullException(nameof(outputStream));
        if (writerProperties == null) throw new ArgumentNullException(nameof(writerProperties));
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (logicalWriteConverterFactory == null) throw new ArgumentNullException(nameof(logicalWriteConverterFactory));
        TupleRowSchema.ValidateLogicalTypeFactory(logicalTypeFactory);
        var getValues = ValidateTupleColumns<TTuple>(columns);
        var writer = new ParquetFileWriter(
            outputStream, columns, logicalTypeFactory, writerProperties, keyValueMetadata)
        {
            LogicalWriteConverterFactory = logicalWriteConverterFactory
        };
        return new ParquetRowWriter<TTuple>(writer, getValues);
    }

    private static ParquetRowWriter<TTuple> CreateRowWriterWithCompression<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        Column[] columns,
        LogicalTypeFactory? logicalTypeFactory,
        LogicalWriteConverterFactory? logicalWriteConverterFactory,
        Compression compression,
        IReadOnlyDictionary<string, string>? keyValueMetadata)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (logicalTypeFactory != null) TupleRowSchema.ValidateLogicalTypeFactory(logicalTypeFactory);
        var getValues = ValidateTupleColumns<TTuple>(columns);
        var writer = new ParquetFileWriter(path, columns, logicalTypeFactory, compression, keyValueMetadata);
        if (logicalWriteConverterFactory != null)
            writer.LogicalWriteConverterFactory = logicalWriteConverterFactory;
        return new ParquetRowWriter<TTuple>(writer, getValues);
    }

    private static ParquetRowWriter<TTuple> CreateRowWriterWithProperties<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(
        string path,
        Column[] columns,
        WriterProperties writerProperties,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        IReadOnlyDictionary<string, string>? keyValueMetadata)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (writerProperties == null) throw new ArgumentNullException(nameof(writerProperties));
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (logicalWriteConverterFactory == null) throw new ArgumentNullException(nameof(logicalWriteConverterFactory));
        TupleRowSchema.ValidateLogicalTypeFactory(logicalTypeFactory);
        var getValues = ValidateTupleColumns<TTuple>(columns);
        var writer = new ParquetFileWriter(path, columns, logicalTypeFactory, writerProperties, keyValueMetadata)
        {
            LogicalWriteConverterFactory = logicalWriteConverterFactory
        };
        return new ParquetRowWriter<TTuple>(writer, getValues);
    }

    private static Func<TTuple, object?[]> ValidateTupleColumns<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(Column[] columns)
    {
        if (columns == null) throw new ArgumentNullException(nameof(columns));
        var members = TupleRowSchema.GetMembers(typeof(TTuple));
        TupleRowSchema.ValidateColumns(members, new SchemaDescriptor(columns));
        return ParquetRowWriter<TTuple>.CreateGetValues();
    }

    private static ParquetRowReader<TTuple> WrapRowReader<[DynamicallyAccessedMembers(TupleRowSchema.RowTypeMembers)] TTuple>(ParquetFileReader reader)
    {
        try
        {
            return new ParquetRowReader<TTuple>(reader);
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }
}
