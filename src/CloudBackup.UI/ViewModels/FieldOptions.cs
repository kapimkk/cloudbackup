using CloudBackup.Domain.Enums;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Listas fixas de opções exibidas nos formulários.
/// </summary>
public static class FieldOptions
{
    /// <summary>Tipos de autenticação do Google Drive.</summary>
    public static IReadOnlyList<EnumOption<AuthType>> AuthTypes { get; } =
    [
        new() { Value = AuthType.OAuthDesktop, Label = "Minha conta Google (recomendado para Gmail)" },
        new() { Value = AuthType.ServiceAccount, Label = "Conta de serviço (Google Workspace / empresas)" }
    ];

    /// <summary>Frequências de agendamento.</summary>
    public static IReadOnlyList<EnumOption<ScheduleFrequency>> Frequencies { get; } =
    [
        new() { Value = ScheduleFrequency.Daily, Label = "Diária" },
        new() { Value = ScheduleFrequency.Weekly, Label = "Semanal" },
        new() { Value = ScheduleFrequency.Hourly, Label = "A cada N horas" },
        new() { Value = ScheduleFrequency.CustomCron, Label = "Avançado (expressão cron)" }
    ];

    /// <summary>Tipos de tarefa.</summary>
    public static IReadOnlyList<EnumOption<BackupJobType>> JobTypes { get; } =
    [
        new() { Value = BackupJobType.FilesAndFolders, Label = "Arquivos e pastas" },
        new() { Value = BackupJobType.Database, Label = "Banco de dados" }
    ];

    /// <summary>Localiza a opção de autenticação correspondente ao valor.</summary>
    public static EnumOption<AuthType> ForAuth(AuthType value) => Find(AuthTypes, value);

    /// <summary>Localiza a opção de frequência correspondente ao valor.</summary>
    public static EnumOption<ScheduleFrequency> ForFrequency(ScheduleFrequency value) => Find(Frequencies, value);

    /// <summary>Localiza a opção de tipo de tarefa correspondente ao valor.</summary>
    public static EnumOption<BackupJobType> ForJobType(BackupJobType value) => Find(JobTypes, value);

    private static EnumOption<TEnum> Find<TEnum>(IReadOnlyList<EnumOption<TEnum>> options, TEnum value)
        where TEnum : struct, Enum
    {
        foreach (var option in options)
        {
            if (EqualityComparer<TEnum>.Default.Equals(option.Value, value))
                return option;
        }

        throw new InvalidOperationException($"O valor '{value}' não é suportado pela interface.");
    }
}
