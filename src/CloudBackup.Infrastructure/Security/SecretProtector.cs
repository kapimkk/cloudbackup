using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Cifra senhas do config.json com o DPAPI do Windows, ligado ao usuário atual.
/// No Linux o texto fica como está: o arquivo deve ser protegido pelas permissões da pasta.
/// </summary>
public static class SecretProtector
{
    /// <summary>Prefixo dos valores cifrados.</summary>
    public const string Prefix = "dpapi:";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CloudBackupPortable.v1");

    /// <summary>O sistema atual sabe cifrar.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>O valor já está cifrado.</summary>
    public static bool IsProtected(string? value) =>
        value is not null && value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Cifra o texto. Vazio continua vazio.</summary>
    public static string Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain) || IsProtected(plain) || !IsSupported)
            return plain ?? string.Empty;

        var data = Encoding.UTF8.GetBytes(plain);
        return Prefix + Convert.ToBase64String(Transform(data, Entropy, protect: true));
    }

    /// <summary>
    /// Decifra o texto. Devolve falso quando o valor foi cifrado em outro usuário ou computador.
    /// </summary>
    public static bool TryUnprotect(string? stored, out string plain)
    {
        plain = stored ?? string.Empty;
        if (!IsProtected(stored))
            return true;

        if (!IsSupported)
        {
            plain = string.Empty;
            return false;
        }

        try
        {
            var data = Convert.FromBase64String(stored![Prefix.Length..]);
            plain = Encoding.UTF8.GetString(Transform(data, Entropy, protect: false));
            return true;
        }
        catch (Exception exception) when (exception is FormatException or Win32Exception or CryptographicFailure)
        {
            plain = string.Empty;
            return false;
        }
    }

    /// <summary>Cifra bytes para o usuário atual do Windows (DPAPI), com uma entropia própria do uso.</summary>
    public static byte[] ProtectBytes(byte[] data, byte[] entropy)
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("DPAPI só existe no Windows.");

        return Transform(data, entropy, protect: true);
    }

    /// <summary>Decifra bytes cifrados por <see cref="ProtectBytes"/>; nulo quando não abre neste usuário.</summary>
    public static byte[]? TryUnprotectBytes(byte[] data, byte[] entropy)
    {
        if (!IsSupported)
            return null;

        try
        {
            return Transform(data, entropy, protect: false);
        }
        catch (Exception exception) when (exception is Win32Exception or CryptographicFailure)
        {
            return null;
        }
    }

    private static byte[] Transform(byte[] input, byte[] entropy, bool protect)
    {
        var inBlob = new DataBlob();
        var entropyBlob = new DataBlob();
        var outBlob = new DataBlob();
        var inHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            inBlob.cbData = input.Length;
            inBlob.pbData = inHandle.AddrOfPinnedObject();
            entropyBlob.cbData = entropy.Length;
            entropyBlob.pbData = entropyHandle.AddrOfPinnedObject();
            const int uiForbidden = 0x1;
            var ok = protect
                ? CryptProtectData(ref inBlob, "CloudBackup", ref entropyBlob, IntPtr.Zero, IntPtr.Zero, uiForbidden, ref outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, uiForbidden, ref outBlob);
            if (!ok)
                throw new CryptographicFailure(Marshal.GetLastWin32Error());

            var output = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, output, 0, outBlob.cbData);
            return output;
        }
        finally
        {
            inHandle.Free();
            entropyHandle.Free();
            if (outBlob.pbData != IntPtr.Zero)
                LocalFree(outBlob.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    private sealed class CryptographicFailure(int code) : Exception("DPAPI falhou com o código " + code + ".");
}
