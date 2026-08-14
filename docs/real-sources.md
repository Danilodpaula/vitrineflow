# Operação de fontes reais

As integrações reais do VitrineFlow são opt-in e falham fechadas. O backend não
consulta nem importa dados reais enquanto `REAL_SOURCES_ENABLED=false`.

## Fronteiras

| Fonte | Uso permitido | Persistência |
| --- | --- | --- |
| Dados Abertos do CNPJ | fonte primária de empresas ativas, após filtro em ETL controlado | somente os campos mínimos do contrato de importação |
| OpenStreetMap | complemento pontual de localização, iniciado por uma pessoa | resposta em cache de memória por 24 horas; nenhuma associação automática |
| Brave Search API | descoberta licenciada de domínios prováveis | resposta transitória sem snippets; nenhuma associação automática |
| Google Places API (New) | comparação pontual de identidade, quando contratada e habilitada | somente Place ID, confiança da correspondência e metadados da consulta; conteúdo retornado permanece transitório |

Sites oficiais e canais comerciais continuam sendo usados apenas para
confirmação humana. Google Maps não é uma fonte de importação e não pode ser
raspado; a única integração aceita é a API oficial, com os campos mínimos
definidos por `X-Goog-FieldMask`.

## Configuração

No `.env`, depois da revisão operacional:

```env
REAL_SOURCES_ENABLED=true
REAL_SOURCES_CONTACT_EMAIL=operador@example.com
OPENSTREETMAP_ENDPOINT=https://nominatim.openstreetmap.org/search
VITRINEFLOW_CNPJ_IMPORT_API_KEY=chave-exclusiva-do-etl-guardada-fora-do-git

SEARCH_PROVIDER=brave
SEARCH_PROVIDER_ENDPOINT=https://api.search.brave.com/res/v1/web/search
SEARCH_PROVIDER_API_KEY=chave-guardada-fora-do-git

GOOGLE_PLACES_ENABLED=true
GOOGLE_PLACES_API_KEY=chave-guardada-fora-do-git
```

O e-mail identifica o operador no `User-Agent` enviado ao Nominatim, conforme a
[política oficial de uso](https://operations.osmfoundation.org/policies/nominatim/).
A chave da busca é enviada somente do backend no header exigido pela
[Brave Search API](https://api-dashboard.search.brave.com/documentation/guides/authentication).
Confirme que o plano contratado permite o uso pretendido; resultados da busca
não são armazenados pelo VitrineFlow.

A integração do Google usa a
[Places API (New)](https://developers.google.com/maps/documentation/places/web-service/choose-fields)
com máscara explícita de campos. Os resultados apresentados no painel são
transitórios. O VitrineFlow pode guardar o
[Place ID](https://developers.google.com/maps/documentation/places/web-service/place-id),
a confiança calculada e a data da comparação para auditoria, mas não mantém
endereço, avaliações, fotos, telefone ou conteúdo do provedor. Antes de
habilitar, confirme também os
[termos específicos do Google Maps Platform](https://cloud.google.com/maps-platform/terms/maps-service-terms).

Após alterar o ambiente:

```powershell
docker compose config --quiet
docker compose up -d --force-recreate backend
```

`GET /sources/status`, acessível com a sessão administrativa, informa apenas
se cada integração está pronta e nunca devolve credenciais.

## Dados Abertos do CNPJ

O backend não baixa o snapshot completo. O repositório oficial publica arquivos
mensais de grande volume em
[arquivos.receitafederal.gov.br](https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/),
com leiaute documentado nos
[metadados da Receita Federal](https://www.gov.br/receitafederal/dados/cnpj-metadados.pdf).
Desde julho de 2026, novas inscrições podem usar as 12 primeiras posições
alfanuméricas e dois dígitos verificadores numéricos; os CNPJs numéricos
anteriores continuam válidos. O adapter aceita ambos os formatos e aplica o
[cálculo oficial do dígito verificador](https://www.gov.br/receitafederal/pt-br/centrais-de-conteudo/publicacoes/documentos-tecnicos/cnpj).

O ETL deve:

1. selecionar explicitamente um diretório mensal oficial;
2. usar apenas `Empresas`, `Estabelecimentos`, `Cnaes` e `Municipios`;
3. descartar integralmente arquivos de sócios e qualquer CPF ou quadro societário;
4. manter somente estabelecimentos com situação cadastral `02` (ativa);
5. filtrar previamente o município e os CNAEs aprovados para o radar;
6. enviar um registro por vez para `POST /sources/cnpj/import`, usando a chave
   separada da automação.

A implementação operacional fica em
[`infrastructure/cnpj-etl`](../infrastructure/cnpj-etl). Antes de qualquer
importação, execute o dry-run documentado ali com uma competência local já
baixada, manifesto de aquisição com conjunto explícito/SHA-256 e allowlists
revisadas. O processo possui checkpoint sem CNPJ em claro, limite de lote,
retry controlado e CI próprio.

Exemplo sintético do contrato, sem representar uma empresa real:

```json
{
  "cnpj": "12.ABC.345/01DE-35",
  "legalName": "EMPRESA SINTÉTICA LTDA",
  "tradeName": "Empresa sintética",
  "primaryCnaeCode": "4321500",
  "primaryCnaeDescription": "Instalação e manutenção elétrica",
  "city": "Manaus",
  "state": "AM",
  "registrationStatusCode": "02",
  "obtainedAt": "2026-01-11",
  "sourceUrl": "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-01/"
}
```

A rota normaliza letras para maiúsculas e valida as 14 posições e os dígitos
verificadores do CNPJ, além de situação ativa, data, host HTTPS e caminho do
snapshot mensal. O endpoint genérico `/businesses/import` não pode declarar
origem CNPJ; somente a rota dedicada recebe essa proveniência.

## OpenStreetMap

A consulta é manual, limitada a uma por segundo, restrita ao Brasil e usa no
máximo cinco resultados. O backend envia identificação do aplicativo, mantém
cache e sempre devolve a atribuição `© OpenStreetMap contributors` e o link da
licença ODbL. Varredura sistemática, autocomplete, coleta de todos os negócios
de uma área e jobs recorrentes são proibidos pela política do Nominatim.

Use `POST /sources/openstreetmap/search` pelo painel. O resultado serve apenas
como evidência para confirmação humana e não cria nem altera um negócio.

## Busca licenciada de domínio

Use `POST /sources/licensed-search/domains` pelo painel. O adapter aceita somente
o endpoint HTTPS exato da Brave, limita a dez consultas por minuto e devolve até
cinco domínios únicos. Snippets não são retornados nem persistidos. A pessoa
operadora deve abrir o candidato, confirmar que é o canal oficial e então usar
a checagem de website já protegida do VitrineFlow.

## Google Places

Use `POST /sources/google-places/match` pelo painel. A consulta requer nome,
cidade e UF, solicita apenas Place ID, nome, endereço formatado, website, link
do Google Maps e situação do negócio, e limita a resposta. Esses campos ficam
em memória somente durante a conferência. O endpoint devolve uma confiança de
identidade calculada; confiança baixa nunca confirma um fato automaticamente.

O Place ID e a avaliação da correspondência podem ser incluídos na proveniência
do enriquecimento. O restante da resposta não entra no banco, no preview nem em
exportações. Fotos, avaliações e textos do Google não são reutilizados.

## Auditoria e desligamento

- A importação CNPJ usa `sourceType=cnpj_open_data`, CNPJ como identificador
  externo, confiança `official_open_data` e URL do snapshot.
- OpenStreetMap, busca e Google Places usam `openstreetmap`, `licensed_search` e
  `google_places` nas respostas; somente os metadados mínimos de correspondência
  do Google podem compor a auditoria de enriquecimento.
- Para interromper todas as integrações, volte `REAL_SOURCES_ENABLED=false` e
  recrie o backend. Dados já importados continuam sujeitos a bloqueio e retenção.
