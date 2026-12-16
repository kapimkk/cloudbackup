namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Tela com formulário que pode ter alterações ainda não gravadas.
/// </summary>
public interface IUnsavedChanges
{
    /// <summary>Nome da aba, para o aviso ao fechar.</summary>
    string SectionName { get; }

    /// <summary>O formulário difere do que está gravado.</summary>
    bool HasUnsavedChanges { get; }

    /// <summary>Grava o formulário. Devolve falso se a validação recusar.</summary>
    Task<bool> SaveChangesAsync();
}
