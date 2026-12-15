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
            new("Envio", "Arquivos e PostgreSQL", AppSection.Send),
            new("Configurações", "Caminhos e conta", AppSection.Settings),
            new("Tarefas", "Arquivos e bancos", AppSection.Jobs),
            new("Google Drive", "Destino e conta", AppSection.GoogleDrive),
            new("Agendamento", "Execução automática", AppSection.Schedule),
            new("Registros", "Log e modelos SQL", AppSection.Logs)
        ];
    }
}
