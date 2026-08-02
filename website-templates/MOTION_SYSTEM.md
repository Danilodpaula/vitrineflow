# Sistema de movimento dos templates

Este documento é obrigatório para todos os templates de sites do VitrineFlow.
Movimento deve explicar mudança, origem, destino, interatividade, confirmação,
carregamento ou prioridade. Animação puramente decorativa não é aceita.

## Linguagem

- precisão, estabilidade, suavidade e confiança;
- entradas verticais entre 4 e 12 px e laterais entre 8 e 20 px;
- escalas de entrada entre 0,97 e 0,99, hover até 1,02 e tap entre 0,97 e 0,99;
- saídas mais rápidas que entradas;
- sem bounce, zoom dramático, parallax pesado, cursor customizado, texto digitado,
  loops decorativos ou brilho pulsante;
- animar preferencialmente `opacity` e `transform`, sem `will-change` global;
- revelar conteúdo de landing pages uma vez, sem esconder informação essencial
  quando JavaScript ou movimento estiverem indisponíveis.

## Tokens compartilhados

Templates estáticos devem carregar `/shared/motion.css` e
`/shared/motion.js`. Durações, curvas, distâncias e stagger ficam centralizados
nesses arquivos. Use somente os padrões realmente necessários:

- `data-reveal` para entrada discreta;
- `data-reveal="scale"` para superfícies que ganham contexto espacial;
- `data-motion-group` para grupos com stagger curto;
- `data-motion-interactive` em controles realmente interativos;
- `data-motion-state` em estados de loading, erro e conteúdo.

O runtime usa `IntersectionObserver` uma única vez por elemento, Web Animations
para mudanças de estado e respeita `prefers-reduced-motion`. Não adicionar
timers, loops ou atualizações por frame.

## Templates React futuros

Se um template adotar React, use o gerenciador de pacotes existente e instale
somente o pacote oficial `motion`. Não instalar `framer-motion` em paralelo.

A integração mínima deve conter:

- `LazyMotion` com `domAnimation`, `strict` e componentes `m` de
  `motion/react-m`;
- `MotionConfig reducedMotion="user"` sem remontar a aplicação;
- tokens e variants tipados em uma pasta compartilhada coerente com o projeto;
- `AnimatePresence` apenas onde a saída precisa ser compreendida;
- `domMax`, `layout` e `layoutId` somente quando houver justificativa espacial;
- `useReducedMotion` para exceções que exigirem tratamento específico.

Rotas devem animar no menor limite estável, preservando providers, cabeçalho,
navegação, estado e scroll. Não repetir entradas em refetch, polling, filtros ou
atualizações frequentes. Tabelas e listas devem animar somente inserção,
remoção, expansão ou mudança relevante de status.

## Componentes

- Botões: hover discreto, tap curto, foco visível e feedback não dependente de
  movimento.
- Cards: movimento apenas se forem interativos.
- Modais, drawers e dropdowns: preservar animações nativas boas e nunca duplicar
  transições.
- Accordions: expansão suave, sem distorcer texto.
- Formulários: movimento somente em feedback, campos condicionais e estados de
  envio; mensagens e ARIA permanecem obrigatórios.
- Loading: preservar conteúdo em refetch silencioso e evitar loaders
  decorativos.

## Validação obrigatória

Antes de entregar um template, validar build, console, teclado, foco visível,
movimento reduzido, telas pequenas e grandes, layout shift e impacto no bundle.
Nenhuma animação pode alterar regras de negócio, textos, permissões, chamadas de
API ou semântica HTML.
