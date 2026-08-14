# Enriquecimento confiável de previews

O pipeline de enriquecimento transforma evidências permitidas em um rascunho
estruturado antes de compor uma nova versão privada do preview. Ele não raspa
provedores, não publica sites e não converte candidatos incertos em fatos.

## Fluxo

1. o backend reúne a identidade armazenada de uma importação oficial ou fixture local validada;
2. registra o último website alcançável como `observed_website`, sem tratá-lo como prova de site oficial;
3. opcionalmente consulta a Places API oficial para comparar identidade;
4. valida cada campo contra a allowlist da fonte;
5. persiste evidência, data, extrator, confiança, atribuição/licença e autorização aplicável;
6. resolve convergências e conflitos por campo;
7. cria afirmações somente com confiança alta ou média e sem conflito;
8. compõe uma nova versão do preview somente quando nome e segmento estão confirmados e não existe conflito;
9. mantém a nova versão em `ready`, ainda sujeita à revisão humana já existente.

Uma recomposição revoga o acesso à versão anterior por `superseded`. Repetir a
mesma operação com a mesma chave de idempotência e a mesma opção
`includeGooglePlaces` reutiliza o run e a mesma versão. A opção do provedor faz
parte da identidade idempotente; mudar essa opção com uma chave já usada retorna
conflito antes de qualquer chamada externa.

## Fontes e campos

| Fonte | Campos aceitos | Requisitos adicionais |
| --- | --- | --- |
| Dados Abertos do CNPJ | identidade, segmento, localidade e situação | URL mensal oficial e data de obtenção |
| fixture validada (`validated_fixture`) | identidade, segmento e localidade | somente importação fictícia marcada explicitamente como `manual_validated`; não fabrica autorização do cliente |
| site observado (`observed_website`) | website | URL HTTP(S) efetivamente alcançada, sempre com confiança baixa; disponibilidade não prova propriedade nem oficialidade |
| site oficial (`official_website`) | identidade, website, descrição, serviços, horários e tagline | evidência explícita com URL HTTP(S) pública; nunca é inferida só por uma resposta HTTP bem-sucedida |
| OpenStreetMap | identidade e localidade | URL canônica de elemento, atribuição e licença ODbL |
| conteúdo autorizado | identidade, serviços e conteúdo licenciado | referência e data da autorização; assets/reviews exigem licença |
| Google Places | `google_place_match` | somente Place ID e metadados escalares de correspondência; `sourceReference` deve ser o mesmo Place ID e a atribuição deve ser exatamente `Google Maps` |

CPF real ou apenas semelhante, sócios/QSA, credenciais, e-mail, telefone e
WhatsApp são recusados na API e também por constraints do banco. A projeção e a
leitura pública do preview repetem essa validação para falhar fechado inclusive
com registros legados. Fotos, logo, textos, avaliações e depoimentos só são
aceitos como conteúdo autorizado e licenciado. O pipeline automático não coleta
essas categorias.

Campos enriquecidos não afirmados nunca recaem para o cadastro bruto. Cidade e
estado ausentes ou bloqueados aparecem como `A confirmar`; um run com identidade
conflitante bloqueia a criação do preview em vez de acionar o fluxo legado.
A migração de endurecimento preserva evidências automáticas antigas, mas coloca
fontes locais sem validação explícita em `legacy_unverified`, remove suas
afirmações e torna previews dependentes delas indisponíveis.

## Confiança e conflitos

- `high`: evidência primária forte ou valor corroborado;
- `medium`: pode virar afirmação quando não há conflito;
- `low`: fica registrado como candidato e é omitido do preview;
- `blocked`: conflito ou dado que não pode ser afirmado.

Duas fontes médias independentes e concordantes elevam a resolução. Valores
divergentes bloqueiam o campo e a composição automática; a decisão e todas as
proveniências continuam visíveis no painel.

## Endpoints

- `GET /enrichment-runs`: última execução por negócio;
- `GET /enrichment-runs/{runId}`: execução completa com evidências e proveniência;
- `GET /businesses/{businessId}/enrichment/latest`: última execução do negócio;
- `POST /businesses/{businessId}/enrichment/automatic`: cruza as fontes armazenadas e recompõe o preview elegível;
- `POST /businesses/{businessId}/enrichment-runs`: recebe evidências explicitamente permitidas para integrações revisadas.

Exemplo de execução automática no painel/API:

```json
{
  "idempotencyKey": "snapshot-2026-08-13-negocio-123",
  "includeGooglePlaces": true
}
```

Google Places desabilitado ou temporariamente indisponível não autoriza
inventar dados: o pipeline continua somente com fontes armazenadas e informa o
aviso. Negócios bloqueados são barrados antes da chamada; falhas HTTP, timeout e
respostas inválidas do provedor também mantêm o fluxo fechado sobre as fontes
armazenadas. Se nenhuma fonte confiável existir, falha fechado.

## Evidência visual e aceite

No painel, abra **Fontes → Enriquecimento e proveniência**. Cada negócio mostra:

- total de afirmações permitidas, omissões e conflitos;
- confiança e decisão por campo;
- fonte e data de cada evidência;
- se a composição automática é segura;
- a ação explícita para executar novamente.

Depois de uma composição segura, a página **Oportunidades** identifica a versão
como enriquecida. Abra o preview, confirme visualmente os serviços e os avisos,
e aprove ou revogue a versão; enriquecimento nunca substitui essa revisão.
