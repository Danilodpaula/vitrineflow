# ETL dos Dados Abertos do CNPJ

Console .NET 8 externo ao backend e ao n8n. Ele lê um snapshot mensal já
baixado do repositório oficial da Receita Federal, filtra os registros antes de
cruzar as empresas e envia, no máximo, um registro por requisição para
`POST /sources/cnpj/import`.

O processo abre exclusivamente arquivos ZIP ou CSV identificados como
`Empresas`, `Estabelecimentos`, `Cnaes` e `Municipios`. Arquivos de `Socios` e
qualquer outro conjunto são ignorados antes da abertura, mesmo quando têm a
extensão `.zip`. O ETL não lê nem envia CPF, nomes de sócios, contatos, endereço
ou quadro societário.

## Pré-requisitos

- SDK .NET 8 para executar a partir do código, ou Docker;
- backend com `REAL_SOURCES_ENABLED=true` e uma chave exclusiva de importação
  CNPJ, diferente da automação geral;
- snapshot local de uma única competência, obtido sob
  `https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/AAAA-MM/`;
- allowlists revisadas de UFs, municípios e CNAEs principais;
- espaço para os arquivos oficiais e para o pequeno diretório de estado.

Baixe os arquivos da competência por um processo operacional separado e gere,
no mesmo ato de aquisição, um manifesto JSON que registre a URL mensal, a
competência e o conjunto explícito com tamanho e SHA-256 de cada arquivo
permitido. Não misture competências no mesmo diretório. O ETL aceita os ZIPs
oficiais sem extração e também CSVs cujo nome identifique inequivocamente o
conjunto.

Exemplo de `acquisition-manifest.json` (hashes ilustrativos; substitua-os pelos
64 dígitos calculados durante a aquisição):

```json
{
  "schemaVersion": 1,
  "competence": "2026-07",
  "sourceUrl": "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/",
  "files": [
    { "name": "Empresas0.zip", "length": 123456, "sha256": "0000000000000000000000000000000000000000000000000000000000000000" },
    { "name": "Estabelecimentos0.zip", "length": 654321, "sha256": "1111111111111111111111111111111111111111111111111111111111111111" },
    { "name": "Cnaes.zip", "length": 1234, "sha256": "2222222222222222222222222222222222222222222222222222222222222222" },
    { "name": "Municipios.zip", "length": 2345, "sha256": "3333333333333333333333333333333333333333333333333333333333333333" }
  ]
}
```

Liste todos os arquivos adquiridos de cada um dos quatro conjuntos, inclusive
as partes numeradas. Nunca liste `Socios`. Antes de abrir qualquer CSV ou ZIP e
antes de retomar um checkpoint, o ETL exige correspondência exata entre esse
conjunto e o diretório e recalcula todos os SHA-256; URL, competência, tamanho
ou conteúdo divergentes interrompem a execução.

## Como o pipeline trabalha

1. valida que `--source-url` é HTTPS, usa exatamente o host oficial, termina na
   raiz mensal `AAAA-MM/`, corresponde a `--competence` e não está no futuro;
2. valida o manifesto de aquisição, o conjunto explícito e o SHA-256 de cada
   arquivo antes de montar o catálogo fechado dos quatro conjuntos permitidos;
3. carrega somente os pequenos dicionários de CNAEs e municípios;
4. percorre `Estabelecimentos` linha a linha e retém somente situação `02`, UF,
   município e CNAE principal presentes nas allowlists;
5. valida CNPJ numérico ou alfanumérico e guarda em memória somente o lote
   filtrado, limitado por `--max-records`;
6. percorre `Empresas` e mantém a razão social apenas das bases selecionadas;
7. envia o contrato mínimo, sequencialmente, e confirma cada sucesso no
   checkpoint antes de seguir.

O lote padrão é de 1.000 registros. Rode novamente com os mesmos parâmetros
para avançar ao próximo lote. Isso limita memória e impacto no backend.

## Dry-run obrigatório antes da primeira importação

PowerShell, a partir da raiz do repositório:

```powershell
dotnet run --project infrastructure/cnpj-etl/VitrineFlow.CnpjEtl.csproj --configuration Release -- `
  --snapshot-dir "D:\dados\cnpj\2026-07" `
  --acquisition-manifest "D:\dados\cnpj\2026-07\acquisition-manifest.json" `
  --competence 2026-07 `
  --source-url "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/" `
  --ufs AM `
  --municipalities Manaus,Parintins `
  --cnaes 4321500,4520001 `
  --obtained-at 2026-08-01 `
  --max-records 1000 `
  --dry-run
```

Bash:

```bash
dotnet run --project infrastructure/cnpj-etl/VitrineFlow.CnpjEtl.csproj --configuration Release -- \
  --snapshot-dir /srv/vitrineflow/cnpj/2026-07 \
  --acquisition-manifest /srv/vitrineflow/cnpj/2026-07/acquisition-manifest.json \
  --competence 2026-07 \
  --source-url https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/ \
  --ufs AM \
  --municipalities Manaus,Parintins \
  --cnaes 4321500,4520001 \
  --obtained-at 2026-08-01 \
  --max-records 1000 \
  --dry-run
```

Para allowlists versionadas fora do repositório, use uma entrada por linha;
linhas vazias e iniciadas por `#` são ignoradas:

```text
--municipality-file D:\config\municipios.txt
--cnae-file D:\config\cnaes.txt
```

Municípios aceitam o código exato do dicionário oficial ou o nome, sem distinção
de caixa/acentos. CNAEs aceitam sete dígitos, com ou sem pontuação. A UF continua
obrigatória para impedir seleção geográfica ampla acidental.

## Importação

Defina a chave somente no ambiente do processo. Nunca a inclua no comando,
arquivo de configuração, log, imagem ou agendador.

PowerShell:

```powershell
$env:VITRINEFLOW_CNPJ_IMPORT_API_KEY = (Get-Content "C:\secrets\vitrineflow-cnpj-import-key" -Raw).Trim()
dotnet run --project infrastructure/cnpj-etl/VitrineFlow.CnpjEtl.csproj --configuration Release -- `
  --snapshot-dir "D:\dados\cnpj\2026-07" `
  --acquisition-manifest "D:\dados\cnpj\2026-07\acquisition-manifest.json" `
  --state-dir "D:\estado\vitrineflow-cnpj-etl" `
  --competence 2026-07 `
  --source-url "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/" `
  --ufs AM `
  --municipality-file "D:\config\municipios.txt" `
  --cnae-file "D:\config\cnaes.txt" `
  --endpoint "https://api.example.com/sources/cnpj/import" `
  --obtained-at 2026-08-01 `
  --max-records 1000 `
  --requests-per-second 2 `
  --max-attempts 5
Remove-Item Env:VITRINEFLOW_CNPJ_IMPORT_API_KEY
```

Bash:

```bash
VITRINEFLOW_CNPJ_IMPORT_API_KEY="$(cat /run/secrets/vitrineflow_cnpj_import_key)" \
dotnet run --project infrastructure/cnpj-etl/VitrineFlow.CnpjEtl.csproj --configuration Release -- \
  --snapshot-dir /srv/vitrineflow/cnpj/2026-07 \
  --acquisition-manifest /srv/vitrineflow/cnpj/2026-07/acquisition-manifest.json \
  --state-dir /var/lib/vitrineflow/cnpj-etl \
  --competence 2026-07 \
  --source-url https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/ \
  --ufs AM \
  --municipality-file /etc/vitrineflow/municipios.txt \
  --cnae-file /etc/vitrineflow/cnaes.txt \
  --endpoint https://api.example.com/sources/cnpj/import \
  --obtained-at 2026-08-01 \
  --max-records 1000 \
  --requests-per-second 2 \
  --max-attempts 5
```

HTTP sem TLS é aceito somente para `localhost`/loopback, facilitando testes
locais. Qualquer destino remoto exige HTTPS e o caminho exato da rota.

## Checkpoint, idempotência e falhas

O estado fica, por padrão, em
`SNAPSHOT/.vitrineflow-cnpj-etl/COMPETENCIA/FINGERPRINT/`, ou em `--state-dir`:

- `manifest.json`: competência, URL canônica, fingerprint do manifesto de
  aquisição, SHA-256 dos containers, endpoint (sem credencial), data de
  obtenção, configuração de filtros, status e contadores da última execução;
- `completed.sha256`: apenas hashes SHA-256 dos CNPJs confirmados pela API;
- `run.lock`: trava temporária contra duas execuções concorrentes iguais.

O manifesto não armazena razão social, nome fantasia, chave ou CNPJ em claro.
Dry-run e importação usam estados separados, assim a simulação sempre percorre
o lote sem alterar ou consultar o checkpoint real. Uma reexecução com a mesma
competência, filtros e endpoint ignora hashes concluídos. Se a
API tiver persistido uma requisição cuja resposta se perdeu, o retry do mesmo
CNPJ é seguro porque o backend faz upsert pela origem e pelo identificador
externo. Mudanças nos arquivos locais invalidam a retomada para evitar combinar
snapshots.

Uma queda durante o append pode deixar somente a última linha do checkpoint
sem terminar. Na retomada, um prefixo hexadecimal final com menos de 64
caracteres é removido de forma durável; um hash completo sem quebra recebe a
quebra canônica. Qualquer corrupção em linha anterior, linha terminada ou com
caractere não hexadecimal interrompe a execução para inspeção manual.

Respostas `408`, `429` e `5xx`, timeouts e falhas de rede recebem retry com
backoff exponencial, jitter, respeito a `Retry-After` e teto configurável.
Erros permanentes, inclusive `400`, `401`, `403` e conflitos, interrompem o lote
sem marcar o registro; corrija a causa e execute novamente. Nenhum corpo de
resposta é lido ou registrado.

Status de saída:

- `0`: lote ou dry-run concluído;
- `2`: configuração, snapshot ou API recusados de forma segura;
- `3`: falha inesperada sem exibição do registro;
- `130`: cancelamento; sucessos anteriores permanecem no checkpoint.

Use `dotnet run --project infrastructure/cnpj-etl/VitrineFlow.CnpjEtl.csproj -- --help`
para consultar todos os limites.

## Docker

```bash
docker build -t vitrineflow-cnpj-etl:local infrastructure/cnpj-etl
docker run --rm \
  --env-file /run/secrets/vitrineflow-cnpj-etl.env \
  --mount type=bind,src=/srv/vitrineflow/cnpj/2026-07,dst=/snapshot,readonly \
  --mount type=bind,src=/var/lib/vitrineflow/cnpj-etl,dst=/state \
  vitrineflow-cnpj-etl:local \
  --snapshot-dir /snapshot \
  --acquisition-manifest /snapshot/acquisition-manifest.json \
  --state-dir /state \
  --competence 2026-07 \
  --source-url https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/ \
  --ufs AM \
  --municipalities Manaus \
  --cnaes 4321500 \
  --endpoint https://api.example.com/sources/cnpj/import
```

O usuário não privilegiado do container precisa de escrita no bind mount de
estado. Restrinja o arquivo passado por `--env-file` e apague-o da máquina após
o uso quando ele não for fornecido por um cofre de segredos.

## Agendamento mensal externo

O agendador deve executar um script operacional que primeiro determina e baixa
a competência publicada, produz o manifesto de aquisição com o conjunto
esperado e SHA-256, roda o dry-run e somente então chama o comando de importação
com os mesmos filtros. O ETL não descobre
automaticamente a competência mais recente, evitando importar um diretório
parcial ou uma publicação ainda em andamento.

Exemplo de cron para o script externo, às 03:30 do dia 10 de cada mês:

```cron
30 3 10 * * /usr/local/sbin/vitrineflow-cnpj-monthly >>/var/log/vitrineflow-cnpj-scheduler.log 2>&1
```

Exemplo de Tarefa Agendada no Windows, criado em PowerShell elevado e executado
como conta de serviço (o `*` faz o Windows solicitar a senha sem gravá-la na
linha de comando):

```powershell
schtasks.exe /Create `
  /TN "VitrineFlow-CNPJ-Mensal" `
  /TR '"C:\Program Files\PowerShell\7\pwsh.exe" -NoProfile -File "C:\VitrineFlow\Run-CnpjMonthly.ps1"' `
  /SC MONTHLY /D 10 /ST 03:30 `
  /RU "DOMINIO\vitrineflow-etl" /RP '*'
```

Não coloque a chave nos argumentos do cron, da Tarefa Agendada ou do script.
Use o cofre de segredos da plataforma/conta de serviço.

## Build, formatação e testes

A partir da raiz do repositório:

```powershell
dotnet restore infrastructure/cnpj-etl.Tests/VitrineFlow.CnpjEtl.Tests.csproj --locked-mode
dotnet format infrastructure/cnpj-etl/VitrineFlow.CnpjEtl.csproj --verify-no-changes --no-restore
dotnet format infrastructure/cnpj-etl.Tests/VitrineFlow.CnpjEtl.Tests.csproj --verify-no-changes --no-restore
dotnet build infrastructure/cnpj-etl/VitrineFlow.CnpjEtl.csproj --configuration Release --no-restore
dotnet test infrastructure/cnpj-etl.Tests/VitrineFlow.CnpjEtl.Tests.csproj --configuration Release --no-restore
```

Os testes usam somente snapshots sintéticos e nunca acessam a Receita Federal
ou o backend real.
