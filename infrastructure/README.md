# Infrastructure

Infraestrutura local e futura preparação de deploy do VitrineFlow.

## Ambiente local planejado

O Docker Compose deverá iniciar:

- PostgreSQL;
- ASP.NET Core API;
- painel administrativo;
- n8n;
- aplicação ou serviço de templates.

## Portas iniciais sugeridas

| Serviço | Porta local |
|---|---:|
| API | 8080 |
| Admin Web | 5173 |
| n8n | 5678 |
| PostgreSQL | 5432 |
| Preview local | 4173 |

As portas poderão ser alteradas por variáveis de ambiente.

## Segurança

- Volumes e dados locais não serão versionados.
- Nenhuma senha será escrita diretamente no Docker Compose.
- Serviços internos não serão expostos publicamente sem necessidade.
- Produção utilizará HTTPS, backups e credenciais separadas.
- Previews terão domínio ou rota separados do painel administrativo.

## Próxima etapa

Criar `docker-compose.yml`, health checks e instruções de inicialização. Esta pasta ainda contém somente a decisão arquitetural.