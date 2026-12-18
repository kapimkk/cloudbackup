# Conta Google no CloudBackup

A conta é configurada dentro do programa, sem editar arquivos. Abra `CloudBackup.exe` e, no menu lateral, em **Configurar backup**, clique em **1. Google Drive**. O módulo **Ajuda** tem o mesmo passo a passo resumido (tópico *Conectar o Google Drive*).

A tela tem cinco blocos: **1. Como entrar no Google**, **2. Credencial**, **3. Pasta do Drive onde os backups vão ficar**, **4. Configuração de envio** e **5. Conectar e conferir**. No topo, **Situação da conta** diz o que ainda falta.

Há dois modos, no bloco 1:

| Modo | Credencial | Quando usar |
| --- | --- | --- |
| Minha conta Google (OAuth) | `client_secret` de um app para computador | Gmail comum, ou quando a organização bloqueia chave de conta de serviço |
| Conta de serviço | `credentials/chaves.json` | Google Workspace, quando o console deixa criar a chave JSON. Detalhes em `docs/chaves-json.md` |

No bloco 2 dá para **Escolher arquivo...** ou marcar **Não tenho o arquivo: vou colar os dados aqui** e colar Client ID e Client secret (OAuth) ou e-mail e chave privada (conta de serviço). Com **Guardar uma cópia na pasta do aplicativo** marcado, o arquivo vai para `credentials/` e a pasta continua portátil.

Um link `https://drive.google.com/drive/u/0/folders/...` ou `https://drive.google.com/drive/folders/...` no bloco 3 vira só o ID da pasta.

**4. Configuração de envio** é obrigatória: digite o nome da pasta dos backups (ex.: *Backups Empresa*). O CloudBackup cria essa pasta dentro da pasta do bloco 3 e guarda tudo o que enviar dentro dela. Se já existir uma pasta com o mesmo nome, ele pergunta se deve usá-la ou se você quer outro nome. Marque as subpastas que quiser (por computador, por tipo, por backup, por mês); o quadro *Onde um backup vai ficar* mostra o caminho.

**Autorizar no navegador**, **Testar conexão** e **Só salvar** gravam o formulário em `config.json` antes de falar com o Google. Na primeira autorização OAuth, a pasta de envio é conferida logo depois que o navegador confirma o acesso.

## OAuth

1. No Google Cloud, no projeto do backup, abra **APIs e serviços** e ative a **Google Drive API**.
2. Em **Credenciais**, crie um **ID do cliente OAuth** do tipo aplicativo para computador e baixe o JSON (ou copie Client ID e Client secret). Se o console pedir a tela de consentimento, configure-a antes.
3. No CloudBackup, em **1. Google Drive**, escolha **Minha conta Google**.
4. Em **2. Credencial**, escolha o JSON ou cole Client ID e Client secret. Em **3.**, cole o link ou o ID da pasta. Em **4.**, digite o nome da pasta dos backups.
5. Clique em **Autorizar no navegador** e depois em **Testar conexão**.

Ao autorizar, a página do Google abre no Chrome que já está aberto. Se houver mais de um perfil do Chrome aberto (ou o Chrome estiver fechado e tiver vários perfis), o programa pergunta em qual perfil abrir; dá para escolher também o navegador padrão. Sem Chrome instalado, usa o navegador padrão. No Google, a lista de contas sempre aparece, para você escolher a certa.

Se a página der erro ou você fechar a aba, clique em **Cancelar** na janela do CloudBackup (ou espere 5 minutos, quando ele desiste sozinho) e clique em **Autorizar no navegador** de novo. Não é preciso reiniciar o programa. Depois disso o programa testa a conexão sozinho e mostra **Conta Google conectada: e-mail** no bloco 5.

O token fica em `tokens/`. O `--run` só funciona depois dessa autorização.

### Trocar de conta Google

Para enviar para outra conta (outro Gmail, ou outro computador que estava com a conta errada):

1. Em **3.**, cole o link ou o ID de uma pasta **da conta nova** (ou compartilhada com ela).
2. Em **5.**, clique em **Trocar conta Google** e confirme. O programa apaga a autorização deste computador, abre o navegador e você escolhe a conta nova.
3. O programa testa a conexão e mostra a conta conectada. A pasta dos backups (bloco 4) é procurada ou criada de novo na conta nova; se já existir uma com o mesmo nome, ele pergunta se deve usá-la.

Seus backups e o agendamento continuam iguais. Escolher outro arquivo JSON de credencial também descarta a autorização anterior (ela só vale para o JSON com que foi feita): basta clicar em **Autorizar no navegador** de novo.

**"O Google Drive respondeu 404" / "não encontra a pasta":** a conta conectada não enxerga a pasta do bloco 3. A pasta é de outra conta ou não foi compartilhada com ela. A mensagem diz qual conta está conectada; use **Trocar conta Google** ou compartilhe a pasta com essa conta. Copiar só o JSON e o ID da pasta para outro computador não troca a conta: a autorização fica em `tokens/` de cada pasta portátil.

### Configurar uma vez e levar para qualquer computador

O login no Google é feito **uma vez só**, no primeiro computador. A autorização fica em `tokens/`, dentro da pasta do programa, e vale em qualquer computador para onde a pasta for copiada.

1. No Google Cloud, crie o ID do cliente OAuth (aplicativo para computador) e baixe o JSON.
2. Em **Tela de consentimento OAuth**, clique em **Publicar app** (status **Em produção**); passo a passo em `docs/publicar-app-google.md`. Em modo **Teste**, o Google derruba a autorização a cada 7 dias e o backup para de enviar. Para uso próprio não precisa de verificação do Google: no login aparece o aviso de app não verificado; clique em **Avançado** e continue.
3. No CloudBackup, configure tudo (Google Drive, backups, agendamento) e clique em **Autorizar no navegador** uma vez.
4. Copie a **pasta inteira** (com `config.json`, `credentials/` e `tokens/`) para o outro computador, em qualquer lugar.
5. Abra o `CloudBackup.exe` uma vez lá e digite a **senha mestra** (só na primeira vez naquele computador). Ele recria o agendamento do Windows sozinho. Pronto, sem login no Google.

O login do Google, as credenciais e as senhas de banco vão junto, cifrados pelo cofre (AES-256-GCM). Quem copiar a pasta sem saber a senha mestra não consegue usá-los. A partir daí, aquele computador abre sozinho (inclusive o backup agendado), porque guarda a chave protegida pelo usuário do Windows.

Sem token, a mensagem é `OAuth token not found. Open the application in GUI mode once to authorize your Google account.`

### Chave de conta de serviço desativada

Se **Chaves** mostrar que a criação está desativada e citar `iam.disableServiceAccountKeyCreation`, a organização bloqueou o JSON da conta de serviço. Criar outra conta não entrega o arquivo. Use OAuth.

A descrição oficial da política está em [Create and delete service account keys](https://docs.cloud.google.com/iam/docs/keys-create-delete).

### Erro 403 org_internal

`Acesso bloqueado: o app só pode ser usado dentro da organização` aparece quando o público do app é **Internal** e a conta do navegador não pertence a essa organização. Um Gmail pessoal não entra nessa regra.

No Google Cloud, abra **Google Auth platform** e depois **Audience**:

1. Mude o tipo de usuário de **Internal** para **External**.
2. Deixe a publicação em **Testing**.
3. Em **Test users**, adicione o Gmail que vai autorizar o backup.

A página oficial é [Manage App Audience](https://support.google.com/cloud/answer/15549945). Em **Testing**, a autorização de um usuário de teste expira em 7 dias, inclusive o refresh token. Quando o backup falhar por token vencido, clique de novo em **Autorizar no navegador**.

Se o console não deixar mudar para **External**, só uma conta que já pertença à organização consegue autorizar.
