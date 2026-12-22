using CloudBackup.Domain.Enums;

namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Documento raiz de <c>config.json</c>.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Versão de esquema compreendida por esta fase.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Versão gravada no arquivo.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Destino Google Drive.</summary>
    public GoogleDriveSettings GoogleDrive { get; set; } = new();

    /// <summary>Agendamento desejado.</summary>
    public ScheduleSettings Schedule { get; set; } = new();

    /// <summary>Caminhos dos programas e o PostgreSQL local.</summary>
    public WorkspaceSettings Workspace { get; set; } = new();

    /// <summary>Tarefas de backup.</summary>
    public List<BackupJob> BackupJobs { get; set; } = [];

    /// <summary>Avisos ao fim das execuções automáticas.</summary>
    public NotificationSettings Notifications { get; set; } = new();

    /// <summary>Limpeza automática de arquivos de log.</summary>
    public LogCleanupSettings LogCleanup { get; set; } = new();

    /// <summary>
    /// Configuração inicial criada quando <c>config.json</c> ainda não existe.
    /// As tarefas de exemplo nascem desabilitadas.
    /// </summary>
    public static AppConfig CreateDefault()
    {
        return new AppConfig
        {
            SchemaVersion = CurrentSchemaVersion,
            GoogleDrive = new GoogleDriveSettings
            {
                AuthType = AuthType.ServiceAccount,
                CredentialsFilePath = string.Empty,
                TargetFolderId = string.Empty
            },
            Schedule = new ScheduleSettings
            {
                Enabled = false,
                Frequency = ScheduleFrequency.Daily,
                TimeOfDay = "02:00",
                DaysOfWeek = [DayOfWeek.Monday],
                IntervalHours = 6,
                CustomCronExpression = string.Empty,
                CronOrTimeExpression = "02:00"
            },
            Workspace = new WorkspaceSettings(),
            BackupJobs =
            [
                new BackupJob
                {
                    Id = "00000000-0000-0000-0000-000000000001",
                    Name = "Exemplo - arquivos locais",
                    IsEnabled = false,
                    Type = BackupJobType.FilesAndFolders,
                    SourcePaths = [],
                    DatabaseConfig = null,
                    CompressToZip = true,
                    RetentionCount = 7
                },
                new BackupJob
                {
                    Id = "00000000-0000-0000-0000-000000000002",
                    Name = "Exemplo - PostgreSQL",
                    IsEnabled = false,
                    Type = BackupJobType.Database,
                    SourcePaths = [],
                    DatabaseConfig = new DatabaseConfig
                    {
                        EngineKey = "postgres",
                        Host = "localhost",
                        Port = 5432,
                        DatabaseName = "exemplo",
                        Username = "usuario",
                        Password = string.Empty,
                        ExtraArgs = string.Empty
                    },
                    CompressToZip = true,
                    RetentionCount = 14
                }
            ]
        };
    }

    /// <summary>
    /// Completa listas e objetos ausentes depois da leitura do JSON.
    /// Não grava o arquivo.
    /// </summary>
    public void Normalize()
    {
        if (SchemaVersion == 0)
            SchemaVersion = CurrentSchemaVersion;

        GoogleDrive ??= new GoogleDriveSettings();
        GoogleDrive.CredentialsFilePath ??= string.Empty;
        GoogleDrive.TargetFolderId ??= string.Empty;
        GoogleDrive.Upload ??= new UploadSettings();
        GoogleDrive.Upload.FolderName = GoogleDrive.Upload.FolderName?.Trim() ?? string.Empty;
        GoogleDrive.Upload.FolderId = GoogleDrive.Upload.FolderId?.Trim() ?? string.Empty;
        if (GoogleDrive.Upload.FolderName.Length == 0 && !string.IsNullOrWhiteSpace(GoogleDrive.TargetFolderId))
        {
            // config.json de antes da 1.4.2: já enviava para o Drive, então continua enviando, agora dentro
            // de uma pasta com nome padrão, sem o backup agendado parar até alguém abrir a tela.
            GoogleDrive.Upload.FolderName = UploadFolderLayout.LegacyFolderName;
        }

        Schedule ??= new ScheduleSettings();
        Schedule.Normalize();

        Workspace ??= new WorkspaceSettings();
        Workspace.Normalize();

        Notifications ??= new NotificationSettings();
        Notifications.LateAfterDays = Math.Clamp(Notifications.LateAfterDays, 0, 365);
        Notifications.IgnoredMachines = Notifications.IgnoredMachines?
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? [];
        LogCleanup ??= new LogCleanupSettings();
        LogCleanup.Normalize();

        BackupJobs = BackupJobs?.Where(job => job is not null).ToList() ?? [];

        foreach (var job in BackupJobs)
        {
            job.Id ??= string.Empty;
            job.Name ??= string.Empty;
            job.ZipPassword ??= string.Empty;
            job.SourcePaths = job.SourcePaths?.Where(path => path is not null).ToList() ?? [];

            if (job.DatabaseConfig is null)
                continue;

            job.DatabaseConfig.Normalize();
        }
    }

    /// <summary>
    /// Regras mínimas para persistir a configuração sem executar o backup.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (SchemaVersion <= 0)
            errors.Add("A versão do esquema deve ser maior que zero.");

        if (SchemaVersion > CurrentSchemaVersion)
        {
            errors.Add(
                $"A versão do esquema {SchemaVersion} é mais nova do que esta aplicação suporta ({CurrentSchemaVersion}).");
        }

        if (GoogleDrive is null)
            errors.Add("As configurações do Google Drive são obrigatórias.");
        else if (!Enum.IsDefined(GoogleDrive.AuthType))
            errors.Add("O tipo de autenticação do Google Drive é inválido.");

        if (Schedule is null)
        {
            errors.Add("As configurações de agendamento são obrigatórias.");
        }
        else
        {
            errors.AddRange(Schedule.Validate());
        }

        if (LogCleanup is not null)
            errors.AddRange(LogCleanup.Validate());

        if (BackupJobs is null)
        {
            errors.Add("A lista de tarefas é obrigatória.");
            return errors;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var job in BackupJobs)
        {
            if (job is null)
            {
                errors.Add("A lista de tarefas contém um item nulo.");
                continue;
            }

            var label = string.IsNullOrWhiteSpace(job.Name) ? job.Id : job.Name;

            if (string.IsNullOrWhiteSpace(job.Id))
                errors.Add("Toda tarefa precisa de um identificador.");
            else if (!ids.Add(job.Id.Trim()))
                errors.Add($"O identificador de tarefa '{job.Id}' está duplicado.");

            if (string.IsNullOrWhiteSpace(job.Name))
                errors.Add($"A tarefa '{job.Id}' precisa de um nome.");

            if (job.RetentionCount < 0)
                errors.Add($"A tarefa '{label}' não pode ter retenção negativa.");

            if (!Enum.IsDefined(job.Type))
                errors.Add($"A tarefa '{label}' tem um tipo inválido.");

            var paths = job.SourcePaths ?? [];
            if (job.IsEnabled && job.Type == BackupJobType.FilesAndFolders && paths.All(string.IsNullOrWhiteSpace))
                errors.Add($"A tarefa habilitada '{label}' precisa de ao menos um caminho de origem.");

            if (job.Type != BackupJobType.Database)
                continue;

            if (job.DatabaseConfig is null)
            {
                errors.Add($"A tarefa '{label}' é de banco de dados e precisa da configuração correspondente.");
                continue;
            }

            var database = job.DatabaseConfig;
            database.Normalize();
            if (string.IsNullOrWhiteSpace(database.EngineKey))
                errors.Add($"A tarefa '{label}' precisa da chave do motor de banco (por exemplo, postgres).");

            if (string.IsNullOrWhiteSpace(database.Host))
                errors.Add($"A tarefa '{label}' precisa do host do banco.");

            if (database.Port is < 1 or > 65535)
                errors.Add($"A tarefa '{label}' precisa de uma porta entre 1 e 65535.");

            if (!database.BackupAllDatabases && database.SelectedDatabases.Count == 0)
                errors.Add($"A tarefa '{label}' precisa de ao menos um banco, ou do backup de todos os bancos.");

            if (string.IsNullOrWhiteSpace(database.Username))
                errors.Add($"A tarefa '{label}' precisa do usuário do banco.");
        }

        return errors;
    }
}
