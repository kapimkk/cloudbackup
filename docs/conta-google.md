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

O token fica em `tokens/`. O `--run` só funciona depois dessa autorização. Sem token, a mensagem é `OAuth token not found. Open the application in GUI mode once to authorize your Google account.`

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
