using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Lê se o plano de energia deixa o Windows acordar o computador para tarefas agendadas
/// ("Permitir temporizadores de despertar"). Sem isso, um notebook dormindo não roda o backup no horário.
/// </summary>
public static partial class WindowsPowerPolicy
{
    /// <summary>Valor atual na tomada (AC) e na bateria (DC). 0 = desativado, 1 = ativado, 2 = só importantes.</summary>
    public readonly record struct WakeTimers(int? OnPower, int? OnBattery);

    /// <summary>
    /// Lê a saída de <c>powercfg /query SCHEME_CURRENT SUB_SLEEP RTCWAKE</c>. As duas linhas com valor
    /// hexadecimal são, nesta ordem, a da tomada e a da bateria, em qualquer idioma do Windows.
    /// </summary>
    public static WakeTimers ParseWakeTimers(string output)
    {
        var values = HexValue().Matches(output ?? string.Empty)
            .Select(match => int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            .ToList();
        return values.Count >= 2 ? new WakeTimers(values[^2], values[^1]) : new WakeTimers(null, null);
    }

    /// <summary>Aviso para o usuário, ou vazio quando o Windows pode acordar o computador.</summary>
    public static string Describe(WakeTimers timers, bool hasBattery)
    {
        if (timers.OnPower == 0)
        {
            return "As Opções de energia do Windows não deixam acordar o computador (temporizadores de despertar desativados). "
                + "Se ele estiver dormindo no horário, o backup só roda quando ele acordar. "
                + "Para mudar: Painel de Controle > Opções de energia > Alterar configurações avançadas > Suspender > Permitir temporizadores de despertar > Ativar.";
        }

        if (hasBattery && timers.OnBattery == 0)
        {
            return "Notebook: na bateria, o Windows não acorda o computador para o backup. Deixe o notebook na tomada no horário do backup "
                + "ou, em Opções de energia > Suspender > Permitir temporizadores de despertar, ative também \"Na bateria\".";
        }

        return string.Empty;
    }

    /// <summary>O computador tem bateria (notebook).</summary>
    public static bool HasBattery()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            // BatteryFlag 128 = sem bateria; 255 = desconhecido.
            return GetSystemPowerStatus(out var status) && status.BatteryFlag != 128 && status.BatteryFlag != 255;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [GeneratedRegex(@":\s*0x([0-9A-Fa-f]{1,8})\s*$", RegexOptions.Multiline)]
    private static partial Regex HexValue();

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
