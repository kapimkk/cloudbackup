namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Item da barra lateral.
/// </summary>
public sealed record NavigationItem(string Title, string Caption, AppSection Section)
{
    /// <summary>Itens na ordem da barra lateral.</summary>
    public static IReadOnlyList<NavigationItem> CreateAll()
    {
        return
        [
            new("Início", "Resumo e primeiros passos", AppSection.Home),
            new("1. Google Drive", "Conectar a conta", AppSection.GoogleDrive),
            new("2. Backups", "O que copiar", AppSection.Jobs),
            new("3. Agendamento", "Quando copiar", AppSection.Schedule),
            new("Envio rápido", "Mandar algo agora", AppSection.Send),
            new("Restaurar", "Baixar um backup do Drive", AppSection.Restore),
            new("Limpeza de logs", "Apagar logs antigos", AppSection.LogCleanup),
            new("Configurações", "PostgreSQL e programas", AppSection.Settings),
            new("Registros", "Histórico e detalhes", AppSection.Logs)
        ];
    }
}
