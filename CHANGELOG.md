# Mudanças

Cada push na `main` gera uma versão (número automático). Para escrever a nota de uma versão, crie a seção `## [X.Y.Z]` com o número que ela vai receber; sem seção, a nota lista os commits desde a versão anterior.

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
