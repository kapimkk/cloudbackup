using CloudBackup.Application.Dtos;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;

namespace CloudBackup.Application.Mapping;

/// <summary>
/// Converte o modelo de domínio nos DTOs da aplicação e o caminho inverso.
/// </summary>
public static class ConfigurationMapper
{
    /// <summary>Copia a configuração de domínio para um DTO.</summary>
    public static AppConfigDto ToDto(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return new AppConfigDto
        {
            SchemaVersion = config.SchemaVersion,
            GoogleDrive = ToDto(config.GoogleDrive ?? new GoogleDriveSettings()),
            Schedule = ToDto(config.Schedule ?? new ScheduleSettings()),
            Workspace = ToDto(config.Workspace ?? new WorkspaceSettings()),
            BackupJobs = (config.BackupJobs ?? []).Select(ToDto).ToList(),
            Notifications = new NotificationSettingsDto
            {
                NotifyOnFailure = config.Notifications?.NotifyOnFailure ?? true,
                NotifyOnSuccess = config.Notifications?.NotifyOnSuccess ?? false,
                NotifyOnLateMachine = config.Notifications?.NotifyOnLateMachine ?? true,
                LateAfterDays = config.Notifications?.LateAfterDays ?? 2,
                IgnoredMachines = config.Notifications?.IgnoredMachines?.ToList() ?? []
            },
            LogCleanup = ToDto(config.LogCleanup ?? new LogCleanupSettings())
        };
    }

    private static LogCleanupSettingsDto ToDto(LogCleanupSettings settings)
    {
        return new LogCleanupSettingsDto
        {
            Schedule = ToDto(settings.Schedule ?? new ScheduleSettings()),
            Rules = (settings.Rules ?? []).Select(rule => new LogCleanupRuleDto
            {
                Id = rule.Id,
                Name = rule.Name,
                IsEnabled = rule.IsEnabled,
                FolderPath = rule.FolderPath,
                Extensions = rule.Extensions?.ToList() ?? [],
                OlderThanDays = rule.OlderThanDays,
                IncludeSubfolders = rule.IncludeSubfolders,
                DeleteEmptyFolders = rule.DeleteEmptyFolders
            }).ToList()
        };
    }

    private static LogCleanupSettings ToDomain(LogCleanupSettingsDto dto)
    {
        return new LogCleanupSettings
        {
            Schedule = ToDomain(dto.Schedule ?? new ScheduleSettingsDto()),
            Rules = (dto.Rules ?? []).Where(rule => rule is not null).Select(rule => new LogCleanupRule
            {
                Id = rule.Id ?? string.Empty,
                Name = rule.Name ?? string.Empty,
                IsEnabled = rule.IsEnabled,
                FolderPath = rule.FolderPath ?? string.Empty,
                Extensions = rule.Extensions?.ToList() ?? [],
                OlderThanDays = rule.OlderThanDays,
                IncludeSubfolders = rule.IncludeSubfolders,
                DeleteEmptyFolders = rule.DeleteEmptyFolders
            }).ToList()
        };
    }

    /// <summary>Copia um DTO para o modelo de domínio.</summary>
    public static AppConfig ToDomain(AppConfigDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var config = new AppConfig
        {
            SchemaVersion = dto.SchemaVersion,
            GoogleDrive = ToDomain(dto.GoogleDrive ?? new GoogleDriveSettingsDto()),
            Schedule = ToDomain(dto.Schedule ?? new ScheduleSettingsDto()),
            Workspace = ToDomain(dto.Workspace ?? new WorkspaceSettingsDto()),
            BackupJobs = (dto.BackupJobs ?? []).Select(ToDomain).ToList(),
            Notifications = new NotificationSettings
            {
                NotifyOnFailure = dto.Notifications?.NotifyOnFailure ?? true,
                NotifyOnSuccess = dto.Notifications?.NotifyOnSuccess ?? false,
                NotifyOnLateMachine = dto.Notifications?.NotifyOnLateMachine ?? true,
                LateAfterDays = dto.Notifications?.LateAfterDays ?? 2,
                IgnoredMachines = dto.Notifications?.IgnoredMachines?.ToList() ?? []
            },
            LogCleanup = ToDomain(dto.LogCleanup ?? new LogCleanupSettingsDto())
        };

        config.Normalize();
        return config;
    }

    /// <summary>Copia um modelo de comando para o DTO exibido na interface.</summary>
    public static DbCommandTemplateDto ToDto(DbCommandTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        var variables = template.EnvironmentVariables ?? [];
        var environment = variables.Count == 0
            ? "Nenhuma"
            : string.Join(", ", variables.Select(variable => $"{variable.Name}={variable.ValueTemplate}"));

        var placeholders = template.Placeholders is { Count: > 0 }
            ? string.Join(" ", template.Placeholders)
            : "{host} {port} {user} {password} {database} {output}";

        return new DbCommandTemplateDto
        {
            EngineKey = template.EngineKey,
            DisplayName = template.DisplayName,
            CommandTemplate = template.CommandTemplate,
            DefaultExtension = template.DefaultExtension,
            IncludesPasswordInArguments = template.IncludesPasswordInArguments,
            Description = template.Description,
            EnvironmentSummary = environment,
            PlaceholderSummary = placeholders
        };
    }

    private static GoogleDriveSettingsDto ToDto(GoogleDriveSettings settings)
    {
        return new GoogleDriveSettingsDto
        {
            AuthType = settings.AuthType,
            CredentialsFilePath = settings.CredentialsFilePath,
            TargetFolderId = settings.TargetFolderId,
            AccountEmail = settings.AccountEmail ?? string.Empty,
            Upload = new UploadSettingsDto
            {
                FolderName = settings.Upload?.FolderName ?? string.Empty,
                FolderId = settings.Upload?.FolderId ?? string.Empty,
                SubfolderPerComputer = settings.Upload?.SubfolderPerComputer ?? false,
                SubfolderPerType = settings.Upload?.SubfolderPerType ?? false,
                SubfolderPerJob = settings.Upload?.SubfolderPerJob ?? false,
                SubfolderPerMonth = settings.Upload?.SubfolderPerMonth ?? false
            }
        };
    }

    private static ScheduleSettingsDto ToDto(ScheduleSettings settings)
    {
        return new ScheduleSettingsDto
        {
            Enabled = settings.Enabled,
            Frequency = settings.Frequency,
            TimeOfDay = settings.TimeOfDay,
            DaysOfWeek = settings.DaysOfWeek?.ToList() ?? [],
            IntervalHours = settings.IntervalHours,
            CustomCronExpression = settings.CustomCronExpression,
            CronOrTimeExpression = settings.CronOrTimeExpression
        };
    }

    private static BackupJobDto ToDto(BackupJob job)
    {
        return new BackupJobDto
        {
            Id = job.Id,
            Name = job.Name,
            IsEnabled = job.IsEnabled,
            Type = job.Type,
            SourcePaths = job.SourcePaths?.ToList() ?? [],
            DatabaseConfig = job.DatabaseConfig is null ? null : ToDto(job.DatabaseConfig),
            CompressToZip = job.CompressToZip,
            RetentionCount = job.RetentionCount,
            KeepLocalCopy = job.KeepLocalCopy,
            EncryptZip = job.EncryptZip,
            ZipPassword = job.ZipPassword ?? string.Empty
        };
    }

    private static DatabaseConfigDto ToDto(DatabaseConfig database)
    {
        return new DatabaseConfigDto
        {
            EngineKey = database.EngineKey,
            Host = database.Host,
            Port = database.Port,
            DatabaseName = database.DatabaseName,
            BackupAllDatabases = database.BackupAllDatabases,
            SelectedDatabases = database.SelectedDatabases?.ToList() ?? [],
            Username = database.Username,
            Password = database.Password,
            ExtraArgs = database.ExtraArgs
        };
    }

    private static WorkspaceSettingsDto ToDto(WorkspaceSettings settings)
    {
        return new WorkspaceSettingsDto
        {
            PgDumpPath = settings.PgDumpPath,
            PsqlPath = settings.PsqlPath,
            MySqlDumpPath = settings.MySqlDumpPath,
            MySqlPath = settings.MySqlPath,
            PostgresHost = settings.PostgresHost,
            PostgresPort = settings.PostgresPort,
            PostgresUsername = settings.PostgresUsername,
            PostgresPassword = settings.PostgresPassword,
            ProtectPasswords = settings.ProtectPasswords,
            PasswordsTravelWithFolder = settings.PasswordsTravelWithFolder
        };
    }

    private static WorkspaceSettings ToDomain(WorkspaceSettingsDto dto)
    {
        return new WorkspaceSettings
        {
            PgDumpPath = dto.PgDumpPath?.Trim() ?? string.Empty,
            PsqlPath = dto.PsqlPath?.Trim() ?? string.Empty,
            MySqlDumpPath = dto.MySqlDumpPath?.Trim() ?? string.Empty,
            MySqlPath = dto.MySqlPath?.Trim() ?? string.Empty,
            PostgresHost = dto.PostgresHost?.Trim() ?? string.Empty,
            PostgresPort = dto.PostgresPort,
            PostgresUsername = dto.PostgresUsername?.Trim() ?? string.Empty,
            PostgresPassword = dto.PostgresPassword ?? string.Empty,
            ProtectPasswords = dto.ProtectPasswords,
            PasswordsTravelWithFolder = dto.PasswordsTravelWithFolder
        };
    }

    private static GoogleDriveSettings ToDomain(GoogleDriveSettingsDto dto)
    {
        return new GoogleDriveSettings
        {
            AuthType = dto.AuthType,
            CredentialsFilePath = dto.CredentialsFilePath?.Trim() ?? string.Empty,
            TargetFolderId = dto.TargetFolderId?.Trim() ?? string.Empty,
            AccountEmail = dto.AccountEmail?.Trim() ?? string.Empty,
            Upload = new UploadSettings
            {
                FolderName = dto.Upload?.FolderName?.Trim() ?? string.Empty,
                FolderId = dto.Upload?.FolderId?.Trim() ?? string.Empty,
                SubfolderPerComputer = dto.Upload?.SubfolderPerComputer ?? false,
                SubfolderPerType = dto.Upload?.SubfolderPerType ?? false,
                SubfolderPerJob = dto.Upload?.SubfolderPerJob ?? false,
                SubfolderPerMonth = dto.Upload?.SubfolderPerMonth ?? false
            }
        };
    }

    private static ScheduleSettings ToDomain(ScheduleSettingsDto dto)
    {
        return new ScheduleSettings
        {
            Enabled = dto.Enabled,
            Frequency = dto.Frequency,
            TimeOfDay = dto.TimeOfDay?.Trim() ?? string.Empty,
            DaysOfWeek = dto.DaysOfWeek?.ToList() ?? [],
            IntervalHours = dto.IntervalHours,
            CustomCronExpression = dto.CustomCronExpression?.Trim() ?? string.Empty,
            CronOrTimeExpression = dto.CronOrTimeExpression?.Trim() ?? string.Empty
        };
    }

    private static BackupJob ToDomain(BackupJobDto dto)
    {
        return new BackupJob
        {
            Id = dto.Id?.Trim() ?? string.Empty,
            Name = dto.Name?.Trim() ?? string.Empty,
            IsEnabled = dto.IsEnabled,
            Type = dto.Type,
            SourcePaths = dto.SourcePaths?
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => path.Trim())
                .ToList() ?? [],
            DatabaseConfig = dto.DatabaseConfig is null ? null : ToDomain(dto.DatabaseConfig),
            CompressToZip = dto.CompressToZip,
            RetentionCount = dto.RetentionCount,
            KeepLocalCopy = dto.KeepLocalCopy,
            EncryptZip = dto.EncryptZip,
            ZipPassword = dto.ZipPassword ?? string.Empty
        };
    }

    private static DatabaseConfig ToDomain(DatabaseConfigDto dto)
    {
        return new DatabaseConfig
        {
            EngineKey = dto.EngineKey?.Trim() ?? string.Empty,
            Host = dto.Host?.Trim() ?? string.Empty,
            Port = dto.Port,
            DatabaseName = dto.DatabaseName?.Trim() ?? string.Empty,
            BackupAllDatabases = dto.BackupAllDatabases,
            SelectedDatabases = dto.SelectedDatabases?
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim())
                .ToList() ?? [],
            Username = dto.Username?.Trim() ?? string.Empty,
            Password = dto.Password ?? string.Empty,
            ExtraArgs = dto.ExtraArgs?.Trim() ?? string.Empty
        };
    }
}
