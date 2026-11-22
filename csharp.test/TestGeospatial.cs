using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Types;
using ParquetSharpRust.Arrow;
using ParquetSharpRust.IO;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestGeospatial
{
    [Fact]
    public void LogicalType_GeometryAndGeography_PropertiesEqualityAndValidation()
    {
        var defaultGeom = LogicalType.Geometry();
        Assert.Equal(LogicalTypeEnum.Geometry, defaultGeom.Type);
        Assert.Null(defaultGeom.Crs);
        Assert.Equal("Geometry", defaultGeom.ToString());
        Assert.Equal(defaultGeom, LogicalType.Geometry(""));
        Assert.Equal(defaultGeom.GetHashCode(), LogicalType.Geometry(null).GetHashCode());

        var crsGeom = LogicalType.Geometry("OGC:CRS84");
        Assert.Equal("OGC:CRS84", crsGeom.Crs);
        Assert.Equal("Geometry(crs=OGC:CRS84)", crsGeom.ToString());
        Assert.NotEqual<LogicalType>(defaultGeom, crsGeom);
        Assert.Equal<LogicalType>(crsGeom, LogicalType.Geometry("OGC:CRS84"));

        var defaultGeog = LogicalType.Geography();
        Assert.Equal(LogicalTypeEnum.Geography, defaultGeog.Type);
        Assert.Null(defaultGeog.Crs);
        Assert.Equal(EdgeInterpolationAlgorithm.Spherical, defaultGeog.Algorithm);
        Assert.Equal("Geography(algorithm=Spherical)", defaultGeog.ToString());
        Assert.Equal(defaultGeog, LogicalType.Geography(""));

        foreach (var algorithm in Enum.GetValues<EdgeInterpolationAlgorithm>())
        {
            var geog = LogicalType.Geography("EPSG:4326", algorithm);
            Assert.Equal("EPSG:4326", geog.Crs);
            Assert.Equal(algorithm, geog.Algorithm);
            Assert.Equal($"Geography(crs=EPSG:4326, algorithm={algorithm})", geog.ToString());
            Assert.Equal<LogicalType>(geog, LogicalType.Geography("EPSG:4326", algorithm));
            Assert.Equal(geog.GetHashCode(), LogicalType.Geography("EPSG:4326", algorithm).GetHashCode());
        }

        Assert.NotEqual<LogicalType>(
            LogicalType.Geography("OGC:CRS84", EdgeInterpolationAlgorithm.Spherical),
            LogicalType.Geography("OGC:CRS84", EdgeInterpolationAlgorithm.Karney));
        Assert.NotEqual<LogicalType>(defaultGeom, defaultGeog);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LogicalType.Geography("OGC:CRS84", (EdgeInterpolationAlgorithm)99));

        // Verify PrimitiveNode and Column validation rejects non-ByteArray types
        Assert.Throws<NotSupportedException>(() =>
            new Column<string>("bad_geom", LogicalType.Geometry()));
        Assert.Throws<NotSupportedException>(() =>
            new Column<int>("bad_geog", LogicalType.Geography()));

        using var badNode = new PrimitiveNode(
            "bad_node",
            Repetition.Optional,
            LogicalType.Geometry(),
            PhysicalType.Int32);
        using var badSchema = new GroupNode("schema", Repetition.Required, new Node[] { badNode });
        using var outStream = new MemoryStream();
        Assert.Throws<NotSupportedException>(() =>
            new ParquetFileWriter(outStream, badSchema, WriterProperties.GetDefaultWriterProperties()));
    }

    [Fact]
    public void SchemaRoundTrip_ColumnsAndGroupNodes_PreservesCrsAndAlgorithm()
    {
        var columns = new Column[]
        {
            new Column<byte[]>("geom_default", LogicalType.Geometry()),
            new Column<byte[]>("geom_crs", LogicalType.Geometry("EPSG:3857")),
            new Column<ByteArray>("geog_default", LogicalType.Geography()),
            new Column<byte[]>("geog_vincenty", LogicalType.Geography("OGC:CRS84", EdgeInterpolationAlgorithm.Vincenty)),
            new Column<byte[]>("geog_thomas", LogicalType.Geography(null, EdgeInterpolationAlgorithm.Thomas)),
            new Column<byte[]>("geog_andoyer", LogicalType.Geography("EPSG:4326", EdgeInterpolationAlgorithm.Andoyer)),
            new Column<byte[]>("geog_karney", LogicalType.Geography("OGC:CRS84", EdgeInterpolationAlgorithm.Karney)),
        };

        var point = CreateWkbPoint2D(10.5, 20.25);

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, columns, leaveOpen: true))
        {
            using var rowGroup = writer.AppendRowGroup();
            for (var i = 0; i < columns.Length; i++)
            {
                if (columns[i].LogicalSystemType == typeof(ByteArray))
                {
                    using var pinned = new ByteArrayChunk(new[] { point });
                    using var colWriter = Assert.IsType<ColumnWriter<ByteArray>>(rowGroup.NextColumn());
                    colWriter.WriteBatch(pinned.Values);
                }
                else
                {
                    using var colWriter = rowGroup.NextColumn().LogicalWriter<byte[]>();
                    colWriter.WriteBatch(new[] { point });
                }
            }
            writer.Close();
        }

        stream.Position = 0;
        using var reader = new ParquetFileReader(stream, leaveOpen: true);
        var schema = reader.FileMetaData.Schema;
        Assert.Equal(columns.Length, schema.NumColumns);

        for (var i = 0; i < columns.Length; i++)
        {
            var colDesc = schema.Column(i);
            Assert.Equal(columns[i].Name, colDesc.Name);
            Assert.Equal(PhysicalType.ByteArray, colDesc.PhysicalType);
            Assert.Equal(SortOrder.Unknown, colDesc.SortOrder);
            Assert.Equal(ColumnOrder.TypeDefinedOrder, colDesc.ColumnOrder);
            Assert.Equal(columns[i].LogicalTypeOverride, colDesc.LogicalType);

            var primitiveNode = Assert.IsType<PrimitiveNode>(schema.GroupNode.Fields[i]);
            Assert.Equal(columns[i].LogicalTypeOverride, primitiveNode.LogicalType);
            Assert.Equal(ConvertedType.None, primitiveNode.ConvertedType);
        }
    }

    [Fact]
    public void NestedGroupSchema_RoundTripsCrsAndAlgorithm()
    {
        using var geomNode = new PrimitiveNode(
            "boundary",
            Repetition.Optional,
            LogicalType.Geometry("EPSG:27700"),
            PhysicalType.ByteArray,
            fieldId: 101);
        using var geogNode = new PrimitiveNode(
            "route",
            Repetition.Required,
            LogicalType.Geography("OGC:CRS84", EdgeInterpolationAlgorithm.Karney),
            PhysicalType.ByteArray,
            fieldId: 102);
        using var nestedGroup = new GroupNode(
            "location",
            Repetition.Optional,
            new Node[] { geomNode, geogNode },
            fieldId: 100);
        using var root = new GroupNode(
            "custom_schema",
            Repetition.Required,
            new Node[] { nestedGroup });

        var pointA = CreateWkbPoint2D(1.0, 2.0);
        var pointB = CreateWkbPoint2D(3.0, 4.0);

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, root, WriterProperties.GetDefaultWriterProperties(), leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            using (var w0 = rg.NextColumn().LogicalWriter<Nested<byte[]?>?>())
            {
                w0.WriteBatch(new Nested<byte[]?>?[] { new Nested<byte[]?>(pointA), null });
            }
            using (var w1 = rg.NextColumn().LogicalWriter<Nested<byte[]>?>())
            {
                w1.WriteBatch(new Nested<byte[]>?[] { new Nested<byte[]>(pointB), null });
            }
            writer.Close();
        }

        stream.Position = 0;
        using var reader = new ParquetFileReader(stream, leaveOpen: true);
        var schema = reader.FileMetaData.Schema;
        Assert.Equal("custom_schema", schema.Name);
        Assert.Equal(2, schema.NumColumns);

        var col0 = schema.Column(0);
        Assert.Equal("location.boundary", col0.Path.ToDotString());
        Assert.Equal(101, col0.SchemaNode.FieldId);
        var geomLogical = Assert.IsType<GeometryLogicalType>(col0.LogicalType);
        Assert.Equal("EPSG:27700", geomLogical.Crs);

        var col1 = schema.Column(1);
        Assert.Equal("location.route", col1.Path.ToDotString());
        Assert.Equal(102, col1.SchemaNode.FieldId);
        var geogLogical = Assert.IsType<GeographyLogicalType>(col1.LogicalType);
        Assert.Equal("OGC:CRS84", geogLogical.Crs);
        Assert.Equal(EdgeInterpolationAlgorithm.Karney, geogLogical.Algorithm);

        var groupField = Assert.IsType<GroupNode>(schema.GroupNode.Fields[0]);
        Assert.Equal("location", groupField.Name);
        Assert.Equal(100, groupField.FieldId);
        Assert.Equal(col0.LogicalType, groupField.Fields[0].LogicalType);
        Assert.Equal(col1.LogicalType, groupField.Fields[1].LogicalType);
    }

    [Fact]
    public void GeospatialStatistics_2DAllGeometryTypes_ComputesBoundingBoxAndTypes()
    {
        var wkbPayloads = new byte[]?[]
        {
            CreateWkbPoint2D(-10.0, 5.0),
            CreateWkbLineString2D((-5.0, -20.0), (15.0, 12.0)),
            CreateWkbPolygon2D((0.0, 0.0), (8.0, 0.0), (8.0, 9.0), (0.0, 0.0)),
            null,
            CreateWkbMultiPoint2D((-30.0, 2.0), (4.0, 25.0)),
            CreateWkbMultiLineString2D(new[] { (1.0, 1.0), (2.0, 2.0) }),
            CreateWkbMultiPolygon2D(new[] { (0.0, 0.0), (40.0, 0.0), (40.0, 3.0), (0.0, 0.0) }),
            CreateWkbGeometryCollection(
                CreateWkbPoint2D(5.0, -45.0),
                CreateWkbLineString2D((1.0, 2.0), (3.0, 50.0)))
        };

        var columns = new Column[]
        {
            new Column<byte[]?>("geom", LogicalType.Geometry("OGC:CRS84")),
            new Column<byte[]?>("geog", LogicalType.Geography("OGC:CRS84", EdgeInterpolationAlgorithm.Spherical))
        };

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, columns, leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            using (var geomWriter = rg.NextColumn().LogicalWriter<byte[]?>())
            {
                geomWriter.WriteBatch(wkbPayloads);
            }
            using (var geogWriter = rg.NextColumn().LogicalWriter<byte[]?>())
            {
                geogWriter.WriteBatch(wkbPayloads);
            }
            writer.Close();
        }

        stream.Position = 0;
        using var reader = new ParquetFileReader(stream, leaveOpen: true);
        using var rgReader = reader.RowGroup(0);

        var geomChunkMeta = rgReader.MetaData.GetColumnChunkMetaData(0);
        var geoStats = geomChunkMeta.GeospatialStatistics;
        Assert.NotNull(geoStats);
        Assert.NotNull(geoStats!.BoundingBox);
        Assert.Equal(-30.0, geoStats.BoundingBox!.XMin);
        Assert.Equal(40.0, geoStats.BoundingBox.XMax);
        Assert.Equal(-45.0, geoStats.BoundingBox.YMin);
        Assert.Equal(50.0, geoStats.BoundingBox.YMax);
        Assert.Null(geoStats.BoundingBox.ZMin);
        Assert.Null(geoStats.BoundingBox.ZMax);
        Assert.Null(geoStats.BoundingBox.MMin);
        Assert.Null(geoStats.BoundingBox.MMax);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, geoStats.GeospatialTypes);

        // Geography columns do not emit planar bounding boxes
        var geogChunkMeta = rgReader.MetaData.GetColumnChunkMetaData(1);
        Assert.Null(geogChunkMeta.GeospatialStatistics);

        // Verify logical and physical read-back
        using (var geomReader = rgReader.Column(0).LogicalReader<byte[]?>())
        {
            var readGeom = geomReader.ReadAll((int)rgReader.MetaData.NumRows);
            Assert.Equal(wkbPayloads.Length, readGeom.Length);
            for (var i = 0; i < wkbPayloads.Length; i++)
            {
                Assert.Equal(wkbPayloads[i], readGeom[i]);
            }
        }

        using (var geogPhysReader = Assert.IsType<ColumnReader<byte[]>>(rgReader.Column(1)))
        {
            var values = new byte[16][];
            var defLevels = new short[16];
            var repLevels = new short[16];
            geogPhysReader.ReadBatch(16, defLevels, repLevels, values, out var valuesRead);
            Assert.Equal(wkbPayloads.Count(x => x != null), valuesRead);
        }
    }

    [Fact]
    public void GeospatialStatistics_ZAndMDimensions_BigAndLittleEndian()
    {
        // Point Z (1001) little-endian: (1.5, -2.5, 100.0)
        // Point M (2001) big-endian: (4.0, 8.0, m = -5.5)
        // Point ZM (3001) little-endian: (-3.0, 12.0, z = 250.5, m = 42.25)
        var payloads = new[]
        {
            CreateWkbPointZ(1.5, -2.5, 100.0, bigEndian: false),
            CreateWkbPointM(4.0, 8.0, -5.5, bigEndian: true),
            CreateWkbPointZM(-3.0, 12.0, 250.5, 42.25, bigEndian: false)
        };

        var columns = new Column[]
        {
            new Column<byte[]>("geom_zm", LogicalType.Geometry())
        };

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, columns, leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            using var colWriter = rg.NextColumn().LogicalWriter<byte[]>();
            colWriter.WriteBatch(payloads);
            writer.Close();
        }

        stream.Position = 0;
        using var reader = new ParquetFileReader(stream, leaveOpen: true);
        using var rgReader = reader.RowGroup(0);
        var stats = rgReader.MetaData.GetColumnChunkMetaData(0).GeospatialStatistics;
        Assert.NotNull(stats);
        Assert.NotNull(stats!.BoundingBox);

        var bbox = stats.BoundingBox!;
        Assert.Equal(-3.0, bbox.XMin);
        Assert.Equal(4.0, bbox.XMax);
        Assert.Equal(-2.5, bbox.YMin);
        Assert.Equal(12.0, bbox.YMax);
        Assert.Equal(100.0, bbox.ZMin);
        Assert.Equal(250.5, bbox.ZMax);
        Assert.Equal(-5.5, bbox.MMin);
        Assert.Equal(42.25, bbox.MMax);
        Assert.Equal(new[] { 1001, 2001, 3001 }, stats.GeospatialTypes);
    }

    [Fact]
    public void GeospatialStatistics_EmptyPoint_Nulls_AndInvalidWkb()
    {
        var pointEmpty = CreateWkbPoint2D(double.NaN, double.NaN);
        var invalidWkb = new byte[] { 0x01, 0xFF, 0x00 };

        var columns = new Column[]
        {
            new Column<byte[]?>("only_empty", LogicalType.Geometry()),
            new Column<byte[]?>("all_null", LogicalType.Geometry()),
            new Column<byte[]?>("corrupt_wkb", LogicalType.Geometry())
        };

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, columns, leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            using (var w0 = rg.NextColumn().LogicalWriter<byte[]?>())
            {
                w0.WriteBatch(new byte[]?[] { pointEmpty, null });
            }
            using (var w1 = rg.NextColumn().LogicalWriter<byte[]?>())
            {
                w1.WriteBatch(new byte[]?[] { null, null });
            }
            using (var w2 = rg.NextColumn().LogicalWriter<byte[]?>())
            {
                w2.WriteBatch(new byte[]?[] { CreateWkbPoint2D(1.0, 2.0), invalidWkb });
            }
            writer.Close();
        }

        stream.Position = 0;
        using var reader = new ParquetFileReader(stream, leaveOpen: true);
        using var rgReader = reader.RowGroup(0);

        // Column 0: POINT EMPTY records type 1, but has no finite coordinates -> BoundingBox is null
        var emptyStats = rgReader.MetaData.GetColumnChunkMetaData(0).GeospatialStatistics;
        Assert.NotNull(emptyStats);
        Assert.Null(emptyStats!.BoundingBox);
        Assert.Equal(new[] { 1 }, emptyStats.GeospatialTypes);

        // Column 1: All null -> no bbox, omitted/null types
        var nullStats = rgReader.MetaData.GetColumnChunkMetaData(1).GeospatialStatistics;
        if (nullStats != null)
        {
            Assert.Null(nullStats.BoundingBox);
            Assert.Null(nullStats.GeospatialTypes);
        }

        // Column 2: Invalid WKB invalidates geospatial statistics for that chunk, but raw data still round-trips
        var corruptStats = rgReader.MetaData.GetColumnChunkMetaData(2).GeospatialStatistics;
        Assert.Null(corruptStats);

        using var r2 = rgReader.Column(2).LogicalReader<byte[]?>();
        var values = r2.ReadAll(2);
        Assert.Equal(CreateWkbPoint2D(1.0, 2.0), values[0]);
        Assert.Equal(invalidWkb, values[1]);
    }

    [Fact]
    public async System.Threading.Tasks.Task ArrowReader_ReadsGeometryAndGeographyAsBinary()
    {
        var wkb0 = CreateWkbPoint2D(-122.4194, 37.7749);
        var wkb1 = CreateWkbPoint2D(-73.9857, 40.7484);

        var columns = new Column[]
        {
            new Column<byte[]?>("geom", LogicalType.Geometry("OGC:CRS84")),
            new Column<byte[]?>("geog", LogicalType.Geography("OGC:CRS84", EdgeInterpolationAlgorithm.Karney))
        };

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, columns, leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            using (var w0 = rg.NextColumn().LogicalWriter<byte[]?>())
            {
                w0.WriteBatch(new byte[]?[] { wkb0, null, wkb1 });
            }
            using (var w1 = rg.NextColumn().LogicalWriter<byte[]?>())
            {
                w1.WriteBatch(new byte[]?[] { wkb1, wkb0, null });
            }
            writer.Close();
        }

        stream.Position = 0;
        using var arrowReader = new FileReader(stream, leaveOpen: true);
        var arrowSchema = arrowReader.Schema;
        Assert.Equal(2, arrowSchema.FieldsList.Count);
        Assert.Equal(ArrowTypeId.Binary, arrowSchema.GetFieldByIndex(0).DataType.TypeId);
        Assert.Equal(ArrowTypeId.Binary, arrowSchema.GetFieldByIndex(1).DataType.TypeId);

        using var streamReader = arrowReader.GetRecordBatchReader();
        using var batch = await streamReader.ReadNextRecordBatchAsync();
        Assert.NotNull(batch);
        Assert.Equal(3, batch.Length);

        var geomArray = Assert.IsType<BinaryArray>(batch.Column(0));
        Assert.Equal(wkb0, geomArray.GetBytes(0).ToArray());
        Assert.True(geomArray.IsNull(1));
        Assert.Equal(wkb1, geomArray.GetBytes(2).ToArray());

        var geogArray = Assert.IsType<BinaryArray>(batch.Column(1));
        Assert.Equal(wkb1, geogArray.GetBytes(0).ToArray());
        Assert.Equal(wkb0, geogArray.GetBytes(1).ToArray());
        Assert.True(geogArray.IsNull(2));
    }

    [Fact]
    public void BoundingBox_AndGeospatialStatistics_EqualityAndValidation()
    {
        var bbox1 = new BoundingBox(-10.0, 10.0, -20.0, 20.0, -5.0, 5.0, 0.0, 100.0);
        var bbox2 = new BoundingBox(-10.0, 10.0, -20.0, 20.0, -5.0, 5.0, 0.0, 100.0);
        var bbox2D = new BoundingBox(-10.0, 10.0, -20.0, 20.0);

        Assert.Equal(bbox1, bbox2);
        Assert.Equal(bbox1.GetHashCode(), bbox2.GetHashCode());
        Assert.NotEqual(bbox1, bbox2D);
        Assert.Contains("x=[-10, 10]", bbox1.ToString(), StringComparison.Ordinal);
        Assert.Contains("z=[-5, 5]", bbox1.ToString(), StringComparison.Ordinal);
        Assert.Contains("m=[0, 100]", bbox1.ToString(), StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => new BoundingBox(0, 1, 0, 1, zMin: 1.0, zMax: null));
        Assert.Throws<ArgumentException>(() => new BoundingBox(0, 1, 0, 1, zMin: null, zMax: 1.0));
        Assert.Throws<ArgumentException>(() => new BoundingBox(0, 1, 0, 1, mMin: 1.0, mMax: null));
        Assert.Throws<ArgumentException>(() => new BoundingBox(0, 1, 0, 1, mMin: null, mMax: 1.0));

        var stats1 = new GeospatialStatistics(bbox1, new[] { 1, 3 });
        var stats2 = new GeospatialStatistics(bbox2, new[] { 1, 3 });
        var stats3 = new GeospatialStatistics(bbox2D, new[] { 1 });

        Assert.Equal(stats1, stats2);
        Assert.Equal(stats1.GetHashCode(), stats2.GetHashCode());
        Assert.NotEqual(stats1, stats3);
        Assert.Contains("types=[1, 3]", stats1.ToString(), StringComparison.Ordinal);
    }

    private static byte[] CreateWkbPoint2D(double x, double y)
    {
        var bytes = new byte[1 + 4 + 16];
        bytes[0] = 1; // Little-endian
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1, 4), 1); // Point
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(5, 8), x);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(13, 8), y);
        return bytes;
    }

    private static byte[] CreateWkbPointZ(double x, double y, double z, bool bigEndian)
    {
        var bytes = new byte[1 + 4 + 24];
        bytes[0] = bigEndian ? (byte)0 : (byte)1;
        WriteUInt32(bytes.AsSpan(1, 4), 1001, bigEndian);
        WriteDouble(bytes.AsSpan(5, 8), x, bigEndian);
        WriteDouble(bytes.AsSpan(13, 8), y, bigEndian);
        WriteDouble(bytes.AsSpan(21, 8), z, bigEndian);
        return bytes;
    }

    private static byte[] CreateWkbPointM(double x, double y, double m, bool bigEndian)
    {
        var bytes = new byte[1 + 4 + 24];
        bytes[0] = bigEndian ? (byte)0 : (byte)1;
        WriteUInt32(bytes.AsSpan(1, 4), 2001, bigEndian);
        WriteDouble(bytes.AsSpan(5, 8), x, bigEndian);
        WriteDouble(bytes.AsSpan(13, 8), y, bigEndian);
        WriteDouble(bytes.AsSpan(21, 8), m, bigEndian);
        return bytes;
    }

    private static byte[] CreateWkbPointZM(double x, double y, double z, double m, bool bigEndian)
    {
        var bytes = new byte[1 + 4 + 32];
        bytes[0] = bigEndian ? (byte)0 : (byte)1;
        WriteUInt32(bytes.AsSpan(1, 4), 3001, bigEndian);
        WriteDouble(bytes.AsSpan(5, 8), x, bigEndian);
        WriteDouble(bytes.AsSpan(13, 8), y, bigEndian);
        WriteDouble(bytes.AsSpan(21, 8), z, bigEndian);
        WriteDouble(bytes.AsSpan(29, 8), m, bigEndian);
        return bytes;
    }

    private static byte[] CreateWkbLineString2D(params (double X, double Y)[] points)
    {
        var bytes = new byte[1 + 4 + 4 + points.Length * 16];
        bytes[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1, 4), 2); // LineString
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(5, 4), (uint)points.Length);
        var offset = 9;
        foreach (var (x, y) in points)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset, 8), x);
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset + 8, 8), y);
            offset += 16;
        }
        return bytes;
    }

    private static byte[] CreateWkbPolygon2D(params (double X, double Y)[] exteriorRing)
    {
        var bytes = new byte[1 + 4 + 4 + 4 + exteriorRing.Length * 16];
        bytes[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1, 4), 3); // Polygon
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(5, 4), 1); // 1 ring
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(9, 4), (uint)exteriorRing.Length);
        var offset = 13;
        foreach (var (x, y) in exteriorRing)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset, 8), x);
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset + 8, 8), y);
            offset += 16;
        }
        return bytes;
    }

    private static byte[] CreateWkbMultiPoint2D(params (double X, double Y)[] points)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(1);
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, 4); // MultiPoint
        ms.Write(buf);
        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)points.Length);
        ms.Write(buf);
        foreach (var (x, y) in points)
        {
            ms.Write(CreateWkbPoint2D(x, y));
        }
        return ms.ToArray();
    }

    private static byte[] CreateWkbMultiLineString2D(params (double X, double Y)[][] lines)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(1);
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, 5); // MultiLineString
        ms.Write(buf);
        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)lines.Length);
        ms.Write(buf);
        foreach (var line in lines)
        {
            ms.Write(CreateWkbLineString2D(line));
        }
        return ms.ToArray();
    }

    private static byte[] CreateWkbMultiPolygon2D(params (double X, double Y)[][] polygons)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(1);
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, 6); // MultiPolygon
        ms.Write(buf);
        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)polygons.Length);
        ms.Write(buf);
        foreach (var polygon in polygons)
        {
            ms.Write(CreateWkbPolygon2D(polygon));
        }
        return ms.ToArray();
    }

    private static byte[] CreateWkbGeometryCollection(params byte[][] geometries)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(1);
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, 7); // GeometryCollection
        ms.Write(buf);
        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)geometries.Length);
        ms.Write(buf);
        foreach (var geom in geometries)
        {
            ms.Write(geom);
        }
        return ms.ToArray();
    }

    private static void WriteUInt32(Span<byte> dest, uint value, bool bigEndian)
    {
        if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(dest, value);
        else BinaryPrimitives.WriteUInt32LittleEndian(dest, value);
    }

    private static void WriteDouble(Span<byte> dest, double value, bool bigEndian)
    {
        if (bigEndian) BinaryPrimitives.WriteDoubleBigEndian(dest, value);
        else BinaryPrimitives.WriteDoubleLittleEndian(dest, value);
    }

    private sealed class ByteArrayChunk : IDisposable
    {
        private readonly System.Runtime.InteropServices.GCHandle[] _handles;
        public ByteArray[] Values { get; }

        public ByteArrayChunk(byte[][] arrays)
        {
            _handles = new System.Runtime.InteropServices.GCHandle[arrays.Length];
            Values = new ByteArray[arrays.Length];
            for (var i = 0; i < arrays.Length; i++)
            {
                _handles[i] = System.Runtime.InteropServices.GCHandle.Alloc(arrays[i], System.Runtime.InteropServices.GCHandleType.Pinned);
                Values[i] = new ByteArray(_handles[i].AddrOfPinnedObject(), arrays[i].Length);
            }
        }

        public void Dispose()
        {
            foreach (var handle in _handles)
            {
                if (handle.IsAllocated) handle.Free();
            }
        }
    }
}

