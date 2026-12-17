using System.Text;
using System.Xml.Linq;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;
using CloudBackup.Domain.Scheduling;
using CloudBackup.Infrastructure.Scheduling;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Scheduling;

public sealed class TaskSchedulerServiceTests : TempWorkspace
{
    [Fact]
    public async Task Windows_register_writes_hidden_task_with_working_directory_and_missed_start()
    {
        var runner = new ScriptedProcessRunner();
        string? xmlText = null;
        runner.Handle = execution =>
        {
            var path = Argument(execution, "/XML");
            xmlText = File.ReadAllText(path, Encoding.Unicode);
            return ProcessResult.Completed(0);
        };
        var service = new WindowsTaskSchedulerService(runner, Paths, new RecordingLogger(), elevated: false);
        var settings = new ScheduleSettings
        {
            Enabled = true,
            Frequency = ScheduleFrequency.Weekly,
            TimeOfDay = "02:00",
            DaysOfWeek = [DayOfWeek.Monday, DayOfWeek.Friday]
        };

        await service.RegisterOrUpdateScheduleAsync(settings);

        var call = Assert.Single(runner.Calls);
        Assert.Equal("schtasks.exe", call.FileName);
        Assert.Equal(
            ["/Create", "/TN", WindowsTaskSchedulerService.TaskName, "/XML", Argument(call, "/XML"), "/F"],
            call.ArgumentList);
        Assert.NotNull(xmlText);
        var document = XDocument.Parse(xmlText);
        Assert.Equal("true", Value(document, "Hidden"));
        Assert.Equal("true", Value(document, "StartWhenAvailable"));
        Assert.Equal("true", Value(document, "WakeToRun"));
        Assert.Equal("true", Value(document, "Enabled"));
        Assert.Equal("LeastPrivilege", Value(document, "RunLevel"));
        Assert.Equal("InteractiveToken", Value(document, "LogonType"));
        Assert.Contains("Monday", LocalNames(document), StringComparer.Ordinal);
        Assert.Contains("Friday", LocalNames(document), StringComparer.Ordinal);
        var launch = PortableLaunchCommand.Resolve();
        Assert.Equal(launch.FileName, Value(document, "Command"));
        Assert.Equal(launch.WindowsArguments(), Value(document, "Arguments"));
        Assert.Equal(launch.WorkingDirectory, Value(document, "WorkingDirectory"));
        Assert.Contains("--run", Value(document, "Arguments"), StringComparison.Ordinal);
        Assert.False(File.Exists(Argument(call, "/XML")));
    }

    [Fact]
    public async Task Windows_register_as_administrator_keeps_highest_privileges()
    {
        var runner = new ScriptedProcessRunner();
        string? xmlText = null;
        runner.Handle = execution =>
        {
            xmlText = File.ReadAllText(Argument(execution, "/XML"), Encoding.Unicode);
            return ProcessResult.Completed(0);
        };
        var service = new WindowsTaskSchedulerService(runner, Paths, new RecordingLogger(), elevated: true);

        await service.RegisterOrUpdateScheduleAsync(DailyAt("02:00"));

        Assert.NotNull(xmlText);
        Assert.Equal("HighestAvailable", Value(XDocument.Parse(xmlText), "RunLevel"));
    }

    [Fact]
    public void Windows_xml_escapes_paths_and_maps_simple_cron()
    {
        var launch = new PortableLaunchCommand(
            @"C:\Meus Programas\Backup\CloudBackup.exe",
            ["--run"],
            @"C:\Meus & Programas");
        var daily = WindowsScheduledTaskXml.Create(DailyAt("02:00"), launch, @"PC\Usuario");
        var hourly = WindowsScheduledTaskXml.Create(
            new ScheduleSettings { Frequency = ScheduleFrequency.Hourly, IntervalHours = 6, TimeOfDay = "02:00" },
            launch,
            "Usuario");
        var fromCron = WindowsScheduledTaskXml.Create(
            new ScheduleSettings { Frequency = ScheduleFrequency.CustomCron, CustomCronExpression = "0 2 * * 1,5" },
            launch,
            "Usuario");

        var text = daily.ToString();
        Assert.Contains("Meus &amp; Programas", text, StringComparison.Ordinal);
        Assert.Equal(@"C:\Meus Programas\Backup\CloudBackup.exe", WindowsScheduledTaskXml.ReadExecution(text).FileName);
        Assert.Equal("--run", WindowsScheduledTaskXml.ReadExecution(text).Arguments);
        Assert.Contains("PT6H", hourly.ToString(), StringComparison.Ordinal);
        Assert.Contains("Monday", LocalNames(fromCron), StringComparer.Ordinal);
        Assert.Contains("Friday", LocalNames(fromCron), StringComparer.Ordinal);

        var blocked = new ScheduleSettings { Frequency = ScheduleFrequency.CustomCron, CustomCronExpression = "15 3 1 * *" };
        var exception = Assert.Throws<BackupExecutionException>(() => WindowsScheduledTaskXml.Create(blocked, launch, "Usuario"));
        Assert.Contains("não mapeia", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Windows_query_reports_path_mismatch_and_access_denied()
    {
        var runner = new ScriptedProcessRunner();
        var service = new WindowsTaskSchedulerService(runner, Paths, new RecordingLogger(), elevated: false);
        runner.Handle = _ => ProcessResult.Completed(1, string.Empty, "ERROR: The system cannot find the file specified.");

        var missing = await service.GetStatusAsync();

        Assert.False(missing.IsRegisteredInOs);
        Assert.Equal(ScheduleStatusInfo.WindowsPlatform, missing.PlatformName);
        Assert.False(missing.PathMismatchWarning);

        runner.Handle = _ => ProcessResult.Completed(0, MovedTaskXml(), string.Empty);
        var moved = await service.GetStatusAsync();
        Assert.True(moved.IsRegisteredInOs);
        Assert.True(moved.PathMismatchWarning);
        Assert.Equal(@"D:\pasta antiga\CloudBackup.exe", moved.RegisteredExecutablePath);

        var launch = PortableLaunchCommand.Resolve();
        runner.Handle = _ => ProcessResult.Completed(0, CurrentTaskXml(launch), string.Empty);
        var current = await service.GetStatusAsync();
        Assert.False(current.PathMismatchWarning);

        runner.Handle = _ => ProcessResult.Completed(1, string.Empty, "ERROR: Access is denied.");
        var denied = await Assert.ThrowsAsync<BackupExecutionException>(() => service.RegisterOrUpdateScheduleAsync(DailyAt("02:00")));
        Assert.Contains("recusou", denied.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Windows_delete_uses_force_and_accepts_an_already_missing_task()
    {
        var runner = new ScriptedProcessRunner { Handle = _ => ProcessResult.Completed(1, string.Empty, "ERROR: The system cannot find the file specified.") };
        var service = new WindowsTaskSchedulerService(runner, Paths, new RecordingLogger(), elevated: false);

        await service.UnregisterScheduleAsync();

        var call = Assert.Single(runner.Calls);
        Assert.Equal(["/Delete", "/TN", WindowsTaskSchedulerService.TaskName, "/F"], call.ArgumentList);
    }

    [Fact]
    public async Task Linux_update_preserves_foreign_lines_and_remove_drops_only_the_marker()
    {
        var existing = "0 1 * * * echo keep\n30 4 * * * /tmp/old --run # CloudBackupPortable_ManagedTask\n";
        var written = new List<string>();
        var runner = new ScriptedProcessRunner
        {
            Handle = execution =>
            {
                if (execution.ArgumentList![0] == "-l")
                    return ProcessResult.Completed(0, existing, string.Empty);

                written.Add(File.ReadAllText(execution.ArgumentList[0]));
                return ProcessResult.Completed(0);
            }
        };
        var service = new LinuxCrontabService(runner, Paths, new RecordingLogger());

        await service.RegisterOrUpdateScheduleAsync(DailyAt("02:00"));

        var content = Assert.Single(written);
        Assert.Contains("0 1 * * * echo keep", content, StringComparison.Ordinal);
        Assert.DoesNotContain("/tmp/old", content, StringComparison.Ordinal);
        Assert.Contains("# CloudBackupPortable_ManagedTask", content, StringComparison.Ordinal);
        Assert.Contains("--run", content, StringComparison.Ordinal);
        Assert.Contains("cron-bootstrap.log", content, StringComparison.Ordinal);
        Assert.Contains("cd \"", content, StringComparison.Ordinal);
        Assert.Equal(2, content.TrimEnd('\n').Split('\n').Length);

        written.Clear();
        existing = content;
        await service.UnregisterScheduleAsync();
        var removed = Assert.Single(written);
        Assert.Contains("echo keep", removed, StringComparison.Ordinal);
        Assert.DoesNotContain("CloudBackupPortable_ManagedTask", removed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Linux_empty_crontab_and_disabled_schedule_are_safe()
    {
        var written = new List<string>();
        var runner = new ScriptedProcessRunner
        {
            Handle = execution =>
            {
                if (execution.ArgumentList![0] == "-l")
                    return ProcessResult.Completed(1, string.Empty, "no crontab for user");

                written.Add(File.ReadAllText(execution.ArgumentList[0]));
                return ProcessResult.Completed(0);
            }
        };
        var service = new LinuxCrontabService(runner, Paths, new RecordingLogger());
        var settings = DailyAt("02:00");
        settings.Enabled = false;

        await service.RegisterOrUpdateScheduleAsync(settings);

        var line = Assert.Single(written).Trim();
        Assert.StartsWith("# ", line, StringComparison.Ordinal);
        Assert.EndsWith("# CloudBackupPortable_ManagedTask", line, StringComparison.Ordinal);

        runner.Handle = execution =>
        {
            if (execution.ArgumentList![0] == "-l")
                return ProcessResult.Completed(0, line + "\n", string.Empty);

            return ProcessResult.Completed(0);
        };
        var status = await service.GetStatusAsync();
        Assert.True(status.IsRegisteredInOs);
        Assert.Equal(ScheduleStatusInfo.LinuxPlatform, status.PlatformName);
        Assert.Contains("comentada", status.HumanReadableSummary, StringComparison.Ordinal);

        runner.Handle = _ => ProcessResult.Completed(0, MovedCronLine() + "\n", string.Empty);
        var moved = await service.GetStatusAsync();
        Assert.True(moved.PathMismatchWarning);
        Assert.Equal("/opt/old/CloudBackup", moved.RegisteredExecutablePath);
    }

    [Fact]
    public void Portable_launch_quotes_spaces_and_falls_back_to_dotnet()
    {
        var directory = Path.Combine(Root, "Meus Programas");
        Directory.CreateDirectory(directory);
        var executableName = OperatingSystem.IsWindows() ? "CloudBackup.exe" : "CloudBackup";
        var executable = Path.Combine(directory, executableName);
        File.WriteAllText(executable, string.Empty);

        var direct = PortableLaunchCommand.Resolve(processPath: null, directory, "CloudBackup");
        Assert.Equal(Path.GetFullPath(executable), direct.FileName);
        Assert.Equal(["--run"], direct.Arguments);
        Assert.Equal(Path.GetFullPath(directory), direct.WorkingDirectory);
        Assert.Equal("--run", direct.WindowsArguments());

        var empty = Path.Combine(Root, "vazio");
        Directory.CreateDirectory(empty);
        var host = Path.Combine(directory, "dotnet.exe");
        var development = PortableLaunchCommand.Resolve(host, empty, "CloudBackup");
        Assert.Equal(Path.GetFullPath(host), development.FileName);
        Assert.EndsWith("CloudBackup.dll", development.Arguments[0], StringComparison.Ordinal);
        Assert.Equal("--run", development.Arguments[1]);
        Assert.EndsWith("--run", development.WindowsArguments(), StringComparison.Ordinal);

        var withSpace = new PortableLaunchCommand("dotnet", [@"C:\Meus Programas\CloudBackup.dll", "--run"], @"C:\Meus Programas");
        Assert.Equal("\"C:\\Meus Programas\\CloudBackup.dll\" --run", withSpace.WindowsArguments());

        var quoted = new PortableLaunchCommand(@"C:\Meus Programas\Backup\CloudBackup.exe", ["--run"], @"C:\Meus Programas\Backup");
        if (OperatingSystem.IsWindows())
            Assert.True(quoted.Matches(@"C:\meus programas\backup\CloudBackup.exe", "--run"));
        Assert.False(quoted.Matches(@"D:\outra\CloudBackup.exe", "--run"));
    }

    [Fact]
    public void Linux_line_quotes_spaces_and_keeps_the_marker_at_the_end()
    {
        var launch = new PortableLaunchCommand(
            "/home/user/Meus Programas/CloudBackup",
            ["--run"],
            "/home/user/Meus Programas");
        var line = CrontabDocument.BuildLine(
            "00 2 * * *",
            launch,
            "/home/user/Meus Programas/logs/cron-bootstrap.log");

        Assert.EndsWith("# CloudBackupPortable_ManagedTask", line, StringComparison.Ordinal);
        Assert.Contains("cd \"/home/user/Meus Programas\"", line, StringComparison.Ordinal);
        Assert.Equal("/home/user/Meus Programas/CloudBackup", CrontabDocument.ReadExecutable(line));

        var dollar = CrontabDocument.BuildLine(
            "0 2 * * *",
            new PortableLaunchCommand("/tmp/a$b", ["--run"], "/tmp/a$b"),
            "/tmp/a$b/cron-bootstrap.log");
        Assert.Contains("/tmp/a\\$b", dollar, StringComparison.Ordinal);
        Assert.Equal("/tmp/a$b", CrontabDocument.ReadExecutable(dollar));
    }

    [Fact]
    public async Task Unsupported_system_does_not_throw_on_status_and_refuses_changes()
    {
        var service = new UnsupportedTaskSchedulerService();

        var status = await service.GetStatusAsync();

        Assert.False(status.IsRegisteredInOs);
        Assert.Equal(ScheduleStatusInfo.UnsupportedPlatform, status.PlatformName);
        await Assert.ThrowsAsync<BackupExecutionException>(() => service.RegisterOrUpdateScheduleAsync(DailyAt("02:00")));
        await Assert.ThrowsAsync<BackupExecutionException>(() => service.UnregisterScheduleAsync());
    }

    [Fact]
    public void Factory_follows_the_current_operating_system()
    {
        var service = TaskSchedulerServiceFactory.Create(new ScriptedProcessRunner(), Paths, new RecordingLogger());

        if (OperatingSystem.IsWindows())
            Assert.IsType<WindowsTaskSchedulerService>(service);
        else if (OperatingSystem.IsLinux())
            Assert.IsType<LinuxCrontabService>(service);
        else
            Assert.IsType<UnsupportedTaskSchedulerService>(service);
    }

    private static ScheduleSettings DailyAt(string time)
    {
        return new ScheduleSettings
        {
            Enabled = true,
            Frequency = ScheduleFrequency.Daily,
            TimeOfDay = time,
            DaysOfWeek = [DayOfWeek.Monday]
        };
    }

    private static string Argument(ProcessExecution execution, string name)
    {
        var list = execution.ArgumentList ?? throw new InvalidOperationException("A chamada não tem argumentos.");
        var index = list.ToList().IndexOf(name);
        Assert.True(index >= 0 && index + 1 < list.Count);
        return list[index + 1];
    }

    private static string Value(XDocument document, string localName)
    {
        return document.Descendants().First(element => element.Name.LocalName == localName).Value;
    }

    private static IReadOnlyList<string> LocalNames(XDocument document)
    {
        return document.Descendants().Select(element => element.Name.LocalName).ToList();
    }

    private static string MovedTaskXml()
    {
        return """
            <?xml version="1.0" encoding="UTF-16"?>
            <Task xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Actions>
                <Exec>
                  <Command>D:\pasta antiga\CloudBackup.exe</Command>
                  <Arguments>--run</Arguments>
                  <WorkingDirectory>D:\pasta antiga</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static string CurrentTaskXml(PortableLaunchCommand launch)
    {
        var command = new XElement("Command", launch.FileName);
        var arguments = new XElement("Arguments", launch.WindowsArguments());
        return new XElement("Task", new XElement("Actions", new XElement("Exec", command, arguments))).ToString();
    }

    private static string MovedCronLine()
    {
        return "00 2 * * * cd \"/opt/old\" && \"/opt/old/CloudBackup\" --run >> \"/opt/old/logs/cron-bootstrap.log\" 2>&1 # CloudBackupPortable_ManagedTask";
    }
}
