# Login do Google que não vence a cada 7 dias

## O problema

O projeto do Google Cloud que você criou é do tipo **Externo** e está com status **Teste**. Nesse status, o Google faz a autorização vencer **7 dias depois do login**, e o backup para de enviar com o erro `invalid_grant`.

A saída que o Google oferece para o tipo Externo é **Publicar app**. Só que, para publicar, o console pede a página de **Branding** preenchida (domínios, link da política de privacidade, termos de serviço). Para um programa de uso próprio isso é burocracia demais.

Há dois caminhos sem essa burocracia. Escolha pelo tipo da sua conta.

| Sua conta | Use | O que fazer |
| --- | --- | --- |
| Gmail comum (`@gmail.com`) | **Modo Pessoal** | Criar um projeto **novo** pelo link do modo Pessoal |
| Google Workspace (e-mail da empresa) | **Interno** | Mudar o projeto para Interno |

## Por que não "Interno" no Gmail

**Interno** só existe para projetos que pertencem a uma **organização** do Google Cloud, o que vem com o Google Workspace (e-mail de empresa). Uma conta `@gmail.com` não tem organização, por isso no Gmail comum o Interno não fica disponível. Para Gmail, o caminho é o modo Pessoal.

O modo Pessoal **não aparece** ao lado de Interno e Externo na tela de Público-alvo. Ele tem uma página própria e só pode ser escolhido ao **criar** um projeto. O projeto que você já tem (Externo) não pode virar Pessoal.

## Caminho A: Gmail comum (modo Pessoal)

O modo Pessoal só aceita login da conta que criou o projeto. Em troca, o Google não pede branding nem verificação, não mostra o aviso de app não verificado e a autorização não vence em 7 dias.

**No Google Cloud** (entre com a **mesma conta Gmail onde ficam os backups**):

1. Abra a página do modo Pessoal: <https://console.cloud.google.com/auth/overview/personal>.
2. Em projeto, deixe criar um novo (o nome padrão é `personal-mode-app`) ou clique em **Create a new project**.
3. Em **Application type**, escolha **Desktop app**.
4. Marque o aceite dos Termos de Serviço e clique em **Continue**.
5. Na janela **OAuth client created**, clique em **Download JSON** e guarde o arquivo. O Google avisa que o segredo completo não aparece de novo depois de fechar essa janela.
6. Ative a API do Drive no projeto novo: abra <https://console.cloud.google.com/apis/library>, confira no topo se o projeto selecionado é o novo, procure **Google Drive API** e clique em **Ativar**.

**No CloudBackup:**

7. Em **1. Google Drive**, deixe **Minha conta Google** e, em **2. Credencial**, escolha o JSON novo.
8. A pasta do bloco 3 precisa ser **dessa mesma conta**.
9. Clique em **Autorizar no navegador**, entre com a mesma conta e depois clique em **Testar conexão**.

Pronto. O projeto antigo pode ficar como está ou ser apagado; o CloudBackup passa a usar só o JSON novo.

Se outra conta tentar autorizar, o Google responde `client_user_mismatch`: só a conta que criou o projeto entra.

## Caminho B: Google Workspace (Interno)

Use se o e-mail dos backups é de uma empresa no Google Workspace e o projeto pertence à organização dessa empresa.

1. Abra <https://console.cloud.google.com/auth/audience> no projeto do CloudBackup.
2. Mude o tipo de usuário para **Interno**.
3. No CloudBackup, clique em **Autorizar no navegador** de novo e depois em **Testar conexão**.

O Google diz que projetos Internos não têm status de publicação, então não existe o status Teste e a regra dos 7 dias, que é desse status, não se aplica. Só contas da própria organização conseguem autorizar; uma conta de fora recebe o erro `org_internal`.

Se a opção Interno não aparecer, o projeto não está numa organização: use o Caminho A.

## E a conta de serviço?

Não resolve no Gmail comum. O Google diz que conta de serviço **não tem espaço de armazenamento e não pode ser dona de arquivos**: ela só envia para um **Drive compartilhado**, que só existe no Google Workspace. Numa conta Gmail o envio falha com `Service Accounts do not have storage quota`. No Workspace, com Drive compartilhado, ela funciona (veja `chaves-json.md`).

## Último caso: publicar o app Externo

Se nenhum caminho acima servir, dá para preencher o Branding e clicar em **Publicar app** em <https://console.cloud.google.com/auth/audience>. Mesmo publicado, sem verificação o login mostra o aviso de app não verificado (**Avançado** e depois **Acessar**) e aceita no máximo 100 contas na vida do projeto. Depois de publicar, autorize de novo no CloudBackup.

## Fontes (Google)

- [Get started with the Google Auth Platform](https://support.google.com/cloud/answer/15544987?hl=en): modo Pessoal, passo a passo e limitações.
- [Manage App Audience](https://support.google.com/cloud/answer/15549945?hl=en): Interno, Externo, status Teste e vencimento de 7 dias.
- [Drive API: Resolve errors](https://developers.google.com/workspace/drive/api/guides/handle-errors): conta de serviço sem armazenamento.
- [Unverified apps](https://support.google.com/cloud/answer/7454865?hl=en): aviso de app não verificado.
