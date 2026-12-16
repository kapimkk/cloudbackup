namespace CloudBackup.UI.Services;

/// <summary>
/// Diálogos do sistema e a abertura da pasta portátil no gerenciador de arquivos.
/// </summary>
public interface IDesktopInteraction
{
    /// <summary>Escolhe uma ou mais pastas. Lista vazia se o operador cancelar.</summary>
    Task<IReadOnlyList<string>> PickFoldersAsync();

    /// <summary>Escolhe um ou mais arquivos. Lista vazia se o operador cancelar.</summary>
    Task<IReadOnlyList<string>> PickFilesAsync();

    /// <summary>Escolhe um JSON de credenciais. Nulo se o operador cancelar.</summary>
    Task<string?> PickJsonAsync();

    /// <summary>Escolhe um programa. Nulo se o operador cancelar.</summary>
    Task<string?> PickProgramAsync();

    /// <summary>Abre a pasta no Explorer ou no gerenciador do Linux.</summary>
    void OpenFolder(string path);

    /// <summary>Escolhe uma única pasta. Nulo se cancelado.</summary>
    Task<string?> PickFolderAsync(string title);

    /// <summary>Fecha a janela principal (passa pelo aviso de alterações não salvas).</summary>
    void CloseMainWindow();

    /// <summary>
    /// Mostra uma pergunta com botões e devolve o índice escolhido, ou -1 se a janela for fechada.
    /// </summary>
    Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> buttons);
}
