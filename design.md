# Earth Technical Design System

> Fonte de verdade visual e estrutural do painel React/Vite do VitrineFlow
> servido na porta 5173. Backend, n8n e templates de clientes ficam fora deste
> escopo.

## Identidade

**Nome:** Earth Technical
**Versão:** 2.0
**Direção:** técnica, madura, densa, calma e confiável.

A interface combina a clareza operacional de um dashboard de infraestrutura com
a paleta natural do Earth. Dados e decisões têm precedência sobre decoração. A
hierarquia nasce de alinhamento, espaço, tipografia, superfícies e contraste.

Princípios obrigatórios:

1. denso, mas respirável;
2. função antes da decoração;
3. cor somente para marca, interação e estado;
4. uma ação primária por contexto;
5. detalhes revelados progressivamente;
6. feedback imediato e acessível;
7. estrutura consistente entre todas as features.

## Paleta preservada

Nenhuma cor de outra identidade deve ser introduzida. Componentes consomem
tokens semânticos definidos em `admin-web/src/earth-tokens.css`.

| Papel | Token Earth |
|---|---|
| sidebar e autenticação | `Earth 900 #2D352A` |
| canvas da aplicação | `Earth 100 #F0F4EF` |
| superfície | `Earth 50 #F9FEF9` |
| superfície elevada | `#FFFFFF` |
| texto | `#111511` |
| texto secundário | `#566052` |
| borda | `Earth 200 #E0E5DF` |
| ação e link | `Leaf 700 #365D2F` |
| hover | `Leaf 800 #2C4D27` |
| foco | `#82AD76` |
| sucesso | `#2E6A35` |
| aviso | `#8A5A13` |
| perigo | `#A23A32` |

As escalas Earth 50–950 e Leaf 50–950 permanecem canônicas. Sombras usam Leaf
950 translúcido, nunca preto puro. Estados não dependem somente de cor.

## Tipografia e densidade

Família:
`Inter, ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif`.

- metadados: 12 px;
- navegação e texto auxiliar: 13 px;
- corpo, botões e campos: 14 px;
- título de seção: 18 px;
- valor de KPI: 24 px;
- título principal: 30 px;
- pesos regulares: 400, 500 e 600;
- sentence case em títulos, labels e ações;
- títulos não usam peso acima de 600.

A escala de espaçamento segue a grade de 4 px: 4, 8, 12, 16, 20, 24, 32, 40,
48 e 64 px.

## Shell da aplicação

```text
┌───────────────────────┬────────────────────────────────────┐
│ Marca / conta         │ Contexto, status, usuário e saída  │ 58 px
├───────────────────────┼────────────────────────────────────┤
│ Sidebar Earth 900     │ Canvas Earth 100                   │
│ 260 px / 57 px        │ Conteúdo até 1120 px               │
└───────────────────────┴────────────────────────────────────┘
```

- topbar: 58 px, sem sombra e com borda de 1 px;
- sidebar: 260 px expandida e 57 px recolhida;
- sidebar usa Earth 900 e contém busca, grupos, navegação e rodapé;
- conteúdo principal usa Earth 100 e superfícies claras;
- container: máximo de 1120 px, centralizado;
- gutters: `clamp(20px, 3vw, 40px)`;
- cabeçalho: breadcrumbs, título, descrição e uma ação contextual;
- o único breakpoint estrutural é 780 px;
- até 780 px a sidebar vira drawer, fecha com `Escape` e backdrop;
- grids passam para uma coluna quando a leitura exigir.

## Forma, elevação e movimento

- raio padrão: 8 px;
- controles compactos: 6 px;
- popovers e superfícies especiais: 12 px;
- pills somente para badges e estados;
- cards regulares usam borda de 1 px e `--shadow-sm`;
- não elevar cards no hover;
- feedback rápido: 120 ms;
- transições comuns: 180 ms;
- shell e drawer: 250 ms;
- easing: `cubic-bezier(0.2, 0, 0, 1)`;
- `prefers-reduced-motion` reduz tudo a 0.01 ms.

## Componentes

### Navegação

Itens têm ícones Phosphor de 16–18 px, texto de 13 px, estado ativo escrito e
foco visível. A sidebar recolhida mostra tooltips nativos. No mobile, todos os
alvos preservam no mínimo 44 × 44 px.

### Botões e campos

- controles têm no mínimo 44 px;
- primary usa Leaf 700 e existe uma vez por contexto;
- secondary usa superfície e borda Earth;
- ghost é reservado a topbar e toolbars;
- destructive usa o token Danger;
- raio de 8 px e peso 500;
- campos têm label ou nome acessível;
- foco usa outline de 3 px com `--color-focus`;
- erros incluem mensagem, nunca apenas uma borda colorida.

### Cards e dados

- padding regular de 16 px;
- títulos em 13–14 px;
- valores em 24–30 px;
- separadores internos usam Earth 100 ou 200;
- não criar card dentro de card;
- tabelas e listas usam linhas de pelo menos 44 px;
- loading, empty e error states preservam a estrutura;
- gráficos não usam 3D nem cor como único diferenciador.

Listas operacionais extensas usam divulgação progressiva: cada negócio possui
cabeçalho recolhível com resumo de estado e alvo mínimo de 44 px. Aprovações,
relacionamentos, presença digital e oportunidades oferecem busca textual,
filtro semântico de relevância e contagem de resultados antes da lista. O
primeiro resultado inicia expandido; os demais preservam uma leitura compacta.
Situação e ordenação são controles independentes. Busca, situação e ordem ficam
persistidas nos parâmetros `q`, `status` e `sort` da URL. A busca da sidebar é
um campo global de oportunidades: `Enter` abre a rota com `q` e o atalho `/`
leva o foco até ela. Cada card recolhido expõe os indicadores necessários para
triagem sem abertura.

A navegação exibe badges numéricos somente quando há ação operacional:
integração habilitada incompleta, aprovação não concluída, relacionamento sem
autorização ou bloqueado, diagnóstico digital com atenção e oportunidade de
alta prioridade ou revisão pendente. Zero nunca gera badge.
Os badges da sidebar são compactos, retangulares e monocromáticos em Earth/Leaf;
não usam a aparência clara de alerta, reservada a falhas dentro do conteúdo.

Todas as listas exibem estados consistentes de carregamento, ausência, falha e
tentativa novamente. Atualizações após a primeira carga usam o estado
"Atualizando dados" sem sugerir uma nova conexão. A lista de supressão permanece
recolhível e possui busca própria por motivo, origem ou identificador.

As regras específicas já existentes para fontes, decisões humanas, contatos,
presença digital, diagnóstico e previews continuam válidas: confirmação humana,
motivo obrigatório, histórico rastreável e nenhuma ação externa implícita.

## Arquitetura React feature-based

```text
src/
  app/
    App.tsx
  features/
    auth/
    contact-operations/
    dashboard/
    human-decisions/
    qualification/
    sources/
    website-presence/
  shared/
    api/
    ui/
  earth-tokens.css
  main.tsx
```

O painel usa rotas de aplicação reais, com shell autenticado persistente:

| Rota | Feature |
|---|---|
| `/overview` | visão geral e fila de preview |
| `/sources` | fontes permitidas e descoberta |
| `/approvals` | decisões humanas |
| `/relationships` | contatos e supressões |
| `/presence` | evidências de presença digital |
| `/opportunities` | qualificação detalhada |

A raiz e caminhos desconhecidos redirecionam para `/overview`. O servidor deve
entregar `index.html` como fallback para que todas as rotas funcionem também em
acesso direto e após recarregar a página.

Regras:

- `main.tsx` apenas inicializa React;
- `app/` compõe autenticação, providers e rotas de alto nível;
- cada feature possui modelos, estado e componentes do próprio domínio;
- `shared/` contém somente infraestrutura ou UI realmente reutilizável;
- features não conhecem credenciais nem configuração do servidor;
- estilos estruturais da feature ficam próximos dela e usam tokens Earth;
- cores e fundamentos continuam canônicos em `earth-tokens.css`;
- evitar arquivos-raiz que concentrem tipos, chamadas e componentes de domínios
  diferentes.

## Acessibilidade

- navegação integral por teclado;
- foco visível com 3 px e offset de 3 px;
- alvos interativos com no mínimo 44 × 44 px;
- landmarks `header`, `nav`, `aside` e `main`;
- headings em ordem semântica;
- botões de ícone com `aria-label`;
- `Escape` fecha overlays;
- foco retorna ao trigger quando aplicável;
- loading e feedback usam `role="status"` ou `aria-live`;
- estado nunca depende apenas de cor.

## Anti-padrões

Não usar gradientes decorativos, glassmorphism, sombra forte, raio excessivo,
títulos gigantes, emoji funcional, múltiplas bibliotecas de ícones,
`transition-all`, cards com movimento, badges sem relevância ou cores fora das
escalas Earth/Leaf e dos estados canônicos.

## Definição de pronto

Uma alteração visual só está pronta quando:

- shell, sidebar e conteúdo obedecem às dimensões canônicas;
- funciona acima e abaixo de 780 px;
- existe apenas uma ação primária por contexto;
- teclado, foco, labels e reduced motion foram verificados;
- nenhuma cor literal paralela foi introduzida;
- build e revisão visual foram executados;
- mudanças de fundamento aparecem primeiro em `earth-tokens.css`;
- mudanças estruturais atualizam este documento.

## Arquivos canônicos

| Arquivo | Responsabilidade |
|---|---|
| `design.md` | especificação visual e estrutural |
| `admin-web/src/earth-tokens.css` | paleta, tokens, reset e componentes-base |
| `admin-web/src/features/dashboard/dashboard.css` | shell e composição do dashboard |
| `admin-web/public/favicon.svg` | ícone Earth |
