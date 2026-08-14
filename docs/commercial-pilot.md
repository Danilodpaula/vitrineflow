# Operação do piloto comercial

Este runbook descreve um processo de baixo volume, revisado por pessoa e sem
disparo automático. Ele vale para e-mail, convite opcional ao WhatsApp,
respostas, proposta e opt-out.

## Estados do pipeline

O estado inicial é `approved`, depois que o negócio e o primeiro contato foram
aprovados. Os demais estados são `contacted`, `interested`, `refused`,
`no_response`, `removed` e `converted`. Toda transição mantém o histórico com
data, responsável e justificativa; o estado atual nunca apaga eventos antigos.

`refused` fecha o pipeline comercial e impede novas abordagens nesse fluxo, mas
não equivale a opt-out e não cria supressão global. Somente o opt-out move para
`removed` e aplica o bloqueio global de contato. `converted` representa uma
decisão comercial humana, não um pagamento inferido.

## Sequência permitida

1. concluir a revisão humana de qualificação, preview e contato;
2. conferir se o negócio não está bloqueado nem na lista de supressão;
3. revisar um template comercial aprovado e renderizá-lo com dados confirmados;
4. incluir link de preview somente se a versão estiver aprovada e vigente;
5. enviar manualmente um e-mail personalizado e registrar o evento;
6. registrar a resposta recebida e atualizar o pipeline;
7. se não houver resposta, permitir no máximo um acompanhamento entre 7 e 10 dias;
8. usar WhatsApp somente quando existir consentimento válido para o canal e a categoria, ou quando a conversa tiver sido iniciada pelo prospect;
9. diante de recusa, fechar o pipeline; diante de opt-out, aplicar o bloqueio global antes de qualquer outra operação.

O sistema compõe e audita; ele não envia e-mail nem mensagem de WhatsApp.

## Consentimento

Cada concessão registra negócio, canal, origem, data, categorias autorizadas,
responsável e evidência resumida. A validação considera a categoria da ação na
data em que ela ocorreu, não apenas o estado atual.

Uma iniciativa recebida do prospect pode autorizar a resposta no mesmo canal e
categoria quando registrada como tal. Isso não se transforma em autorização
genérica para campanhas futuras. Revogação e opt-out têm precedência sobre uma
concessão anterior.

## Conteúdo dos templates

Os templates de e-mail e proposta devem:

- identificar o VitrineFlow e explicar o motivo do contato;
- usar somente fatos confirmados ou linguagem explicitamente provisória;
- oferecer recusa e remoção simples;
- evitar promessa de resultado, prazo ou integração ainda indisponível;
- incluir preview apenas quando a versão estiver aprovada;
- passar por uma revisão registrada antes da renderização operacional.

Variáveis ausentes não são completadas por inferência. A renderização falha e
exige correção humana.

## Tratamento de respostas

| Resposta | Efeito esperado |
| --- | --- |
| positiva | registra interesse e move para `interested` |
| negativa | registra recusa, move para `refused` e fecha o pipeline, sem criar opt-out global |
| sem resposta | move para `no_response`, respeitando o limite de acompanhamento |
| opt-out | move para `removed` e bloqueia e-mail e WhatsApp globalmente |

Todos os eventos registram canal, data, origem, ator e resumo. Erros de gate,
consentimento ou supressão devem permanecer visíveis no painel; nunca devem ser
convertidos silenciosamente em sucesso.

## Aceite antes de usar dados reais

- fontes e licenças revisadas;
- domínio e canal comercial confirmados por pessoa;
- preview aprovado e vigente;
- texto comercial revisado;
- consentimento e lista de supressão conferidos;
- credenciais armazenadas fora do Git;
- responsável e plano de resposta definidos.
