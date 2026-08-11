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
  fontes não revisadas ou registros reais. Proveniência CNPJ só é aceita pela
  rota dedicada.
- `GET /sources/status`: informa readiness das integrações reais sem expor
  chaves, protegido pela sessão administrativa.
- `POST /sources/cnpj/import`: recebe um único registro ativo previamente
  filtrado do snapshot mensal da Receita Federal, valida CNPJ numérico ou
  alfanumérico e a URL oficial, e exige a chave da automação. É a única rota que
  persiste uma empresa real.
- `POST /sources/openstreetmap/search`: consulta humana, identificada, limitada
  e cacheada do Nominatim; devolve até cinco candidatos com atribuição ODbL e
  não persiste associações.
- `POST /sources/licensed-search/domains`: usa a Brave Search API configurada,
  devolve domínios transitórios sem snippets e exige confirmação humana.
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
  pronto ou aprovado e dentro da validade. A resposta usa `noindex` e
  `Cache-Control: no-store`; links inválidos retornam uma mensagem segura sem
  revelar se existe um negócio associado.
- `POST /previews/{id}/review`: aprova um preview pronto ou o recusa, revogando
  imediatamente o token. A decisão exige motivo, autenticação administrativa e
  fica registrada na auditoria.
- O painel apresenta os estados `draft`, `ready`, `approved`, `rejected` e o
  estado derivado `expired`. Versões antigas permanecem como `superseded` para
  preservar o histórico sem manter o acesso público.
- `GET /contact-operations`: lista negócios fictícios, até 20 interações recentes
  por negócio e a lista de supressão operacional.
- `POST /businesses/{id}/contacts`: registra uma interação manual auditada sem
  enviar mensagens. Contatos de saída por WhatsApp exigem `whatsAppOptIn=true`;
  recusas devem usar a rota de bloqueio. Abordagens, acompanhamentos e reuniões
  exigem aprovação humana de contato persistida antes de `occurredAt`.
- `POST /businesses/{id}/block`: exige motivo, bloqueia novas interações,
  qualificação e diagnóstico, remove o negócio das filas, revoga previews ativos
  e grava um hash de supressão para impedir reimportação.
- `GET /human-decisions`: lista o histórico recente de decisões para primeiro
  contato, proposta, publicação e cobrança por negócio.
- `POST /businesses/{id}/human-decisions/{actionType}`: persiste de forma
  append-only uma decisão `approved`, `rejected` ou `deferred`, sempre com
  motivo, autor, data e auditoria.
- `GET /businesses/{id}/action-gates/{actionType}`: informa se a decisão mais
  recente autoriza a ação. Integrações futuras de proposta, publicação e
  cobrança devem consultar o mesmo gate antes de qualquer efeito externo.
- `POST /data-retention/run`: executa imediatamente a mesma política de retenção
  usada pelo worker automático; exige `X-VitrineFlow-Automation-Key`.

## Retenção automática

O backend executa a política de `docs/data-governance.md` ao iniciar e repete a
limpeza a cada 24 horas por padrão. Uma trava transacional impede duas execuções
simultâneas. A limpeza ocorre em lotes e remove também as auditorias detalhadas
associadas aos registros excluídos, mantendo apenas um log agregado da execução.
Em recusas, um hash SHA-256 da identidade normalizada substitui os detalhes e
permanece na lista de bloqueio para impedir uma nova abordagem.

As janelas padrão são:

- importado sem pontuação: 30 dias desde a última atualização;
- qualificado sem contato: 90 dias desde a última pontuação ou revisão;
- contato sem resposta: 90 dias desde o último contato;
- oportunidade interessada: 180 dias desde o último contato;
- recusa ou bloqueio: dados detalhados por até 30 dias;
- preview privado: remoção no primeiro ciclo após `expires_at`, limitado a 30
  dias na criação; o acesso é bloqueado imediatamente no vencimento.

Os estados de contato reconhecidos são `attempted`, `sent`, `delivered`,
`follow_up_sent`, `no_response`, `interested`, `opportunity`,
`opportunity_interested`, `refused`, `opted_out` e `do_not_contact`. Estados
desconhecidos não são excluídos automaticamente.

Negócios bloqueados continuam visíveis no histórico administrativo, mas não
podem receber novos registros de contato nem avançar nos fluxos operacionais.
Estas rotas apenas registram decisões locais; nenhum provedor de comunicação é
acionado por elas.

Uma aprovação nunca autoriza ações retroativas. A decisão mais recente governa
o gate: uma recusa ou um adiamento posterior interrompe imediatamente novas
ações, sem apagar o histórico anterior.

Configure o intervalo, o lote e as janelas pelas variáveis `RETENTION_*` do
`.env.example`. `RETENTION_ENABLED=false` desativa somente o worker; a rota
manual continua disponível. A propagação para backups deve respeitar
`RETENTION_BACKUP_PROPAGATION_DAYS` na política da infraestrutura de backup,
pois o backend não apaga snapshots externos diretamente.

As rotas de automação `POST /test-businesses`, `POST /businesses/import` e
`POST /businesses/{id}/qualification` exigem o header
`X-VitrineFlow-Automation-Key`, configurado por
`VITRINEFLOW_AUTOMATION_API_KEY` no `.env`. A chave não deve ser gravada no
workflow nem versionada.

Os endpoints genéricos de cadastro aceitam somente registros fictícios. O
adapter do CNPJ não recebe telefone, e-mail pessoal, CPF ou quadro societário;
OpenStreetMap e busca não persistem suas respostas. Consulte
[`docs/real-sources.md`](../docs/real-sources.md).

## Configuração de homologação

No ambiente `Staging`, o backend aceita segredos pelo provider key-per-file em
`/run/secrets`. A senha do banco é combinada com host, porta, banco e usuário
não secretos sem criar uma connection string sensível no ambiente do container.
O processo falha na inicialização se HTTPS, forwarded headers, senha
administrativa, senha do banco ou chave de automação estiverem ausentes, fracos
ou repetidos. Cookies administrativos passam a exigir `Secure` e o Swagger fica
disponível somente em `Development`.

O perfil, preflight e procedimentos de backup/restore estão em
[`docs/homologation.md`](../docs/homologation.md).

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
