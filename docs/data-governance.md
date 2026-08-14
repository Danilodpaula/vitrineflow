# Governança de dados do VitrineFlow

## Fontes permitidas

- Dados Abertos do CNPJ como fonte principal.
- OpenStreetMap como complemento, respeitando licença e atribuição.
- API de busca licenciada para descoberta de domínio.
- Sites e canais oficiais para confirmação humana.
- Places API oficial apenas para correspondência pontual de identidade, sem
  scraping, exportação ou formação da base; somente Place ID e metadados mínimos
  do match podem ser persistidos.

As integrações reais permanecem desativadas por padrão. A operação,
os limites de cada provedor e o contrato mínimo do ETL estão documentados em
[`real-sources.md`](real-sources.md). OpenStreetMap e busca licenciada produzem
somente candidatos transitórios; apenas o endpoint dedicado do CNPJ cria ou
atualiza empresas reais, depois de filtrar situação ativa e campos proibidos.

## Dados mínimos

- identificação empresarial e CNPJ;
- situação cadastral, abertura, CNAEs e porte como sinais auxiliares;
- município, bairro e CEP;
- URLs, status do website e resultados técnicos;
- pontuações e justificativas;
- canais comerciais públicos confirmados;
- fonte, data, nível de confiança e responsável pela verificação;
- histórico de aprovação, contato e bloqueio.

## Dados proibidos

- CPF;
- nomes e quadro societário;
- dados sensíveis;
- endereço residencial identificado como tal;
- telefone pessoal sem uso comercial confirmado;
- crédito, dívidas, patrimônio ou faturamento inventado;
- senhas, tokens e credenciais;
- avaliações copiadas do Google;
- fotos, logos ou textos sem autorização.

## Retenção inicial

- registro importado não analisado: 30 dias;
- lead qualificado não abordado: 90 dias;
- preview privado: 30 dias;
- lead abordado sem resposta: 90 dias após o último contato;
- oportunidade interessada: 180 dias após a última interação;
- dados detalhados de quem recusou: exclusão em até 30 dias;
- backups: propagação da exclusão em até 30 dias.

O backend aplica essas janelas ao iniciar e em ciclos diários, com execução
manual protegida disponível para operação. Registros com estados de contato
desconhecidos são preservados para revisão, evitando exclusões por inferência.
Previews deixam de responder no instante do vencimento e são removidos no ciclo
seguinte. A expiração de snapshots externos continua sendo responsabilidade da
política de backup da infraestrutura.

Antes de excluir os detalhes de um opt-out ou bloqueio, o backend reduz a
identidade a um HMAC-SHA-256 versionado, preservado apenas para impedir nova
importação e abordagem. O digest usa chave exclusiva do backend; quando a fonte
possui identificador estável, como CNPJ, usa `source_type + external_id` para
continuar reconhecendo o negócio mesmo após uma atualização cadastral. Fixtures
sem identificador usam a composição normalizada. A rotina considera a projeção comercial mais recente em
`refused` ou `removed`, além dos registros históricos de contato e bloqueio; as
demais janelas não podem apagar esses negócios sem antes produzir a evidência
mínima de supressão.

## Bloqueio operacional

Quando houver pedido para não receber contato:

1. interromper contatos imediatamente;
2. retirar o lead das filas;
3. excluir dados e análises desnecessários;
4. manter somente identificador mínimo ou hash necessário para impedir uma nova importação e abordagem;
5. revisar anualmente a necessidade desse registro mínimo.

O bloqueio manual é aplicado de forma transacional: o negócio recebe estado
`blocked`, previews ativos são revogados, a interação `do_not_contact` fica
auditada e o hash de supressão impede uma nova importação. Enquanto o bloqueio
estiver ativo, a API recusa novos contatos, diagnósticos, qualificações e
previews. Após a janela de retenção, os detalhes podem ser removidos sem perder
o identificador pseudonimizado necessário para a supressão. A chave não pode
ser girada sem uma migração coordenada dos digests existentes.

Durante a transição, a verificação mantém leitura compatível dos digests legados
`sha256:`. Registros ainda associados a um negócio são migrados de forma
oportunista para `hmac-sha256:v1`; registros já órfãos continuam sendo
consultados no formato legado, pois não existe mais identidade de origem para
recalculá-los. Antes de qualquer contato real com uma identidade oficial que
tenha mudado desde a retenção, o operador deve revisar o arquivo histórico de
supressões; essa exceção não autoriza envio automático.

## Revisão humana

Exigem aprovação humana:

- domínio provável;
- canal comercial;
- pontuação e diagnóstico;
- reutilização de conteúdo;
- geração e aprovação do preview;
- primeiro contato;
- proposta;
- publicação;
- cobrança.

No futuro, essas decisões poderão chegar ao WhatsApp pessoal do administrador com resumo, nota de 0 a 5 e ações de aprovar, recusar ou adiar. Os detalhes completos permanecerão em painel autenticado.

No MVP local, primeiro contato, proposta, publicação e cobrança usam gates
independentes. Cada decisão é append-only e registra ação, resultado, motivo,
autor e data. Somente a decisão mais recente pode autorizar a ação, e a
aprovação precisa ser anterior ao evento. Recusas e adiamentos fecham o gate
sem apagar o histórico. Abordagens, acompanhamentos e reuniões já aplicam essa
verificação diretamente; integrações futuras devem consultar o mesmo gate antes
de proposta, publicação ou cobrança. O pipeline comercial, consentimentos e
respostas são append-only. WhatsApp de saída exige concessão persistida por
canal e categoria; iniciativa recebida do prospect não vira opt-in genérico.

## Abordagem comercial

- primeiro contato frio: e-mail personalizado e de baixo volume;
- no máximo um acompanhamento entre 7 e 10 dias;
- WhatsApp ao prospect somente após opt-in ou conversa iniciada por ele;
- toda mensagem deve permitir recusa e remoção simples.

Templates comerciais são versionados e só podem ser renderizados quando sua
última revisão estiver aprovada. A renderização é uma prévia sem envio externo;
links de preview são derivados no servidor e exigem versão aprovada e vigente.
Opt-out cria bloqueio transversal e tem precedência sobre consentimentos
anteriores. Uma recusa encerra imediatamente o caminho comercial, mas não é
tratada como opt-out global: consentimentos e sua evidência permanecem
append-only até a revogação ou a aplicação da retenção. E-mail inicial e proposta
incluem link de preview privado derivado no servidor somente quando a versão
está aprovada e vigente, além de um convite opcional — nunca presumido — para
continuar por WhatsApp.
