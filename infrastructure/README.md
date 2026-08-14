# Infrastructure

Infraestrutura local e perfil isolado de homologação do VitrineFlow.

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
- Homologação utiliza HTTPS automático, backups verificáveis e credenciais
  separadas por componente.
- Previews terão domínio ou rota separados do painel administrativo.

## Operação atual

O `docker-compose.yml` da raiz contém health checks, volumes persistentes e a
rede privada `vitrineflow-network`. As instruções de configuração, inicialização
e validação ficam no `README.md` principal.

O ETL mensal dos Dados Abertos do CNPJ fica em [`cnpj-etl`](./cnpj-etl). Ele é
um console .NET isolado, opera sobre um snapshot já baixado, abre somente os
quatro conjuntos permitidos depois de verificar manifesto de aquisição e
SHA-256, filtra situação ativa/UF/município/CNAE antes da importação e possui
dry-run, checkpoint, retry e testes sintéticos próprios.

## Homologação preparada

O arquivo `docker-compose.homologation.yml` publica somente o gateway Caddy nas
portas 80/443. Backend, PostgreSQL, n8n, painel e preview permanecem nas redes
Docker. Backend e n8n usam bancos, usuários e senhas diferentes; segredos são
montados por arquivo e não aparecem no Compose renderizado.

O runbook completo, incluindo DNS, preflight, backup, teste de restore e
recuperação de desastre, está em [`../docs/homologation.md`](../docs/homologation.md).
