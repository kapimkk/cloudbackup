# CloudBackup Portable

Ferramenta de backup portátil para Windows e Linux: copia pastas, arquivos e bancos (PostgreSQL, MySQL) para o Google Drive, com retenção, agendamento no sistema, restauração, limpeza de logs e atualização automática pelo GitHub. Tudo fica na pasta do programa e é configurado pela tela. Não há tela de login.

## Baixar e instalar

1. Abra [Releases](https://github.com/kapimkk/cloudbackup/releases) e baixe o `.zip` do seu sistema: `CloudBackupPortable-win-x64-vX.Y.Z.zip` ou `CloudBackupPortable-linux-x64-vX.Y.Z.zip`.
2. (Opcional) Confira o arquivo com o `SHA256SUMS.txt` da mesma release:
   ```powershell
   Get-FileHash .\CloudBackupPortable-win-x64-vX.Y.Z.zip -Algorithm SHA256
   ```
3. Extraia numa pasta em que seu usuário possa gravar (ex.: `C:\CloudBackup` ou `~/cloudbackup`) e abra `CloudBackup.exe` (no Linux, `chmod +x CloudBackup` e `./CloudBackup`).
4. Siga a tela **Início** (3 passos) ou o módulo **Ajuda**.

## Atualizar o sistema

No programa, abra **Sistema > Atualizar sistema**. Ao abrir, o CloudBackup consulta o GitHub em segundo plano e, se houver versão nova, mostra a etiqueta **Nova** no menu e um aviso no topo.

- **Procurar atualização** consulta a última release (`api.github.com/repos/kapimkk/cloudbackup/releases/latest`) e mostra a versão e *O que mudou*.
- **Atualizar agora** baixa o `.zip` do seu sistema, confere o SHA-256 (o publicado pelo GitHub ou o do `SHA256SUMS.txt`) e só então fecha o programa. Um script espera a janela fechar, guarda uma cópia dos arquivos atuais em `temp/update/rollback-*`, copia os novos e abre o CloudBackup de novo. Se a cópia falhar, a versão anterior volta.
- `config.json`, `db_commands.json`, `credentials/`, `tokens/`, `backup/`, `logs/`, `staging/` e `restaurados/` nunca são sobrescritos. Os agendamentos continuam válidos, porque o caminho do executável não muda.
- O registro da troca fica em `logs/update.log`. Se a pasta do programa estiver protegida, abra como administrador (ou use `sudo` no Linux) para atualizar.
- Se houver alterações não salvas, o programa pergunta se deve salvar antes. Com um backup em andamento, a atualização espera.

## Gerar uma nova versão (release automática)

Todo push na `main` que mexe em código gera uma release nova, sem precisar mudar nada à mão:

1. O workflow `.github/workflows/release.yml` calcula o número com `.github/scripts/next-version.ps1`: pega a maior tag e soma 1 no último número (`v1.4.0` → `v1.4.1` → `v1.4.2`...).
2. Roda os testes e publica Windows e Linux com `publish-portable.ps1 -Package -Version X.Y.Z`. Esse número fica gravado no executável, então o **Atualizar sistema** reconhece a versão nova.
3. Cria a tag e a release com os dois `.zip` e o `SHA256SUMS.txt`. As notas vêm da seção `## [X.Y.Z]` do `CHANGELOG.md`, se existir; senão, da lista de commits desde a versão anterior.
4. Os programas instalados passam a oferecer a atualização.

Para pular para uma versão maior (ex.: `1.5.0` ou `2.0.0`), troque `<Version>` no `Directory.Build.props`: quando ela é maior que todas as tags, é usada no lugar do número automático, e as próximas continuam a partir dela (`1.5.1`, `1.5.2`...).

Não geram release: pushes que só mudam documentação (`*.md`, `docs/`) e o mesmo commit rodado de novo (ele já tem tag). Também dá para rodar à mão em **Actions > Release > Run workflow**. Pull requests e outros branches rodam só os testes (`.github/workflows/ci.yml`).

Assinatura no CI (opcional): crie os segredos do repositório `CODESIGN_PFX_BASE64` (o `.pfx` em Base64) e `CODESIGN_PASSWORD`. Sem eles o executável da release sai sem assinatura. O certificado nunca fica no repositório.

Para gerar os pacotes localmente: `.\publish-portable.ps1 -Package` (resultado em `release/`, ignorado pelo git; `-Version 1.4.3` força o número).

## Requisitos

- SDK do .NET 8. O `global.json` aceita qualquer SDK 8.0 a partir do 8.0.100. Esta solução foi compilada com o SDK **8.0.428**.
- Windows ou Linux para executar. A interface usa Avalonia **11.3.23**.

O Avalonia 12.2 exige um compilador mais novo do que o que acompanha o SDK 8. Por isso a Fase 1 fica no Avalonia 11.3, que compila e roda em .NET 8.

Neste computador o host em `C:\Program Files\dotnet` não tem SDK. O SDK 8 usado no desenvolvimento está em `%LOCALAPPDATA%\Microsoft\dotnet`. Se `dotnet build` responder que não há SDK, coloque essa pasta no início do `PATH` da sessão:

```powershell
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;" + $env:PATH
dotnet build CloudBackupPortable.sln
dotnet test CloudBackupPortable.sln
```

## Estrutura

```text
CloudBackupPortable.sln
src/
  CloudBackup.Domain/           entidades, enums e contratos, sem pacotes externos
  CloudBackup.Application/      DTOs, casos de uso e o orquestrador
  CloudBackup.Infrastructure/   JSON, log, ZIP, processo externo, Google Drive e agendador do sistema
  CloudBackup.UI/               Avalonia, DI e o Main híbrido
tests/
  CloudBackup.Tests/            validação, JSON, log, CLI, orquestrador e agendador
samples/                        exemplos de config.json e db_commands.json
packaging/                      guia curto copiado para a pasta publicada
.github/workflows/              CI (testes) e Release (pacotes e atualização)
CHANGELOG.md                    mudanças por versão (vira a nota da release)
SECURITY.md                     o que nunca vai para o git e como relatar falhas
docs/arquitetura.md
docs/chaves-json.md             campos da conta de serviço
docs/conta-google.md            OAuth, chave bloqueada e erro org_internal
```

Regra de dependência:

```text
UI → Application, Infrastructure, Domain
Infrastructure → Application, Domain
Application → Domain
Domain → nenhuma
```

As portas ficam no Domain: configuração, log, orquestração, estratégia de backup, compactação, processo externo, área de trabalho e o contrato de armazenamento remoto. Infrastructure referencia Application para manter essa regra explícita no grafo da solução.

## Como executar

A compilação gera `src/CloudBackup.UI/bin/<Debug|Release>/net8.0/CloudBackup.UI.exe` no Windows. Em `dotnet run` e nessa pasta de build, os JSON e os logs nascem ao lado do executável. Na pasta publicada, as bibliotecas nativas ficam ao lado de `CloudBackup.exe`. Nada é descompactado em uma pasta temporária na inicialização.

### Interface

```powershell
dotnet run --project src/CloudBackup.UI
```

Ou dê um duplo clique em `CloudBackup.exe`.

O duplo clique abre a janela na tela **Início**, que mostra os três passos para deixar o backup automático, cada um com o estado atual (clique na linha para abrir), e o resultado do último backup. **Fazer backup agora** fica no rodapé do menu: grava as tarefas da tela e roda o mesmo fluxo do `--run` sem travar a janela. Avisos de sucesso e erro aparecem no topo e podem ser fechados no **✕**.

A barra lateral segue a ordem de configuração:

- **Início:** resumo, passos pendentes e último resultado lido de `logs/backup.log`.
- **1. Google Drive:** único lugar da conta Google. **Minha conta Google** (OAuth, recomendado para Gmail comum) ou **Conta de serviço** (Google Workspace). Na conta de serviço dá para escolher o JSON baixado ou marcar *Não tenho o arquivo* e colar e-mail e chave privada; o aplicativo grava `credentials/chaves.json` e tira o projeto do e-mail se o campo ficar vazio. Um link de pasta do Drive é reduzido ao ID. **Autorizar no navegador** e **Testar conexão** gravam o formulário antes de falar com o Google, e o topo da aba mostra se falta credencial, pasta ou autorização. O login abre no Chrome que já está aberto (com vários perfis abertos, o programa pergunta qual). Se a página do Google der errado, **Cancelar** na janela (ou o limite de 5 minutos) libera os botões para tentar de novo. **Trocar conta Google** desconecta a conta deste computador e abre o navegador já pedindo para escolher a conta; o bloco 5 mostra **Conta Google conectada**. Um 404 do Drive diz qual conta está conectada e que a pasta é de outra conta. O passo a passo está em `docs/conta-google.md`.
- **Configuração de envio (obrigatória, em 1. Google Drive):** nome da pasta que o CloudBackup cria dentro da pasta de destino; todo backup e todo Envio rápido vai para dentro dela. Sem esse nome o envio é recusado com uma mensagem clara e o passo 1 do Início fica pendente. Ao salvar, o programa procura no Drive uma pasta com o mesmo nome: se existir, pergunta **Usar a pasta existente** ou **Escolher outro nome** (com a data e se foi criada pelo CloudBackup); se não existir, cria. Trocar o nome ou a pasta de destino faz a conferência de novo. Subpastas opcionais por checkbox, nesta ordem: **Por computador** (nome do PC), **Por tipo** (`Arquivos` / `Bancos de dados`), **Por backup** (nome do backup) e **Por mês** (`aaaa-mm`). A linha *Onde um backup vai ficar* mostra o caminho de exemplo. As subpastas são criadas no primeiro envio que precisar delas.
- **2. Backups:** lista com tipo, interruptor **ligado/desligado** e **Rodar**. O formulário troca entre arquivos e banco. O banco usa os motores de `db_commands.json`, busca os bancos do servidor e aceita vários de uma vez, ou todos os que existirem na hora do backup. Argumentos extras, prévia do comando e o identificador para `--job` ficam recolhidos em seções *Avançado*. **Quantas cópias manter no Drive** aceita 0 para manter todas.
- **3. Agendamento:** frequência e horário. **Ativar agendamento** salva, liga e registra no Agendador de Tarefas (ou crontab); **Desativar agendamento** tira a tarefa do sistema e grava o agendamento como desligado. Se a pasta foi movida, o aviso **Atualizar caminho** regrava a tarefa. Ao abrir o programa, a tarefa é conferida e reparada sozinha quando precisa (criada por versão antiga, desativada no Windows, sumida ou apontando para uma pasta que não existe mais), mantendo horário e backups. A tela avisa quando as Opções de energia não deixam o Windows acordar o computador, mostra a **última execução automática** (início, fim e resultado) e tem **Testar pelo Agendador**, que faz o mesmo que o *Executar* do Agendador de Tarefas e diz se o backup começou e como terminou.
- **Envio rápido:** envio único de pastas ou arquivos, sem criar backup fixo, e **Bancos PostgreSQL** > **Gerar dump e enviar**, que copia todos os bancos. A pasta `backup` nasce na raiz do executável: `backup/pendentes` guarda o que ainda não foi, `backup/enviados` o que já saiu, e `backup/ledger.json` separa **Aguardando envio** e **Já está no Drive**. Uma seleção que não mudou não é enviada de novo.
- **Menu lateral:** os módulos ficam em grupos que abrem e fecham pela seta: *Configurar backup* (1. Google Drive, 2. Backups, 3. Agendamento, com ✓ quando o passo está feito e um ponto amarelo quando falta), *Ferramentas* (Envio rápido, Restaurar, Restaurar banco, Situação das máquinas, Limpeza de logs) e *Sistema* (Configurações, Registros, Atualizar sistema). **Fazer backup agora** fica sempre no rodapé do menu. Pare o mouse sobre um item para ver o que ele faz; as opções menos óbvias das telas também têm dica ao passar o mouse.
- **Ajuda:** tópicos curtos com passo a passo numerado (primeira configuração, conectar o Drive, backup de pastas e de PostgreSQL, agendar, envio rápido, restaurar, restaurar banco, senha mestra, limpeza de logs, administrador/sudo, o que fazer quando falha, levar para outro computador, atualizar o programa), busca por palavra e um botão que abre o módulo certo. Fica no fim do menu lateral.
- **Atualizar sistema** (grupo *Sistema*): versão em uso, última versão no GitHub, *O que mudou*, **Procurar atualização** e **Atualizar agora**. Veja [Atualizar o sistema](#atualizar-o-sistema).
- **Restaurar banco:** volta um backup num PostgreSQL deste computador. Escolha o arquivo (`.dump`, `.backup`, `.tar`, `.sql` ou o `.zip` do CloudBackup; num ZIP com vários bancos, escolha qual), confira o servidor (vem de Configurações) e escolha **Banco existente** (**Conectar e listar bancos**) ou **Banco novo** com o nome desejado. Opções: cópia de segurança antes (em `backup/antes-de-restaurar/`), apagar e recriar os objetos do backup (`--clean --if-exists`), ignorar dono e permissões (`--no-owner --no-acl`) e transação única. Pede confirmação antes de restaurar.
  O backup também pode vir direto do Drive: **Buscar no Drive** lista os backups de banco de todos os computadores da pasta e **Baixar e usar** baixa, confere e já deixa selecionado. ZIP com senha: digite em **Senha do ZIP** ou deixe em branco para usar as senhas salvas nos backups.
- **Situação das máquinas:** mostra, pelos arquivos do Drive, todos os computadores que mandam backup para a mesma pasta: último backup, cópias, espaço, atraso, nome repetido e o espaço da conta Google; embaixo, tempo e tamanho dos backups deste computador. Funciona mesmo se a outra máquina estiver desligada. Todas precisam usar o **mesmo arquivo JSON do Google** (o Drive só mostra a identificação dos arquivos ao app que os enviou); os demais aparecem como *sem identificação*.
- **Senha no ZIP (2. Backups e Envio rápido):** *Colocar senha no ZIP antes de enviar* cifra o conteúdo com AES-256 no computador. Os nomes dos arquivos dentro do ZIP continuam visíveis. Use 10 caracteres ou mais, sem acento, e **anote a senha fora do computador: sem ela não há como abrir o backup**. Trocar a senha vale só para os próximos.
- **Restaurar:** **Buscar backups no Drive** lista os arquivos da pasta de envio e de todas as subpastas, além dos antigos soltos na raiz do destino (data, tamanho e subpasta, com filtro por nome ou pasta). **Baixar backup escolhido** salva em `restaurados/` (ou outra pasta) e, se for `.zip`, descompacta numa subpasta. Entradas de ZIP que tentam sair da pasta são recusadas.
- **Limpeza de logs:** regras por pasta (Windows ou Linux), cada uma com formatos marcados (`.log`, rotacionados `*.log.*`, `.txt`, `.gz`...) ou digitados, idade mínima em dias, subpastas e remoção de pastas vazias. **Simular** lista o que sairia sem apagar; **Limpar agora** pede confirmação. **Ativar limpeza automática** grava e registra uma tarefa própria (`\CloudBackupPortable\LogCleanup` no Windows, linha marcada `# CloudBackupPortable_LogCleanupTask` no crontab) que executa `--clean-logs`. Raízes de disco, pastas do sistema, a pasta do usuário e o padrão "todos os arquivos" são recusados, e links simbólicos não são seguidos.
- **Pastas encontradas e permissões na limpeza:** a aba lista as pastas de log que existem no computador (logs do CloudBackup, PostgreSQL por versão e pelo registro do Windows, IIS, Tomcat, XAMPP, temporários; no Linux `/var/log/postgresql`, nginx, Apache, MySQL, Docker...). **Criar regra** preenche pasta e formatos e já simula. **Salvar e agendar** grava e cria a tarefa no mesmo clique; **Salvar** mantém o agendador igual ao que foi gravado. Pastas sem leitura aparecem como *SEM PERMISSÃO* em vez de serem puladas em silêncio, e o app explica o que fazer: no Windows, **Reabrir como administrador** (a tarefa registrada assim roda com `HighestAvailable`); no Linux, `setfacl` para o seu usuário ou `sudo ./CloudBackup` (a tarefa vai para o crontab do root). Cada arquivo só é apagado se ainda for antigo no momento da exclusão, perde o atributo somente leitura e depois é conferido no disco.
- **Garantias do backup:** um item escolhido diretamente que não existe ou não pode ser lido interrompe o backup (não some do ZIP). Arquivos em uso dentro de pastas ficam de fora com aviso e são listados em `_CLOUDBACKUP_NAO_INCLUIDOS.txt` dentro do ZIP. O ZIP é reaberto e conferido antes do envio. Cada upload compara tamanho e MD5 com o Drive e, se não conferir, a cópia ruim é removida e o envio é repetido; a cópia local só é apagada depois disso. A retenção só apaga arquivos marcados com o id da tarefa (em qualquer subpasta da pasta de envio) ou, para arquivos antigos sem marca, com o prefixo exato do nome na raiz do destino (a tarefa `db` não toca em `mydb_...`). Cada arquivo leva o nome do computador que enviou, e a retenção de um computador não apaga as cópias de outro. O Envio rápido confere no Drive antes de dizer que uma seleção já está enviada. A restauração confere tamanho e MD5 do download.
- **Configurações:** PostgreSQL deste computador (host, porta, usuário, senha) e caminhos de `pg_dump`, `psql`, `mysqldump` e `mysql`, com **Procurar automaticamente**. Salvar aplica o PostgreSQL às tarefas sem descartar edições ainda não salvas na aba Backups. As pastas do aplicativo ficam recolhidas no fim, com **Abrir pasta do aplicativo**.
  Também ficam aqui a **Senha mestra** (estado do cofre, **Trocar senha mestra** e **Esquecer neste computador**), os **avisos** (notificação do sistema quando um backup ou limpeza automática falha, e opcionalmente no sucesso; toast no Windows, `notify-send` no Linux), a opção de **guardar as senhas cifradas** (padrão: **Pasta portátil**, com a chave `credentials/senhas.key` e prefixo `pasta:`, abrindo em qualquer computador; desmarcando, DPAPI do usuário do Windows com prefixo `dpapi:`, que em outro computador volta vazio) e, em *Avançado*, o editor dos **modelos de comando** do `db_commands.json`.
- Fechar a janela com alterações não salvas (Google Drive, Backups, Agendamento, Limpeza de logs, Configurações ou modelos) pergunta se deve **Salvar e sair**, **Sair sem salvar** ou **Voltar**.
- Na aba Google Drive, *Não tenho o arquivo* também vale para o OAuth: colar Client ID e Client secret grava `credentials/client_secret.json`. Nenhum arquivo de configuração precisa ser editado à mão.
- **Registros:** log do dia, **Atualizar**, **Abrir pasta do aplicativo** e, recolhidos, os modelos de `db_commands.json` com **Recarregar modelos**.

### Linha de comando

```powershell
CloudBackup.exe --help
CloudBackup.exe --run
CloudBackup.exe --run --job 00000000-0000-0000-0000-000000000001
CloudBackup.exe --clean-logs
```

| Situação | Código |
| --- | --- |
| Ajuda, todas as tarefas selecionadas concluídas, ou nenhuma tarefa habilitada | 0 |
| Argumento inválido, tarefa inexistente, JSON ilegível, falha de disco ou qualquer tarefa com erro | 1 |

`--run` sem `--job` executa só as tarefas habilitadas. As duas tarefas de exemplo nascem desligadas, então o primeiro `--run` termina com sucesso e avisa que não havia tarefa habilitada. `--job` executa a tarefa daquele `id`, mesmo desligada. Se uma tarefa falha, o erro fica no log e a próxima continua. O código de saída é 1 quando qualquer tarefa selecionada falha.

`--job` sem `--run` é recusado, para não abrir a janela com um argumento incompleto.

### Console no Windows

O projeto da interface é `WinExe`. No duplo clique não fica um console atrás da janela.

No `--run`, o processo anexa o console do programa que o chamou (`AttachConsole`). Se não houver console, abre um. No Linux não existe esse subsistema: o terminal já recebe a saída.

`dotnet run` ainda mostra um console, porque quem está na frente é o host do SDK, que é um programa de console. Isso não acontece com o `CloudBackup.exe` publicado ou compilado.

Foi verificado no executável Release: `--help` e `--run` escreveram no console do PowerShell, `--run` saiu com código 0 e `--run --job nao-existe` saiu com código 1.

## Arquivos portáteis

Tudo fica em `AppContext.BaseDirectory`:

| Arquivo | Função |
| --- | --- |
| `config.json` | Tarefas, agendamento e destino Google Drive |
| `db_commands.json` | Modelos de `pg_dump` e `mysqldump` |
| `logs/backup-YYYY-MM-DD.log` | Log do dia |
| `logs/backup.log` | As mesmas linhas, num caminho estável |
| `temp/{tarefa}_{instante}/` | Pasta de trabalho, apagada ao fim de cada tarefa |
| `staging/` | Artefato final até o envio. Some depois do upload, salvo se `keepLocalCopy` for verdadeiro |
| `tokens/` | Refresh token OAuth. Não use `%APPDATA%` nem `~/.credentials` |
| `credentials/` | JSON copiado pelo painel para a pasta continuar portátil (cifrado pelo cofre) e `cofre.json`, o cabeçalho do cofre |
| `backup/` | Envio rápido: `pendentes/`, `enviados/` e `ledger.json` |
| `backup/envios-em-andamento.json` | Envios interrompidos, para continuar de onde pararam |
| `logs/historico-backups.json` | Duração e tamanho dos últimos 500 backups |
| `restaurados/` | Downloads da aba Restaurar |
| `backup/antes-de-restaurar/` | Cópia de segurança do banco feita antes de Restaurar banco |
| `temp/update/` | Pacote de atualização baixado e cópia de segurança da versão anterior |

Fora da pasta ficam só um identificador aleatório deste computador (`instalacao.json`, que diferencia máquinas com o mesmo nome) e a chave do cofre deste computador, protegida pelo usuário: `%LOCALAPPDATA%\CloudBackupPortable\cofre\` no Windows (DPAPI) e `~/.config/cloudbackup-portable/cofre/` no Linux (`0600`). Ela evita digitar a senha mestra toda vez e não serve em outro computador. Nada mais é gravado em AppData, ProgramData ou `/etc`.

A publicação autocontida junta o código gerenciado num executável e deixa as bibliotecas nativas na mesma pasta. A extração dessas bibliotecas para `%TEMP%` fica desligada, e o arquivo único não é compactado.

O comando suportado é `.\publish-portable.ps1` (ou `./publish-portable.sh`). Ele publica `win-x64` e `linux-x64` sem extração nativa e sem compactar o arquivo único. Republicar mantém `config.json`, `db_commands.json`, `credentials/`, `tokens/`, `backup/`, `logs/`, `staging/` e `client_secret*.json` que já estavam na pasta, e esses arquivos ficam fora do `SHA256SUMS.txt`.

## config.json

Propriedades em camelCase. Enums com o nome do código (`ServiceAccount`, `Daily`, `FilesAndFolders`, `Database`). O arquivo é indentado e aceita comentário e vírgula final, para edição manual. Um JSON inválido não é substituído.

Campos principais:

- `schemaVersion`: hoje é `1`. Uma versão maior que a aplicação recusa o arquivo sem alterá-lo.
- `googleDrive.authType`: `ServiceAccount` ou `OAuthDesktop`.
- `googleDrive.credentialsFilePath` e `googleDrive.targetFolderId`: usados na conexão e no envio.
- `googleDrive.accountEmail`: conta confirmada no último teste, só para mostrar na tela (preenchida pelo programa).
- `googleDrive.upload`: `folderName` (obrigatório para enviar), `folderId` (preenchido pelo programa), `subfolderPerComputer`, `subfolderPerType`, `subfolderPerJob`, `subfolderPerMonth`. Tudo é preenchido pela tela.
- `schedule.enabled`, `schedule.frequency` (`Daily`, `Weekly`, `Hourly`, `CustomCron`), `schedule.timeOfDay` (`HH:mm`), `schedule.daysOfWeek`, `schedule.intervalHours` e `schedule.customCronExpression`.
- `schedule.cronOrTimeExpression` continua no arquivo para não perder o valor de configurações antigas. `Custom` antigo é lido como `CustomCron`. Um horário nesse campo vira agendamento diário.
- `backupJobs[]`: `id`, `name`, `isEnabled`, `type`, `sourcePaths`, `databaseConfig`, `compressToZip`, `retentionCount`.

`databaseConfig` leva `engineKey`, `host`, `port`, `databaseName`, `username`, `password` e `extraArgs`. Ele é obrigatório quando o tipo é `Database`. Uma tarefa de arquivos habilitada precisa de ao menos um caminho. A de exemplo nasce desligada, então pode ficar sem caminho.

O exemplo comentado no repositório está em `samples/config.example.json`. O arquivo gerado na primeira execução tem o mesmo conteúdo de exemplo.

## db_commands.json

Lista extensível. Na primeira execução entram:

- `postgres`: `pg_dump -h {host} -p {port} -U {user} -F c -b -v -f "{output}" {database}`
  - senha prevista em `PGPASSWORD={password}`, fora dos argumentos;
  - extensão `.dump`.
- `mysql`: `mysqldump -h {host} -P {port} -u {user} {database} --result-file="{output}"`
  - senha em `MYSQL_PWD={password}`, fora da lista de processos;
  - extensão `.sql`.

Marcadores: `{host}`, `{port}`, `{user}`, `{password}`, `{database}`, `{output}`. `ExtraArgs` é acrescentado ao final do comando.

Um `db_commands.json` criado na Fase 1, com `-p"{password}"` no MySQL, não é reescrito. Na execução, esse trecho é removido e a senha vai para `MYSQL_PWD`, para não aparecer na lista de processos. O exemplo atual está em `samples/db_commands.example.json`.

## Log

Cada evento vai, sob um semáforo, para o arquivo do dia e para `logs/backup.log`. O formato é hora local com fuso, nível (`INF`, `WRN`, `ERR`) e a mensagem.

O orquestrador não grava usuário, senha, argumentos extras nem o texto do comando. Se uma mensagem contiver `password=`, `pwd=` ou `senha=`, o valor é trocado por `[redigido]` antes de ir para o arquivo e para o console.

## Segurança

**Senha mestra (cofre).** Na primeira abertura o programa pede uma senha mestra. Ela protege tudo o que dá acesso à sua conta: `tokens/` (login do Google), `credentials/` (`client_secret`, `chaves.json`) e as senhas de banco do `config.json` (`cofre:...`).

- Cifra: **AES-256-GCM** (NIST SP 800-38D), nonce aleatório de 12 bytes por gravação e etiqueta de 16 bytes. Um arquivo alterado não abre. O caminho lógico do dado entra como dado autenticado, então trocar um arquivo de lugar com outro também é detectado.
- Chave: 32 bytes aleatórios, guardada em `credentials/cofre.json` embrulhada (também AES-GCM) por uma chave derivada da senha mestra com **PBKDF2-HMAC-SHA256 e 600.000 iterações** (OWASP Password Storage Cheat Sheet) e sal de 16 bytes. Parâmetros adulterados ou abaixo do mínimo são recusados.
- Cada computador digita a senha uma vez e guarda a chave protegida pelo usuário (DPAPI no Windows, arquivo `0600` no Linux). O backup agendado usa essa cópia; sem ela, para com mensagem clara em vez de rodar sem credenciais.
- Sem a senha mestra não há como recuperar os dados protegidos. **Esqueci a senha mestra** apaga só esses dados e cria um cofre novo.
- Gravar o `config.json` com o cofre trancado é recusado, para nunca apagar as senhas por engano.

Antes do cofre (versões até 1.4.7), com **guardar as senhas cifradas** ligado (padrão), as senhas de banco vão para o `config.json` cifradas com AES-GCM e a chave `credentials/senhas.key` da própria pasta (`pasta:...`), para a pasta funcionar em qualquer computador. Desmarcando **Pasta portátil** (Windows), usam DPAPI do usuário (`dpapi:...`) e só abrem nele. Senhas `dpapi:` são regravadas com a chave da pasta na primeira leitura em que abrirem. Com a proteção desligada, ficam em texto no `config.json`, gravado com permissão `0600`. Quem tiver a pasta inteira (com `credentials/` e `tokens/`) consegue abrir as senhas e enviar para o Drive: guarde a pasta com cuidado.

**Levar para outro computador:** autorize o Google uma vez, copie a pasta inteira e abra o `CloudBackup.exe` uma vez no destino: digite a senha mestra (só na primeira vez naquele computador) e ele recria o agendamento. Não há novo login no Google. Crie o cliente OAuth num projeto em **modo Pessoal** (Gmail comum) ou **Interno** (Google Workspace): um projeto Externo em status Teste faz a autorização vencer a cada 7 dias. Passo a passo em `docs/publicar-app-google.md`; detalhes da conta em `docs/conta-google.md`.

**Repositório público:** `config.json`, `db_commands.json`, `credentials/`, `tokens/`, `client_secret*.json`, `chaves*.json`, `backup/`, `logs/`, `certs/` (certificado e senha de assinatura), `*.pfx`, `*.pem`, `*.key`, `.env`, `dist/` e `release/` estão no `.gitignore`. Os exemplos em `samples/` não têm dados reais. Detalhes em `SECURITY.md`.

- A senha não entra no log. No PostgreSQL ela vai em `PGPASSWORD`; no MySQL, em `MYSQL_PWD`. O log também apaga tokens do Google (`ya29.`, `1//`), `Bearer`, `client_secret`, `refresh_token` e afins.
- Restaurar banco: senha em `PGPASSWORD` com `-w` (nunca pede no terminal), nome do banco conferido (letras, números, `_` e `-`, até 63 bytes; `postgres`, `template0` e `template1` recusados) e sempre entre aspas no SQL. Entradas de ZIP com `..` não saem da pasta temporária. O processo é iniciado sem shell (`UseShellExecute = false`).
- Arquivo bloqueado por outro programa é ignorado, com aviso, em vez de derrubar o ZIP inteiro. Se nenhum arquivo puder ser lido, a tarefa falha.
- A chave da conta de serviço e o `client_secret.json` ficam no caminho informado em `config.json`, relativo à pasta do executável ou absoluto. O token OAuth fica só em `tokens/`. Com o app OAuth Externo em **Testing**, o Google expira essa autorização em 7 dias; projetos em modo Pessoal ou Internos não têm essa regra.
- No `--run`, se o OAuth ainda não tiver refresh token, a execução para com a mensagem `OAuth token not found. Open the application in GUI mode once to authorize your Google account.` O navegador não abre nesse modo.
- No Linux, a gravação do JSON tenta deixar o arquivo só com leitura e escrita do usuário (`0600`). Se o sistema de arquivos não permitir, o JSON ainda é gravado.

## Testes

```powershell
dotnet test CloudBackupPortable.sln
```

Os testes cobrem a validação, o JSON, o log, o parser da linha de comando, o ZIP, o dump, a limpeza de `temp/`, a retenção que não derruba um envio já feito, o caminho portátil das credenciais, a recusa do OAuth headless sem token, o agendador, a limpeza de logs, a navegação e a Ajuda, e o atualizador (leitura da release, escolha do pacote, SHA-256 errado recusado, ZIP que tenta sair da pasta e o script real de troca no Windows preservando `config.json` e `tokens/`). Os testes do agendador não chamam o `schtasks` nem o `crontab` de verdade: um processo simulado devolve a saída. Não há chamada real à API do Google nos testes.

## Execução local

Para cada tarefa selecionada:

1. Cria `temp/{id}_{instante}`.
2. Arquivos e pastas: confere os caminhos e compacta a árvore em ZIP, sempre. Pastas e arquivos soltos podem vir juntos. A leitura usa blocos de 81920 bytes.
3. Banco: monta o comando do modelo, executa o programa e exige código de saída 0 e um dump com tamanho maior que zero. Se um banco falha e outro da mesma tarefa conclui, o que falhou fica como aviso, com o nome e o motivo, e o restante segue para o ZIP e o envio. Se nenhum dump for gerado, a tarefa falha. Se `compressToZip` estiver ligado, os dumps concluídos também viram ZIP.
4. O nome do artefato é `{NomeSanitizado}_{yyyyMMdd_HHmmss}.ext`, em `staging/`.
5. O arquivo sobe ao Google Drive em blocos de 10 MiB, com as propriedades `CloudBackupJobId` e `CloudBackupJobName`.
6. Se o envio for confirmado e `keepLocalCopy` for falso, a cópia local é apagada. A retenção apaga no Drive os arquivos dessa tarefa que passarem do limite. Uma falha só da retenção fica como aviso e não desfaz o envio.
   A retenção só apaga arquivos enviados por esta instalação, mesmo que outro computador tenha o mesmo nome. Envio interrompido continua de onde parou na próxima execução.
7. A pasta `temp` da tarefa é apagada, inclusive quando há erro ou cancelamento.

Na tela do Google Drive, **Testar conexão** confere a credencial e a pasta de destino. **Autorizar OAuth no navegador** abre o navegador uma vez e grava o token em `tokens/`. Salve as configurações antes. `pg_dump` e `mysqldump` precisam estar no `PATH`.

## Agendamento no sistema

O botão de configurar usa o executável atual. Se o processo é o `CloudBackup.exe` (ou o binário no Linux), a tarefa chama esse arquivo com `--run`. Se a aplicação está em `dotnet run`, a tarefa chama `dotnet` com a DLL e `--run`. Caminhos com espaço ficam entre aspas.

A pasta de trabalho da tarefa é a pasta do executável. A aplicação lê `config.json` nessa mesma raiz portátil, então o backup não depende da pasta em que o sistema iniciou o processo.

No Windows a tarefa se chama `\CloudBackupPortable\AutoBackup`. Ela é criada com `schtasks /Create /XML`, para o usuário atual, em nível mínimo, oculta, **acordando o computador no horário** (`WakeToRun`) e com execução atrasada se ele estava desligado. Roda também na bateria. Ela usa a sessão do Windows do usuário (pode estar bloqueada): depois de um reinício sem login, o backup perdido roda assim que você entrar. Isso é necessário quando as senhas dos bancos estão no modo preso a este Windows (DPAPI), que depende da conta do usuário.

**Para um notebook fazer backup de madrugada:** deixe-o na tomada e com a sessão aberta (tela bloqueada serve). Se a tela de Agendamento avisar sobre as Opções de energia, ative *Permitir temporizadores de despertar* (Painel de Controle > Opções de energia > Alterar configurações avançadas > Suspender). No horário, o backup agendado espera até 3 minutos a internet voltar e não abre janela. Confira o resultado na própria tela de Agendamento (*Última execução automática*) ou em **Registros** (`logs/`), onde a linha *Modo: linha de comando* marca cada execução agendada.

**O Executar do Agendador de Tarefas não faz nada?** A tarefa está desativada: o Windows recusa rodar e nada chega ao programa. Abra o CloudBackup (1.4.3 ou mais nova liga a tarefa sozinha) ou clique em **Ativar agendamento**, e use **Testar pelo Agendador** para conferir. Atualizar substitui a tarefa. Remover usa `schtasks /Delete /F`. Se o Agendador recusar o acesso, a mensagem explica que a tarefa pessoal não exige administrador, mas a política do computador pode bloquear o comando.

No Linux a linha do crontab termina com `# CloudBackupPortable_ManagedTask`. Atualizar e remover leem `crontab -l`, preservam as outras linhas e instalam o resultado com `crontab` apontando para um arquivo temporário. A ausência de crontab é tratada como lista vazia. A linha entra na pasta do executável e acrescenta a saída em `logs/cron-bootstrap.log`. Um agendamento desligado fica comentado.

No macOS e nos demais sistemas a consulta responde que não há agendador suportado. Registrar ou remover explica o limite, sem derrubar a janela.

Diário vira `mm HH * * *`. Semanal vira `mm HH * *` seguido dos dias, com domingo em `0`. Horário vira `0 */N * * *`. Uma expressão cron livre precisa ter cinco campos e não pode carregar comando. No Windows, só as formas diária, semanal e horária dessa expressão são importadas.

## Pasta portátil publicada

Os scripts na raiz geram as duas pastas autocontidas. No Windows o script também assina `CloudBackup.exe`, grava `SHA256SUMS.txt` e deixa `trust-this-pc.bat` para conferir o arquivo e confiar no certificado neste usuário:

```powershell
.\publish-portable.ps1            # pastas em dist/
.\publish-portable.ps1 -Package   # também os .zip da release em release/
.\publish-portable.ps1 -NoSign    # sem assinar (usado no CI sem certificado)
.\publish-portable.ps1 -Version 1.4.3   # grava essa versão no executável e nos pacotes
```

```bash
./publish-portable.sh
```

O resultado fica em `dist/CloudBackupPortable-win-x64/` e `dist/CloudBackupPortable-linux-x64/`. Cada uma traz o executável, `db_commands.json` e `README-PORTABLE.txt`. `config.json` nasce na primeira abertura. Copie a pasta inteira para onde quiser e execute. Os `.zip` de `-Package` levam só os arquivos do programa: nenhum dado de usuário que esteja em `dist/` entra no pacote.
