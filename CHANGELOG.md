# Mudanças

Cada versão nova começa com `## [X.Y.Z]`. O texto da seção vira a nota da release no GitHub.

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
