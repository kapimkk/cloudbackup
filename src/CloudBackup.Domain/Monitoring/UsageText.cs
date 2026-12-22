using System.Globalization;

namespace CloudBackup.Domain.Monitoring;

/// <summary>Tempo, espaço e variação em texto curto para as telas e o log.</summary>
public static class UsageText
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Tamanho legível (ex.: 1,4 GB).</summary>
    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(unit == 0 || value >= 100 ? "0" : "0.#", Portuguese) + " " + units[unit];
    }

    /// <summary>Duração legível (ex.: 4 min 10 s).</summary>
    public static string Duration(TimeSpan time)
    {
        if (time.TotalSeconds < 1)
            return "menos de 1 s";
        if (time.TotalMinutes < 1)
            return $"{(int)time.TotalSeconds} s";
        if (time.TotalHours < 1)
            return time.Seconds == 0 ? $"{time.Minutes} min" : $"{time.Minutes} min {time.Seconds} s";

        return time.Minutes == 0 ? $"{(int)time.TotalHours} h" : $"{(int)time.TotalHours} h {time.Minutes} min";
    }

    /// <summary>Há quanto tempo (ex.: há 3 dias).</summary>
    public static string Ago(TimeSpan age)
    {
        if (age.TotalMinutes < 2)
            return "agora";
        if (age.TotalHours < 1)
            return $"há {(int)age.TotalMinutes} min";
        if (age.TotalHours < 48)
            return $"há {(int)age.TotalHours} h";

        return $"há {(int)age.TotalDays} dias";
    }

    /// <summary>Variação em relação ao backup anterior; vazio quando não há com o que comparar.</summary>
    public static string Change(long current, long? previous)
    {
        if (previous is not > 0)
            return string.Empty;

        var percent = (current - previous.Value) * 100d / previous.Value;
        if (Math.Abs(percent) < 0.5)
            return "mesmo tamanho do anterior";

        return (percent > 0 ? "+" : "-") + Math.Abs(percent).ToString("0", Portuguese) + "% em relação ao anterior";
    }

    /// <summary>O tamanho mudou tanto que merece atenção: dobrou ou caiu para menos da metade.</summary>
    public static bool IsUnusualChange(long current, long? previous) =>
        previous is > 0 && (current >= previous.Value * 2 || current * 2 < previous.Value);
}
