# Backend

ASP.NET Core Web API responsável pelas regras centrais do VitrineFlow.

## Responsabilidades

- importar e normalizar registros recebidos das automações;
- remover duplicidades;
- aplicar regras de privacidade e retenção;
- verificar presença digital por provedores permitidos;
- calcular pontuações e guardar justificativas;
- gerenciar aprovações humanas;
- registrar contatos, bloqueios e auditoria;
- fornecer dados ao painel administrativo;
- coordenar geração e expiração de previews.

## Estrutura planejada

```text
backend/
├── VitrineFlow.Api/
├── VitrineFlow.Application/
├── VitrineFlow.Domain/
├── VitrineFlow.Infrastructure/
├── VitrineFlow.Worker/
└── VitrineFlow.Tests/
```

Essa separação será criada na próxima etapa com os comandos do .NET. O MVP continuará como uma única aplicação modular, não como microsserviços.

## Regras importantes

- Nenhuma integração externa deve espalhar lógica pelo domínio.
- Provedores de busca, IA, ClickUp, e-mail e WhatsApp serão acessados por interfaces.
- Toda decisão automática relevante deve guardar pontuação, evidências e versão da regra.
- Ações críticas devem gerar registro de auditoria.
- Dados proibidos devem ser descartados antes da persistência.