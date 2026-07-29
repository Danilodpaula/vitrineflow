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

## Estrutura futura

```text
website-templates/
├── shared/
├── climatizacao/
├── eletrica/
├── oficina/
├── generator/
└── tests/
```