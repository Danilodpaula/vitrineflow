# Fechamento das tarefas e pendências até 13 de agosto de 2026

Esta consolidação cobre todas as tarefas abertas do folder ClickUp
`VitrineFlow — MVP 30 Dias` com vencimento até 13 de agosto de 2026. O aceite
foi executado somente com fixtures fictícias e serviços locais. Nenhum e-mail,
WhatsApp, site público, cobrança ou contato com prospect foi realizado.

## Resultado por tarefa

| Tarefa | Vencimento | Resultado entregue | Evidência principal |
| --- | --- | --- | --- |
| Revisar Sprint 3 e preparar piloto comercial | 10/08 | revisão de prontidão, gates humanos, preview privado, checklist e dependências externas documentados | `docs/sprint-3-review.md` e `docs/commercial-pilot.md` |
| Integrar enriquecimento confiável | 12/08 | ETL CNPJ isolado, manifesto verificável, proveniência, allowlist, quarentena de legado, idempotência, Google Places mínimo e composição fail-closed | `docs/automated-enrichment.md`, migrations 014/016/017 e `infrastructure/cnpj-etl` |
| Implementar pipeline comercial e status do lead | 11/08 | estados e histórico append-only, gates humanos, estados terminais, respostas, painel e retenção | migration 015/018, `backend/CommercialOperations.cs` e painel de Relacionamento |
| Criar templates de e-mail e proposta | 12/08 | templates versionados e revisáveis, renderização sem envio, variáveis estritas, opt-out e link privado somente quando aprovado | catálogo comercial v2 e testes de política comercial |
| Definir opt-in e abordagem por e-mail/WhatsApp | 13/08 | consentimento por canal/categoria, origem, evidência, data, revogação, proibição de WhatsApp frio e um follow-up entre 7 e 10 dias | ledger no painel, API de consentimentos e validação funcional fictícia |
| Registrar respostas, opt-out e auditoria | 13/08 | respostas positivas/negativas/sem resposta/opt-out, supressão global imediata, bloqueio transversal e trilha auditável | API, banco e painel validados com negócio fictício |

## Aceite executado

- backend formatado e com **320/320 testes** aprovados em Release;
- ETL CNPJ formatado e com **34/34 testes** aprovados;
- painel React compilado para produção;
- templates de sites com **25 testes aprovados e 3 ignorados por não se
  aplicarem**, Lighthouse de acessibilidade 96 e demais métricas avaliadas em
  100 no cenário local;
- auditoria de dependências npm e NuGet sem vulnerabilidades reportadas;
- dois workflows GitHub Actions aprovados pelo `actionlint`;
- Compose local e de homologação validados; backend, painel, preview, n8n e
  PostgreSQL executados localmente com saúde positiva;
- cadeia de migrations 001–018 e atualização sobre dados existentes validadas
  em PostgreSQL 17;
- validação visual em 780 px e 1440 px sem overflow horizontal, sem alvos
  interativos visíveis abaixo de 44 px e sem erros no console;
- concessão e revogação de consentimento sintético confirmadas no histórico;
- opt-out sintético confirmado no status do negócio, resposta, lista de
  supressão e painel;
- reexecução do enriquecimento confirmou omissões seguras e nenhuma chamada ao
  Google quando a integração está desativada.

## Dependências externas remanescentes

O código e o aceite local estão concluídos. Permanecem como habilitação
operacional, e não como implementação pendente:

1. fornecer snapshot oficial do CNPJ, manifesto e chave dedicada de importação;
2. revisar contratos e fornecer credenciais de provedores reais, inclusive
   Google Places, antes de habilitar `REAL_SOURCES_ENABLED`;
3. provisionar servidor, DNS e segredos exclusivos de homologação;
4. selecionar prospects reais e obter aprovação humana antes do primeiro
   contato do piloto;
5. habilitar proteções adicionais do repositório quando o plano do GitHub as
   disponibilizar.

Enquanto esses itens não forem fornecidos, as integrações reais permanecem
desativadas e falham fechadas. O Compose local também deixa a importação CNPJ
indisponível quando `VITRINEFLOW_CNPJ_IMPORT_API_KEY` não está configurada.
