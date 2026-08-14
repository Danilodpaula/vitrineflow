# Admin Web

Painel interno do VitrineFlow, desenvolvido com React, TypeScript e Vite.

## Arquitetura

O frontend é organizado por features:

- `src/app`: composição da aplicação e providers;
- `src/features/auth`: sessão e acesso administrativo;
- `src/features/dashboard`: shell persistente, contexto de dados e visão geral;
- `src/features/contact-operations`: pipeline, templates, histórico, consentimento e bloqueios;
- `src/features/human-decisions`: gates de aprovação;
- `src/features/qualification`: leitura e revisão de oportunidades;
- `src/features/sources`: descoberta por fontes permitidas, enriquecimento e proveniência;
- `src/features/website-presence`: checagem e diagnóstico técnico;
- `src/shared`: API e elementos reutilizáveis sem regra de negócio.

`src/main.tsx` apenas inicializa React. Cores e fundamentos visuais são definidos
em `src/earth-tokens.css`; o shell técnico do dashboard fica junto da feature em
`src/features/dashboard/dashboard.css`. A especificação canônica está em
`../design.md`.

As áreas funcionais possuem páginas e URLs próprias: `/overview`, `/sources`,
`/approvals`, `/relationships`, `/presence` e `/opportunities`. A sessão, o
cliente de API e os dados operacionais ficam acima das rotas para não serem
reinicializados durante a navegação. O Nginx entrega `index.html` como fallback
em acessos diretos.

## Usuário

Uso exclusivo do Danilo durante o MVP. Não haverá cadastro público, planos ou múltiplos perfis.

## Áreas disponíveis

- resumo do funil;
- oportunidades qualificadas;
- detalhes do negócio e fontes;
- diagnóstico mobile e técnico;
- pontuação e justificativas;
- central de aprovações;
- previews privados;
- histórico de contato;
- lista de bloqueio;

## Regras de interface

- Mobile-first, mesmo sendo um painel interno.
- Evidências sempre visíveis ao lado das pontuações.
- Diagnósticos de website mostram nota, classificação textual, estado mobile e
  justificativa por critério, sem depender somente de cor.
- Ações críticas com confirmação.
- Aprovar, recusar e adiar devem registrar usuário, data e motivo.
- O painel executa essas três decisões pela API, exige motivo e atualiza a fila
  de preview após o registro auditado.
- O controle de preview mostra rascunho, pronto, aprovado, recusado e expirado,
  exige motivo para aprovar ou recusar e revoga o link imediatamente após uma
  recusa. Versões substituídas permanecem identificadas no histórico.
- O painel lista pipeline e histórico de relacionamento, registra interações
  manuais sem enviar mensagens e exige consentimento persistido por origem,
  data e categoria antes de um WhatsApp de saída.
- Enriquecimentos exibem confiança, conflitos e proveniência por campo. Baixa
  confiança nunca aparece como fato e uma versão recomposta volta para revisão.
- Templates comerciais são versionados, aprovados/rejeitados e renderizados
  como prévia de texto; o navegador não possui integração de envio.
- O painel mantém gates independentes para primeiro contato, proposta,
  publicação e cobrança. Cada aprovação, recusa ou adiamento exige motivo e
  confirmação, preserva o histórico e substitui somente o estado operacional
  mais recente.
- Abordagem, acompanhamento e reunião ficam desabilitados enquanto o gate de
  contato não estiver aprovado; contatos recebidos e notas continuam
  registráveis sem criar aprovações retroativas.
- O bloqueio operacional exige motivo e confirmação, revoga previews ativos e
  impede novas etapas para o negócio; a lista de supressão permanece visível
  com identificadores irreversíveis.
- Nenhum segredo será exposto ao navegador.
- Links enviados pelo WhatsApp futuro terão expiração e exigirão autenticação.
