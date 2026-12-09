# Atualizações do PC Monitor

A partir da versão 2.2.0, o PC Monitor consulta automaticamente a última release estável de [rafapeiter/pc-monitor](https://github.com/rafapeiter/pc-monitor/releases/latest), cerca de 8 segundos após abrir e depois a cada 6 horas. A consulta funciona em segundo plano e não envia métricas nem logs do computador. É necessário acesso à internet; sem conexão, a coleta local continua funcionando.

Quando houver uma versão mais recente, aparece um ícone de download com um ponto verde no topo do painel e um indicador na bandeja. Clique no ícone e escolha **Baixar e atualizar**. O programa baixa o pacote oficial, confere tamanho e SHA256, instala e abre novamente. O download e a instalação começam somente após esse clique.

Em **Preferências → Atualizações** é possível verificar agora, abrir o GitHub e ativar ou desativar a verificação automática. Essa preferência é salva ao alterar a opção. Versões iguais, anteriores, rascunhos e pré-lançamentos não são oferecidos.

## Instalação e recuperação

A nova versão fica em uma pasta própria dentro de `%LOCALAPPDATA%\Programs\PCMonitor`. Preferências, histórico e exportações continuam em `%LOCALAPPDATA%\PCMonitor` (ou na pasta de dados escolhida). A instalação anterior é mantida. Se a nova versão não abrir e responder com uma amostra, o atualizador tenta restaurar as configurações e reiniciar a anterior; o resultado aparece em Preferências.

O início com Windows e o caminho existente do servidor MCP no arquivo local do Codex são ajustados quando apontam para a instalação atual. Reabra o cliente MCP para carregar o novo servidor. Os executáveis da versão 2.2.0 em diante também encaminham a abertura para uma instalação posterior verificada da mesma conta.

Se houver uma tarefa de sensores configurada, o Windows pedirá permissão administrativa para ajustar essa tarefa. Use a mesma conta do monitor. O atualizador preserva o estado da tarefa e não instala drivers. Se a permissão for cancelada, a versão atual continua disponível.

Versões anteriores à 2.2.0 precisam receber este primeiro pacote manualmente, pois ainda não possuem o atualizador. Mantenha todos os arquivos do ZIP juntos.

## Pacotes de release

O atualizador usa a API pública do GitHub, sem token. A release deve ter tag estável `vMAJOR.MINOR.PATCH`, arquivo `PCMonitor-vMAJOR.MINOR.PATCH-win-x64.zip` e o digest `sha256` fornecido pelo GitHub para esse arquivo. Publique todos os arquivos da aplicação, do atualizador, da integração MCP e do coletor de sensores. Os pacotes podem ser planos ou conter uma pasta `PCMonitor-vMAJOR.MINOR.PATCH`.

Inclua `PCMonitor.Update.exe`, seu `.config`, `PCMonitor.Core.dll` e `Update-Sensors.ps1` para permitir a próxima atualização. O executável principal precisa informar a mesma versão da release. Os arquivos de release não devem conter configurações pessoais, logs ou credenciais.

O download só aceita HTTPS em domínios do GitHub usados para a API e seus arquivos. Há limites de tamanho e quantidade de arquivos; caminhos que escapem da instalação, links e nomes duplicados são rejeitados. O SHA256 comprova que o download corresponde ao pacote publicado; não equivale a assinatura digital do executável.

O resultado e o ponteiro para a instalação ativa ficam na subpasta `updates` da pasta de dados. Cópias baixadas e instalações anteriores permanecem disponíveis para diagnóstico e recuperação, sem limpeza automática nesta versão.
