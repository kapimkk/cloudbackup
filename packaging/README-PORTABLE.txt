CloudBackup Portable — abra o executável para o painel. Tudo fica nesta pasta (config.json, credentials, tokens, logs, backup).
Duplo clique em CloudBackup.UI.exe no Windows, ou ./CloudBackup.UI no Linux. Não há tela de login.
A aba Envio escolhe pastas ou arquivos e manda para o Drive. Gerar dump e enviar localiza o PostgreSQL e sobe os bancos de usuário.
A conta Google é preenchida na aba Configurações. O aplicativo grava credentials/chaves.json. Não edite esse arquivo à mão. O passo a passo está em chaves-json.md.
A pasta backup mostra o que falta enviar (pendentes) e o que já foi (enviados).
Para rodar sem janela: CloudBackup.UI --run. Uma tarefa só: CloudBackup.UI --run --job ID.
Se mover esta pasta depois de agendar, abra o painel e use Atualizar caminho no agendador.
