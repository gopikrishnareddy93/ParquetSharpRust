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

    private static readonly UInt128 MaximumDecimal = ((UInt128)1 << 96) - 1;
    private static readonly UInt128[] PowersOfTen = CreatePowersOfTen();
}
