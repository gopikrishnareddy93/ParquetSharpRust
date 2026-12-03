using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace ParquetSharpRust;

internal static class DecimalConverter
{
    [InlineArray(4)]
    private struct DecimalBitsBuffer
    {
        private int _element0;
    }

    internal static void Write(Span<byte> destination, decimal value, ColumnDescriptor descriptor)
    {
        DecimalBitsBuffer bitsBuffer = default;
        Span<int> bits = bitsBuffer;
        decimal.GetBits(value, bits);
        var scale = (bits[3] >> 16) & 255;
        var magnitude = (UInt128)(uint)bits[0] | ((UInt128)(uint)bits[1] << 32) | ((UInt128)(uint)bits[2] << 64);
        if (scale < descriptor.Scale)
        {
            var multiplier = PowersOfTen[descriptor.Scale - scale];
            if (magnitude > MaximumDecimal / multiplier) throw new OverflowException("Scaled value exceeds System.Decimal range.");
            magnitude *= multiplier;
        }
        else if (scale > descriptor.Scale) magnitude /= PowersOfTen[scale - descriptor.Scale];
        if (magnitude >= PowersOfTen[descriptor.Precision]) throw new OverflowException("Decimal exceeds column precision.");
        if (bits[3] < 0) magnitude = unchecked((UInt128)0 - magnitude);
        if (descriptor.Physical == 1)
        {
            BinaryPrimitives.WriteInt32LittleEndian(destination, unchecked((int)magnitude));
            return;
        }
        if (descriptor.Physical == 2)
        {
            BinaryPrimitives.WriteInt64LittleEndian(destination, unchecked((long)magnitude));
            return;
        }
        if (destination.Length == 16)
        {
            BinaryPrimitives.WriteUInt64BigEndian(destination, (ulong)(magnitude >> 64));
            BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(8), (ulong)magnitude);
            return;
        }
        for (var index = destination.Length - 1; index >= 0; --index)
        {
            destination[index] = (byte)magnitude;
            magnitude >>= 8;
        }
    }

    private static UInt128[] CreatePowersOfTen()
    {
        var powers = new UInt128[30];
        powers[0] = 1;
        for (var index = 1; index < powers.Length; ++index) powers[index] = powers[index - 1] * 10;
        return powers;
    }

    internal static decimal ReadDecimal(ReadOnlySpan<byte> bytes, int scale)
    {
        if (bytes.Length is > 0 and <= 16)
        {
            UInt128 raw = (sbyte)bytes[0] < 0 ? UInt128.MaxValue : UInt128.Zero;
            for (var i = 0; i < bytes.Length; ++i)
            {
                raw = (raw << 8) | bytes[i];
            }
            var negative = (sbyte)bytes[0] < 0;
            var magnitude = negative ? unchecked((UInt128)0 - raw) : raw;
            if (magnitude <= MaximumDecimal && (uint)scale <= 28u)
            {
                var lo = (int)(uint)magnitude;
                var mid = (int)(uint)(magnitude >> 32);
                var hi = (int)(uint)(magnitude >> 64);
                return new decimal(lo, mid, hi, negative, (byte)scale);
            }
        }
        var unscaled = new System.Numerics.BigInteger(bytes, isUnsigned: false, isBigEndian: true);
        return ScaleDecimal((decimal)unscaled, scale);
    }

    internal static decimal ScaleDecimal(int value, int scale)
    {
        if ((uint)scale <= 28u && value != int.MinValue)
        {
            var negative = value < 0;
            var mag = negative ? -value : value;
            return new decimal(mag, 0, 0, negative, (byte)scale);
        }
        return ScaleDecimal((decimal)value, scale);
    }

    internal static decimal ScaleDecimal(long value, int scale)
    {
        if ((uint)scale <= 28u && value != long.MinValue)
        {
            var negative = value < 0;
            var mag = (ulong)(negative ? -value : value);
            return new decimal((int)(uint)mag, (int)(uint)(mag >> 32), 0, negative, (byte)scale);
        }
        return ScaleDecimal((decimal)value, scale);
    }

    internal static decimal ScaleDecimal(decimal value, int scale)
    {
        for (var index = 0; index < scale; ++index) value /= 10;
        return value;
    }

    private static readonly UInt128 MaximumDecimal = ((UInt128)1 << 96) - 1;
    private static readonly UInt128[] PowersOfTen = CreatePowersOfTen();
}
