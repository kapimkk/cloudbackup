using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Um módulo da barra lateral.</summary>
public sealed partial class NavigationItem : ObservableObject
{
    /// <summary>Cria o item.</summary>
    public NavigationItem(string title, string caption, AppSection section, string icon)
    {
        Title = title;
        Caption = caption;
        Section = section;
        Icon = icon;
    }

    /// <summary>Nome do módulo.</summary>
    public string Title { get; }

    /// <summary>Frase curta abaixo do nome.</summary>
    public string Caption { get; }

    /// <summary>Tela aberta.</summary>
    public AppSection Section { get; }

    /// <summary>Chave do ícone em App.axaml.</summary>
    public string Icon { get; }

    /// <summary>Tela aberta agora.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Mostra um indicador de passo (feito ou pendente).</summary>
    [ObservableProperty]
    private bool _showStatus;

    /// <summary>Passo concluído.</summary>
    [ObservableProperty]
    private bool _isDone;

    /// <summary>Etiqueta curta à direita (ex.: "Nova"). Vazia esconde.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    private string? _badge;

    /// <summary>Etiqueta visível.</summary>
    public bool HasBadge => !string.IsNullOrEmpty(Badge);

    /// <summary>Indicador pendente.</summary>
    public bool IsPending => ShowStatus && !IsDone;

    /// <summary>Indicador concluído.</summary>
    public bool IsDoneVisible => ShowStatus && IsDone;

    partial void OnShowStatusChanged(bool value)
    {
        OnPropertyChanged(nameof(IsPending));
        OnPropertyChanged(nameof(IsDoneVisible));
    }

    partial void OnIsDoneChanged(bool value)
    {
        OnPropertyChanged(nameof(IsPending));
        OnPropertyChanged(nameof(IsDoneVisible));
    }
}

/// <summary>Grupo da barra lateral que abre e fecha com uma seta.</summary>
public sealed partial class NavigationGroup : ObservableObject
{
    /// <summary>Cria o grupo.</summary>
    public NavigationGroup(string title, string icon, bool isStandalone, params NavigationItem[] items)
    {
        Title = title;
        Icon = icon;
        IsStandalone = isStandalone;
        Items = new ObservableCollection<NavigationItem>(items);
    }

    /// <summary>Título em maiúsculas.</summary>
    public string Title { get; }

    /// <summary>Chave do ícone.</summary>
    public string Icon { get; }

    /// <summary>Item solto, sem cabeçalho (Início, Ajuda).</summary>
    public bool IsStandalone { get; }

    /// <summary>Tem cabeçalho com seta.</summary>
    public bool HasHeader => !IsStandalone;

    /// <summary>Módulos do grupo.</summary>
    public ObservableCollection<NavigationItem> Items { get; }

    /// <summary>Aberto.</summary>
    [ObservableProperty]
    private bool _isExpanded = true;

    /// <summary>Itens visíveis.</summary>
    public bool ShowItems => IsStandalone || IsExpanded;

    /// <summary>Abre ou fecha o grupo.</summary>
    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ShowItems));

    /// <summary>Barra lateral completa, na ordem de uso.</summary>
    public static IReadOnlyList<NavigationGroup> CreateAll()
    {
        return
        [
            new("Início", "IconHome", true,
                new NavigationItem("Início", "Resumo e próximos passos", AppSection.Home, "IconHome")),
            new("Configurar backup", "IconCloudUpload", false,
                new NavigationItem("1. Google Drive", "Conectar a conta", AppSection.GoogleDrive, "IconCloud") { ShowStatus = true },
                new NavigationItem("2. Backups", "O que copiar", AppSection.Jobs, "IconDatabase") { ShowStatus = true },
                new NavigationItem("3. Agendamento", "Quando copiar", AppSection.Schedule, "IconClock") { ShowStatus = true }),
            new("Ferramentas", "IconWrench", false,
                new NavigationItem("Envio rápido", "Mandar algo agora", AppSection.Send, "IconSend"),
                new NavigationItem("Restaurar", "Baixar um backup do Drive", AppSection.Restore, "IconDownload"),
                new NavigationItem("Restaurar banco", "Voltar um backup no PostgreSQL", AppSection.DbRestore, "IconDatabase"),
                new NavigationItem("Situação das máquinas", "Quem está em dia", AppSection.Machines, "IconMachines"),
                new NavigationItem("Limpeza de logs", "Apagar logs antigos", AppSection.LogCleanup, "IconBroom")),
            new("Sistema", "IconCog", false,
                new NavigationItem("Configurações", "PostgreSQL, avisos e permissões", AppSection.Settings, "IconCog"),
                new NavigationItem("Registros", "Histórico e detalhes", AppSection.Logs, "IconDocument"),
                new NavigationItem("Atualizar sistema", "Instalar a versão nova", AppSection.Update, "IconUpdate")),
            new("Ajuda", "IconHelp", true,
                new NavigationItem("Ajuda", "Passo a passo do que fazer", AppSection.Help, "IconHelp"))
        ];
    }
}
