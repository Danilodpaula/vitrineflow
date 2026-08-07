# Earth Design System

> Fonte de verdade visual para o painel React/Vite do VitrineFlow servido na
> porta 5173. Backend, n8n e templates de sites para clientes ficam fora deste
> escopo.

## Identidade

**Nome:** Earth

**Versão:** 1.3

**Direção:** natural, calma, humana, confiável e editorial.

O sistema combina canvas carvão-esverdeado, superfícies quase brancas e um verde
folha escuro para ações. A sensação deve ser orgânica sem parecer rústica,
minimalista sem ficar clínica e acolhedora sem perder contraste.

## Paleta e tokens semânticos

| Token | Valor |
|---|---:|
| `--color-canvas` | `#2D352A` |
| `--color-canvas-subtle` | `#1B2119` |
| `--color-surface` | `#F9FEF9` |
| `--color-surface-subtle` | `#F0F4EF` |
| `--color-surface-raised` | `#FFFFFF` |
| `--color-accent` | `#365D2F` |
| `--color-accent-hover` | `#2C4D27` |
| `--color-accent-pressed` | `#223D1E` |
| `--color-accent-soft` | `#E4F0E2` |
| `--color-text` | `#111511` |
| `--color-text-muted` | `#566052` |
| `--color-text-on-dark` | `#F9FEF9` |
| `--color-text-on-accent` | `#FFFFFF` |
| `--color-border` | `#E0E5DF` |
| `--color-border-strong` | `#A0A99D` |
| `--color-focus` | `#82AD76` |
| `--color-success` | `#2E6A35` |
| `--color-warning` | `#8A5A13` |
| `--color-danger` | `#A23A32` |

### Earth

`950 #1B2119` · `900 #2D352A` · `800 #3C4638` · `700 #4D5948` ·
`600 #626D5D` · `500 #7D8878` · `400 #A0A99D` · `300 #C3CAC1` ·
`200 #E0E5DF` · `100 #F0F4EF` · `50 #F9FEF9`.

### Leaf

`950 #152712` · `900 #223D1E` · `800 #2C4D27` · `700 #365D2F` ·
`600 #47763E` · `500 #5C8E52` · `400 #7CAA72` · `300 #A2C79C` ·
`200 #C8E0C4` · `100 #E4F0E2` · `50 #F3F8F2`.

## Tipografia

Use `-apple-system, BlinkMacSystemFont, "Segoe UI", Helvetica, Arial, sans-serif`.

- Display: `clamp(36px, 6vw, 72px)`, peso 800, line-height 0.98,
  tracking -0.055em e máximo de 10ch.
- Título de seção: 28px, peso 700, line-height 1.1.
- Título de cartão: 18px, peso 700.
- Introdução: 18px, line-height 1.5.
- Corpo: 16px, line-height 1.5.
- Label: 14px, peso 700.
- Eyebrow: 14px, peso 800, tracking 0.12em, caixa alta.

Escala: 12, 14, 16, 18, 22 e 28 px, além do display fluido.

## Espaçamento, forma e elevação

Grade base de 4 px. Escala: 4, 8, 12, 16, 20, 24, 32, 40, 48, 64 e
80 px. Controles usam 12–16 px horizontal, cartões 24 px e seções 48–64 px.

Raios: 8 px para pequenos elementos, 12 px para campos, 16 px para cartões,
24 px para painéis e pill (`999px`) para botões e chips. Não use raio menor que
8 px.

```css
--shadow-sm: 0 1px 2px rgb(21 39 18 / 0.08);
--shadow-md: 0 10px 30px rgb(21 39 18 / 0.12);
--shadow-lg: 0 24px 70px rgb(21 39 18 / 0.18);
```

Sombras usam Leaf 950, nunca preto puro. Não use mais de três níveis de elevação
na mesma tela.

## Movimento

Movimento usa 120 ms rápido, 200 ms base e
`cubic-bezier(0.2, 0, 0, 1)`. Press pode deslocar 1 px. Com
`prefers-reduced-motion: reduce`, reduza animações e transições a 0.01 ms.

## Layout

- Canvas escuro ocupa 20–40% da tela e pelo menos 100vh no shell.
- Contêiner: `min(1160px, calc(100% - 32px))`, centralizado.
- Hero desktop: `1.15fr 0.85fr`, gap 48 px, padding 64 px 0 80 px e halo
  Leaf no topo direito.
- Conteúdo longo fica sobre `#F9FEF9`, com raio superior de 24 px.
- Seções usam 48 px vertical e borda superior `#E0E5DF`.
- Cabeçalho de seção: `0.35fr 1fr`.
- Único breakpoint estrutural: 780 px. Abaixo dele, hero, cabeçalhos e grids
  passam para uma coluna.

## Componentes

- Botões: mínimo 44 px, pill, peso 700; primary usa Accent, secondary Surface e
  ghost transparência branca.
- Acesso administrativo: antes do shell do painel, usa canvas escuro em 100vh,
  narrativa editorial e cartão elevado em duas colunas no desktop; até 780 px,
  passa para uma coluna. Campos de usuário e senha seguem os controles canônicos,
  erros usam texto em `aria-live` e o estado sem configuração oferece orientação
  operacional sem exibir ou persistir credenciais.
- Descoberta de fontes: apresenta o estado de CNPJ aberto, OpenStreetMap e busca
  licenciada em três cartões textuais; quando habilitada, usa um único formulário
  de identidade empresarial e resultados em duas colunas no desktop, reduzidos a
  uma coluna até 780 px. Resultados externos sempre mostram a fonte, abrem em nova
  aba e informam que exigem confirmação humana antes de qualquer persistência.
- Campos: mínimo 46 px, raio 12 px, borda Earth 400; focus usa Accent e halo
  `0 0 0 3px rgb(130 173 118 / 0.32)`.
- Chips: mínimo 32 px, fundo Accent Soft, borda Leaf 200 e raio pill.
- Cards: padding 24 px, raio 16 px, borda Earth 200 e até três elevações.
- Cards de destaque podem usar raio 24 px e sombra grande.
- Cards de oportunidade exibem cidade, fonte e status em uma faixa de metadados
  compacta abaixo da data, com labels de 12 px e valores de 14 px.
- Ícones interativos: 44 × 44 px.
- Painéis de decisão: superfície sutil, campo de motivo obrigatório e uma única
  ação primária. Aprovar usa Accent, adiar usa Surface e recusar usa Danger Soft;
  toda ação mantém 44 px mínimos e apresenta retorno em região `aria-live`.
- Controles de preview: aparecem como próxima etapa dentro do painel de decisão,
  separados por borda canônica. Gerar ou abrir o preview é a única ação primária
  dessa sub-região e o estado inclui validade em texto, nunca apenas em cor.
- Cartões de presença digital: exibem negócio, origem da URL, estado textual,
  resposta HTTP, data e duração da checagem. O campo de URL e a única ação
  primária ficam em uma faixa inferior; falhas usam mensagem escrita além da cor.
- Diagnóstico técnico: dentro do cartão de presença, usa superfície sutil e
  organiza nota de 0 a 100, classificação textual, estado mobile e critérios
  rastreáveis. Os critérios ficam em disclosure com alvo mínimo de 44 px; cada
  item apresenta símbolo, texto, pontos e justificativa, nunca somente cor.
- Cartões de relacionamento: combinam linha do tempo e registro manual em duas
  colunas no desktop e uma coluna até 780 px. Exibem estado textual de contato,
  consentimento explícito para WhatsApp e retorno em `aria-live`; o bloqueio
  fica em disclosure Danger, exige motivo e confirmação. A lista de supressão
  mostra origem, motivo, data e hash sem depender apenas da cor.
- Cartões de controle humano: exibem quatro gates em grade de duas colunas no
  desktop e uma coluna até 780 px. Cada gate usa disclosure com estado textual,
  motivo e histórico; aprovar é a única ação Primary, adiar é Secondary e
  recusar usa Danger. Novas decisões exigem motivo, confirmação e retorno em
  `aria-live`. Estados pendente, aprovado, adiado e recusado nunca dependem
  somente da cor.

## Acessibilidade

- Todo alvo interativo mede no mínimo 44 × 44 px.
- `:focus-visible` usa outline sólido de 3 px e offset de 3 px.
- Estado nunca depende apenas de cor.
- Imagens têm texto alternativo; decoração usa `aria-hidden="true"`.
- Contrastes canônicos: Surface/Canvas 12.44:1, branco/Accent 7.60:1,
  Accent/Surface 7.44:1 e texto/Surface 18.06:1.

## Favicon

SVG 64 × 64: quadrado arredondado `#2D352A` com raio 16 px, círculo externo
`#F9FEF9` em (30,34) raio 20, círculo interno `#365D2F` raio 11 e folha
superior direita `#7CAA72`.

## Regras obrigatórias

1. Use canvas escuro em 20–40% da tela e superfícies claras para texto longo.
2. Use somente uma ação primária por região.
3. Reserve Accent para interação, seleção ou ênfase funcional.
4. Não introduza verdes neon, cinzas azulados ou sombras pretas.
5. Preserve whitespace generoso e hierarquia editorial.
6. Mudanças de cor ou componente começam em `earth-tokens.css` e alterações
   estruturais também atualizam este documento.

## Arquivos canônicos

| Arquivo | Responsabilidade |
|---|---|
| `admin-web/src/earth-tokens.css` | Tokens, reset e componentes-base |
| `admin-web/public/favicon.svg` | Ícone do painel |
| `design.md` | Esta especificação |
