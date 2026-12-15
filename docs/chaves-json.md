# Preencher a conta de serviço

Este arquivo só vale quando o Google Cloud deixa criar a chave JSON. Se a tela disser que a criação está desativada e citar `iam.disableServiceAccountKeyCreation`, use o OAuth descrito em `docs/conta-google.md`.

O arquivo `credentials/chaves.json` fica ao lado do executável. Não edite esse arquivo à mão. Na aba **Configurações**, bloco **Conta Google**, preencha os campos e clique em **Salvar configurações**.

Os quatro valores saem do JSON que o Google Cloud baixa ao criar uma chave de conta de serviço. O procedimento oficial está em [Create and delete service account keys](https://docs.cloud.google.com/iam/docs/keys-create-delete):

1. No Google Cloud console, abra a página **Service accounts**.
2. Selecione o projeto.
3. Clique no e-mail da conta de serviço.
4. Abra a aba **Keys**.
5. Em **Add key**, escolha **Create new key**.
6. Selecione **JSON** e clique em **Create**.

O navegador baixa o arquivo. O Google não permite baixar a mesma chave de novo.

## O que copiar para a tela

| Campo na tela | Campo no JSON baixado |
| --- | --- |
| Projeto | `project_id` |
| E-mail da conta de serviço | `client_email` |
| ID da chave | `private_key_id` |
| Chave privada | `private_key` |

A chave privada é o texto que começa com `-----BEGIN PRIVATE KEY-----` e termina com `-----END PRIVATE KEY-----`. Cole esse trecho inteiro. O ID da chave pode ficar vazio.

Ao salvar, o programa exige:

- projeto preenchido;
- e-mail com `@`;
- chave privada contendo `BEGIN PRIVATE KEY`.

Se a chave vier com `\n` no lugar da quebra de linha, o programa converte isso ao gravar.

## O que o programa grava sozinho

Com esses campos preenchidos, **Salvar configurações** cria `credentials/chaves.json` e aponta `config.json` para `credentials/chaves.json`. O programa completa o arquivo com `type` igual a `service_account`, `client_id` vazio, `auth_uri`, `token_uri`, `auth_provider_x509_cert_url`, `client_x509_cert_url` e `universe_domain`. Esses itens não são digitados na tela.

## Se você já tem o JSON baixado

No mesmo bloco existe **Ou escolha um JSON já baixado** e a opção **Copiar o JSON para a pasta credentials**, marcada por padrão.

Deixe Projeto, e-mail e chave privada em branco, escolha o arquivo e salve. O programa copia o JSON para `credentials/`, com o nome original, e grava esse caminho no `config.json`.

Se qualquer um dos três campos da tela estiver preenchido, o programa ignora o arquivo escolhido e grava `credentials/chaves.json` a partir da tela.

## O que não entra no chaves.json

O **ID da pasta de destino** é outro campo da mesma tela. Ele vai para `config.json`, em `googleDrive.targetFolderId`. Pode ser o ID ou um link `drive.google.com` com `/folders/` ou `?id=`. O programa guarda só o ID.
