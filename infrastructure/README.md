# Infrastructure

Infraestrutura local e futura preparação de deploy do VitrineFlow.

## Ambiente local disponível

O Docker Compose inicia:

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

## Operação atual

O `docker-compose.yml` da raiz contém health checks, volumes persistentes e a
rede privada `vitrineflow-network`. As instruções de configuração, inicialização
e validação ficam no `README.md` principal.

A próxima etapa de infraestrutura é preparar um ambiente de homologação com
HTTPS, backups e credenciais separadas, somente depois da validação local do MVP.
