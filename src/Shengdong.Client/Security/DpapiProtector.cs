using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Shengdong.Client.Security;

/// <summary>
/// 使用 Windows DPAPI（当前用户范围）加密本地保存的登录令牌。
/// 只有同一台电脑上的同一个 Windows 用户能解密，复制配置文件到别的电脑无法冒用登录态。
/// </summary>
internal static class DpapiProtector
{
    private const string Prefix = "dpapi:";
    private const int CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static string Protect(string value)
    {
        if (value.Length == 0 || value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return value;
        }

        var inputBytes = Encoding.UTF8.GetBytes(value);
        var handle = GCHandle.Alloc(inputBytes, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob { Size = inputBytes.Length, Data = handle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref input, "Shengdong token", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out var output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                return Prefix + Convert.ToBase64String(Copy(output));
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            handle.Free();
        }
    }

    public static string Unprotect(string value)
    {
        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            // 兼容旧版本保存的明文令牌，下次保存时会自动转成密文。
            return value;
        }

        var payload = Convert.FromBase64String(value[Prefix.Length..]);
        var handle = GCHandle.Alloc(payload, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob { Size = payload.Length, Data = handle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out var output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                return Encoding.UTF8.GetString(Copy(output));
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            handle.Free();
        }
    }

    public static bool IsProtected(string value)
    {
        return value.StartsWith(Prefix, StringComparison.Ordinal);
    }

    private static byte[] Copy(DataBlob blob)
    {
        var bytes = new byte[blob.Size];
        Marshal.Copy(blob.Data, bytes, 0, blob.Size);
        return bytes;
    }
}
