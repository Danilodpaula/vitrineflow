# VitrineFlow

Ferramenta interna para descobrir oportunidades, avaliar a presença digital de negócios locais, gerar demonstrações privadas de websites e apoiar uma abordagem comercial controlada.

> Status: MVP em construção — Sprint 1 de 4.

## Objetivo do MVP

Em 30 dias, o VitrineFlow deverá ser capaz de:

1. importar empresas de fontes permitidas;
2. normalizar e remover duplicidades;
3. verificar a presença e a qualidade do website;
4. qualificar oportunidades por necessidade e potencial comercial;
5. gerar previews privados a partir de templates controlados;
6. executar testes automáticos de qualidade;
7. exigir aprovação humana antes de contato, publicação ou cobrança;
8. apoiar os primeiros contatos e propostas comerciais.

## Segmentos do piloto

- Climatização e refrigeração.
- Eletricistas e manutenção elétrica.
- Oficinas mecânicas e autoelétricas.
- Marcenarias e móveis planejados apenas em oportunidades de reconstrução com conteúdo prévio aproveitável.

## Estrutura do monorepositório

```text
vitrineflow/
├── backend/              # API, regras de negócio, persistência e workers
├── admin-web/            # painel interno de oportunidades e aprovações
├── website-templates/    # templates e geração de previews privados
├── automation/           # workflows exportados do n8n
├── infrastructure/       # Docker Compose e configurações locais
├── docs/                 # arquitetura, segurança e decisões do produto
├── .env.example          # nomes de variáveis, sem segredos reais
├── .gitignore
└── README.md
```

## Arquitetura inicial

- **Backend:** ASP.NET Core Web API.
- **Banco de dados:** PostgreSQL.
- **Painel interno:** React, TypeScript e Vite.
- **Automação:** n8n.
- **Templates:** aplicações web mobile-first alimentadas por dados estruturados.
- **Infraestrutura local:** Docker Compose.

A arquitetura completa está em [`docs/architecture.md`](docs/architecture.md).

## Princípios obrigatórios

- Qualidade antes de volume.
- Dados mínimos e rastreáveis.
- Nenhum scraping do Google Maps.
- Nenhum conteúdo reutilizado sem autorização.
- Nenhum contato, publicação ou cobrança sem aprovação humana.
- Demonstrações privadas, não oficiais e não indexadas.
- Segredos apenas em arquivos locais ou gerenciadores de credenciais.

## Segurança

Nunca envie para o Git:

- arquivos `.env`;
- tokens e chaves de API;
- senhas de banco;
- credenciais do WhatsApp, ClickUp, n8n ou provedores de busca;
- dados reais de prospects ou clientes.

Use `.env.example` apenas como referência e mantenha as credenciais reais fora do repositório.

## Execução local

A execução ainda não está disponível nesta etapa. Na próxima tarefa técnica serão criados o `docker-compose.yml`, os projetos iniciais e os comandos de inicialização.

## Uso

Projeto privado e de uso interno. Não é uma plataforma SaaS e não possui cadastro público de usuários no MVP.