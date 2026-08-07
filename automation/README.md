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
- Dados reais de prospects não serão usados em exemplos versionados.
- Toda ação externa exigirá status de aprovação válido no backend.

## Workflow local disponível

`workflows/fictitious-lead-qualification.json` cria uma empresa exclusivamente
fictícia, solicita sua qualificação persistida e consulta a fila de preview. O
tipo de fonte é declarado como `fictitious_dataset`; fontes fora da allowlist
local são rejeitadas pela API antes da persistência. O
arquivo não contém credenciais, vem inativo e mantém as confirmações humanas
como `false`, portanto nunca libera automaticamente um preview.

Antes de qualquer integração futura executar primeiro contato, proposta,
publicação ou cobrança, o workflow deverá consultar
`GET /businesses/{id}/action-gates/{actionType}` e prosseguir somente com
`authorized: true`. O n8n não cria aprovações nem substitui a decisão humana
persistida no backend.

Importe no ambiente local com:

```powershell
docker compose exec n8n n8n import:workflow --input=/files/workflows/fictitious-lead-qualification.json
```

Revise o workflow na interface do n8n antes de ativar o agendamento diário.

## Estrutura

```text
automation/
├── workflows/
├── examples/
└── README.md
```

Todo workflow exportado deve continuar sem credenciais e sem dados reais.
