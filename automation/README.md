# Automation

Workflows do n8n usados para agendamento e integração entre os componentes do VitrineFlow.

## Responsabilidades previstas

- importar lotes de empresas de fontes permitidas;
- solicitar verificações ao backend;
- executar rotinas diárias de retenção e expiração;
- enviar lembretes e pedidos de aprovação;
- integrar e-mail e, futuramente, WhatsApp Business;
- registrar resultados de execuções.

## Limites

O n8n não será a fonte principal das regras de negócio. Pontuação, privacidade, bloqueios e autorização permanecerão no backend.

## Segurança

- Credenciais serão armazenadas no gerenciador do n8n.
- Workflows exportados não poderão conter tokens ou senhas.
- Nodes não podem ler variáveis de ambiente (`N8N_BLOCK_ENV_ACCESS_IN_NODE=true`).
- Dados reais de prospects não serão usados em exemplos versionados.
- Toda ação externa exigirá status de aprovação válido no backend.

## Workflow local disponível

`workflows/fictitious-lead-qualification.json` cria uma empresa exclusivamente
fictícia, solicita sua qualificação pela rota restrita
`/test-businesses/{id}/qualification` e consulta somente
`/test-preview-queue`. O
tipo de fonte é declarado como `fictitious_dataset`; fontes fora da allowlist
local são rejeitadas pela API antes da persistência. O
arquivo não contém credenciais, vem inativo e mantém as confirmações humanas
como `false`, portanto nunca libera automaticamente um preview.

A credencial genérica de automação não acessa `/preview-queue` nem qualifica
IDs reais. Essas capacidades permanecem exclusivas da sessão administrativa.

Antes de qualquer integração futura executar primeiro contato, proposta,
publicação ou cobrança, o workflow deverá consultar
`GET /businesses/{id}/action-gates/{actionType}` e prosseguir somente com
`authorized: true`. O n8n não cria aprovações nem substitui a decisão humana
persistida no backend.

Importe no ambiente local com:

```powershell
docker compose exec n8n n8n import:workflow --input=/files/workflows/fictitious-lead-qualification.json
```

Antes de executar, crie no gerenciador do n8n uma credencial **Header Auth** com
o nome `VitrineFlow Automation Header`, header
`X-VitrineFlow-Automation-Key` e o valor de `VITRINEFLOW_AUTOMATION_API_KEY`.
Associe essa credencial aos três nodes HTTP do workflow importado. O arquivo
versionado declara o tipo de autenticação, mas deliberadamente não fixa ID nem
valor de credencial; por isso ele falha fechado até essa associação manual.
Uma cópia antiga já importada que ainda use `$env.VITRINEFLOW_AUTOMATION_API_KEY`
deve ser migrada para a mesma credencial; com o bloqueio de ambiente ela não é
mais executável.

Em homologação, leia o valor no host de
`secrets/homologation/automation_api_key` apenas durante o cadastro da
credencial. O secret não é montado no container n8n e não é exposto ao ambiente
dos workflows; a credencial passa a ficar cifrada no banco pelo
`N8N_ENCRYPTION_KEY`. Revise o workflow na interface antes de ativar o
agendamento diário.

## Estrutura

```text
automation/
├── workflows/
├── examples/
└── README.md
```

Todo workflow exportado deve continuar sem credenciais e sem dados reais.

## ETL de fontes reais

Fontes reais continuam fora do workflow fictício. O processo de CNPJ deve ler
um snapshot mensal oficial fora do n8n, descartar arquivos de sócios, filtrar
situação ativa, município e CNAEs aprovados e enviar apenas o contrato mínimo
para `POST /sources/cnpj/import`. A rota exige
`X-VitrineFlow-Automation-Key`, mas compara exclusivamente a chave dedicada
`VITRINEFLOW_CNPJ_IMPORT_API_KEY`, que nunca é entregue ao n8n. A rota valida a
origem oficial e permanece desligada enquanto `REAL_SOURCES_ENABLED=false`.

OpenStreetMap não pode ser usado por workflow periódico ou varredura em massa.
A busca licenciada e o Nominatim são acionados somente pelo painel, com
confirmação humana e sem persistência automática. Consulte
[`docs/real-sources.md`](../docs/real-sources.md).
