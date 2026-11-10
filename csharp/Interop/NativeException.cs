using System;
using System.Runtime.InteropServices;
using System.Text;
using TextEncoding = System.Text.Encoding;
using ParquetSharpRust.IO;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust.Interop;

internal static unsafe class NativeException
{
    internal static void Check(int status, sbyte* error, string operation)
    {
        try
        {
            if (status == 0) return;
            var length = 0;
            if (error != null)
            {
                while (error[length] != 0) ++length;
            }
            var bytes = new byte[length];
            if (length != 0) Marshal.Copy((IntPtr)error, bytes, 0, length);
            var message = $"{operation}: {TextEncoding.UTF8.GetString(bytes)}";
            throw status switch
            {
                1 => new ArgumentException(message),
                2 => new InvalidOperationException(message),
                _ => new ParquetException(message)
            };
        }
        finally
        {
            Methods.psr_error_free(error);
        }
    }

    internal static void Check(int status, sbyte* error, NativeManagedOutputStream output, string operation)
    {
        try
        {
            output.ThrowIfFailed();
            if (status == 0)
            {
                return;
            }
            var length = 0;
            if (error != null)
            {
                while (error[length] != 0)
                {
                    ++length;
                }
            }
            var bytes = new byte[length];
            if (length != 0)
            {
                Marshal.Copy((IntPtr)error, bytes, 0, length);
            }
            var message = $"{operation}: {TextEncoding.UTF8.GetString(bytes)}";
            throw status switch
            {
                1 => new ArgumentException(message),
                2 => new InvalidOperationException(message),
                _ => new ParquetException(message)
            };
        }
        finally
        {
            Methods.psr_error_free(error);
        }
    }
}
