# Mudanças

Cada push na `main` gera uma versão (número automático). Para escrever a nota de uma versão, crie a seção `## [X.Y.Z]` com o número que ela vai receber; sem seção, a nota lista os commits desde a versão anterior.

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
