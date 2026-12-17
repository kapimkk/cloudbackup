using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Scheduling;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Registra, consulta e remove a execução automática de <c>--run</c> no sistema operacional.
/// </summary>
public interface ITaskSchedulerService
{
    /// <summary>Lê o agendamento deste usuário e compara o executável com o processo atual.</summary>
    Task<ScheduleStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Cria ou substitui o agendamento com a preferência informada.</summary>
    Task RegisterOrUpdateScheduleAsync(ScheduleSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Remove só o agendamento desta aplicação.</summary>
    Task UnregisterScheduleAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Pede ao agendador do sistema para rodar a tarefa agora, como o botão Executar do Agendador do Windows.
    /// Sistemas sem esse recurso recusam com uma mensagem.
    /// </summary>
    Task RunNowAsync(CancellationToken cancellationToken = default) =>
        Task.FromException(new Exceptions.BackupExecutionException(
            "Este sistema não permite iniciar o agendamento pela tela. Use Fazer backup agora."));
}
