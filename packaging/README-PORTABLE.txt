CloudBackup Portable — tudo fica nesta pasta (config.json, credentials, tokens, logs, backup).
Duplo clique em CloudBackup.exe no Windows, ou ./CloudBackup no Linux. Não há tela de login.

A tela Início mostra os 3 passos: 1. Google Drive (conta e pasta), 2. Backups (o que copiar), 3. Agendamento (quando copiar).
Login do Google: abre no Chrome já aberto (com vários perfis, pergunta qual). Se der errado, clique em Cancelar
na janela do programa e tente de novo; não precisa reiniciar.
Para usar outra conta Google: 1. Google Drive > cole a pasta da conta nova > Trocar conta Google.
A autorização fica em tokens/ desta pasta; copiar só o JSON não troca a conta.
Em 1. Google Drive, a Configuração de envio é obrigatória: o nome da pasta que o CloudBackup cria no Drive
para guardar tudo o que envia (com subpastas opcionais por computador, tipo, backup e mês).
Tudo é preenchido pela tela: conta Google (arquivo ou campos colados), senhas, programas de banco e modelos de comando.
Não é preciso editar config.json, chaves.json, client_secret.json nem db_commands.json à mão.

Menu lateral em grupos (clique na seta para abrir/fechar):
  Configurar backup: 1. Google Drive, 2. Backups, 3. Agendamento
  Ferramentas: Envio rápido, Restaurar, Limpeza de logs
  Sistema: Configurações, Registros, Atualizar sistema
Dúvidas: botão Ajuda (canto de cada tela) tem o passo a passo de cada tarefa.

Atualizar: Sistema > Atualizar sistema > Atualizar agora. Baixa a versão nova,
confere o SHA-256, troca só o programa e abre de novo. Seus dados nesta pasta não mudam.

Linha de comando: CloudBackup --run | CloudBackup --run --job ID | CloudBackup --clean-logs | CloudBackup --help
Backup agendado: o Windows acorda o computador no horário. Em notebook, deixe na tomada e com a sessão aberta
(tela bloqueada serve). A tela 3. Agendamento avisa se as Opções de energia impedem acordar o computador.
Ao abrir o programa, um agendamento antigo, desativado ou apontando para outra pasta é reparado sozinho.
A tela 3. Agendamento mostra a última execução automática e tem Testar pelo Agendador (o mesmo que o Executar
do Agendador de Tarefas). Se o Executar do Agendador não faz nada, a tarefa estava desativada: abra o programa.
Se mover esta pasta depois de agendar, abra o painel e use Atualizar caminho no agendador (backup) e Ativar limpeza automática (logs).
Levar para outro computador: autorize o Google uma vez, copie a pasta INTEIRA (config.json, credentials, tokens)
e abra o CloudBackup.exe uma vez no outro computador (ele recria o agendamento). Não precisa login de novo.
As senhas de banco vão junto, cifradas com credentials/senhas.key. Guarde a pasta como guardaria uma senha.
No Google Cloud, deixe o app OAuth "Em produção": em modo Teste a autorização vence a cada 7 dias.
