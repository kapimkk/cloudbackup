namespace CloudBackup.Domain.Scheduling;

/// <summary>
/// Última execução de <c>--run</c> (pelo Agendador do Windows, crontab ou linha de comando).
/// Mostrada na tela de Agendamento para saber, sem abrir o log, se o backup automático rodou.
/// </summary>
/// <param name="StartedAt">Quando o processo começou.</param>
/// <param name="FinishedAt">Quando terminou, ou nulo se ainda está rodando ou foi interrompido.</param>
/// <param name="Succeeded">Resultado, ou nulo enquanto não terminou.</param>
/// <param name="Message">Resumo do resultado.</param>
public sealed record ScheduledRunRecord(DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, bool? Succeeded, string Message);
