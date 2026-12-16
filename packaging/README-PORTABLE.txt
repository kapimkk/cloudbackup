CloudBackup Portable — tudo fica nesta pasta (config.json, credentials, tokens, logs, backup).
Duplo clique em CloudBackup.exe no Windows, ou ./CloudBackup no Linux. Não há tela de login.

A tela Início mostra os 3 passos: 1. Google Drive (conta e pasta), 2. Backups (o que copiar), 3. Agendamento (quando copiar).
Tudo é preenchido pela tela: conta Google (arquivo ou campos colados), senhas, programas de banco e modelos de comando.
Não é preciso editar config.json, chaves.json, client_secret.json nem db_commands.json à mão.

Outras abas: Envio rápido (mandar algo uma vez), Restaurar (baixar um backup do Drive),
Limpeza de logs (apagar logs antigos por pasta e formato, com agendamento próprio), Configurações e Registros.

Linha de comando: CloudBackup --run | CloudBackup --run --job ID | CloudBackup --clean-logs | CloudBackup --help
Se mover esta pasta depois de agendar, abra o painel e use Atualizar caminho no agendador (backup) e Ativar limpeza automática (logs).
No Windows as senhas ficam cifradas para o seu usuário: em outro computador, digite-as de novo em Configurações e Backups.
