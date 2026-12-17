# Segurança

## O que nunca vai para o repositório

Este repositório é público. Tudo o que é do usuário ou secreto fica fora do git pelo `.gitignore`:

| Item | Por quê |
| --- | --- |
| `config.json`, `db_commands.json` (na raiz) | tarefas, pastas, servidores e senhas de banco |
| `credentials/`, `client_secret*.json`, `chaves*.json`, `*service-account*.json` | credenciais do Google |
| `tokens/` | refresh token OAuth da conta Google |
| `backup/`, `staging/`, `temp/`, `logs/`, `restaurados/` | dados copiados e registros |
| `certs/`, `*.pfx`, `*.p12`, `*.pem`, `*.key`, `*password*.txt`, `.env*` | certificado de assinatura, chaves e senhas |
| `dist/`, `release/`, `bin/`, `obj/` | resultado de compilação e pacotes |

Os arquivos em `samples/` são exemplos sem dados reais. Os pacotes da release são montados só com os arquivos do programa; o script exclui os dados de usuário mesmo que existam em `dist/`.

Antes de um commit, confira:

```powershell
git status --short
git diff --cached --name-only
```

## Segredos do GitHub Actions

A release usa só o `GITHUB_TOKEN` automático. Para assinar o executável no CI, crie em *Settings > Secrets and variables > Actions*:

- `CODESIGN_PFX_BASE64`: o certificado `.pfx` em Base64 (`[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))`);
- `CODESIGN_PASSWORD`: a senha do `.pfx`.

## Dados sensíveis na pasta do programa

`tokens/`, `credentials/` e as senhas de banco do `config.json` são cifrados com AES-256-GCM por uma chave aleatória, protegida pela senha mestra (PBKDF2-HMAC-SHA256, 600.000 iterações). Cada computador guarda essa chave protegida pelo usuário (DPAPI no Windows, arquivo `0600` no Linux) depois que a senha é digitada uma vez. Detalhes em `docs/arquitetura.md`, seção *Cofre*.

## Atualizações

O programa só baixa pacotes de endereços `https` do GitHub deste repositório, confere o SHA-256 publicado e recusa o pacote se o hash faltar ou não bater. A troca de arquivos guarda uma cópia da versão anterior e a restaura em caso de falha.

## Relatar uma falha

Abra uma *issue* sem colar senhas, tokens, `config.json` ou trechos de log com dados pessoais. Para algo sensível, use *Security > Report a vulnerability* no GitHub.
