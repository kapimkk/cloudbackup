using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CloudBackup.Domain.Abstractions;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Identificador aleatório deste computador, guardado fora da pasta portátil (copiar a pasta não o leva junto).
/// Uma VM clonada traz o arquivo do disco original, mas com outras placas de rede: nesse caso nasce um
/// identificador novo, para a retenção de uma máquina nunca apagar os backups da outra.
/// </summary>
public sealed class InstallationIdentity(string? directory = null, Func<IReadOnlyList<string>>? adapters = null) : IInstallationIdentity
{
    private static readonly string[] VirtualNames =
        ["virtual", "vpn", "tap-", "wintun", "wireguard", "tailscale", "bluetooth", "loopback", "docker", "hamachi", "zerotier"];

    private static readonly string[] VirtualLinuxPrefixes =
        ["docker", "veth", "br-", "virbr", "tun", "tap", "wg", "tailscale", "zt", "lo"];

    private readonly Lazy<string> _id = new(() => Resolve(
        directory ?? Path.GetDirectoryName(new MachineKeyStore().Directory)!,
        (adapters ?? PhysicalAdapters)()));

    /// <summary>Nome do arquivo.</summary>
    public const string FileName = "instalacao.json";

    /// <inheritdoc />
    public string Id => _id.Value;

    /// <inheritdoc />
    public string ComputerName => Environment.MachineName;

    private static string Resolve(string directory, IReadOnlyList<string> current)
    {
        var path = Path.Combine(directory, FileName);
        var stored = Read(path);
        if (stored is not null && Guid.TryParse(stored.Id, out var known))
        {
            // Sem placa visível agora (rede desligada) não há como comparar: mantém o que está gravado.
            var sameMachine = current.Count == 0 || stored.Adapters.Count == 0 || stored.Adapters.Intersect(current, StringComparer.OrdinalIgnoreCase).Any();
            if (sameMachine)
            {
                var merged = stored.Adapters.Union(current, StringComparer.OrdinalIgnoreCase).ToList();
                if (merged.Count > stored.Adapters.Count)
                    TryWrite(path, new Stored { Id = stored.Id, Adapters = merged });
                return known.ToString("N");
            }
        }

        var created = Guid.NewGuid().ToString("N");
        if (TryWrite(path, new Stored { Id = created, Adapters = current.ToList() }))
            return created;

        // Sem onde gravar, o identificador é calculado para continuar o mesmo na próxima execução.
        var seed = Environment.MachineName + "|" + string.Join("|", current.Order(StringComparer.OrdinalIgnoreCase));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..32].ToLowerInvariant();
    }

    private static Stored? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(path)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool TryWrite(string path, Stored value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Endereços das placas de rede reais (ou da VM), sem VPN, Docker e afins, que repetem entre máquinas.</summary>
    public static IReadOnlyList<string> PhysicalAdapters()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(IsPhysical)
                .Select(adapter => adapter.GetPhysicalAddress().GetAddressBytes())
                .Where(address => address.Length == 6 && address.Any(value => value != 0))
                .Select(Convert.ToHexString)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception exception) when (exception is NetworkInformationException or PlatformNotSupportedException or IOException)
        {
            return [];
        }
    }

    private static bool IsPhysical(NetworkInterface adapter)
    {
        var wireless = adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        if (!wireless && adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT))
            return false;

        if (OperatingSystem.IsWindows())
        {
            var text = adapter.Description + " " + adapter.Name;
            if (VirtualNames.Any(name => text.Contains(name, StringComparison.OrdinalIgnoreCase)))
                return false;
        }
        else if (VirtualLinuxPrefixes.Any(prefix => adapter.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // Wi-Fi com endereço aleatório muda a cada rede e não serve para reconhecer o computador.
        var address = adapter.GetPhysicalAddress().GetAddressBytes();
        return !(wireless && address.Length > 0 && (address[0] & 0x02) != 0);
    }

    private sealed class Stored
    {
        public string Id { get; set; } = string.Empty;

        public List<string> Adapters { get; set; } = [];
    }
}
