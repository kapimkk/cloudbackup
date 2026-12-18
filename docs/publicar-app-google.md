# Deixar o app do Google "Em produção" (sem reautorizar a cada 7 dias)

## Por que a autorização vence

No Google Cloud, todo app OAuth do tipo **Externo** começa com o status **Teste**. Nesse status, o Google diz que a autorização de um usuário de teste **vence 7 dias depois do consentimento**, e o refresh token (o que fica em `tokens/`) vence junto. O CloudBackup acessa o Drive, então essa regra vale para ele.

A exceção do Google é só para apps que pedem apenas nome, e-mail e perfil, o que não é o caso de um backup no Drive.

Por isso, com o app em **Teste**, o backup para de enviar a cada 7 dias com o erro `invalid_grant` (autorização vencida).

## Como resolver: publicar o app

Faça isso uma vez, na conta Google onde você criou o ID do cliente OAuth (o JSON `client_secret_...`).

1. Abra o Google Cloud Console no projeto do CloudBackup: <https://console.cloud.google.com/auth/audience>. É a página **Google Auth Platform > Público-alvo** (*Audience*). Confira no topo se o projeto selecionado é o certo.
2. Em **Status da publicação**, deve estar **Teste**. Clique em **Publicar app** (*Publish app*) e confirme.
3. O status muda para **Em produção**.
4. No CloudBackup, autorize de novo uma vez: **1. Google Drive > Autorizar no navegador** (ou **Trocar conta Google**). A autorização antiga foi dada no status Teste e pode continuar com o prazo de 7 dias.
5. Clique em **Testar conexão**. Pronto.

Não é preciso gerar outro JSON nem trocar nada no CloudBackup além de autorizar de novo.

## O que muda depois de publicar

- **A tela "O Google não verificou este app" continua aparecendo no login.** É normal: o acesso ao Drive é um escopo que o Google classifica como restrito, e o app não passou pela verificação do Google. Clique em **Avançado** e depois em **Acessar ... (não seguro)** para continuar. Isso só aparece na hora de autorizar, não no backup automático.
- **Não precisa pedir a verificação do Google** para uso próprio. A página do Google sobre quando a verificação não é necessária cita apps de público limitado, com menos de 100 usuários conhecidos por você, que podem passar pela tela de aviso.
- **Limite de 100 usuários.** Sem verificação, o Google aceita no máximo 100 contas diferentes autorizando o app durante toda a vida do projeto. Esse limite não zera. Para uso próprio ou da sua equipe, sobra.
- A autorização deixa de vencer em 7 dias. Ela ainda para de valer se você remover o acesso do app na sua Conta Google, ou se ficar 6 meses sem ser usada (com o backup agendado rodando, ela é usada sempre).

## Alternativa: projeto em modo Pessoal

O Google também oferece o tipo de usuário **Pessoal** para projetos novos: só a conta que criou o projeto pode autorizar. Nesse modo não há tela de app não verificado, limite de usuários nem vencimento em 7 dias.

Cuidados:

- Só dá para escolher ao **criar** o projeto e o cliente OAuth (<https://console.cloud.google.com/auth/overview/personal>). Um projeto que já existe não pode virar Pessoal, e um projeto Pessoal não pode mudar depois.
- Só a conta criadora consegue autorizar. Outra conta recebe o erro `client_user_mismatch`.
- Exige baixar o JSON novo e colocar no CloudBackup (**1. Google Drive**, escolher o arquivo e autorizar).

Se você já tem o projeto funcionando, o caminho mais simples é o de cima: **Publicar app**.

## Fontes (Google)

- [Manage App Audience](https://support.google.com/cloud/answer/15549945?hl=en): status Teste e Em produção, vencimento de 7 dias, limite de 100 usuários, modo Pessoal.
- [When is verification not needed](https://support.google.com/cloud/answer/13464323?hl=en): apps de público limitado e modo Pessoal.
- [Using OAuth 2.0 to Access Google APIs](https://developers.google.com/identity/protocols/oauth2): quando um refresh token para de valer.
- [Unverified apps](https://support.google.com/cloud/answer/7454865?hl=en): tela de app não verificado.
