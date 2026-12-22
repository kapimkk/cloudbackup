using System.IO.Compression;
using CloudBackup.Domain.Exceptions;
using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.Zip;
using SharpZipFile = ICSharpCode.SharpZipLib.Zip.ZipFile;

namespace CloudBackup.Infrastructure.Compression;

/// <summary>
/// ZIP com senha no padrão WinZip AES-256, que 7-Zip e WinRAR também abrem.
/// Os nomes dos arquivos dentro do ZIP continuam visíveis: o padrão cifra só o conteúdo.
/// </summary>
public static class EncryptedZip
{
    private const int BufferSize = 1024 * 1024;

    // Acima disso a entrada usa ZIP64. A folga cobre arquivos que não comprimem.
    private const long Zip64Threshold = 2_000_000_000;

    /// <summary>O ZIP tem ao menos uma entrada com senha.</summary>
    public static bool IsEncrypted(string path) => Read(path, null, zip => zip.Cast<ZipEntry>().Any(entry => entry.IsCrypted));

    /// <summary>Grava um ZIP com senha a partir de outro ZIP aberto ou de um arquivo qualquer.</summary>
    public static void Create(string sourcePath, string destinationZip, string password, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        using var output = new FileStream(destinationZip, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize);
        using var zip = new ZipOutputStream(output) { Password = password };
        if (Path.GetExtension(sourcePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(sourcePath);
            foreach (var entry in archive.Entries.Where(entry => entry.Name.Length > 0))
            {
                using var input = entry.Open();

                // O que já não encolheu na primeira vez (dumps, fotos, outros ZIPs) só é cifrado: bem mais rápido.
                zip.SetLevel(entry.CompressedLength >= entry.Length * 0.9 ? 0 : 6);
                Add(zip, input, entry.FullName, entry.Length, entry.LastWriteTime.LocalDateTime, cancellationToken);
            }
        }
        else
        {
            zip.SetLevel(6);
            using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
            Add(zip, input, Path.GetFileName(sourcePath), input.Length, File.GetLastWriteTime(sourcePath), cancellationToken);
        }

        zip.Finish();
    }

    private static void Add(ZipOutputStream zip, Stream input, string name, long length, DateTime modified, CancellationToken cancellationToken)
    {
        zip.UseZip64 = length >= Zip64Threshold || zip.Length >= Zip64Threshold ? UseZip64.On : UseZip64.Off;
        var entry = new ZipEntry(name) { AESKeySize = 256, IsUnicodeText = true };
        if (modified.Year is >= 1980 and <= 2107)
            entry.DateTime = modified;
        zip.PutNextEntry(entry);
        Copy(input, zip, cancellationToken);
        zip.CloseEntry();
    }

    /// <summary>Lê tudo com a senha: confere o código de autenticação de cada entrada. Devolve quantas são.</summary>
    public static int Verify(string path, string password, CancellationToken cancellationToken) => Read(path, password, zip =>
    {
        var count = 0;
        foreach (var entry in zip.Cast<ZipEntry>().Where(entry => entry.IsFile))
        {
            using var stream = zip.GetInputStream(entry);
            Copy(stream, Stream.Null, cancellationToken);
            count++;
        }

        return count;
    });

    /// <summary>A senha abre o ZIP. Confere pelo início da primeira entrada, sem ler o arquivo todo.</summary>
    public static bool PasswordOpens(string path, string password)
    {
        try
        {
            return Read(path, password, zip =>
            {
                var entry = zip.Cast<ZipEntry>().First(candidate => candidate.IsCrypted);
                using var stream = zip.GetInputStream(entry);
                _ = stream.ReadByte();
                return true;
            });
        }
        catch (Exception exception) when (exception is ZipPasswordException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Extrai uma entrada para um arquivo novo.</summary>
    public static void ExtractEntry(string path, string entryName, string destination, string password, CancellationToken cancellationToken) =>
        Read(path, password, zip =>
        {
            var entry = zip.Cast<ZipEntry>().FirstOrDefault(candidate => candidate.IsFile && string.Equals(candidate.Name, entryName, StringComparison.Ordinal))
                ?? throw new BackupExecutionException("O arquivo escolhido não está mais no ZIP.");
            Extract(zip, entry, destination, cancellationToken);
            return true;
        });

    /// <summary>Extrai tudo, sem deixar uma entrada sair da pasta de destino.</summary>
    public static void ExtractAll(string path, string destination, string? password, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(destination);
        Directory.CreateDirectory(root);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Read(path, password, zip =>
        {
            foreach (ZipEntry entry in zip)
            {
                var target = Path.GetFullPath(Path.Combine(root, entry.Name));
                if (!target.StartsWith(prefix, comparison))
                    throw new IOException("O ZIP tem um caminho inválido: " + entry.Name);

                if (entry.IsDirectory)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Extract(zip, entry, target, cancellationToken);
            }

            return true;
        });
    }

    private static void Extract(SharpZipFile zip, ZipEntry entry, string destination, CancellationToken cancellationToken)
    {
        // O arquivo só ganha o nome final depois de lido inteiro e autenticado.
        var partial = destination + ".part";
        try
        {
            using (var input = zip.GetInputStream(entry))
            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
                Copy(input, output, cancellationToken);
            File.Move(partial, destination, overwrite: true);
        }
        catch
        {
            if (File.Exists(partial))
                File.Delete(partial);
            throw;
        }
    }

    private static void Copy(Stream input, Stream output, CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
        }
    }

    private static T Read<T>(string path, string? password, Func<SharpZipFile, T> action)
    {
        try
        {
            using var zip = new SharpZipFile(path) { Password = password };
            return action(zip);
        }
        catch (Exception exception) when (exception is SharpZipBaseException or EndOfStreamException)
        {
            if (exception.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
                throw new ZipPasswordException("A senha do ZIP não confere.");

            throw new InvalidDataException("O ZIP está danificado ou foi alterado.", exception);
        }
    }
}
