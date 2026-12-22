using CloudBackup.Domain.Abstractions;

namespace CloudBackup.Domain.Monitoring;

/// <summary>Um backup de uma máquina, visto pelos arquivos do Drive.</summary>
public sealed record MachineJobStatus(
    string JobId,
    string Name,
    DateTimeOffset LastBackup,
    int Files,
    long TotalBytes,
    long LastSize,
    long? PreviousSize,
    bool IsLate);

/// <summary>Uma máquina que envia backups para esta pasta do Drive.</summary>
public sealed record MachineStatus
{
    /// <summary>Identificador da instalação, ou <c>nome:X</c> para arquivos de versões antigas.</summary>
    public required string Key { get; init; }

    /// <summary>Nome do computador.</summary>
    public required string Machine { get; init; }

    /// <summary>É este computador.</summary>
    public bool IsThisComputer { get; init; }

    /// <summary>Último arquivo enviado por um backup configurado (ou, sem nenhum, por um envio rápido).</summary>
    public DateTimeOffset LastBackup { get; init; }

    /// <summary>Quantidade de arquivos no Drive.</summary>
    public int Files { get; init; }

    /// <summary>Espaço usado no Drive.</summary>
    public long TotalBytes { get; init; }

    /// <summary>Passou do prazo sem mandar backup.</summary>
    public bool IsLate { get; init; }

    /// <summary>Outra máquina ativa usa o mesmo nome.</summary>
    public bool HasNameConflict { get; init; }

    /// <summary>O usuário pediu para não avisar mais desta máquina.</summary>
    public bool IsIgnored { get; init; }

    /// <summary>Backups da máquina, do mais novo para o mais antigo.</summary>
    public IReadOnlyList<MachineJobStatus> Jobs { get; init; } = [];
}

/// <summary>Um aviso sobre as máquinas.</summary>
/// <param name="Key">Chave estável, para não repetir o mesmo aviso no mesmo dia.</param>
/// <param name="Message">Texto pronto para a tela.</param>
public sealed record MachineAlert(string Key, string Message);

/// <summary>Espaço da conta do Drive. <paramref name="Limit"/> nulo quando a conta não tem limite próprio.</summary>
public sealed record DriveQuota(long? Limit, long Usage);

/// <summary>Situação de todas as máquinas que usam a pasta.</summary>
public sealed record MachineOverview(
    IReadOnlyList<MachineStatus> Machines,
    IReadOnlyList<MachineAlert> Alerts,
    int UnidentifiedFiles,
    long UnidentifiedBytes,
    DriveQuota? Quota = null);

/// <summary>Regras da análise.</summary>
/// <param name="LateAfterDays">Dias sem backup para avisar. Zero desliga.</param>
/// <param name="IgnoredKeys">Máquinas sem aviso.</param>
public sealed record MachineRules(int LateAfterDays, IReadOnlyCollection<string> IgnoredKeys);

/// <summary>Lê a lista de arquivos do Drive e diz quem está em dia, quem parou e quem tem nome repetido.</summary>
public static class MachineAnalyzer
{
    /// <summary>Prefixo da chave dos arquivos de versões sem identificador de instalação.</summary>
    public const string LegacyPrefix = "nome:";

    /// <summary>Uma máquina parada há mais tempo que isto não conta como nome repetido.</summary>
    public static readonly TimeSpan ConflictWindow = TimeSpan.FromDays(15);

    /// <summary>Tarefas do Envio rápido: são avulsas, então não têm atraso.</summary>
    public static bool IsQuickSend(string? jobId) =>
        jobId is not null
        && (jobId.StartsWith("paths-", StringComparison.Ordinal)
            || jobId.StartsWith("arquivo-", StringComparison.Ordinal)
            || jobId.Equals("postgres-local", StringComparison.Ordinal));

    /// <summary>Monta a situação.</summary>
    public static MachineOverview Analyze(
        IReadOnlyList<RemoteBackupFile> files,
        DateTimeOffset now,
        MachineRules rules,
        IInstallationIdentity self)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(self);

        var known = files.Where(file => file.JobId.Length > 0 && file.Machine.Length > 0 && file.CreatedTime is not null).ToList();
        var others = files.Except(known).ToList();

        // Arquivos de antes do identificador entram na máquina de mesmo nome, quando só existe uma.
        var idsByName = known
            .Where(file => file.InstallationId.Length > 0)
            .GroupBy(file => file.InstallationId, StringComparer.Ordinal)
            .Select(group => (Id: group.Key, Name: group.MaxBy(file => file.CreatedTime)!.Machine))
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Id).ToList(), StringComparer.OrdinalIgnoreCase);

        string KeyOf(RemoteBackupFile file)
        {
            if (file.InstallationId.Length > 0)
                return file.InstallationId;

            return idsByName.TryGetValue(file.Machine, out var ids) && ids.Count == 1
                ? ids[0]
                : LegacyPrefix + file.Machine.ToUpperInvariant();
        }

        var groups = known.GroupBy(KeyOf, StringComparer.Ordinal).ToList();
        var conflicts = FindConflicts(known, now);
        var machines = groups
            .Select(group => Describe(group.Key, group.ToList(), now, rules, self, conflicts, idsByName))
            .OrderByDescending(machine => machine.IsThisComputer)
            .ThenByDescending(machine => machine.IsLate || machine.HasNameConflict)
            .ThenBy(machine => machine.Machine, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new MachineOverview(machines, Alerts(machines, now), others.Count, others.Sum(file => file.Size ?? 0));
    }

    /// <summary>
    /// Instalações ativas com o mesmo nome: os períodos de envio das duas se cruzam. Uma máquina trocada por
    /// outra de mesmo nome não entra, porque a antiga parou antes de a nova começar.
    /// </summary>
    public static IReadOnlySet<string> FindConflicts(IReadOnlyList<RemoteBackupFile> files, DateTimeOffset now)
    {
        var spans = files
            .Where(file => file.InstallationId.Length > 0 && file.Machine.Length > 0 && file.CreatedTime is not null)
            .GroupBy(file => file.InstallationId, StringComparer.Ordinal)
            .Select(group =>
            {
                // Quem foi renomeado responde só pelo nome atual.
                var name = group.MaxBy(file => file.CreatedTime)!.Machine;
                var current = group.Where(file => string.Equals(file.Machine, name, StringComparison.OrdinalIgnoreCase)).ToList();
                return (Id: group.Key, Name: name, First: current.Min(file => file.CreatedTime!.Value), Last: current.Max(file => file.CreatedTime!.Value));
            })
            .Where(span => now - span.Last <= ConflictWindow)
            .ToList();

        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var left in spans)
        {
            foreach (var right in spans)
            {
                if (left.Id != right.Id
                    && string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase)
                    && left.First <= right.Last
                    && right.First <= left.Last)
                {
                    result.Add(left.Id);
                }
            }
        }

        return result;
    }

    private static MachineStatus Describe(
        string key,
        List<RemoteBackupFile> files,
        DateTimeOffset now,
        MachineRules rules,
        IInstallationIdentity self,
        IReadOnlySet<string> conflicts,
        Dictionary<string, List<string>> idsByName)
    {
        var jobs = files
            .GroupBy(file => file.JobId, StringComparer.Ordinal)
            .Select(group =>
            {
                var ordered = group.OrderByDescending(file => file.CreatedTime).ToList();
                var last = ordered[0];
                return new MachineJobStatus(
                    group.Key,
                    last.JobName.Length > 0 ? last.JobName : last.Name,
                    last.CreatedTime!.Value,
                    ordered.Count,
                    ordered.Sum(file => file.Size ?? 0),
                    last.Size ?? 0,
                    ordered.Count > 1 ? ordered[1].Size : null,
                    !IsQuickSend(group.Key) && IsLate(last, now, rules));
            })
            .OrderByDescending(job => job.LastBackup)
            .ToList();

        var newest = files.MaxBy(file => file.CreatedTime)!;
        var scheduled = files.Where(file => !IsQuickSend(file.JobId)).MaxBy(file => file.CreatedTime);
        var legacy = key.StartsWith(LegacyPrefix, StringComparison.Ordinal);

        // Se já há instalações identificadas com esse nome, os arquivos antigos são só histórico.
        var superseded = legacy && idsByName.ContainsKey(newest.Machine);
        var ignored = rules.IgnoredKeys.Contains(key);
        return new MachineStatus
        {
            Key = key,
            Machine = newest.Machine,
            IsThisComputer = string.Equals(key, self.Id, StringComparison.Ordinal)
                || (legacy && !superseded && string.Equals(newest.Machine, self.ComputerName, StringComparison.OrdinalIgnoreCase)),
            LastBackup = (scheduled ?? newest).CreatedTime!.Value,
            Files = files.Count,
            TotalBytes = files.Sum(file => file.Size ?? 0),
            IsLate = !superseded && scheduled is not null && IsLate(scheduled, now, rules),
            HasNameConflict = conflicts.Contains(key),
            IsIgnored = ignored,
            Jobs = jobs
        };
    }

    private static bool IsLate(RemoteBackupFile last, DateTimeOffset now, MachineRules rules)
    {
        if (rules.LateAfterDays <= 0)
            return false;

        // Um backup semanal não está atrasado no terceiro dia: vale o prazo do agendamento dele mais um dia.
        var hours = Math.Max(rules.LateAfterDays * 24, last.ExpectedEveryHours > 0 ? last.ExpectedEveryHours + 24 : 0);
        return now - last.CreatedTime!.Value > TimeSpan.FromHours(hours);
    }

    private static List<MachineAlert> Alerts(IReadOnlyList<MachineStatus> machines, DateTimeOffset now)
    {
        var alerts = new List<MachineAlert>();
        foreach (var group in machines
                     .Where(machine => machine.HasNameConflict && !machine.IsIgnored)
                     .GroupBy(machine => machine.Machine, StringComparer.OrdinalIgnoreCase))
        {
            alerts.Add(new MachineAlert(
                "nome-repetido:" + group.Key.ToUpperInvariant(),
                $"Dois ou mais computadores usam o nome {group.Key}. Nenhum apaga os backups do outro, mas troque o nome de um deles para saber de quem é cada backup."));
        }

        foreach (var machine in machines.Where(machine => machine.IsLate && !machine.IsIgnored))
        {
            alerts.Add(new MachineAlert(
                "atraso:" + machine.Key,
                $"{machine.Machine}{(machine.IsThisComputer ? " (este computador)" : string.Empty)} não manda backup {UsageText.Ago(now - machine.LastBackup)}."));
        }

        return alerts;
    }
}
