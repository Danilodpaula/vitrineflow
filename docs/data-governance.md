# Governança de dados do VitrineFlow

## Fontes permitidas

- Dados Abertos do CNPJ como fonte principal.
- OpenStreetMap como complemento, respeitando licença e atribuição.
- API de busca licenciada para descoberta de domínio.
- Sites e canais oficiais para confirmação humana.
- Google Maps apenas para consulta visual pontual, sem scraping, exportação ou formação da base.

As três integrações implementadas permanecem desativadas por padrão. A operação,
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

Antes de excluir os detalhes de uma recusa, o backend reduz a identidade
normalizada a um hash SHA-256 sem reversão, preservado apenas para impedir nova
importação e abordagem.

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
o identificador irreversível necessário para a supressão.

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
de proposta, publicação ou cobrança.

## Abordagem comercial

- primeiro contato frio: e-mail personalizado e de baixo volume;
- no máximo um acompanhamento entre 7 e 10 dias;
- WhatsApp ao prospect somente após opt-in ou conversa iniciada por ele;
- toda mensagem deve permitir recusa e remoção simples.
