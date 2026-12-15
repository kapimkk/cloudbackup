using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Processes;

namespace CloudBackup.Tests.Support;

internal sealed class RecordingProcessRunner : IProcessRunner
{
    public ProcessExecution? Last { get; private set; }

    public int ExitCode { get; set; }

    public bool WriteQuotedOutput { get; set; } = true;

    public string OutputContent { get; set; } = "dump-ok";

    public Task<ProcessResult> RunAsync(ProcessExecution execution, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(execution);
        Last = execution;

        if (WriteQuotedOutput)
        {
            var output = LastQuotedPath(execution.Arguments);
            if (!string.IsNullOrWhiteSpace(output))
            {
                var directory = Path.GetDirectoryName(output);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(output, OutputContent);
            }
        }

        return Task.FromResult(ProcessResult.Completed(ExitCode));
    }

    private static string? LastQuotedPath(string arguments)
    {
        var last = default(string);
        var index = 0;
        while (index < arguments.Length)
        {
            var start = arguments.IndexOf('"', index);
            if (start < 0)
                break;

            var end = arguments.IndexOf('"', start + 1);
            if (end < 0)
                break;

            last = arguments[(start + 1)..end];
            index = end + 1;
        }

        return last;
    }
}
