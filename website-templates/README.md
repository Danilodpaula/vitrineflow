# Website Templates

Templates controlados para gerar demonstrações privadas e, após contratação, sites oficiais.

## Segmentos iniciais

- Climatização e refrigeração.
- Eletricistas e manutenção elétrica.
- Oficinas mecânicas e autoelétricas.

Marcenarias e móveis planejados poderão utilizar uma variação de reconstrução quando houver conteúdo autorizado suficiente.

## Princípios

- Mobile-first.
- Conteúdo alimentado por dados estruturados.
- Nenhum serviço, horário, garantia ou certificação inventado.
- Nenhuma foto, avaliação, logo ou texto reutilizado sem autorização.
- Variação visual controlada, sem gerar uma base de código completamente diferente para cada lead.

## Preview privado

Antes da venda, toda demonstração deverá possuir:

- aviso de demonstração conceitual não oficial;
- `noindex` e `nofollow`;
- URL privada e difícil de adivinhar;
- data de expiração;
- formulário desativado;
- conteúdo provisório claramente identificado;
- testes de responsividade, links, desempenho e acessibilidade.

## Templates disponíveis

O catálogo do backend seleciona `climatizacao-v1`, `eletrica-v1` ou
`oficina-v1` a partir do segmento. Os três usam o mesmo runtime visual
controlado servido pelo container `preview-web` na porta 4173, mas recebem
introdução e serviços provisórios específicos. A identidade em azul, gelo e
laranja continua separada do Earth Design System do painel.

O HTML inclui `noindex`, `nofollow`, aviso de demonstração não oficial,
formulário desativado, data de expiração e estados para token inválido ou
revogado.

Todos os templates carregam o sistema compartilhado descrito em
[`MOTION_SYSTEM.md`](./MOTION_SYSTEM.md). O runtime estático fica em `shared/`
e centraliza tokens, movimento reduzido, revelações únicas, mudanças de estado
e feedback de controles. Templates React futuros devem seguir o adaptador
`motion/react` documentado, sem forçar React nos templates estáticos.

## Testes de qualidade

O gate automatizado cobre os critérios obrigatórios do preview:

- responsividade em Chromium desktop e mobile, incluindo overflow horizontal e
  alvos interativos mínimos de 44 px;
- links internos e destinos existentes;
- acessibilidade WCAG A e AA com axe;
- navegação por teclado, foco visível e preferência de movimento reduzido;
- ausência de erros de console e exceções de página;
- desempenho, acessibilidade e boas práticas com Lighthouse CI;
- proteções de preview privado, incluindo `noindex` e formulário desativado.

Execute localmente:

```bash
npm ci
npx playwright install chromium
npm test
```

Os testes usam um servidor e dados fictícios próprios; não dependem do banco nem
de fixtures com dados reais.

### Adaptação futura da identidade visual

A camada visual usa tokens `--brand-primary`, `--brand-secondary`,
`--brand-accent`, `--brand-soft`, `--surface-*`, `--border-color` e
`--text-muted`. Esses tokens formam o ponto de entrada para uma identidade já
existente do cliente, depois que cores, tipografia, logotipo e imagens forem
confirmados. O template não deve substituir essa identidade por uma estética
genérica do VitrineFlow.

## Estrutura

```text
website-templates/
├── shared/
│   ├── motion.css
│   └── motion.js
├── public/
│   ├── index.html
│   ├── styles.css
│   └── app.js
├── Dockerfile
├── MOTION_SYSTEM.md
└── nginx.conf
```
