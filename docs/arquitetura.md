# Arquitetura

CloudBackup Portable separa o modelo, os casos de uso, os adaptadores de disco e a interface. O executável é um só. O modo gráfico e o modo `--run` usam o mesmo contêiner de injeção de dependência e os mesmos arquivos.

## Projetos

`CloudBackup.Domain` não referencia pacotes. Contém:

- `AppConfig`, `BackupJob`, `DatabaseConfig`, `GoogleDriveSettings`, `ScheduleSettings`;
- `DbCommandCatalog` e `DbCommandTemplate`;
- os enums `AuthType`, `BackupJobType` e `ScheduleFrequency`;
- `BackupRunResult` e `BackupArtifactResult`;
- as portas de configuração, log, orquestração, `IBackupStrategy`, `ICompressionService`, `IProcessRunner`, `IBackupWorkspace`, `ICloudStorageService` e `ITaskSchedulerService`;
- `ScheduleStatusInfo` e a tradução de `ScheduleSettings` para cron;
- `ConfigurationException` e `BackupExecutionException`.

`CloudBackup.Application` depende só do Domain. Contém os DTOs, o mapeamento, os casos de uso de leitura e gravação, o parser `CliRunRequest` e o `BackupOrchestrator`. O orquestrador escolhe a estratégia, publica o artefato em `staging/` e isola a falha de cada tarefa.

`CloudBackup.Infrastructure` grava JSON com `System.Text.Json` (`WriteIndented = true`), mantém o log, compacta em ZIP, executa o dump e resolve os caminhos a partir de `AppContext.BaseDirectory`. Também referencia Application, para a direção da dependência ficar registrada na solução.

`CloudBackup.UI` é o único executável. Monta o `ServiceCollection`, garante os dois JSON na subida e escolhe o modo.

## Subida

`Program.Main` interpreta os argumentos antes de qualquer tipo do Avalonia.

1. `--help` anexa o console no Windows, imprime o uso e sai com 0.
2. Argumento inválido anexa o console, imprime o erro e sai com 1. A janela não abre.
3. `--run` anexa o console, monta o DI com log em arquivo e no console, cria os JSON se faltarem, resolve `IBackupOrchestrator`, chama `RunAsync` e sai com 0 ou 1. O Avalonia não é inicializado.
4. Sem argumentos, monta o DI só com o log em arquivo, cria os JSON, registra uma linha de abertura e chama `StartWithClassicDesktopLifetime`.

O projeto é `WinExe` para o Windows não manter um console no modo gráfico. `WindowsConsoleAttacher` só roda na ajuda, no erro de argumento e no `--run`.

## Contêiner

Os dois modos registram:

- `PortablePaths`
- `FileLoggerService`
- `IConfigService` → `JsonConfigService`
- `IDbCommandTemplateProvider` → `JsonDbCommandProvider`
- `IBackupWorkspace` → `PortableBackupWorkspace`
- `IProcessRunner` → `ProcessRunner`
- `ITaskSchedulerService` → `WindowsTaskSchedulerService`, `LinuxCrontabService` ou `UnsupportedTaskSchedulerService`, escolhido por `TaskSchedulerServiceFactory`
- `ICompressionService` → `CompressionService`
- `ICloudStorageService` → `GoogleDriveStorageService`
- `IGoogleDriveAuthProvider` → `GoogleDriveAuthProvider`
- `IBackupStrategy` → `FilesBackupStrategy` e `DatabaseBackupStrategy`
- `IDatabaseDiscoveryService` → `DatabaseDiscoveryService`
- `IDriveDeskService` → `DriveDeskService`
- `IBackupOrchestrator` → `BackupOrchestrator`
- casos de uso de carregar e salvar configuração e de ler os modelos

O modo headless acrescenta `ConsoleLoggerService` e publica `ILoggerService` como um composto: primeiro o arquivo, depois o console. O modo gráfico publica só o arquivo e registra `MainWindowViewModel`.

`ValidateOnBuild` e `ValidateScopes` ficam ligados para falhar na subida se um registro estiver incompleto.

## Persistência

`PortablePaths` escolhe a pasta do executável quando `Environment.ProcessPath` é o `CloudBackup.UI`, e `AppContext.BaseDirectory` quando o processo é o host `dotnet` ou o `testhost`. Assim a publicação de arquivo único não grava `config.json` na pasta temporária das bibliotecas nativas. Credenciais copiadas pelo painel vão para `credentials/` com caminho relativo. A pasta `backup` (`pendentes`, `enviados` e `ledger.json`) fica na mesma raiz.

`JsonFileStore` lê com nomes de propriedade sem diferenciar maiúsculas e grava indentado, em camelCase, com os enums no nome do C#. Acentos não são escapados como `\uXXXX`, para o arquivo continuar legível. Aspas dentro de um comando continuam escapadas porque o JSON exige.

A gravação usa um temporário de nome único na mesma pasta e só então `File.Move` com substituição. Duas instâncias não disputam o mesmo `.tmp`. Um JSON inválido gera `ConfigurationException` e o arquivo original permanece.

`EnsureDefaultAsync` não reescreve um arquivo que já existe. Apagar o arquivo e abrir de novo recria o padrão.

No Linux, depois da gravação, o código tenta `0600`. Falha de permissão não desfaz o JSON.

## Log

`FileLoggerService` serializa as escritas com `SemaphoreSlim`. Cada linha é acrescentada a `logs/backup-YYYY-MM-DD.log` e a `logs/backup.log`. O arquivo diário muda sozinho quando a data local muda; os dias anteriores não são apagados nesta fase.

`LogSanitizer` redige atribuições `password=`, `pwd=`, `senha=`, `pgpassword`, `client_secret`, `refresh_token`, `access_token`, `private_key` (também na forma JSON), cabeçalhos `Bearer` e tokens do Google (`ya29.`, `1//`) antes da formatação. O orquestrador, além disso, simplesmente não envia usuário, senha, `extraArgs` nem o comando.

## Cofre (senha mestra)

`SecretVault` (Infrastructure/Security) segue o desenho de *envelope encryption*:

- **DEK:** 32 bytes de `RandomNumberGenerator`. Cifra os dados com AES-256-GCM (`AesGcm`): arquivo = `"CBV1"` + nonce 12 + tag 16 + cifra. Nonce aleatório por gravação; o número de gravações por chave fica muito abaixo do limite de 2^32 do NIST SP 800-38D para nonces aleatórios. O AAD é `cloudbackup-vault-v1|{id do cofre}|{finalidade}` (`arquivo` ou `senha`).
- **KEK:** PBKDF2-HMAC-SHA256 (600.000 iterações, sal de 16 bytes) da senha mestra. Embrulha a DEK com AES-GCM; o AAD do embrulho amarra id, algoritmo e iterações, então adulterar o `cofre.json` impede abrir. Iterações abaixo de 100.000 são recusadas. `check` (HMAC da DEK) distingue senha errada de cofre danificado.
- **Cache por máquina:** `IMachineKeyStore`/`MachineKeyStore` guarda a DEK fora da pasta: DPAPI `CurrentUser` com entropia própria no Windows, arquivo `0600` no Linux. `TryUnlockFromMachine` é chamado na subida (`AppHost`); a tarefa agendada usa `InteractiveToken`, então tem acesso ao DPAPI do usuário. `HeadlessRunner` sem o cofre aberto finaliza o diário como falha e notifica.
- `SecureFile` lê e grava (atômico, via `.tmp`) com ou sem cifra e recusa gravar em claro quando o cofre existe e está trancado. `EncryptedFileDataStore` substitui o `FileDataStore` do Google com os mesmos nomes de arquivo e lê tokens antigos em claro. `VaultMigration` cifra `tokens/` e `credentials/` (menos `cofre.json`) e apaga os dados protegidos no "Esqueci a senha mestra".
- `JsonConfigService` grava senhas como `cofre:` + base64 com o cofre aberto, converte `pasta:`/`dpapi:`/texto na leitura e apaga `senhas.key` quando não há mais `pasta:`. Gravar com o cofre trancado lança `ConfigurationException`.
- Interface: `VaultDialogs.EnsureUnlockedAsync` roda no `OnOpened` da janela principal antes de carregar as telas. Sem cofre, a criação é obrigatória (ou fecha o programa).

Referências: OWASP Password Storage Cheat Sheet (PBKDF2-HMAC-SHA256, 600.000 iterações), NIST SP 800-38D (GCM e limites de nonce), documentação do AWS Encryption SDK sobre limites de uso de chave simétrica.

## Restaurar banco

`IDatabaseRestoreService` (Domain) e `PostgresRestoreService` (Infrastructure):

- `Inspect` reconhece o formato pelo conteúdo: `PGDMP` no início (custom), `ustar` no byte 257 (tar), texto (SQL) ou ZIP (lista as entradas de dump).
- Programas: `psql`/`pg_dump` de Configurações, `pg_restore` ao lado deles, senão `DatabaseToolLocator`. Sempre `ArgumentList`, sem shell, com `PGPASSWORD`, `PGCONNECT_TIMEOUT=15` e `-w`.
- Banco novo: `CREATE DATABASE "nome" TEMPLATE template0`. Banco existente: cópia `pg_dump -F c` em `backup/antes-de-restaurar/` antes (falhou, nada é alterado) e `--clean --if-exists`.
- `pg_restore --no-owner --no-acl` e `--single-transaction` (ou `--exit-on-error`); SQL puro via `psql -X -v ON_ERROR_STOP=1 [--single-transaction] -f`.
- Um banco criado pela restauração recebe `DROP DATABASE IF EXISTS` se ela falhar ou for cancelada. `Detail` mostra a linha FATAL/ERRO do PostgreSQL, sem a senha.
- ZIP: a entrada escolhida é extraída para `temp/restauracao-{guid}/` com nome fixo (sem zip slip) e apagada no fim.
- `DatabaseNames` valida (`^[A-Za-z_][A-Za-z0-9_-]*$`, até 63 bytes, sem bancos de sistema), cita com aspas e sugere um nome a partir do arquivo.

## Instalação, retenção e situação das máquinas

- `InstallationIdentity`: identificador aleatório em `%LOCALAPPDATA%\CloudBackupPortable\instalacao.json` (Linux `~/.config/cloudbackup-portable/`), com os endereços das placas de rede. Se nenhuma placa coincide (VM clonada), nasce outro.
- Cada arquivo enviado leva em `appProperties`: `CloudBackupInstall`, `CloudBackupMachine`, `CloudBackupKind` (`banco` ou `arquivos`) e `CloudBackupEvery` (maior intervalo do agendamento, em horas). `appProperties` só é visível ao mesmo cliente OAuth.
- Retenção: arquivo com identificador de outra instalação nunca é candidato. Arquivo antigo, sem identificador, é comparado pelo nome do computador e fica de fora se houver nome repetido.
- `MachineAnalyzer` (domínio, sem E/S): nome repetido = duas instalações com o mesmo nome e períodos de envio que se cruzam, ativas nos últimos 15 dias. Atraso = mais que o maior entre `lateAfterDays` e o intervalo esperado mais um dia. Envios rápidos não atrasam.
- `MachineMonitor` consulta o Drive na janela (só com a conta conectada) e depois do `--run`; `logs/avisos-maquinas.json` limita a um aviso por dia.
- `BackupHistoryStore`: `logs/historico-backups.json`, 500 execuções, com trava de arquivo entre a janela e o agendado.

## ZIP com senha

`ArchiveProtector` regrava o artefato pronto em um ZIP AES-256 (`EncryptedZip`, SharpZipLib), lê tudo de volta para conferir e só então apaga o aberto. O orquestrador chama isso antes do envio e falha se a senha não estiver disponível. O que já não encolheu na primeira compactação é só cifrado. Arquivos acima de 2 GB usam ZIP64. Na restauração, `ZipPasswordBook` tenta a senha digitada e as salvas nas tarefas.

## Envio que continua

O endereço da sessão resumível do Drive é gravado em `backup/envios-em-andamento.json` antes do primeiro bloco. A sessão só é reaproveitada se caminho, tamanho, MD5 e pasta de destino forem os mesmos e ela tiver menos de 6 dias. No começo de cada execução o orquestrador termina os envios pendentes das tarefas. Em falha de rede são até 8 tentativas seguidas sem avanço; cada avanço zera a conta. No fim, tamanho e MD5 são conferidos no Drive.

## Interface

A janela usa Fluent Theme escuro e MVVM com CommunityToolkit.Mvvm 8.4, no formato de campo (`[ObservableProperty]` em campo privado), compatível com C# 12.

`MainWindowViewModel` fala com os casos de uso, não com o arquivo. Salvar valida no domínio, grava e relê. Erro de validação ou de disco aparece na faixa vermelha e não fecha a janela. A seção de registros mostra o final do log do dia, com o arquivo aberto em modo compartilhado para não brigar com o logger.

O botão **Executar backups habilitados agora** chama `IBackupOrchestrator.RunAsync(null)` em segundo plano. Na seção Google Drive, **Testar conexão** e **Autorizar OAuth no navegador** gravam o formulário em `config.json` e só depois falam com o Google. Os comandos da tela são reavaliados quando a leitura termina, para os botões não ficarem desligados até um clique extra.

O painel registra `SendDeskViewModel`, `SettingsViewModel`, `JobsViewModel`, `CloudConfigViewModel`, `SchedulerViewModel` e `LogsViewModel`. A janela só navega e dispara **Executar backups habilitados agora**. Cada módulo grava a própria seção do `config.json` depois de reler o disco, para não apagar o que outra tela já salvou. Backup, teste de conexão e registro no sistema rodam em segundo plano; a barra superior mostra sucesso ou erro e uma barra de progresso indeterminada.

A aba **Envio** usa `DriveDeskService`. Pastas e arquivos viram um ZIP em `backup/pendentes`. O PostgreSQL local é descoberto e despejado com os dados de `WorkspaceSettings`, e o artefato também entra nessa pasta. O envio chama `UploadAsync` e, em seguida, a retenção. Sucesso move o arquivo para `backup/enviados` e marca o item em `backup/ledger.json`. Falha deixa o arquivo em `pendentes`. A lista **Atualizado no Drive** mostra o que o controle já confirmou. Uma seleção de arquivos com a mesma impressão (caminho, tamanho e data) não sobe de novo. O dump do PostgreSQL sobe a cada clique, porque o conteúdo do banco pode ter mudado.

`DatabaseToolLocator` escolhe o `bin` de versão mais alta. Uma pasta chamada `16` vale como versão 16.0, porque `Version.TryParse` recusa um número só. No Windows procura `Program Files\PostgreSQL\{versão}\bin` e pastas MySQL ou MariaDB em Program Files. No Linux procura `/usr/lib/postgresql/{versão}/bin`, `/usr/lib64/postgresql`, `/usr/pgsql-{versão}/bin`, `/usr/local/pgsql/bin`, `/usr/bin` e `/usr/local/bin`. `DatabaseBackupStrategy` e `DatabaseDiscoveryService` trocam um nome solto (`pg_dump`, `psql`, `mysqldump`, `mysql`) por esse caminho. Um caminho já absoluto permanece.

As duas formas de conta (OAuth e conta de serviço) ficam em **1. Google Drive**. `ServiceAccountDocument` grava `credentials/chaves.json` no formato do Google. A chave privada não entra no `config.json`. O OAuth usa o `client_secret` de um aplicativo para computador, escolhido ou colado (Client ID e Client secret). O passo a passo das duas contas está em `docs/conta-google.md`. Ao entrar em Configurações ou em Google Drive, a tela relê o `config.json`, para uma seção não gravar por cima da outra com dados velhos. O ícone do executável Windows é `Assets/app.ico`.

A seção de agendamento mostra `ScheduleStatusInfo`. **Configurar no agendador do sistema** grava a preferência e chama `RegisterOrUpdateScheduleAsync`. Se `PathMismatchWarning` estiver ligado, **Atualizar caminho no agendador** faz o mesmo com o executável atual. **Remover agendamento automático** chama `UnregisterScheduleAsync`. A consulta de estado não marca a janela como ocupada.

## Configuração de envio

`GoogleDriveSettings.Upload` (`UploadSettings`) guarda o nome da pasta de envio, o ID dela depois de conferida e as quatro opções de subpasta. `UploadFolderLayout` valida o nome (obrigatório, até 100 caracteres, sem `/ \ : * ? " < > |`) e monta as subpastas na ordem computador / tipo / backup / mês.

`GoogleDriveStorageService` recusa o envio sem nome válido (`UploadFolderLayout.MissingMessage`). No envio, resolve a pasta: o `FolderId` gravado se ainda existir e não estiver na lixeira; senão a pasta mais antiga com o nome dentro do destino; senão cria (pastas criadas levam `appProperties.CloudBackupFolder`). As subpastas são procuradas pelo nome exato e criadas quando faltam. Cada arquivo leva `CloudBackupJobId`, `CloudBackupJobName` e `CloudBackupMachine`.

A retenção e o `HasJobBackupAsync` procuram pelo id da tarefa em qualquer pasta (`DriveFileQuery.ByJobIdAnywhere`) e descartam arquivos de outro computador (`FromOtherComputer`). Arquivos antigos, sem id, só são achados pelo prefixo do nome na raiz do destino. A restauração lista a raiz do destino e a árvore da pasta de envio (até 8 níveis), com o caminho de cada arquivo.

Na tela, `CloudConfigViewModel` grava o formulário e, quando dá para falar com o Drive sem abrir o navegador (conta de serviço ou OAuth já autorizado), chama `IDriveUploadFolderService.CheckUploadFolderAsync`. Pasta com o mesmo nome abre a confirmação **Usar a pasta existente** / **Escolher outro nome**; recusar devolve a configuração de envio anterior ao `config.json`. Sem pasta, `CreateUploadFolderAsync` cria e o ID é gravado. Trocar o nome ou a pasta de destino zera o ID e repete a conferência. Sem conexão, o nome fica salvo e a conferência acontece no **Testar conexão** ou no primeiro envio.

## Atualização

`CloudBackup.Infrastructure.Updates.UpdateService` cuida da atualização pelo GitHub Releases do repositório `kapimkk/cloudbackup`.

1. `CheckAsync` lê `releases/latest` (sem token, com `User-Agent` próprio). 404 vira "nenhuma versão publicada" e 403 vira limite de consultas, sem erro. A tag `vX.Y.Z` é comparada com a versão do assembly, que vem de `<Version>` no `Directory.Build.props`.
2. `PickPackage` escolhe o `.zip` cujo nome contém o `RuntimeId` (`win-x64`, `linux-x64`...).
3. `DownloadAsync` só aceita endereço `https` do GitHub, grava em `temp/update/vX.Y.Z/*.part`, confere o tamanho e o SHA-256 (o `digest` do asset ou a linha do `SHA256SUMS.txt`; sem hash, recusa) e extrai com `ExtractSafely`, que recusa entradas fora da pasta.
4. `StartApply` confere se a pasta do programa aceita gravação, escreve `apply-update.ps1` (Windows) ou `apply-update.sh` (Linux) e o inicia desacoplado. O script espera o processo terminar (até 10 minutos), copia os arquivos atuais para `rollback-*`, copia os novos pulando `UserDataNames` (`config.json`, `db_commands.json`, `credentials`, `tokens`, `backup`, `logs`, `staging`, `temp`, `restaurados`), repete cópias de arquivo em uso, restaura a cópia de segurança se algo falhar, grava `updated.txt` e abre o executável de novo. Tudo é registrado em `logs/update.log`.
5. Na abertura seguinte, `ConsumeUpdatedMarker` mostra "atualizado para a versão X" e limpa pacotes antigos.

Na interface, `UpdateViewModel` (tela **Sistema > Atualizar sistema**) consulta em segundo plano ao abrir, coloca a etiqueta **Nova** no item do menu, pede confirmação, mostra o progresso do download e, antes de fechar, passa por `MainWindowViewModel.ConfirmCloseForUpdateAsync`, que oferece salvar alterações pendentes.

O lado do GitHub fica em `.github/workflows/release.yml`: em cada push na `main` (exceto só documentação), `.github/scripts/next-version.ps1` calcula a versão (a base do `Directory.Build.props` se for maior que todas as tags, senão a maior tag com o último número +1; commit já com tag é pulado), roda os testes, chama `publish-portable.ps1 -Package -NoSign -Version X.Y.Z`, que grava o número no assembly (assina se os segredos `CODESIGN_PFX_BASE64` e `CODESIGN_PASSWORD` existirem) e cria a release `vX.Y.Z` com os dois `.zip` e o `SHA256SUMS.txt`. Os pacotes são montados a partir de `dist/` excluindo os dados de usuário.

## Agendador

`TaskSchedulerServiceFactory` escolhe a implementação com `OperatingSystem.IsWindows()` e `OperatingSystem.IsLinux()`. Outros sistemas recebem `UnsupportedTaskSchedulerService`.

`PortableLaunchCommand` lê `Environment.ProcessPath`. Se esse caminho é o executável da aplicação, a tarefa o chama com `--run`. Se o processo é o host `dotnet` ou o `testhost`, a tarefa usa o executável ao lado da DLL ou, na falta dele, `dotnet` mais a DLL. A pasta de trabalho é a pasta desse executável. O restante da aplicação continua em `AppContext.BaseDirectory`, então um início em `C:\Windows\System32` ou `/root` não muda o `config.json`.

No Windows, `WindowsScheduledTaskXml` gera o XML da tarefa `\CloudBackupPortable\AutoBackup` com `InteractiveToken`, `LeastPrivilege`, `Hidden`, `StartWhenAvailable`, `WakeToRun`, sem restrição de bateria e com `WorkingDirectory`. `InteractiveToken` (e não S4U) é proposital: no modo preso ao Windows, `SecretProtector` usa DPAPI da conta do usuário para as senhas dos bancos, que não fica disponível numa tarefa sem sessão.

As senhas do `config.json` (`JsonConfigService.CaptureSecrets`: senha do PostgreSQL local e de cada tarefa) são cifradas por `FolderSecretProtector` quando `workspace.passwordsTravelWithFolder` é verdadeiro (padrão): AES-GCM com chave aleatória de 32 bytes em `credentials/senhas.key`, formato `pasta:` + base64(nonce 12 + tag 16 + cifra). Com falso, `SecretProtector` (DPAPI, `dpapi:`). A leitura aceita os dois prefixos; sem a chave ou com chave diferente, a senha volta vazia e o log avisa. Na leitura, valores `dpapi:` que abriram são regravados com a chave da pasta, para a pasta passar a funcionar em outro computador. O token OAuth (`tokens/`, `FileDataStore`) é JSON sem vínculo com a máquina e o caminho da credencial é relativo à pasta, então copiar a pasta inteira leva a conta Google junto. `TokenResponseException` com `invalid_grant` vira mensagem sobre autorização vencida e app OAuth em modo Teste. `schtasks /Create /XML /F` importa o arquivo. `schtasks /Query /XML` devolve a tarefa em UTF-16, e o serviço compara o `<Command>` (e a DLL, quando o lançamento é via `dotnet`) com o processo atual. Caminhos diferentes ligam `PathMismatchWarning`. `ReadState` lê `Settings/Enabled` e `WakeToRun`: tarefa desligada vira `IsEnabledInOs = false` e tarefa sem `WakeToRun` (criada antes da 1.4.3) vira `IsOutdated`. O serviço também lê `powercfg /query SCHEME_CURRENT SUB_SLEEP RTCWAKE` (`WindowsPowerPolicy`, valores hexadecimais na ordem tomada/bateria, em qualquer idioma) e devolve `PowerWarning` quando os temporizadores de despertar estão desligados (na bateria, só se o computador tiver bateria).

`SchedulerViewModel.LoadAsync`, chamado na abertura do programa, repara a tarefa sem perguntar: com o agendamento ligado no `config.json`, regrava a tarefa antiga ou desativada, recria a que não existe e reaponta a que aponta para um executável que não existe mais (se a outra cópia ainda existe, só mostra o aviso, para duas pastas portáteis não brigarem pela mesma tarefa). Uma tarefa antiga existente com o agendamento desligado veio do botão antigo, que gravava a tarefa desligada com a caixa *Rodar automaticamente* desmarcada: o agendamento é ligado e gravado. **Ativar agendamento** sempre grava `Enabled = true`; **Desativar agendamento** remove a tarefa e grava `Enabled = false`, para o reparo não recriá-la.

`ITaskSchedulerService.RunNowAsync` pede ao sistema para rodar a tarefa agora; no Windows é `schtasks /Run /TN`, e a saída "desabilitada"/"disabled" vira uma mensagem dizendo que a tarefa está desativada (o Windows não roda tarefa desativada, e nada chega ao programa). Outros sistemas usam a implementação padrão da interface, que recusa. **Testar pelo Agendador** chama `RunNowAsync` e lê `IScheduledRunJournal` até ver uma execução que começou depois do pedido (60 s), depois acompanha até o fim.

`ScheduledRunJournal` grava `logs/ultima-execucao-automatica.json` (`ScheduledRunRecord`: início, fim, resultado, resumo) no começo e no fim de cada `--run`, com troca atômica pelo arquivo `.tmp`. Erros de gravação são ignorados para nunca interromper o backup. Uma execução sem tarefa ligada é gravada como não bem-sucedida, porque nada foi enviado. Sem fim depois de 12 h, a tela diz que a execução não terminou.

No modo `--run`, `WindowsConsoleAttacher` só usa o console de quem chamou (sem `AllocConsole`, para não abrir janela pela tarefa) e `NetworkReadiness` espera até 3 minutos o DNS de `www.googleapis.com` responder antes de começar. `schtasks /Delete /F` remove a tarefa. Acesso negado vira uma mensagem clara, sem elevação automática.

No Linux, `CrontabDocument` marca a linha com `# CloudBackupPortable_ManagedTask`. `crontab -l` com saída "no crontab" vira lista vazia. As demais linhas do usuário são regravadas. A linha gerenciada faz `cd` para a pasta do executável, chama `--run` e acrescenta a saída em `logs/cron-bootstrap.log`.

`ScheduleFrequencyJsonConverter` lê o valor antigo `Custom` e o número antigo `2` como `CustomCron`, antes do conversor genérico de enum. A gravação nova usa os nomes `Daily`, `Weekly`, `Hourly` e `CustomCron`.

## Pipeline local

`BackupOrchestrator` percorre as tarefas selecionadas em sequência. Para cada uma:

1. `IBackupWorkspace` cria `temp/{id}_{instante}`.
2. A `IBackupStrategy` do tipo prepara a origem. Arquivos devolvem um manifesto. Banco devolve o dump. Se um banco da tarefa falha e outro conclui, o aviso fica no log e no resultado, e os dumps concluídos seguem. Nenhum dump gerado faz a tarefa falhar.
3. Arquivos são sempre compactados. O dump só é compactado quando `CompressToZip` está ligado.
4. `GoogleDriveStorageService` envia o arquivo em upload resumível. Só depois da confirmação a cópia local sai, se `KeepLocalCopy` for falso, e a retenção roda. Erro de retenção vira aviso.
5. O `finally` apaga a pasta temp, também em erro e cancelamento.

A autenticação usa `CredentialFactory` para conta de serviço e, no OAuth, `GoogleAuthorizationCodeFlow` com `Prompt = "select_account consent"` (o Google sempre pergunta a conta e devolve refresh token novo), `AuthorizationCodeInstalledApp` com `LocalServerCodeReceiver` e `FileDataStore` em `tokens/`. A página de login abre por `ChromeProfileCodeReceiver` (subclasse de `LocalServerCodeReceiver` que troca só o `OpenBrowser`): com um perfil escolhido em `OAuthBrowserChoice` (singleton), chama `chrome --profile-directory=<pasta> <url>`; senão, o navegador padrão. `ChromeProfiles` lê `Local State` do Chrome (`profile.info_cache`: pasta, nome e `user_name`; `profile.last_active_profiles`: perfis abertos, considerados só com processo `chrome` rodando) e `Decide` escolhe: um aberto → ele; vários abertos, ou nenhum aberto com vários perfis → perguntar; sem Chrome → padrão. O e-mail do perfil vai como `LoginHint`. A pergunta é feita pela tela (`CloudConfigViewModel.ChooseBrowserAsync`) só quando o navegador vai abrir (OAuth sem token).

`UiActivity.BeginCancellable` cria o token das operações longas e mostra **Cancelar** na janela (`CancelCommand`); com tempo limite, cancela sozinho. `RunSavedCloudAsync` usa isso com `CloudTimeout` (5 min) no autorizar e no testar: o `LocalServerCodeReceiver` respeita o cancelamento e libera a porta, então uma nova tentativa funciona. Cancelado pelo usuário ou por tempo, a mensagem diz qual foi e os botões voltam.

`ForgetOAuthTokenAsync` limpa `tokens/`; `ICloudStorageService.SignOutAsync` expõe isso para a tela.

**Trocar conta Google** (`CloudConfigViewModel.SwitchAccountAsync`) confirma, chama `SignOutAsync`, zera `googleDrive.accountEmail` e `upload.folderId` (a pasta de envio era da conta anterior) e roda a autorização, que em seguida chama `TestConnectionAsync` e grava o e-mail confirmado em `googleDrive.accountEmail` (só para mostrar). Gravar o formulário com outro arquivo de credencial OAuth faz o mesmo descarte, porque o token só vale para o cliente que o emitiu. No teste de conexão, 404 ou 403 ao ler a pasta de destino vira `FolderNotVisible`, com o e-mail da conta conectada e o caminho para trocar de conta; em outros pontos, um 404 do Drive também explica que a pasta pode ser de outra conta. O escopo é `DriveService.ScopeConstants.Drive`. No `--run`, a ausência de refresh token encerra a tarefa na hora, sem esperar um navegador.

`CompressionService` usa `ZipArchive` com `CompressionLevel.Optimal` e cópia em blocos de 81920 bytes. Abre a origem com `FileShare.ReadWrite`. Arquivo bloqueado vira aviso e segue. Reparse point não é seguido, para não entrar em laço.

`ProcessRunner` não usa o shell. Lê stdout e stderr ao mesmo tempo, devolve o texto acumulado, aplica tempo máximo e encerra a árvore do processo no cancelamento ou no estouro do tempo. Uma lista de argumentos pronta evita quebrar caminhos com espaço. A senha do modelo vai para o ambiente do processo (`PGPASSWORD`, `MYSQL_PWD`), não para os argumentos. `DatabaseDiscoveryService` usa o comando de descoberta do mesmo arquivo para listar os bancos. Com `backupAllDatabases`, essa lista é feita de novo em cada `--run`. Vários dumps da mesma tarefa saem num único ZIP. Um `db_commands.json` antigo recebe o comando de descoberta na leitura, sem trocar o comando de dump.

## Resultado do `--run`

- Tarefa pedida que não existe: falha, código 1.
- Nenhuma tarefa habilitada, sem `--job`: sucesso, código 0, com aviso no log.
- Todas as tarefas selecionadas concluídas: sucesso, código 0.
- Uma ou mais tarefas com erro: as demais continuam, e o código final é 1.
- Exceção de disco ou JSON inválido: código 1, com a falha no log e no console.

A frase fixa `Headless backup triggered` continua sendo a primeira linha funcional do orquestrador.
