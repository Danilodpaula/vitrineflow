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

## Estrutura futura

```text
automation/
├── workflows/
├── examples/
└── README.md
```

Os primeiros workflows serão exportados para `workflows/` somente depois de revisados para remover credenciais e dados reais.