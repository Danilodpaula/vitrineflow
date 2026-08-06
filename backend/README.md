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

## Endpoints locais iniciais

- `GET /health`: saúde do backend.
- `GET /health/database`: conexão com PostgreSQL.
- `POST /database/migrations/apply`: aplica migrações pendentes.
- `GET /database/migrations`: lista migrações aplicadas.
- `POST /test-businesses`: cadastra uma empresa fictícia local, exigindo `sourceName`
  e `obtainedAt`. O campo opcional `externalId` identifica o registro na fonte.
  Nome, segmento e localidade são normalizados; reimportações equivalentes
  atualizam o mesmo negócio, e divergências de identidade retornam conflito
  auditável sem criar cópias.
- `POST /businesses/import`: entrada controlada equivalente para o radar; aceita
  apenas `fictitious_dataset` e `manual_validated`, normaliza o tipo da fonte,
  usa `sourceType` + `externalId` quando disponíveis para deduplicar e rejeita
  fontes não revisadas ou registros reais enquanto não houver allowlist.
- `GET /test-businesses`: lista empresas fictícias locais.
- `GET /test-businesses/{id}`: consulta uma empresa fictícia local.
- `GET /website-presence`: lista o estado mais recente da presença digital de
  cada negócio, incluindo URL, origem, resposta HTTP, nota técnica, condição
  mobile, critérios avaliados, evidências e falha.
- `POST /businesses/{id}/website-checks`: verifica a URL informada no payload ou
  reutiliza a URL importada. A checagem limita tempo, redirecionamentos e HTML a
  256 KiB, além de bloquear destinos locais, privados ou reservados.
- `POST /businesses/{id}/qualification`: avalia uma empresa fictícia e persiste
  pontuação, evidências, decisão e auditoria. A regra
  `lead-qualification-v2` incorpora a última presença verificada, condição
  mobile e problemas técnicos persistidos antes de calcular a nota.
- `POST /businesses/{id}/qualification/review`: aprova, recusa ou adia a
  qualificação mais recente, exigindo motivo e registrando auditoria.
- `GET /leads/qualification`: lista a avaliação persistida mais recente de cada empresa.
- `GET /preview-queue`: lista somente avaliações com decisão humana `approved` persistida.
- A fila de preview considera somente uma decisão `approved` persistida; flags
  de confirmação recebidas durante a avaliação não substituem a revisão humana.
- `POST /leads/qualification/evaluate`: simula uma avaliação sem persistir dados.
- `POST /businesses/{id}/previews`: gera ou devolve o preview privado ativo da
  empresa, somente após decisão humana `approved`.
- `GET /previews/{token}`: entrega o conteúdo provisório enquanto o token estiver
  ativo e dentro da validade.

As rotas de automação `POST /test-businesses`, `POST /businesses/import` e
`POST /businesses/{id}/qualification` exigem o header
`X-VitrineFlow-Automation-Key`, configurado por
`VITRINEFLOW_AUTOMATION_API_KEY` no `.env`. A chave não deve ser gravada no
workflow nem versionada.

O endpoint de cadastro aceita somente registros fictícios e não recebe telefone, e-mail pessoal, CPF, quadro societário ou qualquer dado real de contato.

Exemplo de verificação manual:

```bash
curl -X POST http://localhost:8080/businesses/ID_DO_NEGOCIO/website-checks \
  -H "Content-Type: application/json" \
  -d '{"websiteUrl":"https://example.com"}'
```

Os estados de presença persistidos são `pending`, `verified`, `failed` e
`unavailable`. O diagnóstico usa `good`, `needs_attention`, `critical` ou
`not_checked`, com nota de 0 a 100; o mobile usa `ready`, `needs_attention` ou
`not_checked`. Falhas de validação, DNS, timeout, conexão, HTTP e segurança
incluem código e mensagem compreensíveis. Apenas respostas HTML públicas 2xx
são analisadas, sem executar scripts, seguir links ou baixar recursos da página.
