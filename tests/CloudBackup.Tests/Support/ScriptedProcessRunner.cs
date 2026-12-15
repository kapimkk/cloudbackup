using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Processes;

namespace CloudBackup.Tests.Support;

/// <summary>
/// Processo falso que devolve o resultado programado e guarda a chamada.
/// </summary>
internal sealed class ScriptedProcessRunner : IProcessRunner
{
    public List<ProcessExecution> Calls { get; } = [];

    public Func<ProcessExecution, ProcessResult> Handle { get; set; } = _ => ProcessResult.Completed(0);

    public Task<ProcessResult> RunAsync(ProcessExecution execution, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(execution);
        Calls.Add(execution);
        return Task.FromResult(Handle(execution));
    }
}
