using CloudBackup.Application.Dtos;
using CloudBackup.Application.UseCases;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Processes;
using CloudBackup.Domain.Scheduling;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Scheduling;
using CloudBackup.Tests.Support;
using CloudBackup.UI.Services;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.Scheduling;

/// <summary>
/// Backup agendado que não rodava: tarefa gravada desativada pelo botão Ativar, tarefa que não acordava
/// o computador e reparo automático do que já estava configurado.
/// </summary>
public sealed class ScheduledRunFixTests : TempWorkspace
{
    private static string TaskXml(string command, bool enabled, bool wakes) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Settings>
            <Enabled>{(enabled ? "true" : "false")}</Enabled>
            <StartWhenAvailable>true</StartWhenAvailable>
            {(wakes ? "<WakeToRun>true</WakeToRun>" : string.Empty)}
          </Settings>
          <Actions>
            <Exec>
              <Command>{command}</Command>
              <Arguments>--run</Arguments>
            </Exec>
          </Actions>
        </Task>
        """;

    [Fact]
    public async Task Status_reports_disabled_and_old_tasks()
    {
        var launch = PortableLaunchCommand.Resolve();
        var runner = new ScriptedProcessRunner();
        var service = new WindowsTaskSchedulerService(runner, Paths, new RecordingLogger(), elevated: false, hasBattery: () => false);

        runner.Handle = _ => ProcessResult.Completed(0, TaskXml(launch.FileName, enabled: false, wakes: false), string.Empty);
        var old = await service.GetStatusAsync();
        Assert.True(old.IsRegisteredInOs);
        Assert.False(old.IsEnabledInOs);
        Assert.True(old.IsOutdated);
        Assert.Contains("desativada", old.HumanReadableSummary, StringComparison.Ordinal);

        runner.Handle = _ => ProcessResult.Completed(0, TaskXml(launch.FileName, enabled: true, wakes: true), string.Empty);
        var current = await service.GetStatusAsync();
        Assert.True(current.IsEnabledInOs);
        Assert.False(current.IsOutdated);
        Assert.Contains("acorda", current.HumanReadableSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void Power_policy_reads_wake_timers_in_any_language()
    {
        const string portuguese = """
            Índice de Configurações Possíveis: 000
            Nome Amigável de Configuração Possível: Desativar
            Índice de Configurações Possíveis: 001
            Índice de Configurações de Correntes Alternadas Atuais: 0x00000001
            Índice de Configurações de Correntes Contínuas Atuais: 0x00000000
            """;
        const string english = """
            Possible Setting Index: 000
            Current AC Power Setting Index: 0x00000000
            Current DC Power Setting Index: 0x00000002
            """;

        var pt = WindowsPowerPolicy.ParseWakeTimers(portuguese);
        Assert.Equal(1, pt.OnPower);
        Assert.Equal(0, pt.OnBattery);
        Assert.Contains("Notebook", WindowsPowerPolicy.Describe(pt, hasBattery: true), StringComparison.Ordinal);
        Assert.Equal(string.Empty, WindowsPowerPolicy.Describe(pt, hasBattery: false));

        var en = WindowsPowerPolicy.ParseWakeTimers(english);
        Assert.Equal(0, en.OnPower);
        Assert.Contains("temporizadores", WindowsPowerPolicy.Describe(en, hasBattery: false), StringComparison.Ordinal);
        Assert.Equal(string.Empty, WindowsPowerPolicy.Describe(WindowsPowerPolicy.ParseWakeTimers("sem dados"), hasBattery: true));
    }

    [Fact]
    public async Task Activate_button_always_turns_the_schedule_on()
    {
        var (viewModel, store, scheduler) = await CreateAsync(enabled: false, Status.Missing());
        Assert.False(viewModel.ScheduleEnabled);

        await viewModel.ConfigureCommand.ExecuteAsync(null);

        var registered = Assert.Single(scheduler.Registered);
        Assert.True(registered.Enabled);
        Assert.True(store.Config.Schedule.Enabled);
        Assert.Equal("03:00", registered.TimeOfDay);
    }

    [Fact]
    public async Task Opening_the_app_repairs_an_old_task_left_disabled_by_the_old_button()
    {
        var (viewModel, store, scheduler) = await CreateAsync(enabled: false, Status.Registered(enabled: false, outdated: true));

        var registered = Assert.Single(scheduler.Registered);
        Assert.True(registered.Enabled);
        Assert.Equal("03:00", registered.TimeOfDay);
        Assert.True(store.Config.Schedule.Enabled);
        Assert.True(viewModel.HasRepairMessage);
        Assert.False(viewModel.HasUnsavedChanges);
    }

    [Fact]
    public async Task Opening_the_app_rewrites_an_old_task_and_recreates_a_missing_one()
    {
        var (_, _, outdated) = await CreateAsync(enabled: true, Status.Registered(enabled: true, outdated: true));
        Assert.Single(outdated.Registered);

        var (_, _, missing) = await CreateAsync(enabled: true, Status.Missing());
        Assert.Single(missing.Registered);
    }

    [Fact]
    public async Task Opening_the_app_leaves_alone_what_is_already_right_or_turned_off()
    {
        var (_, _, current) = await CreateAsync(enabled: true, Status.Registered(enabled: true, outdated: false));
        Assert.Empty(current.Registered);

        var (_, _, off) = await CreateAsync(enabled: false, Status.Missing());
        Assert.Empty(off.Registered);

        // Outra cópia do programa, que ainda existe, é dona da tarefa: não toma a tarefa dela.
        var otherCopy = Path.Combine(Root, "outra-copia", "CloudBackup.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(otherCopy)!);
        await File.WriteAllTextAsync(otherCopy, "exe");
        var (_, _, other) = await CreateAsync(enabled: true, Status.Registered(enabled: true, outdated: true, mismatchPath: otherCopy));
        Assert.Empty(other.Registered);

        // A pasta antiga não existe mais: reaponta para esta.
        var (_, _, moved) = await CreateAsync(enabled: true, Status.Registered(enabled: true, outdated: false, mismatchPath: Path.Combine(Root, "sumiu", "CloudBackup.exe")));
        Assert.Single(moved.Registered);
    }

    [Fact]
    public async Task Deactivate_turns_it_off_in_config_so_it_is_not_recreated()
    {
        var (viewModel, store, scheduler) = await CreateAsync(enabled: true, Status.Registered(enabled: true, outdated: false));

        await viewModel.RemoveCommand.ExecuteAsync(null);

        Assert.Equal(1, scheduler.Removed);
        Assert.False(store.Config.Schedule.Enabled);

        scheduler.Next = Status.Missing();
        await viewModel.LoadAsync();
        Assert.Empty(scheduler.Registered);
    }

    [Fact]
    public async Task Waits_for_the_internet_after_waking_up()
    {
        var logger = new RecordingLogger();
        var answers = new Queue<bool>([false, false, true]);

        var ready = await NetworkReadiness.WaitAsync(logger, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(1), _ => Task.FromResult(answers.Dequeue()));

        Assert.True(ready);
        Assert.Contains(logger.Information, line => line.Contains("Aguardando a internet", StringComparison.Ordinal));

        var never = await NetworkReadiness.WaitAsync(logger, TimeSpan.Zero, TimeSpan.FromMilliseconds(1), _ => Task.FromResult(false));
        Assert.False(never);
        Assert.NotEmpty(logger.Warnings);
    }

    [Fact]
    public void Old_config_without_upload_folder_name_keeps_sending()
    {
        var legacy = AppConfig.CreateDefault();
        legacy.GoogleDrive.TargetFolderId = "pasta123";
        legacy.GoogleDrive.Upload = new UploadSettings();
        legacy.Normalize();
        Assert.Equal(UploadFolderLayout.LegacyFolderName, legacy.GoogleDrive.Upload.FolderName);

        var fresh = AppConfig.CreateDefault();
        fresh.Normalize();
        Assert.Equal(string.Empty, fresh.GoogleDrive.Upload.FolderName);

        var named = AppConfig.CreateDefault();
        named.GoogleDrive.TargetFolderId = "pasta123";
        named.GoogleDrive.Upload.FolderName = "PoliPB";
        named.Normalize();
        Assert.Equal("PoliPB", named.GoogleDrive.Upload.FolderName);
    }

    [Fact]
    public async Task Run_on_a_disabled_task_explains_why_nothing_happens()
    {
        var runner = new ScriptedProcessRunner
        {
            Handle = _ => ProcessResult.Completed(1, string.Empty, "ERRO: a tarefa agendada \"\\CloudBackupPortable\\AutoBackup\" não pôde ser executada porque está desabilitada.")
        };
        var service = new WindowsTaskSchedulerService(runner, Paths, new RecordingLogger(), elevated: false);

        var error = await Assert.ThrowsAsync<CloudBackup.Domain.Exceptions.BackupExecutionException>(() => service.RunNowAsync());

        Assert.Contains("desativada", error.Message, StringComparison.Ordinal);
        Assert.Equal(["/Run", "/TN", WindowsTaskSchedulerService.TaskName], Assert.Single(runner.Calls).ArgumentList);

        runner.Handle = _ => ProcessResult.Completed(0, "ÊXITO", string.Empty);
        await service.RunNowAsync();
    }

    [Fact]
    public async Task Journal_keeps_start_and_end_of_the_last_automatic_run()
    {
        var journal = new ScheduledRunJournal(Paths);
        Assert.Null(await journal.ReadAsync());

        await journal.StartAsync();
        var running = await journal.ReadAsync();
        Assert.NotNull(running);
        Assert.Null(running.FinishedAt);

        await journal.FinishAsync(true, "1 backup enviado.");
        var done = await journal.ReadAsync();
        Assert.NotNull(done);
        Assert.Equal(running.StartedAt, done.StartedAt);
        Assert.True(done.Succeeded);
        Assert.True(File.Exists(Path.Combine(Paths.LogsDirectory, ScheduledRunJournal.FileName)));

        var now = DateTimeOffset.Now;
        Assert.Contains("concluída", SchedulerViewModel.DescribeLastRun(done, now).Text, StringComparison.Ordinal);
        Assert.Equal(false, SchedulerViewModel.DescribeLastRun(new ScheduledRunRecord(now.AddHours(-13), null, null, ""), now).Succeeded);
        Assert.Null(SchedulerViewModel.DescribeLastRun(new ScheduledRunRecord(now.AddMinutes(-1), null, null, ""), now).Succeeded);
        Assert.Contains("falhou", SchedulerViewModel.DescribeLastRun(new ScheduledRunRecord(now, now, false, "Sem internet."), now).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_button_confirms_the_scheduler_really_ran_the_backup()
    {
        var journal = new ScheduledRunJournal(Paths);
        var activity = new UiActivity();
        var (viewModel, _, scheduler) = await CreateAsync(enabled: true, Status.Registered(enabled: true, outdated: false), journal, activity);
        scheduler.OnRun = async () =>
        {
            await journal.StartAsync();
            await journal.FinishAsync(true, "Sucesso: 1. Falha: 0.");
        };

        await viewModel.TestRunCommand.ExecuteAsync(null);

        Assert.Equal(1, scheduler.Runs);
        Assert.False(activity.IsError, activity.Message);
        Assert.Contains("concluído", activity.Message, StringComparison.Ordinal);
        Assert.True(viewModel.LastRunSucceeded);
    }

    [Fact]
    public async Task Test_button_reports_a_disabled_task_and_a_backup_that_never_started()
    {
        var activity = new UiActivity();
        var (viewModel, _, scheduler) = await CreateAsync(enabled: true, Status.Registered(enabled: true, outdated: false), new ScheduledRunJournal(Paths), activity);
        viewModel.StartTimeout = TimeSpan.FromMilliseconds(50);

        await viewModel.TestRunCommand.ExecuteAsync(null);
        Assert.True(activity.IsError);
        Assert.Contains("não começou", activity.Message, StringComparison.Ordinal);

        scheduler.OnRun = () => throw new CloudBackup.Domain.Exceptions.BackupExecutionException("A tarefa está desativada no Agendador do Windows.");
        await viewModel.TestRunCommand.ExecuteAsync(null);
        Assert.True(activity.IsError);
        Assert.Contains("desativada", activity.Message, StringComparison.Ordinal);
    }

    private static async Task<(SchedulerViewModel ViewModel, MemoryConfiguration Store, FakeScheduler Scheduler)> CreateAsync(
        bool enabled, ScheduleStatusInfo status, IScheduledRunJournal? journal = null, UiActivity? activity = null)
    {
        var store = new MemoryConfiguration();
        store.Config.Schedule.Enabled = enabled;
        store.Config.Schedule.TimeOfDay = "03:00";
        var scheduler = new FakeScheduler { Next = status };
        var viewModel = new SchedulerViewModel(new ConfigSectionStore(store, store), scheduler, activity ?? new UiActivity(), journal)
        {
            PollInterval = TimeSpan.FromMilliseconds(5)
        };
        await viewModel.LoadAsync();
        return (viewModel, store, scheduler);
    }

    private static class Status
    {
        public static ScheduleStatusInfo Missing() =>
            ScheduleStatusInfo.NotRegistered(ScheduleStatusInfo.WindowsPlatform, "Nenhum agendamento.");

        public static ScheduleStatusInfo Registered(bool enabled, bool outdated, string? mismatchPath = null) => new(
            true,
            ScheduleStatusInfo.WindowsPlatform,
            mismatchPath ?? PortableLaunchCommand.Resolve().FileName,
            mismatchPath is not null,
            "Registrado.",
            enabled,
            outdated);
    }

    private sealed class FakeScheduler : ITaskSchedulerService
    {
        public required ScheduleStatusInfo Next { get; set; }

        public List<ScheduleSettings> Registered { get; } = [];

        public int Removed { get; private set; }

        public Func<Task>? OnRun { get; set; }

        public int Runs { get; private set; }

        public Task RunNowAsync(CancellationToken cancellationToken = default)
        {
            Runs++;
            return OnRun?.Invoke() ?? Task.CompletedTask;
        }

        public Task<ScheduleStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(Next);

        public Task RegisterOrUpdateScheduleAsync(ScheduleSettings settings, CancellationToken cancellationToken = default)
        {
            Registered.Add(settings);
            Next = new ScheduleStatusInfo(true, ScheduleStatusInfo.WindowsPlatform, PortableLaunchCommand.Resolve().FileName, false, "Registrado.", settings.Enabled, false);
            return Task.CompletedTask;
        }

        public Task UnregisterScheduleAsync(CancellationToken cancellationToken = default)
        {
            Removed++;
            Next = Status.Missing();
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryConfiguration : ILoadConfigurationUseCase, ISaveConfigurationUseCase
    {
        public AppConfigDto Config { get; private set; } = new();

        public Task<LoadConfigurationResult> ExecuteAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(LoadConfigurationResult.Ok(Config, "config.json"));

        public Task<SaveConfigurationResult> ExecuteAsync(AppConfigDto config, CancellationToken cancellationToken = default)
        {
            Config = config;
            return Task.FromResult(SaveConfigurationResult.Ok());
        }
    }
}
