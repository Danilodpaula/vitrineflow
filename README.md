# VitrineFlow

Ferramenta interna para descobrir oportunidades, avaliar a presença digital de negócios locais, gerar demonstrações privadas de websites e apoiar uma abordagem comercial controlada.

> Status: Sprint 4 implementada localmente; piloto real e homologação pública dependem das aprovações e credenciais operacionais documentadas.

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
| Migrações | http://localhost:8080/database/migrations | Migrações aplicadas |
| Empresas fictícias | http://localhost:8080/test-businesses | Cadastro e consulta local de teste |
| Importação controlada | http://localhost:8080/swagger | `POST /businesses/import` com fonte fictícia ou validada |
| Fontes reais | http://localhost:8080/swagger | CNPJ oficial, OpenStreetMap, busca licenciada e Google Places oficial, desativados por padrão |
| Enriquecimento | http://localhost:8080/enrichment-runs | Evidência, confiança, proveniência e composição segura de previews |
| Qualificações | http://localhost:8080/leads/qualification | Resultados persistidos mais recentes |
| Presença digital | http://localhost:8080/website-presence | Disponibilidade, nota técnica e evidências das checagens de website |
| Fila de preview | http://localhost:8080/preview-queue | Leads liberados por revisão humana |
| Histórico de contatos | http://localhost:8080/contact-operations | Interações e bloqueios operacionais |
| Pipeline comercial | http://localhost:8080/commercial-pipeline | Estado comercial e histórico append-only |
| Templates comerciais | http://localhost:8080/commercial-templates | E-mail, acompanhamento e proposta sem envio externo |
| Decisões humanas | http://localhost:8080/human-decisions | Gates persistidos para ações críticas |
| Retenção de dados | http://localhost:8080/swagger | Execução automática e rota manual protegida |
| Preview privado | http://localhost:4173 | Demonstrações temporárias por token |
| n8n | http://localhost:5678 | Automações |
| n8n health check | http://localhost:5678/healthz | Estado do n8n |
| PostgreSQL | localhost:5432 | Banco local |

As portas podem ser alteradas no arquivo `.env`.

Os containers se comunicam pela rede Docker `vitrineflow-network`:

- `backend` acessa PostgreSQL em `postgres:5432`;
- `n8n` acessa PostgreSQL em `postgres:5432`;
- `admin-web` chama o backend por `/api`, proxyado pelo Nginx para `backend:8080`.
- `preview-web` busca conteúdo provisório no backend e nunca expõe dados além do token privado.

## Pré-requisitos

- Docker Desktop ou Docker Engine com Docker Compose v2.
- Portas `4173`, `5173`, `5432`, `5678` e `8080` livres, ou portas alternativas configuradas no `.env`.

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
- `N8N_ENCRYPTION_KEY`;
- `ADMIN_PASSWORD`, com pelo menos 16 caracteres e diferente do valor de exemplo.

Use somente credenciais locais. O arquivo `.env` está ignorado pelo Git.

Fontes reais começam com `REAL_SOURCES_ENABLED=false`. Antes de habilitar,
configure um e-mail operacional para identificar consultas ao OpenStreetMap e,
se houver contrato com o provedor, a chave da busca licenciada. O procedimento
completo está em [`docs/real-sources.md`](docs/real-sources.md).

Valide a configuração efetiva do Compose sem imprimir variáveis resolvidas:

```bash
docker compose config --quiet
```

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

Abra o painel administrativo e entre com `ADMIN_USERNAME` (por padrão,
`danilo`) e a senha definida em `ADMIN_PASSWORD`. Sem uma senha forte
configurada, o backend falha fechado e o painel apresenta a instrução de setup.
Depois do login, o painel exibe `API conectada` quando consegue acessar o
backend.

As rotas de leitura e ação do painel exigem a sessão por cookie e as mutações
também exigem o token contra CSRF. Rotas próprias do n8n continuam separadas e
usam `VITRINEFLOW_AUTOMATION_API_KEY`; health checks e previews por token
permanecem públicos. Trocar `ADMIN_PASSWORD` invalida as sessões existentes.
O ETL de CNPJ usa `VITRINEFLOW_CNPJ_IMPORT_API_KEY`, dedicada e não exposta ao
n8n; a chave geral de automação não autoriza a rota de importação real.

Quando habilitada, a seção **Fontes permitidas** do painel faz consultas
pontuais ao OpenStreetMap, à busca licenciada e à API oficial do Google Places.
Os resultados são candidatos para revisão. Do Google, somente Place ID e
metadados da correspondência podem compor a auditoria; conteúdo retornado não é
armazenado. O enriquecimento cruza fontes permitidas, omite baixa confiança e
conflitos e recompõe somente previews privados ainda sujeitos à aprovação.

Uma chamada direta a rotas administrativas como
`GET /database/migrations` ou `GET /leads/qualification`, sem o cookie da
sessão, deve retornar `401`. Essa é a resposta segura esperada.

Cadastro de empresa fictícia:

```bash
curl -X POST http://localhost:8080/test-businesses \
  -H "X-VitrineFlow-Automation-Key: $VITRINEFLOW_AUTOMATION_API_KEY" \
  -H "Content-Type: application/json" \
  -d '{
    "displayName": "Empresa Ficticia de Teste",
    "segment": "Climatizacao e refrigeracao",
    "city": "Manaus",
    "state": "AM",
    "sourceName": "Teste local manual",
    "obtainedAt": "2026-07-30",
    "sourceType": "manual_validated",
    "externalId": "teste-local-001"
  }'
```

Reenviar o mesmo `sourceType` + `externalId`, ou a mesma identidade normalizada
de nome, segmento e localidade, atualiza o registro existente. Uma divergência
incompatível para o mesmo identificador retorna `409 business_import_conflict`
e fica registrada na auditoria.

A checagem de website lê no máximo 256 KiB de uma resposta HTML pública e
registra nota técnica de 0 a 100, condição mobile e evidências básicas de HTTPS,
estrutura, título, descrição, idioma, semântica e tempo de resposta. Destinos
locais, privados ou reservados continuam bloqueados. A qualificação persistida
reutiliza esses sinais automáticos antes de calcular a pontuação.

O painel registra pipeline, respostas e histórico de contatos sem enviar
mensagens. Consentimentos ficam persistidos por canal, origem, data e categoria;
WhatsApp de saída exige um consentimento válido e o checkbox do navegador nunca
é prova suficiente. Opt-out bloqueia e-mail e WhatsApp de forma transversal. Um bloqueio
manual exige motivo, revoga previews ativos e interrompe diagnóstico,
qualificação e novas interações; o hash de supressão também impede que a mesma
identidade seja reimportada.

Contato, proposta, publicação e cobrança possuem aprovações independentes e
append-only. A decisão mais recente controla cada gate; abordagens,
acompanhamentos e reuniões são recusados pela API sem uma aprovação de contato
persistida anteriormente. Templates de e-mail, acompanhamento e proposta são
versionados, revisados e renderizados somente como prévia. Link de preview,
quando usado, é derivado no servidor e exige versão aprovada e vigente. Os
demais efeitos externos continuam fora deste estágio local.

n8n:

```bash
curl http://localhost:5678/healthz
```

## Parar e reiniciar

Reiniciar os containers sem apagar os dados:

```bash
docker compose restart
```

Parar os containers sem apagar os dados:

```bash
docker compose down
```

Reiniciar:

```bash
docker compose up -d
```

Os dados do PostgreSQL, do n8n e as chaves criptográficas da sessão
administrativa permanecem nos volumes nomeados:

- `vitrineflow_postgres_data`;
- `vitrineflow_n8n_data`;
- `vitrineflow_backend_data_protection`.

Para validar a persistência do PostgreSQL, crie um registro de teste, reinicie os containers e consulte novamente:

```bash
docker compose exec postgres sh -lc 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "CREATE TABLE IF NOT EXISTS local_persistence_check (id integer primary key); INSERT INTO local_persistence_check (id) VALUES (1) ON CONFLICT (id) DO NOTHING;"'
docker compose restart
docker compose exec postgres sh -lc 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "SELECT id FROM local_persistence_check WHERE id = 1;"'
```

Para validar a persistência do n8n, crie um workflow local de teste pela interface, reinicie com `docker compose restart` e confirme que o workflow continua listado.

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

### Atualizar dependências .NET

Uma atualização de pacote pode alterar também o grafo transitivo dos projetos
de teste. Depois de modificar qualquer `PackageReference` — inclusive em um PR
do Dependabot — regenere e valide todos os locks da solução antes do commit:

```powershell
dotnet restore VitrineFlow.sln --force-evaluate
dotnet restore VitrineFlow.sln --locked-mode
git diff -- '**/packages.lock.json'
```

Inclua no mesmo commit todos os `packages.lock.json` modificados. O CI mantém o
restore em modo bloqueado para impedir que um lock consumidor fique obsoleto.

## Segurança

Nunca envie para o Git:

- arquivos `.env`;
- tokens e chaves de API;
- senhas de banco;
- senha administrativa;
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

## Homologação

Há um perfil separado em `docker-compose.homologation.yml`. Ele não é iniciado
pelo Compose local e não publica o banco, a API, o n8n ou os frontends
diretamente: somente o gateway HTTPS usa portas do host. Não reutilize o `.env`
local nem seus segredos nesse ambiente.

Para preparar um servidor, copie `.env.homologation.example`, gere credenciais
exclusivas e execute o preflight. DNS, backup, restore e critérios de aceite
estão em [`docs/homologation.md`](docs/homologation.md).

## Uso

Projeto privado e de uso interno. Não é uma plataforma SaaS e não possui cadastro público de usuários no MVP.
