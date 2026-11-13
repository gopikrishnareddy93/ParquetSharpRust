using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace ParquetSharpRust;

internal static class LogicalWrite<T>
{
    internal static bool Value(ByteBuffer buffer, T value, ColumnDescriptor descriptor)
    {
        if (typeof(T) == typeof(bool))
            buffer.Append(1)[0] = Unsafe.As<T, bool>(ref value) ? (byte)1 : (byte)0;
        else if (typeof(T) == typeof(sbyte))
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), Unsafe.As<T, sbyte>(ref value));
        else if (typeof(T) == typeof(byte))
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), Unsafe.As<T, byte>(ref value));
        else if (typeof(T) == typeof(short))
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), Unsafe.As<T, short>(ref value));
        else if (typeof(T) == typeof(ushort))
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), Unsafe.As<T, ushort>(ref value));
        else if (typeof(T) == typeof(int))
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), Unsafe.As<T, int>(ref value));
        else if (typeof(T) == typeof(uint))
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.Append(4), Unsafe.As<T, uint>(ref value));
        else if (typeof(T) == typeof(long))
            BinaryPrimitives.WriteInt64LittleEndian(buffer.Append(8), Unsafe.As<T, long>(ref value));
        else if (typeof(T) == typeof(ulong))
            BinaryPrimitives.WriteUInt64LittleEndian(buffer.Append(8), Unsafe.As<T, ulong>(ref value));
        else if (typeof(T) == typeof(Int96))
        {
            var v = Unsafe.As<T, Int96>(ref value);
            var destination = buffer.Append(12);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(0, 4), v.A);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(4, 4), v.B);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(8, 4), v.C);
        }
        else if (typeof(T) == typeof(float))
            BinaryPrimitives.WriteSingleLittleEndian(buffer.Append(4), Unsafe.As<T, float>(ref value));
        else if (typeof(T) == typeof(double))
            BinaryPrimitives.WriteDoubleLittleEndian(buffer.Append(8), Unsafe.As<T, double>(ref value));
        else if (typeof(T) == typeof(Half))
        {
            var destination = buffer.Append(6);
            BinaryPrimitives.WriteInt32LittleEndian(destination, 2);
            BinaryPrimitives.WriteHalfLittleEndian(destination.Slice(4), Unsafe.As<T, Half>(ref value));
        }
        else if (typeof(T) == typeof(string))
        {
            var text = Unsafe.As<T, string?>(ref value);
            if (text == null) return false;
            buffer.AppendUtf8(text);
        }
        else if (typeof(T) == typeof(byte[]))
        {
            var bytes = Unsafe.As<T, byte[]?>(ref value);
            if (bytes == null) return false;
            if (descriptor.Physical == 6 && bytes.Length != descriptor.Length)
                throw new ArgumentException($"Fixed-length byte array column '{descriptor.Name}' requires {descriptor.Length} bytes, got {bytes.Length}.");
            var destination = buffer.Append(checked(4 + bytes.Length));
            BinaryPrimitives.WriteInt32LittleEndian(destination, bytes.Length);
            bytes.AsSpan().CopyTo(destination.Slice(4));
        }
        else if (typeof(T) == typeof(ByteArray))
        {
            var byteArray = Unsafe.As<T, ByteArray>(ref value);
            if (descriptor.Physical == 6 && byteArray.Length != descriptor.Length)
                throw new ArgumentException($"Fixed-length byte array column '{descriptor.Name}' requires {descriptor.Length} bytes, got {byteArray.Length}.");
            var destination = buffer.Append(checked(4 + byteArray.Length));
            BinaryPrimitives.WriteInt32LittleEndian(destination, byteArray.Length);
            if (byteArray.Length > 0)
            {
                unsafe
                {
                    new ReadOnlySpan<byte>((void*)byteArray.Pointer, byteArray.Length).CopyTo(destination.Slice(4));
                }
            }
        }
        else if (typeof(T) == typeof(FixedLenByteArray))
        {
            var fixedBytes = Unsafe.As<T, FixedLenByteArray>(ref value);
            var destination = buffer.Append(checked(4 + descriptor.Length));
            BinaryPrimitives.WriteInt32LittleEndian(destination, descriptor.Length);
            if (descriptor.Length > 0)
            {
                unsafe
                {
                    new ReadOnlySpan<byte>((void*)fixedBytes.Pointer, descriptor.Length).CopyTo(destination.Slice(4));
                }
            }
        }
        else if (typeof(T) == typeof(Guid))
        {
            var destination = buffer.Append(20);
            BinaryPrimitives.WriteInt32LittleEndian(destination, 16);
            if (!Unsafe.As<T, Guid>(ref value).TryWriteBytes(destination.Slice(4), bigEndian: true, out _))
                throw new InvalidOperationException("UUID buffer must hold 16 bytes.");
        }
        else if (typeof(T) == typeof(decimal))
        {
            var destination = buffer.Append(descriptor.Physical == 1 ? 4 : descriptor.Physical == 2 ? 8 : descriptor.Length + 4);
            if (descriptor.Physical == 6)
            {
                BinaryPrimitives.WriteInt32LittleEndian(destination, descriptor.Length);
                destination = destination.Slice(4);
            }
            DecimalConverter.Write(destination, Unsafe.As<T, decimal>(ref value), descriptor);
        }
        else if (typeof(T) == typeof(Date))
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), Unsafe.As<T, Date>(ref value).Days);
        else if (typeof(T) == typeof(DateTime))
        {
            if (descriptor.Logical == 7)
                BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), new Date(Unsafe.As<T, DateTime>(ref value)).Days);
            else if (descriptor.Unit == TimeUnit.Millis)
                BinaryPrimitives.WriteInt64LittleEndian(buffer.Append(8),
                    (Unsafe.As<T, DateTime>(ref value).Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond);
            else
                BinaryPrimitives.WriteInt64LittleEndian(buffer.Append(8),
                    (Unsafe.As<T, DateTime>(ref value).Ticks - DateTime.UnixEpoch.Ticks) / 10L);
        }
        else if (typeof(T) == typeof(TimeSpan))
            Time(buffer, Unsafe.As<T, TimeSpan>(ref value).Ticks, descriptor);
        else if (typeof(T) == typeof(DateTimeNanos))
            BinaryPrimitives.WriteInt64LittleEndian(buffer.Append(8), Unsafe.As<T, DateTimeNanos>(ref value).Ticks);
        else if (typeof(T) == typeof(TimeSpanNanos))
            BinaryPrimitives.WriteInt64LittleEndian(buffer.Append(8), Unsafe.As<T, TimeSpanNanos>(ref value).Ticks);
        else if (typeof(T) == typeof(DateOnly))
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), Unsafe.As<T, DateOnly>(ref value).DayNumber - EpochDayNumber);
        else if (typeof(T) == typeof(TimeOnly))
            Time(buffer, Unsafe.As<T, TimeOnly>(ref value).Ticks, descriptor);
        else if (typeof(T) == typeof(bool?)) return Optional<bool>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(sbyte?)) return Optional<sbyte>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(byte?)) return Optional<byte>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(short?)) return Optional<short>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(ushort?)) return Optional<ushort>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(int?)) return Optional<int>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(uint?)) return Optional<uint>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(long?)) return Optional<long>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(ulong?)) return Optional<ulong>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(Int96?)) return Optional<Int96>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(float?)) return Optional<float>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(double?)) return Optional<double>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(Half?)) return Optional<Half>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(Guid?)) return Optional<Guid>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(decimal?)) return Optional<decimal>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(Date?)) return Optional<Date>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(DateTime?)) return Optional<DateTime>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(TimeSpan?)) return Optional<TimeSpan>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(DateTimeNanos?)) return Optional<DateTimeNanos>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(TimeSpanNanos?)) return Optional<TimeSpanNanos>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(DateOnly?)) return Optional<DateOnly>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(TimeOnly?)) return Optional<TimeOnly>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(ByteArray?)) return Optional<ByteArray>(buffer, ref value, descriptor);
        else if (typeof(T) == typeof(FixedLenByteArray?)) return Optional<FixedLenByteArray>(buffer, ref value, descriptor);
        else throw new NotSupportedException($"Unsupported conversion for {typeof(T)}.");
        return true;
    }

    private static bool Optional<TValue>(ByteBuffer buffer, ref T value, ColumnDescriptor descriptor) where TValue : struct
    {
        var optional = Unsafe.As<T, TValue?>(ref value);
        return optional.HasValue && LogicalWrite<TValue>.Value(buffer, optional.Value, descriptor);
    }

    private static void Time(ByteBuffer buffer, long ticks, ColumnDescriptor descriptor)
    {
        if (descriptor.Unit == TimeUnit.Millis) BinaryPrimitives.WriteInt32LittleEndian(buffer.Append(4), unchecked((int)(ticks / 10000)));
        else BinaryPrimitives.WriteInt64LittleEndian(buffer.Append(8), ticks / 10);
    }

    internal const int EpochDayNumber = 719162;
}
