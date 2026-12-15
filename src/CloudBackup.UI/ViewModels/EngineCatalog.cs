using System.Collections.ObjectModel;
using CloudBackup.Application.UseCases;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Motores e modelos lidos de db_commands.json. Recarregar atualiza a tela sem reiniciar.
/// </summary>
public partial class EngineCatalog : ObservableObject
{
    private readonly ILoadDbCommandTemplatesUseCase _loadTemplates;

    /// <summary>Cria o catálogo ainda vazio.</summary>
    public EngineCatalog(ILoadDbCommandTemplatesUseCase loadTemplates)
    {
        _loadTemplates = loadTemplates;
    }

    /// <summary>Motores para o combo das tarefas.</summary>
    public ObservableCollection<EngineOption> Engines { get; } = [];

    /// <summary>Cartões somente leitura da tela de registros.</summary>
    public ObservableCollection<DbCommandTemplateItemViewModel> Templates { get; } = [];

    /// <summary>Caminho de db_commands.json.</summary>
    [ObservableProperty]
    private string _catalogFilePath = string.Empty;

    /// <summary>Falha da última leitura, ou nulo.</summary>
    [ObservableProperty]
    private string? _error;

    /// <summary>Há uma falha da última leitura para mostrar.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    /// <summary>Disparado depois de cada leitura, com ou sem falha.</summary>
    public event EventHandler? Reloaded;

    /// <summary>Lê o catálogo de novo.</summary>
    public async Task ReloadAsync()
    {
        var result = await _loadTemplates.ExecuteAsync();
        CatalogFilePath = result.CatalogFilePath;
        Engines.Clear();
        Templates.Clear();

        if (!result.Success)
        {
            Error = string.IsNullOrWhiteSpace(result.Error)
                ? "Não foi possível ler db_commands.json."
                : result.Error;
            Reloaded?.Invoke(this, EventArgs.Empty);
            return;
        }

        foreach (var template in result.Templates)
        {
            Templates.Add(DbCommandTemplateItemViewModel.FromDto(template));
            if (string.IsNullOrWhiteSpace(template.EngineKey))
                continue;

            Engines.Add(new EngineOption
            {
                Key = template.EngineKey.Trim(),
                Label = string.IsNullOrWhiteSpace(template.DisplayName) ? template.EngineKey.Trim() : template.DisplayName.Trim(),
                CommandTemplate = template.CommandTemplate ?? string.Empty
            });
        }

        Error = null;
        Reloaded?.Invoke(this, EventArgs.Empty);
    }
}
