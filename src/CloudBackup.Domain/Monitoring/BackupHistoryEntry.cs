namespace CloudBackup.Domain.Monitoring;

/// <summary>Uma execução registrada no histórico deste computador.</summary>
public sealed record BackupHistoryEntry
{
    /// <summary>Tarefa.</summary>
    public string JobId { get; init; } = string.Empty;

    /// <summary>Nome da tarefa na hora da execução.</summary>
    public string JobName { get; init; } = string.Empty;

    /// <summary>Início.</summary>
    public DateTimeOffset StartedAt { get; init; }

    /// <summary>Duração total, em segundos.</summary>
    public double DurationSeconds { get; init; }

    /// <summary>Parte da duração gasta no envio ao Drive, em segundos.</summary>
    public double UploadSeconds { get; init; }

    /// <summary>Tamanho enviado, em bytes.</summary>
    public long SizeBytes { get; init; }

    /// <summary>Terminou bem.</summary>
    public bool Succeeded { get; init; }

    /// <summary>Enviado com senha no ZIP.</summary>
    public bool Encrypted { get; init; }

    /// <summary>Motivo da falha ou aviso.</summary>
    public string Message { get; init; } = string.Empty;
}
