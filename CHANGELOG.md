# Mudanças

Cada push na `main` gera uma versão (número automático). Para escrever a nota de uma versão, crie a seção `## [X.Y.Z]` com o número que ela vai receber; sem seção, a nota lista os commits desde a versão anterior.

## [1.4.13]

- Correção: em 2. Backups, *Tipo de banco* aparecia em branco mesmo com o banco configurado. Era só a exibição; a configuração e os backups não mudaram.
- Correção: logo depois de criar a senha mestra, Configurações ainda dizia que ela não existia e escondia *Trocar senha mestra* e *Trancar este computador* até reabrir o programa.
- Início: ponto final repetido no texto do agendamento.

## [1.4.12]

- **Visual mais simples.** Saíram as legendas embaixo de cada item do menu e dos títulos, o logo em degradê, os ícones coloridos, as etiquetas arredondadas e os cartões. As telas usam cinza neutro, listas simples e linhas separando as seções.
- **Início** virou uma lista curta: os três passos com a situação de cada um, o último backup e, se houver, o aviso de máquina parada. As ferramentas ficam só no menu lateral.
- Textos explicativos encurtados ou movidos para a dica ao passar o mouse; o passo a passo completo continua em Ajuda. Avisos importantes (senha do ZIP, erros, confirmações) continuam na tela.
- Nenhuma função foi removida.

## [1.4.11]

- **Situação das máquinas** (Ferramentas): lê a pasta do Drive e mostra cada computador que manda backup, o último backup, o espaço usado e o espaço da conta Google. Quem para de mandar aparece destacado aqui e no Início, e depois do backup agendado o sistema mostra uma notificação (no máximo uma por dia para cada aviso). O prazo fica em Configurações (padrão 2 dias; um backup semanal espera o próprio intervalo). **Não avisar mais** serve para computadores aposentados.
- **Computadores com o mesmo nome:** cada instalação ganha um identificador próprio, gravado fora da pasta (copiar a pasta não o copia; uma VM clonada, com outra placa de rede, ganha um novo). A retenção de um computador nunca apaga os backups do outro, mesmo com nomes iguais, e o programa avisa para trocar o nome.
- **Senha no ZIP:** em 2. Backups e no Envio rápido, *Colocar senha no ZIP antes de enviar* cifra o backup com AES-256 no computador, antes do envio. Abre no 7-Zip e no WinRAR. A senha fica cifrada no `config.json`; sem ela disponível, o backup falha em vez de ir aberto. **Perdeu a senha, perdeu o backup:** anote fora do computador.
- **Restaurar banco direto do Drive:** *Buscar no Drive* > *Baixar e usar*, sem passar antes por Restaurar. Um arquivo já baixado e igual não é baixado de novo, e o download pode ser cancelado.
- **Tempo e espaço:** cada backup mostra duração, tempo de envio, tamanho e a variação em relação ao anterior; se dobrar ou cair para menos da metade, aparece *Tamanho mudou muito*. Histórico em `logs/historico-backups.json` (500 execuções).
- **Envios grandes continuam de onde pararam**, mesmo se o computador desligar: a próxima execução termina o envio pendente (o Google guarda a sessão por cerca de uma semana). Com a internet instável, o envio espera e continua do ponto em que caiu.
- Correção: nome de backup muito longo podia ser recusado pelo Drive no envio. Download cancelado ou com erro não deixa mais arquivo `.part`.

## [1.4.10]

- Guia `publicar-app-google.md` reescrito: para o login do Google não vencer a cada 7 dias sem preencher Branding nem publicar, use um projeto em **modo Pessoal** (Gmail comum) ou **Interno** (Google Workspace). Explica por que Interno não existe no Gmail, por que conta de serviço não envia para um Gmail comum e deixa Publicar app como último caso.
- A mensagem de autorização vencida (`invalid_grant`), a Ajuda e o `conta-google.md` agora indicam o modo Pessoal ou Interno em vez de Publicar app.

## [1.4.9]

- Guia `docs/publicar-app-google.md`: como deixar o app OAuth **Em produção** no Google Cloud para a autorização não vencer a cada 7 dias, o que continua aparecendo (tela de app não verificado, limite de 100 usuários) e a alternativa do projeto em modo Pessoal, com links para as páginas do Google.

## [1.4.8]

Segurança dos dados da pasta e nova ferramenta para restaurar banco PostgreSQL.

- **Senha mestra (cofre).** Na primeira abertura o programa pede para criar uma senha mestra (mínimo 10 caracteres; uma frase longa é o ideal). Com ela, os arquivos sensíveis são cifrados com **AES-256-GCM** (cifra autenticada: qualquer alteração no arquivo é detectada e recusada):
  - `tokens/` (login do Google), `credentials/` (`client_secret`, `chaves.json`) e as senhas de banco do `config.json` (prefixo `cofre:`).
  - A chave dos dados é aleatória (32 bytes) e fica guardada no `credentials/cofre.json` embrulhada por uma chave derivada da senha mestra com **PBKDF2-HMAC-SHA256, 600.000 iterações** (recomendação da OWASP) e sal aleatório. A senha mestra não é gravada em lugar nenhum.
  - Arquivos que já existiam são cifrados sozinhos ao criar a senha; a `credentials/senhas.key` da versão anterior é apagada quando não é mais usada.
- **Uma vez por computador.** Depois de digitar a senha mestra, este computador guarda a chave protegida pelo usuário do Windows (DPAPI, em `%LOCALAPPDATA%\CloudBackupPortable\cofre`; no Linux `~/.config/cloudbackup-portable/cofre` com permissão `0600`). O programa e o backup agendado abrem sozinhos depois disso. Levou a pasta para outro computador: abra o programa lá e digite a senha mestra uma vez. Quem copiar só a pasta, sem a senha mestra, não abre o login do Google nem as senhas.
  - Se o backup agendado rodar num computador onde a senha ainda não foi digitada, ele para com mensagem clara, registra na *Última execução automática* e avisa por notificação.
  - Em **Configurações > Senha mestra**: **Trocar senha mestra** (sem cifrar tudo de novo) e **Esquecer neste computador**.
  - **Esqueci a senha mestra** apaga os dados protegidos (login do Google, credenciais e senhas de banco) e cria um cofre novo; backups, agendamento e o resto da configuração continuam.
- **Restaurar banco** (Ferramentas): volta um backup num PostgreSQL deste computador (o mesmo que aparece no pgAdmin).
  - Aceita `.dump`/`.backup` (formato custom), `.tar`, `.sql` e o `.zip` gerado pelo CloudBackup (escolhe qual banco de dentro do ZIP). O formato é reconhecido pelo conteúdo.
  - **Banco existente** (lista os bancos do servidor) ou **Banco novo** com o nome que quiser (o nome é sugerido pelo arquivo e conferido).
  - Antes de mexer num banco existente, guarda uma **cópia de segurança** em `backup/antes-de-restaurar/` (pode desmarcar). Se a cópia falhar, nada é alterado.
  - Usa `pg_restore` (ou `psql` para `.sql`) numa transação única por padrão: se der erro, o banco fica como estava. Um banco criado para a restauração é removido se ela falhar ou for cancelada. Pede confirmação antes, com aviso forte quando o banco já existe.
- Registros: tokens do Google (`ya29.`, `1//`), `Bearer`, `client_secret`, `refresh_token`, `PGPASSWORD` e afins são apagados das mensagens antes de ir para o log.

## [1.4.7]

Pasta portátil de verdade: configure uma vez e leve a pasta para qualquer computador.

- **Senhas de banco abrem em qualquer computador.** Agora elas são cifradas com uma chave da própria pasta (`credentials/senhas.key`), e não mais presas ao usuário do Windows (DPAPI). Copiou a pasta inteira, abriu, e as senhas estão lá. Senhas já gravadas no modo antigo são regravadas sozinhas na primeira abertura, no computador onde foram criadas. Quem preferir o modo antigo desmarca **Pasta portátil** em Configurações.
- O login do Google já viajava com a pasta (`tokens/`); a Ajuda e o guia agora explicam o fluxo completo: autorizar uma vez e copiar a pasta inteira.
- Autorização do Google vencida (`invalid_grant`) agora tem mensagem própria, explicando que app OAuth em modo **Teste** no Google Cloud vence a cada 7 dias e precisa ser publicado.

## [1.4.6]

- **Login no Google não trava mais a janela.** Se a página do Google der erro ou a aba for fechada, aparece o botão **Cancelar** na janela e o login também desiste sozinho depois de 5 minutos. Os botões voltam e dá para tentar de novo sem reiniciar o programa. Antes, o programa esperava a resposta do navegador para sempre.
- **O login abre no Chrome que já está aberto.** Com um perfil do Chrome aberto, a página do Google abre nele. Com dois ou mais perfis abertos (ou o Chrome fechado com vários perfis), o programa pergunta em qual perfil abrir, mostrando nome e conta de cada um, com a opção de usar o navegador padrão. Antes abria sempre o navegador/perfil padrão do Windows.
- A janela de escolha mostra as opções uma por linha quando são muitas ou longas.

## [1.4.5]

Trocar de conta Google ficou fácil.

- Botão **Trocar conta Google** em 1. Google Drive: desconecta a conta deste computador, abre o navegador **sempre pedindo para escolher a conta**, testa a conexão e mostra a conta conectada. A pasta dos backups é procurada ou criada de novo na conta nova.
- **Conta Google conectada: e-mail** fica visível no bloco 5, para saber em qual conta os backups estão indo.
- O **404** ao testar a pasta agora explica o motivo: a conta conectada (com o e-mail) não enxerga a pasta, que é de outra conta ou não foi compartilhada, e indica o Trocar conta Google. Antes aparecia só "O Google Drive respondeu 404".
- Escolher outro arquivo JSON de credencial descarta a autorização antiga, que só valia para o JSON anterior.
- Causa do caso relatado: copiar o JSON e trocar o ID da pasta não trocava a conta, porque a autorização da conta antiga continuava em `tokens/` e o Autorizar no navegador a reaproveitava sem perguntar.

## [1.4.4]

Para saber, sem abrir o log, se o Agendador rodou o backup.

- Causa confirmada do *Executar* do Agendador de Tarefas que "não fazia nada": a tarefa estava **desativada** (gravada assim pelo botão antigo, corrigido na 1.4.3). O Windows recusa rodar uma tarefa desativada e nada chega ao programa, então não havia log nem envio. Ao abrir a 1.4.3 ou mais nova, a tarefa é ligada sozinha.
- **Última execução automática** na tela de Agendamento: quando começou, quando terminou e o resultado (verde, vermelho ou em andamento). Fica em `logs/ultima-execucao-automatica.json`. Uma execução sem nenhum backup ligado aparece em vermelho, porque nada foi enviado.
- Botão **Testar pelo Agendador**: faz o mesmo que o *Executar* do Agendador do Windows e confere se o backup começou de verdade. Se a tarefa estiver desativada ou não existir, diz isso e como resolver; depois mostra o resultado quando o backup termina.

## [1.4.3]

Correção do backup agendado que não rodava (ex.: notebook com backup às 3h).

- **Ativar agendamento agora sempre ativa.** Antes, com a caixa *Rodar automaticamente* desmarcada, o botão gravava a tarefa **desativada** no Windows e dizia que estava tudo certo; a caixa foi retirada. **Desativar agendamento** também grava o agendamento como desligado.
- **A tarefa acorda o computador** no horário (`WakeToRun`). Antes, um notebook dormindo ou com a tampa fechada não rodava o backup.
- **Reparo automático ao abrir o programa**, sem recadastrar nada: a tarefa criada pela versão anterior é regravada com o mesmo horário e os mesmos backups; a que ficou desativada pelo botão antigo é ligada; a que sumiu com o agendamento ligado é recriada; a que apontava para uma pasta que não existe mais passa a apontar para esta. A tela mostra o que foi reparado.
- A tela de Agendamento e o Início avisam quando a tarefa está desativada no Windows e quando as Opções de energia não deixam acordar o computador (na tomada ou, em notebook, na bateria), com o caminho para mudar.
- O backup agendado espera a internet voltar (até 3 minutos) depois que o computador acorda, em vez de falhar no envio.
- O backup agendado não abre mais uma janela preta de console no meio da noite (fechá-la interrompia o backup).
- `config.json` antigo, com pasta do Drive mas sem o nome da pasta de envio, passa a usar a pasta `CloudBackup` em vez de recusar o envio.
- Build local (`publish-portable.ps1` sem `-Version`) recebe o número da próxima release. Antes saía com o número base, parecia mais velho que as releases e o *Atualizar sistema* trocava o programa novo por uma versão anterior.

## [1.4.2]

- **Configuração de envio obrigatória** em 1. Google Drive: nome da pasta que o CloudBackup cria dentro da pasta de destino. Todo backup e Envio rápido vai para dentro dela.
- Se já existir uma pasta com o mesmo nome no Drive, o programa pergunta se deve usá-la ou se você prefere outro nome.
- Subpastas opcionais por checkbox: por computador, por tipo (Arquivos / Bancos de dados), por backup e por mês, com prévia do caminho.
- Retenção acha os backups em qualquer subpasta e não apaga cópias de outro computador. Restaurar mostra em qual subpasta está cada backup.
- Tópico *Organizar os envios em pastas* na Ajuda.

**Atenção ao atualizar:** depois de instalar, abra 1. Google Drive, preencha *Nome da pasta dos backups* e salve. Até lá os envios são recusados.

## [1.4.1]

- Release automática a cada push na `main`, com o número da versão subindo sozinho e gravado no executável.
- A tela Atualizar sistema não mostra mais endereço nem link do repositório; fica só a atualização.
- Correção do teste do agendador quando os testes rodam como administrador.

## [1.4.0] - 2026-12-16

- **Atualizar sistema:** nova tela em *Sistema* que consulta o GitHub, mostra o que mudou e instala a versão nova com um clique. O pacote é conferido por SHA-256, só os arquivos do programa são trocados e a versão anterior volta se algo falhar. Configurações, contas, backups, logs e agendamentos ficam como estão.
- O programa verifica atualizações ao abrir e marca **Nova** no menu quando há versão.
- Releases automáticas: subir a versão no `Directory.Build.props` e enviar para a `main` publica os pacotes Windows e Linux no GitHub.
- Tópico *Atualizar o programa* na Ajuda.
- `.gitignore` reforçado para o repositório público (dados de usuário, certificados, chaves e `.env`).

## [1.3.0]

- Menu lateral em grupos com setas, módulo **Ajuda** com passo a passo e novo visual escuro.
- Limpeza de logs com pastas encontradas automaticamente, agendamento próprio e tratamento de permissões (administrador/sudo).
- Backup conferido: ZIP reaberto antes do envio, tamanho e MD5 conferidos no Drive, retenção restrita aos arquivos da própria tarefa.
- Restauração de backups do Drive, avisos do sistema, senhas cifradas (DPAPI) e configuração completa pela tela.
