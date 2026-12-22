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
  Ferramentas: Envio rápido, Restaurar, Restaurar banco, Situação das máquinas, Limpeza de logs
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
e abra o CloudBackup.exe uma vez no outro computador: digite a senha mestra (uma vez por computador) e ele
recria o agendamento. Não precisa login no Google de novo.
Senha mestra: criada na primeira abertura. Cifra (AES-256-GCM) tokens/, credentials/ e as senhas de banco.
Sem ela, quem copiar a pasta não usa sua conta. Esqueceu? "Esqueci a senha mestra" apaga só esses dados.
Restaurar banco: Ferramentas > Restaurar banco. Escolha o .dump/.sql/.zip, o banco existente ou um nome novo.
Antes de mexer num banco existente, uma cópia de segurança vai para backup/antes-de-restaurar/.
O backup pode vir direto do Drive: Buscar no Drive > Baixar e usar.
Situação das máquinas (Ferramentas): quem está em dia, quem parou de mandar backup, nomes repetidos, tempo e espaço.
Use o mesmo JSON do Google em todos os computadores para eles aparecerem juntos.
Senha no ZIP: em 2. Backups, marque Colocar senha no ZIP antes de enviar (AES-256; abre no 7-Zip e WinRAR).
ANOTE a senha fora do computador: sem ela não há como abrir o backup.
Envio grande interrompido continua de onde parou na próxima execução.
Login do Google vencendo a cada 7 dias? Crie o cliente OAuth num projeto em modo Pessoal (Gmail comum)
ou Interno (Google Workspace). Passo a passo em publicar-app-google.md, nesta pasta.
