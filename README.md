# VitrineFlow

Ferramenta interna para descobrir oportunidades, avaliar a presença digital de negócios locais, gerar demonstrações privadas de websites e apoiar uma abordagem comercial controlada.

> Status: MVP em construção — Sprint 1 de 4.

## Objetivo do MVP

Em 30 dias, o VitrineFlow deverá ser capaz de:

1. importar empresas de fontes permitidas;
2. normalizar e remover duplicidades;
3. verificar a presença e a qualidade do website;
4. qualificar oportunidades por necessidade e potencial comercial;
5. gerar previews privados a partir de templates controlados;
6. executar testes automáticos de qualidade;
7. exigir aprovação humana antes de contato, publicação ou cobrança;
8. apoiar os primeiros contatos e propostas comerciais.

## Estrutura do monorepositório

```text
vitrineflow/
├── backend/              # API ASP.NET Core
├── admin-web/            # painel interno React + TypeScript + Vite
├── website-templates/    # templates e geração de previews privados
├── automation/           # arquivos e workflows do n8n
├── infrastructure/       # configurações adicionais de infraestrutura
├── docs/                 # arquitetura, segurança e decisões do produto
├── docker-compose.yml    # ambiente local completo
├── .env.example          # nomes de variáveis, sem segredos reais
└── README.md
```

## Serviços locais

| Serviço | Endereço local | Uso |
| --- | --- | --- |
| Painel administrativo | http://localhost:5173 | Interface interna |
| Backend | http://localhost:8080 | API ASP.NET Core |
| Swagger | http://localhost:8080/swagger | Documentação e testes da API |
| Health check | http://localhost:8080/health | Estado do backend |
| Banco de dados | http://localhost:8080/health/database | Teste da conexão com PostgreSQL |
| n8n | http://localhost:5678 | Automações |
| PostgreSQL | localhost:5432 | Banco local |

As portas podem ser alteradas no arquivo `.env`.

## Pré-requisitos

- Docker Desktop ou Docker Engine com Docker Compose v2.
- Portas `5173`, `5432`, `5678` e `8080` livres, ou portas alternativas configuradas no `.env`.

Não é necessário instalar .NET, Node.js, PostgreSQL ou n8n diretamente na máquina.

## Configuração inicial

Crie o arquivo local de variáveis:

```bash
cp .env.example .env
```

No PowerShell:

```powershell
Copy-Item .env.example .env
```

Antes de iniciar, substitua no `.env` pelo menos:

- `POSTGRES_PASSWORD`;
- `N8N_ENCRYPTION_KEY`.

Use somente credenciais locais. O arquivo `.env` está ignorado pelo Git.

## Executar o ambiente

Construa as imagens e inicie todos os serviços:

```bash
docker compose up --build -d
```

Acompanhe os logs:

```bash
docker compose logs -f
```

Confira o estado dos containers:

```bash
docker compose ps
```

Todos os containers devem aparecer como `running` e os serviços com health check devem ficar `healthy`.

## Validar a comunicação

Backend:

```bash
curl http://localhost:8080/health
```

PostgreSQL por meio do backend:

```bash
curl http://localhost:8080/health/database
```

Resposta esperada do banco:

```json
{
  "status": "healthy",
  "database": "postgresql"
}
```

O painel administrativo exibe `API conectada` quando consegue acessar o backend.

## Parar e reiniciar

Parar os containers sem apagar os dados:

```bash
docker compose down
```

Reiniciar:

```bash
docker compose up -d
```

Os dados do PostgreSQL e do n8n permanecem nos volumes nomeados:

- `vitrineflow_postgres_data`;
- `vitrineflow_n8n_data`.

Para apagar containers **e os dados persistidos**:

```bash
docker compose down -v
```

Esse comando é destrutivo e deve ser usado somente quando você realmente quiser zerar o ambiente local.

## Comandos úteis

```bash
# Reconstruir apenas o backend
docker compose up --build -d backend

# Reconstruir apenas o painel
docker compose up --build -d admin-web

# Ver logs de um serviço
docker compose logs -f backend

# Abrir um terminal no PostgreSQL
docker compose exec postgres psql -U vitrineflow -d vitrineflow

# Ver volumes persistentes
docker volume ls | grep vitrineflow
```

## Segurança

Nunca envie para o Git:

- arquivos `.env`;
- tokens e chaves de API;
- senhas de banco;
- credenciais do WhatsApp, ClickUp, n8n ou provedores de busca;
- dados reais de prospects ou clientes.

Use `.env.example` apenas como referência e mantenha as credenciais reais fora do repositório.

## Arquitetura

- **Backend:** ASP.NET Core Web API.
- **Banco de dados:** PostgreSQL.
- **Painel interno:** React, TypeScript e Vite.
- **Automação:** n8n.
- **Infraestrutura local:** Docker Compose.

A arquitetura completa está em [`docs/architecture.md`](docs/architecture.md).

## Uso

Projeto privado e de uso interno. Não é uma plataforma SaaS e não possui cadastro público de usuários no MVP.
