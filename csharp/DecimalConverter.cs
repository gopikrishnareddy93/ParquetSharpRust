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

    internal static void Write(Span<byte> destination, decimal value, ColumnDescriptor descriptor) =>
        Write(destination, value, descriptor.Physical, descriptor.Precision, descriptor.Scale);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Write(Span<byte> destination, decimal value, uint physical, int precision, int targetScale)
    {
        DecimalBitsBuffer bitsBuffer = default;
        Span<int> bits = bitsBuffer;
        decimal.GetBits(value, bits);
        var scale = (bits[3] >> 16) & 255;
        var magnitude = (UInt128)(uint)bits[0] | ((UInt128)(uint)bits[1] << 32) | ((UInt128)(uint)bits[2] << 64);
        if (scale < targetScale)
        {
            var scaleDiff = targetScale - scale;
            if (magnitude > MaxMagnitudeBeforeMultiply[scaleDiff])
                throw new OverflowException("Scaled value exceeds System.Decimal range.");
            magnitude *= PowersOfTen[scaleDiff];
        }
        else if (scale > targetScale)
        {
            magnitude /= PowersOfTen[scale - targetScale];
        }
        if (magnitude >= PowersOfTen[precision])
            throw new OverflowException("Decimal exceeds column precision.");
        if (bits[3] < 0)
            magnitude = unchecked((UInt128)0 - magnitude);
        if (physical == 1)
        {
            BinaryPrimitives.WriteInt32LittleEndian(destination, unchecked((int)magnitude));
            return;
        }
        if (physical == 2)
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

    internal static void WriteBigEndian(Span<byte> destination, decimal value, decimal multiplier)
    {
        DecimalBitsBuffer bitsBuffer = default;
        Span<int> bits = bitsBuffer;
        var scaledDecimal = decimal.Truncate(value * multiplier);
        decimal.GetBits(scaledDecimal, bits);
        var scale = (bits[3] >> 16) & 255;
        var magnitude = (UInt128)(uint)bits[0] | ((UInt128)(uint)bits[1] << 32) | ((UInt128)(uint)bits[2] << 64);
        if (scale > 0)
            magnitude /= PowersOfTen[scale];
        var typeLength = destination.Length;
        if (typeLength == 16)
        {
            if (bits[3] < 0 && magnitude != 0)
                magnitude = unchecked((UInt128)0 - magnitude);
            BinaryPrimitives.WriteUInt64BigEndian(destination, (ulong)(magnitude >> 64));
            BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(8), (ulong)magnitude);
            return;
        }
        if (typeLength < 16)
        {
            var maxMag = ((UInt128)1 << (typeLength * 8 - 1)) - 1;
            var minMag = (UInt128)1 << (typeLength * 8 - 1);
            if (bits[3] >= 0 ? magnitude > maxMag : magnitude > minMag)
                throw new OverflowException("Scaled decimal does not fit in the requested fixed-length byte array.");
        }
        if (bits[3] < 0 && magnitude != 0)
            magnitude = unchecked((UInt128)0 - magnitude);
        var signFill = bits[3] < 0 && magnitude != 0 ? (byte)0xff : (byte)0;
        for (var index = typeLength - 1; index >= 0; --index)
        {
            if (typeLength - 1 - index < 16)
            {
                destination[index] = (byte)magnitude;
                magnitude >>= 8;
            }
            else
            {
                destination[index] = signFill;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteBigEndianFast(Span<byte> destination, decimal value, int targetScale)
    {
        DecimalBitsBuffer bitsBuffer = default;
        Span<int> bits = bitsBuffer;
        decimal.GetBits(value, bits);
        var scale = (bits[3] >> 16) & 255;
        var magnitude = (UInt128)(uint)bits[0] | ((UInt128)(uint)bits[1] << 32) | ((UInt128)(uint)bits[2] << 64);
        if (scale < targetScale)
        {
            var scaleDiff = targetScale - scale;
            if ((uint)scaleDiff >= (uint)MaxMagnitudeBeforeMultiply.Length || magnitude > MaxMagnitudeBeforeMultiply[scaleDiff])
                throw new OverflowException("Scaled value exceeds System.Decimal range.");
            magnitude *= PowersOfTen[scaleDiff];
        }
        else if (scale > targetScale)
        {
            var scaleDiff = scale - targetScale;
            magnitude = (uint)scaleDiff < (uint)PowersOfTen.Length ? magnitude / PowersOfTen[scaleDiff] : 0;
        }
        var typeLength = destination.Length;
        if (typeLength == 16)
        {
            if (bits[3] < 0 && magnitude != 0)
                magnitude = unchecked((UInt128)0 - magnitude);
            BinaryPrimitives.WriteUInt64BigEndian(destination, (ulong)(magnitude >> 64));
            BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(8), (ulong)magnitude);
            return;
        }
        if (typeLength < 16)
        {
            var maxMag = ((UInt128)1 << (typeLength * 8 - 1)) - 1;
            var minMag = (UInt128)1 << (typeLength * 8 - 1);
            if (bits[3] >= 0 ? magnitude > maxMag : magnitude > minMag)
                throw new OverflowException("Scaled decimal does not fit in the requested fixed-length byte array.");
        }
        if (bits[3] < 0 && magnitude != 0)
            magnitude = unchecked((UInt128)0 - magnitude);
        var signFill = bits[3] < 0 && magnitude != 0 ? (byte)0xff : (byte)0;
        for (var index = typeLength - 1; index >= 0; --index)
        {
            if (typeLength - 1 - index < 16)
            {
                destination[index] = (byte)magnitude;
                magnitude >>= 8;
            }
            else
            {
                destination[index] = signFill;
            }
        }
    }

    private static UInt128[] CreatePowersOfTen()
    {
        var powers = new UInt128[30];
        powers[0] = 1;
        for (var index = 1; index < powers.Length; ++index) powers[index] = powers[index - 1] * 10;
        return powers;
    }

    private static UInt128[] CreateMaxMagnitudeBeforeMultiply(UInt128[] powers)
    {
        var limits = new UInt128[powers.Length];
        for (var index = 0; index < powers.Length; ++index)
            limits[index] = MaximumDecimal / powers[index];
        return limits;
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
    private static readonly UInt128[] MaxMagnitudeBeforeMultiply = CreateMaxMagnitudeBeforeMultiply(PowersOfTen);
}
