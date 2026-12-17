using System.Text;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Lê e grava os arquivos sensíveis (tokens/ e credentials/) pelo cofre. Arquivo cifrado só abre com o
/// cofre aberto; arquivo antigo em texto ainda é lido, para a migração. Com o cofre aberto, tudo é gravado cifrado.
/// </summary>
public static class SecureFile
{
    /// <summary>O arquivo está cifrado pelo cofre.</summary>
    public static bool IsEncrypted(string path)
    {
        if (!File.Exists(path))
            return false;

        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[32];
        var read = stream.Read(head);
        return SecretVault.IsEncrypted(head[..read]);
    }

    /// <summary>Lê o conteúdo, decifrando quando preciso.</summary>
    public static byte[] ReadAllBytes(string path, SecretVault? vault = null)
    {
        var data = File.ReadAllBytes(path);
        if (!SecretVault.IsEncrypted(data))
            return data;

        vault ??= SecretVault.Current;
        if (vault is null || !vault.IsUnlocked)
        {
            throw new BackupExecutionException(
                "O arquivo '" + Path.GetFileName(path) + "' está protegido pelo cofre, que está trancado. Abra o CloudBackup neste computador e digite a senha mestra.");
        }

        return vault.Decrypt(data, SecretVault.FilePurpose);
    }

    /// <summary>Lê o texto (UTF-8), decifrando quando preciso.</summary>
    public static string ReadAllText(string path, SecretVault? vault = null)
    {
        var bytes = ReadAllBytes(path, vault);
        return new UTF8Encoding(false).GetString(bytes).TrimStart('﻿');
    }

    /// <summary>Abre para leitura, já decifrado.</summary>
    public static Stream OpenRead(string path, SecretVault? vault = null) =>
        new MemoryStream(ReadAllBytes(path, vault), writable: false);

    /// <summary>Grava o texto; cifrado quando o cofre está aberto. A troca é atômica.</summary>
    public static void WriteAllText(string path, string text, SecretVault? vault = null) =>
        WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text), vault);

    /// <summary>Grava os bytes; cifrados quando o cofre está aberto. A troca é atômica.</summary>
    public static void WriteAllBytes(string path, byte[] data, SecretVault? vault = null)
    {
        vault ??= SecretVault.Current;
        if (vault is { Exists: true } && !vault.IsUnlocked)
        {
            throw new BackupExecutionException(
                "O cofre está trancado: não dá para gravar dados protegidos. Abra o CloudBackup e digite a senha mestra.");
        }

        var content = vault is { IsUnlocked: true } ? vault.Encrypt(data, SecretVault.FilePurpose) : data;
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, content);
        RestrictToOwner(temporary);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Cifra um arquivo em texto que ainda não está cifrado. Devolve verdadeiro quando cifrou.</summary>
    public static bool EncryptInPlace(string path, SecretVault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        if (!vault.IsUnlocked || !File.Exists(path) || IsEncrypted(path))
            return false;

        WriteAllBytes(path, File.ReadAllBytes(path), vault);
        return true;
    }

    private static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows())
            return;

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Sistema de arquivos sem permissões Unix (pen drive FAT): o conteúdo continua cifrado.
        }
    }
}
