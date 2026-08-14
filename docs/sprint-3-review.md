# Revisão da Sprint 3 e prontidão para o piloto comercial

Revisão executada em **13 de agosto de 2026**, cobrindo o produto, a operação
local e as pendências conhecidas até essa data.

## Resultado da revisão

| Critério | Resultado | Evidência |
| --- | --- | --- |
| Qualificação com decisão humana | Atendido | a decisão mais recente é persistida e controla a fila de preview |
| Preview privado e temporário | Atendido | token aleatório persistido, expiração máxima de 30 dias, `noindex` e formulário desativado |
| Aprovação do preview | Atendido | somente uma revisão explícita libera o preview; rejeição revoga o token |
| Proteção contra publicação acidental | Atendido | não existe rota de publicação e o frontend de preview responde somente por token |
| Bloqueio e retenção | Atendido | bloqueio revoga previews, interrompe novas ações e mantém supressão mínima |
| Qualidade automatizada | Atendido | backend, painel, preview, acessibilidade, Lighthouse e imagens Docker possuem gates automatizados |
| Fontes reais | Preparado, desativado | integrações falham fechadas e dependem de habilitação e credenciais operacionais |
| Homologação pública | Bloqueado externamente | depende de servidor, DNS e segredos exclusivos; nenhum serviço foi exposto para contornar isso |

Não há envio automático de mensagens, publicação de site ou cobrança. O painel
registra decisões e eventos operacionais; qualquer ação externa continua sob
controle humano.

## Checklist antes do primeiro contato do piloto

1. confirmar a origem permitida e a data de obtenção do negócio;
2. revisar identidade, domínio e canal comercial público;
3. revisar a qualificação e aprovar explicitamente o gate `contact`;
4. gerar o preview, conferir conteúdo, responsividade e links, e aprová-lo;
5. revisar o texto comercial renderizado e o link privado aprovado;
6. conferir a lista de supressão imediatamente antes do registro da abordagem;
7. enviar manualmente um e-mail personalizado;
8. registrar canal, data, origem, responsável e resultado no VitrineFlow;
9. não iniciar conversa fria no WhatsApp; usar o canal somente após opt-in válido ou iniciativa do prospect;
10. no máximo, fazer um acompanhamento entre 7 e 10 dias depois.

## Pendências priorizadas da Sprint 4

### Entregues no código

- enriquecimento rastreável e idempotente antes da composição do preview;
- ETL controlado dos Dados Abertos do CNPJ;
- templates de preview para climatização, elétrica e oficina;
- pipeline comercial com histórico append-only;
- consentimento por canal e categoria, respostas, opt-out global e auditoria;
- templates comerciais revisáveis, sem disparo automático;
- verificações de dependências e segredos no CI.

### Dependências externas

- fornecer credenciais reais somente após revisão contratual e operacional dos provedores;
- provisionar servidor de homologação, apontar DNS e gerar segredos exclusivos;
- executar o piloto com empresas reais somente após a conferência humana de fonte, identidade e canal;
- habilitar proteção de branch e recursos nativos adicionais de segurança quando o plano do repositório permitir.

As dependências externas não impedem o desenvolvimento e os testes locais, mas
impedem afirmar que uma integração real, a homologação pública ou o piloto com
prospects foram executados.
