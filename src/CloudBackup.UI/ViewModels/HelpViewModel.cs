using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Um passo numerado de um tópico da ajuda.</summary>
public sealed record HelpStep(int Number, string Text);

/// <summary>Um assunto da ajuda: o que é, passos e o módulo que resolve.</summary>
public sealed partial class HelpTopic : ObservableObject
{
    /// <summary>Cria o tópico.</summary>
    public HelpTopic(string title, string summary, string icon, AppSection? target, string? targetLabel, params string[] steps)
    {
        Title = title;
        Summary = summary;
        Icon = icon;
        Target = target;
        TargetLabel = targetLabel ?? string.Empty;
        Steps = steps.Select((text, index) => new HelpStep(index + 1, text)).ToList();
    }

    /// <summary>Título.</summary>
    public string Title { get; }

    /// <summary>Uma frase sobre quando usar.</summary>
    public string Summary { get; }

    /// <summary>Chave do ícone.</summary>
    public string Icon { get; }

    /// <summary>Módulo que o botão abre.</summary>
    public AppSection? Target { get; }

    /// <summary>Texto do botão.</summary>
    public string TargetLabel { get; }

    /// <summary>Há botão para abrir o módulo.</summary>
    public bool HasTarget => Target is not null;

    /// <summary>Passos.</summary>
    public IReadOnlyList<HelpStep> Steps { get; }

    /// <summary>Aberto.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>Texto usado na busca.</summary>
    public string SearchText => Title + " " + Summary + " " + string.Join(" ", Steps.Select(step => step.Text));
}

/// <summary>
/// Módulo de ajuda: tópicos curtos com passo a passo e um botão que abre o módulo certo.
/// </summary>
public partial class HelpViewModel : ObservableObject
{
    private readonly IReadOnlyList<HelpTopic> _all;

    /// <summary>Monta os tópicos.</summary>
    public HelpViewModel()
    {
        _all = CreateTopics();
        _all[0].IsExpanded = true;
        foreach (var topic in _all)
            Topics.Add(topic);
    }

    /// <summary>Pede para abrir outro módulo.</summary>
    public event EventHandler<AppSection>? NavigateRequested;

    /// <summary>Tópicos visíveis (após a busca).</summary>
    public ObservableCollection<HelpTopic> Topics { get; } = [];

    /// <summary>Texto da busca.</summary>
    [ObservableProperty]
    private string _search = string.Empty;

    /// <summary>A busca não achou nada.</summary>
    public bool NothingFound => Topics.Count == 0;

    /// <summary>Abre o módulo do tópico.</summary>
    [RelayCommand]
    private void Open(HelpTopic? topic)
    {
        if (topic?.Target is AppSection section)
            NavigateRequested?.Invoke(this, section);
    }

    /// <summary>Abre ou fecha todos.</summary>
    [RelayCommand]
    private void ExpandAll()
    {
        var open = Topics.Any(topic => !topic.IsExpanded);
        foreach (var topic in Topics)
            topic.IsExpanded = open;
    }

    partial void OnSearchChanged(string value)
    {
        var words = (value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Topics.Clear();
        foreach (var topic in _all.Where(topic => words.All(word => topic.SearchText.Contains(word, StringComparison.CurrentCultureIgnoreCase))))
        {
            Topics.Add(topic);
            if (words.Length > 0)
                topic.IsExpanded = true;
        }

        OnPropertyChanged(nameof(NothingFound));
    }

    /// <summary>Conteúdo da ajuda, em linguagem direta.</summary>
    public static IReadOnlyList<HelpTopic> CreateTopics() =>
    [
        new("Primeira vez: deixar o backup automático",
            "Três passos e o backup passa a rodar sozinho, mesmo com o programa fechado.",
            "IconHome", AppSection.Home, "Ver os 3 passos no Início",
            "Abra 1. Google Drive e conecte sua conta (tópico abaixo).",
            "Abra 2. Backups e ligue o que deve ser copiado: pastas, arquivos ou bancos de dados.",
            "Abra 3. Agendamento, escolha o horário e clique em Ativar agendamento.",
            "Volte ao Início: os três passos ficam com ✓ verde. Clique em Fazer backup agora para testar."),

        new("Conectar o Google Drive (Gmail)",
            "Liga o programa à sua conta para ele poder enviar os backups.",
            "IconCloud", AppSection.GoogleDrive, "Abrir Google Drive",
            "No Google Cloud Console, no seu projeto, ative a Google Drive API (APIs e serviços > Biblioteca).",
            "Em APIs e serviços > Credenciais, crie um ID do cliente OAuth do tipo App para computador e baixe o JSON.",
            "No CloudBackup, em 1. Google Drive, escolha Minha conta Google em Como entrar no Google.",
            "Clique em Escolher arquivo... e selecione o JSON baixado. Sem o arquivo, marque Não tenho o arquivo e cole o Client ID e o Client secret.",
            "Abra no navegador a pasta do Drive que vai guardar os backups, copie o endereço e cole no campo da pasta.",
            "Em 4. Configuração de envio, digite o nome da pasta dos backups (obrigatório). Marque as subpastas que quiser.",
            "Clique em Autorizar no navegador. Ele abre no Chrome que já está aberto; com vários perfis, escolha em qual. Entre com sua conta e permita o acesso.",
            "Se a página do Google der erro ou você fechar a aba, clique em Cancelar na janela do CloudBackup e tente de novo.",
            "Clique em Testar conexão. A mensagem verde confirma que está tudo certo."),

        new("Trocar de conta Google",
            "Para mandar os backups para outro Gmail, ou quando o Drive responde 404.",
            "IconCloud", AppSection.GoogleDrive, "Abrir Google Drive",
            "Abra 1. Google Drive. Em 3., cole o link ou o ID de uma pasta da conta nova (ou compartilhada com ela).",
            "Em 5., clique em Trocar conta Google e confirme. O navegador abre pedindo para escolher a conta: escolha a nova e permita o acesso.",
            "O programa testa sozinho e mostra Conta Google conectada com o e-mail novo.",
            "Se aparecer que a conta não encontra a pasta, a pasta é de outra conta: troque a pasta em 3. ou compartilhe-a com a conta conectada.",
            "Copiar só o arquivo JSON para outro computador não troca a conta: use Trocar conta Google em cada computador."),

        new("Organizar os envios em pastas",
            "Tudo o que o CloudBackup envia fica dentro de uma pasta sua, com subpastas opcionais.",
            "IconCloudUpload", AppSection.GoogleDrive, "Abrir Configuração de envio",
            "Abra 1. Google Drive e vá até 4. Configuração de envio.",
            "Digite o nome da pasta dos backups, por exemplo Backups Empresa. Sem esse nome nenhum backup é enviado.",
            "Marque as subpastas que ajudam a organizar: por computador, por tipo (Arquivos e Bancos de dados), por backup e por mês. O quadro Onde um backup vai ficar mostra o caminho.",
            "Clique em Só salvar ou Testar conexão. Se já existir uma pasta com esse nome no Drive, o programa pergunta se deve usá-la ou se você prefere outro nome.",
            "Na aba Restaurar, cada backup mostra em qual subpasta está."),

        new("Copiar pastas e arquivos",
            "Para documentos, fotos, planilhas ou qualquer pasta do computador.",
            "IconDatabase", AppSection.Jobs, "Abrir Backups",
            "Em 2. Backups, clique em + Novo backup.",
            "Dê um nome e escolha Arquivos e pastas em O que copiar.",
            "Clique em Adicionar pasta... ou Adicionar arquivos... e escolha o que copiar.",
            "Em Quantas cópias manter no Drive, diga quantas guardar (as mais antigas são apagadas; 0 mantém todas).",
            "Ligue a chave do backup e clique em Salvar.",
            "Clique em Rodar para testar esse backup agora."),

        new("Copiar banco de dados PostgreSQL",
            "Gera o dump dos bancos e envia ao Drive.",
            "IconDatabase", AppSection.Settings, "Abrir Configurações",
            "Em Configurações, confira servidor, porta, usuário e senha do PostgreSQL e clique em Procurar automaticamente para achar o pg_dump.",
            "Clique em Salvar configurações.",
            "Em 2. Backups, crie um backup e escolha Banco de dados em O que copiar, clique em Buscar bancos no servidor e marque os bancos (ou Copiar todos os bancos).",
            "Ligue o backup, salve e clique em Rodar para testar."),

        new("Agendar o backup automático",
            "Faz o backup rodar sozinho no horário escolhido.",
            "IconClock", AppSection.Schedule, "Abrir Agendamento",
            "Em 3. Agendamento, escolha a frequência (diária, semanal, a cada X horas) e o horário.",
            "Clique em Ativar agendamento. No Windows ele vai para o Agendador de Tarefas e acorda o computador no horário; no Linux, vai para o crontab.",
            "Notebook: deixe na tomada e com a sessão do Windows aberta (tela bloqueada serve). Se aparecer o aviso das Opções de energia, siga o caminho indicado para permitir acordar o computador.",
            "Clique em Testar pelo Agendador: ele faz o mesmo que o Executar do Agendador de Tarefas e mostra se o backup começou e como terminou.",
            "No dia seguinte, veja Última execução automática nesta tela (verde = enviado; vermelho = falhou ou nada foi enviado).",
            "Se mover a pasta do programa, abra o programa: o agendamento é reparado sozinho quando a pasta antiga não existe mais."),

        new("Mandar algo uma vez só",
            "Para enviar um arquivo ou pasta agora, sem criar um backup fixo.",
            "IconSend", AppSection.Send, "Abrir Envio rápido",
            "Abra Envio rápido.",
            "Clique em Adicionar pasta ou Adicionar arquivo.",
            "Clique em Enviar para o Drive. Se a internet cair, use Tentar enviar de novo depois."),

        new("Restaurar um backup",
            "Traz de volta para o computador um arquivo que está no Drive.",
            "IconDownload", AppSection.Restore, "Abrir Restaurar",
            "Abra Restaurar e clique em Buscar backups no Drive.",
            "Escolha o backup na lista (use o filtro para achar pelo nome).",
            "Confira a pasta em Salvar em e deixe marcado Descompactar automaticamente.",
            "Clique em Baixar backup escolhido. O programa confere o arquivo e abre a pasta com Abrir pasta."),

        new("Restaurar um banco PostgreSQL",
            "Volta um backup (.dump, .sql ou .zip) num banco deste computador, existente ou novo.",
            "IconDatabase", AppSection.DbRestore, "Abrir Restaurar banco",
            "Abra Restaurar banco. Para um backup do Drive, clique em Buscar no Drive, escolha na lista e clique em Baixar e usar. Para um arquivo daqui, clique em Escolher arquivo.",
            "Num .zip com vários bancos, escolha qual. Se o ZIP tem senha, digite-a ou deixe em branco para usar as salvas nos backups.",
            "Confira o servidor (vem de Configurações) e clique em Conectar e listar bancos.",
            "Escolha Banco existente (o programa guarda uma cópia dele antes) ou Banco novo e digite o nome.",
            "Clique em Restaurar banco e confirme. Se der erro, o banco fica como estava."),

        new("Colocar senha no backup",
            "Cifra o ZIP no computador antes de enviar: quem abrir o Drive não lê o conteúdo.",
            "IconDatabase", AppSection.Jobs, "Abrir Backups",
            "Em 2. Backups, escolha o backup e marque Colocar senha no ZIP antes de enviar.",
            "Digite a senha duas vezes: 10 caracteres ou mais, sem acento. Uma frase longa é melhor.",
            "Anote a senha fora deste computador. Sem ela não há como abrir o backup.",
            "Clique em Salvar e em Rodar para testar. Em Envio rápido há a mesma opção, com uma senha que não fica salva.",
            "Para abrir: Restaurar e Restaurar banco usam a senha salva. Fora do programa, use 7-Zip ou WinRAR.",
            "Se trocar a senha, os backups antigos continuam com a antiga: guarde as duas."),

        new("Acompanhar vários computadores",
            "Mostra quem está em dia, quem parou de mandar backup e quanto espaço cada um usa.",
            "IconMachines", AppSection.Machines, "Abrir Situação das máquinas",
            "Use a mesma pasta do Drive e o mesmo arquivo JSON do Google em todos os computadores.",
            "Abra Situação das máquinas e clique em Atualizar. Cada computador mostra o último backup e o espaço usado.",
            "Sem backup recente: ligue esse computador, abra o CloudBackup nele e veja 3. Agendamento.",
            "Nome repetido: troque o nome de um dos computadores no sistema. Enquanto isso, nenhum apaga os backups do outro.",
            "Computador que não existe mais: clique em Não avisar mais.",
            "O prazo do aviso fica em Configurações > Avisos e segurança."),

        new("Senha mestra",
            "Protege o login do Google, as credenciais e as senhas de banco desta pasta.",
            "IconCog", AppSection.Settings, "Abrir Configurações",
            "Na primeira abertura, crie a senha mestra (mínimo 10 caracteres; uma frase longa é melhor). Anote em lugar seguro.",
            "Cada computador pede a senha uma vez. Depois, o programa e o backup agendado abrem sozinhos.",
            "Para trocar: Configurações > Senha mestra > Trocar senha mestra.",
            "Para um computador que não deve mais abrir sozinho: Esquecer neste computador.",
            "Esqueceu? Esqueci a senha mestra apaga só o login do Google, as credenciais e as senhas de banco; depois conecte o Google de novo."),

        new("Apagar logs antigos automaticamente",
            "Libera espaço apagando logs velhos de uma pasta, no Windows ou no Linux.",
            "IconBroom", AppSection.LogCleanup, "Abrir Limpeza de logs",
            "Abra Limpeza de logs. Em Pastas de log encontradas, escolha uma e clique em Criar regra (ou + Nova regra para outra pasta).",
            "Marque os formatos que podem ser apagados (.log, .txt, .gz...) e quantos dias o arquivo precisa ter.",
            "Clique em Simular: a lista mostra o que sairia, sem apagar nada.",
            "Clique em Salvar e agendar para gravar e criar a tarefa automática no mesmo clique.",
            "Para limpar na hora, use Limpar agora; ele pede confirmação antes de apagar."),

        new("Quando pede administrador ou sudo",
            "Pastas do sistema (logs do PostgreSQL, IIS, /var/log) só abrem com permissão maior.",
            "IconCog", AppSection.Settings, "Abrir Configurações",
            "Se aparecer SEM PERMISSÃO, clique em Reabrir como administrador (Windows).",
            "Aceite o aviso do Windows. O programa abre de novo com permissão de administrador.",
            "Ative de novo a tarefa (Salvar e agendar ou Ativar agendamento): ela passa a rodar com essa permissão.",
            "No Linux, feche o programa e rode sudo ./CloudBackup, ou dê acesso à pasta para seu usuário."),

        new("O backup falhou. E agora?",
            "Onde ver o motivo e como resolver os casos mais comuns.",
            "IconDocument", AppSection.Logs, "Abrir Registros",
            "Abra Registros: a última linha vermelha diz o motivo.",
            "Token vencido ou acesso negado do Google: em 1. Google Drive clique em Autorizar no navegador de novo.",
            "Arquivo ou pasta não existe: em 2. Backups, corrija o caminho ou remova o item.",
            "Envio grande que caiu no meio: rode o backup de novo. Ele continua de onde parou.",
            "Sem internet: os arquivos ficam em Envio rápido > Aguardando envio; clique em Tentar enviar de novo.",
            "Para ser avisado na hora, deixe ligado em Configurações o aviso de falha."),

        new("Levar para outro computador",
            "O programa é portátil: tudo fica na própria pasta.",
            "IconWrench", AppSection.Settings, "Abrir Configurações",
            "Configure tudo e clique em Autorizar no navegador uma vez, no primeiro computador.",
            "Copie a pasta inteira do CloudBackup (com config.json, credentials e tokens) para qualquer lugar do outro computador.",
            "Abra o CloudBackup.exe uma vez lá e digite a senha mestra (só na primeira vez naquele computador). O agendamento é recriado sozinho e não precisa fazer login no Google de novo.",
            "Se a autorização vence a cada 7 dias, o projeto do Google Cloud é Externo em modo Teste. Crie o cliente OAuth num projeto em modo Pessoal (Gmail comum) ou Interno (Google Workspace) e escolha o JSON novo em 1. Google Drive.",
            "Sem a senha mestra, quem copiar a pasta não consegue usar sua conta Google nem as senhas de banco."),

        new("Atualizar o programa",
            "Instala a versão mais nova sem perder nada.",
            "IconUpdate", AppSection.Update, "Abrir Atualizar sistema",
            "Ao abrir, o CloudBackup procura versão nova. Quando há versão nova aparece a etiqueta Nova em Sistema > Atualizar sistema.",
            "Abra Atualizar sistema e leia O que mudou.",
            "Clique em Atualizar agora. O pacote é baixado e conferido (SHA-256).",
            "O programa fecha, troca os arquivos e abre sozinho já na versão nova.",
            "Configurações, contas, backups, logs e agendamentos continuam iguais. Se algo der errado, a versão anterior volta e o motivo fica em logs/update.log.")
    ];
}
