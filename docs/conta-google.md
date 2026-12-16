# Conta Google no CloudBackup

A conta não fica numa aba do navegador. Abra `CloudBackup.exe`. Na coluna esquerda, o segundo item é **1. Google Drive**, com o texto Conectar a conta. A janela abre em **Início**.

Há dois modos, no campo **Autenticação**:

| Modo | JSON | Quando usar |
| --- | --- | --- |
| OAuth (aplicativo desktop) | `client_secret` baixado em Credenciais | A organização bloqueia chave de conta de serviço, ou o backup usa uma conta Google pessoal |
| Conta de serviço | `credentials/chaves.json` | O console deixa criar a chave JSON. O preenchimento está em `docs/chaves-json.md` |

**Testar conexão** e **Autorizar OAuth no navegador** gravam o formulário em `config.json` antes de falar com o Google. O aviso aparece uma vez, na barra de cima. Os três botões ficam disponíveis quando a tela termina de carregar.

O texto cinza `credentials/chave.json` é um exemplo. Não é um arquivo escolhido. **Escolher JSON...** abre o seletor do Windows, que só lista nomes terminados em `.json` e não começa na pasta do executável. Não escolha `config.json` nem `db_commands.json`. Passe o mouse sobre a caixa para ver o caminho inteiro.

Um link `https://drive.google.com/drive/u/0/folders/...` ou `https://drive.google.com/drive/folders/...` vira só o ID da pasta.

Se a aba **Configurações** tiver Projeto, e-mail ou chave privada preenchidos, salvar essa aba grava `credentials/chaves.json` e ignora o JSON do OAuth. Para OAuth, deixe esses três campos vazios.

## OAuth

1. No Google Cloud, no projeto do backup, abra **APIs e serviços** e ative a **Google Drive API**.
2. Em **Credenciais**, crie um **ID do cliente OAuth** do tipo aplicativo para computador e baixe o JSON. Se o console pedir a tela de consentimento, configure-a antes.
3. No CloudBackup, em **Google Drive**, escolha **OAuth (aplicativo desktop)**.
4. Clique em **Escolher JSON...**, marque **Copiar o JSON para a pasta portátil (credentials/)** e cole o link ou o ID da pasta.
5. Clique em **Autorizar OAuth no navegador** e depois em **Testar conexão**.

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

A página oficial é [Manage App Audience](https://support.google.com/cloud/answer/15549945). Em **Testing**, a autorização de um usuário de teste expira em 7 dias, inclusive o refresh token. Quando o backup falhar por token vencido, clique de novo em **Autorizar OAuth no navegador**.

Se o console não deixar mudar para **External**, só uma conta que já pertença à organização consegue autorizar.
