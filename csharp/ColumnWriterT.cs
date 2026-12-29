using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace ParquetSharpRust;

public sealed class ColumnWriter<TValue> : ColumnWriter
{
    internal ColumnWriter(ColumnWriter columnWriter) : base(columnWriter)
    {
        var expectedType = columnWriter.Type switch
        {
            PhysicalType.Boolean => typeof(bool),
            PhysicalType.Int32 => typeof(int),
            PhysicalType.Int64 => typeof(long),
            PhysicalType.Int96 => typeof(Int96),
            PhysicalType.Float => typeof(float),
            PhysicalType.Double => typeof(double),
            PhysicalType.ByteArray => typeof(TValue) == typeof(ByteArray) ? typeof(ByteArray) : typeof(byte[]),
            PhysicalType.FixedLenByteArray => typeof(TValue) == typeof(FixedLenByteArray) ? typeof(FixedLenByteArray) : typeof(byte[]),
            _ => throw new NotSupportedException($"Physical type {columnWriter.Type} is not supported by the typed writer.")
        };
        if (typeof(TValue) != expectedType)
            throw new InvalidCastException($"Column {columnWriter.ColumnIndex} has physical type {expectedType}, not {typeof(TValue)}.");
    }

    public override Type ElementType => typeof(TValue);

    public override TReturn Apply<TReturn>(IColumnWriterVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        return visitor.OnColumnWriter(this);
    }

    public void WriteBatch(ReadOnlySpan<TValue> values) => WriteBatch(values, CancellationToken.None);

    public void WriteBatch(ReadOnlySpan<TValue> values, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        WriteBatchCore(values.Length, default, default, values, default, 0, spaced: false, cancellationToken);
    }

    public void WriteBatch(
        int numValues,
        ReadOnlySpan<short> defLevels,
        ReadOnlySpan<short> repLevels,
        ReadOnlySpan<TValue> values) => WriteBatch(numValues, defLevels, repLevels, values, CancellationToken.None);

    public void WriteBatch(
        int numValues,
        ReadOnlySpan<short> defLevels,
        ReadOnlySpan<short> repLevels,
        ReadOnlySpan<TValue> values,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        WriteBatchCore(numValues, defLevels, repLevels, values, default, 0, spaced: false, cancellationToken);
    }

    public void WriteBatchSpaced(
        int numValues,
        ReadOnlySpan<short> defLevels,
        ReadOnlySpan<short> repLevels,
        ReadOnlySpan<byte> validBits,
        long validBitsOffset,
        ReadOnlySpan<TValue> values) => WriteBatchSpaced(numValues, defLevels, repLevels, validBits, validBitsOffset, values, CancellationToken.None);

    public void WriteBatchSpaced(
        int numValues,
        ReadOnlySpan<short> defLevels,
        ReadOnlySpan<short> repLevels,
        ReadOnlySpan<byte> validBits,
        long validBitsOffset,
        ReadOnlySpan<TValue> values,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        WriteBatchCore(numValues, defLevels, repLevels, values, validBits, validBitsOffset, spaced: true, cancellationToken);
    }

    private unsafe void WriteBatchCore(
        int numValues,
        ReadOnlySpan<short> defLevels,
        ReadOnlySpan<short> repLevels,
        ReadOnlySpan<TValue> values,
        ReadOnlySpan<byte> validBits,
        long validBitsOffset,
        bool spaced,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (numValues < 0) throw new ArgumentOutOfRangeException(nameof(numValues));
        var descriptor = ColumnDescriptor;
        if (descriptor.MaxRepetitionLevel != 0 && spaced)
            throw new NotSupportedException("Spaced physical writes of repeated columns are not supported.");
        if (!defLevels.IsEmpty && defLevels.Length != numValues)
            throw new ArgumentException("Definition levels must contain numValues entries.", nameof(defLevels));
        if (descriptor.MaxRepetitionLevel != 0 && repLevels.Length != numValues)
            throw new ArgumentException("Repeated columns require one repetition level per entry.", nameof(repLevels));
        if (!repLevels.IsEmpty)
        {
            if (repLevels.Length != numValues)
                throw new ArgumentException("Repetition levels must contain numValues entries.", nameof(repLevels));
            foreach (var level in repLevels)
                if (level < 0 || level > descriptor.MaxRepetitionLevel)
                    throw new ArgumentOutOfRangeException(nameof(repLevels));
            if (numValues != 0 && repLevels[0] != 0)
                throw new ArgumentException("A physical batch must start at a row boundary.", nameof(repLevels));
        }
        if (spaced)
        {
            if (values.Length < numValues) throw new ArgumentException("The values span is shorter than numValues.", nameof(values));
            if (validBitsOffset < 0 || validBitsOffset > (long)validBits.Length * 8 - numValues)
                throw new ArgumentOutOfRangeException(nameof(validBitsOffset));
        }
        else if (defLevels.IsEmpty)
        {
            if (values.Length != numValues) throw new ArgumentException("The values span must contain numValues entries.", nameof(values));
        }
        else if (values.Length != CountDefined(defLevels, descriptor.MaxDefinitionLevel))
        {
            throw new ArgumentException("The values span must contain one entry for each defined level.", nameof(values));
        }

        var maxDefinitionLevel = descriptor.MaxDefinitionLevel;
        var levelCount = 0;
        for (var index = 0; index < numValues; ++index)
        {
            var defined = spaced
                ? IsValid(validBits, validBitsOffset + index)
                : defLevels.IsEmpty || defLevels[index] == maxDefinitionLevel;
            if (!spaced && !defLevels.IsEmpty &&
                (defLevels[index] < 0 || defLevels[index] > maxDefinitionLevel))
                throw new ArgumentOutOfRangeException(nameof(defLevels));
            if (defined) ++levelCount;
            else if (maxDefinitionLevel == 0)
                throw new ArgumentException("Required columns cannot contain undefined values.");
        }

        if (spaced && maxDefinitionLevel == 0 && levelCount != numValues)
            throw new ArgumentException("Required columns cannot contain undefined values.");
        if (spaced && !defLevels.IsEmpty &&
            CountDefined(defLevels, maxDefinitionLevel) != levelCount)
            throw new ArgumentException("Definition levels and valid bits disagree.", nameof(defLevels));

        short[]? rentedLevels = null;
        var writeLevels = defLevels;
        if (maxDefinitionLevel != 0 && defLevels.IsEmpty && numValues != 0)
        {
            rentedLevels = ArrayPool<short>.Shared.Rent(numValues);
            var span = rentedLevels.AsSpan(0, numValues);
            if (!spaced)
            {
                span.Fill(maxDefinitionLevel);
            }
            else
            {
                for (var index = 0; index < numValues; ++index)
                {
                    span[index] = IsValid(validBits, validBitsOffset + index) ? maxDefinitionLevel : (short)0;
                }
            }
            writeLevels = span;
        }

        BeginWrite();
        try
        {
            if (!spaced && (typeof(TValue) == typeof(int) || typeof(TValue) == typeof(long)
                || typeof(TValue) == typeof(float) || typeof(TValue) == typeof(double)
                || typeof(TValue) == typeof(Int96)) && BitConverter.IsLittleEndian)
            {
                if (levelCount == 0)
                {
                    WriteBatch(default, 0, writeLevels,
                        descriptor.MaxRepetitionLevel == 0 ? default : repLevels, cancellationToken);
                    return;
                }
                var elemWidth = typeof(TValue) == typeof(int) || typeof(TValue) == typeof(float) ? 4
                    : typeof(TValue) == typeof(long) || typeof(TValue) == typeof(double) ? 8 : 12;
                fixed (byte* pointer = &Unsafe.As<TValue, byte>(ref MemoryMarshal.GetReference(values)))
                {
                    WriteBatch(new ReadOnlySpan<byte>(pointer, checked(levelCount * elemWidth)), levelCount, writeLevels,
                        descriptor.MaxRepetitionLevel == 0 ? default : repLevels, cancellationToken);
                }
                return;
            }
            var buffer = _stagingBuffer ??= new ByteBuffer();
            buffer.Clear();
            var valueIndex = 0;
            var physicalCount = 0;
            if (!spaced && typeof(TValue) == typeof(FixedLenByteArray) && descriptor.Length > 0)
            {
                var fixedLen = descriptor.Length;
                var destination = buffer.Append(checked(levelCount * fixedLen));
                for (var index = 0; index < levelCount; ++index)
                {
                    var val = values[index];
                    var fba = Unsafe.As<TValue, FixedLenByteArray>(ref val);
                    new ReadOnlySpan<byte>((void*)fba.Pointer, fixedLen).CopyTo(destination.Slice(index * fixedLen, fixedLen));
                }
                physicalCount = levelCount;
            }
            else
            {
                for (var index = 0; index < numValues; ++index)
                {
                    var defined = spaced
                        ? IsValid(validBits, validBitsOffset + index)
                        : defLevels.IsEmpty || defLevels[index] == maxDefinitionLevel;
                    if (!defined) continue;
                    var value = values[spaced ? index : valueIndex++];
                    if (!LogicalWrite<TValue>.Value(buffer, value, descriptor))
                        throw new ArgumentException("Null values must be represented by definition levels.");
                    ++physicalCount;
                }
            }
            WriteBatch(buffer.WrittenSpan, physicalCount, writeLevels,
                descriptor.MaxRepetitionLevel == 0 ? default : repLevels, cancellationToken);
        }
        catch
        {
            Fault();
            throw;
        }
        finally
        {
            if (rentedLevels != null)
                ArrayPool<short>.Shared.Return(rentedLevels, clearArray: false);
            EndWrite();
        }
    }

    public override void Dispose()
    {
        _stagingBuffer?.Dispose();
        _stagingBuffer = null;
        base.Dispose();
    }

    private ByteBuffer? _stagingBuffer;

    private static int CountDefined(ReadOnlySpan<short> definitionLevels, short maxDefinitionLevel)
    {
        var count = 0;
        foreach (var level in definitionLevels)
        {
            if (level < 0 || level > maxDefinitionLevel)
                throw new ArgumentOutOfRangeException(nameof(definitionLevels));
            if (level == maxDefinitionLevel) ++count;
        }
        return count;
    }

    private static bool IsValid(ReadOnlySpan<byte> bits, long bitIndex) =>
        (bits[checked((int)(bitIndex / 8))] & (1 << (int)(bitIndex % 8))) != 0;

    private void ThrowIfDisposed()
    {
        ThrowIfUnavailable();
    }

}
