# Arquitetura inicial do VitrineFlow

## Objetivo

Manter o MVP simples, executável localmente e preparado para crescer sem introduzir serviços desnecessários antes da validação comercial.

## Visão geral

```mermaid
flowchart LR
    S[Fontes permitidas] --> A[n8n: importação e agendamento]
    A --> B[ASP.NET Core API]
    B --> D[(PostgreSQL)]
    B --> W[Verificador de presença digital]
    W --> D
    B --> R[Enriquecimento confiável]
    R --> D
    D --> P[Painel administrativo React]
    P --> H{Aprovação humana}
    H -->|Aprovar preview| G[Gerador de templates]
    G --> Q[Testes de qualidade]
    Q --> P
    H -->|Aprovar contato| E[Fluxo comercial controlado]
    E --> D
    H -->|Aprovar proposta, publicação ou cobrança| K[Gates operacionais]
    K --> D
```

## Componentes

### Backend

Responsável por:

- normalização e deduplicação de empresas;
- regras de privacidade e retenção;
- classificação da presença digital;
- pontuação de oportunidades;
- fila de aprovações humanas;
- auditoria de decisões;
- histórico de contatos e bloqueio transversal dos fluxos operacionais;
- decisões humanas append-only e gates para ações críticas;
- API consumida pelo painel e pelas automações.
- adapters isolados e fail-closed para CNPJ aberto, OpenStreetMap e busca
  licenciada, sem espalhar contratos externos pelo domínio;
- comparação transitória via Places API oficial e persistência somente do Place
  ID e metadados mínimos de correspondência;
- resolução de evidências por campo, proveniência e recomposição idempotente de
  preview;
- pipeline, consentimentos, respostas e templates comerciais sem envio externo.

Tecnologia inicial: ASP.NET Core Web API com arquitetura modular. Não será dividido em microsserviços no MVP.

### Banco de dados

PostgreSQL armazenará:

- empresas e fontes;
- verificações de website;
- evidências e pontuações;
- aprovações;
- histórico de contatos;
- lista de bloqueio;
- metadados de previews.
- runs de enriquecimento, evidências, campos resolvidos e proveniência;
- eventos append-only do pipeline e consentimento comercial.

Dados reais não serão enviados ao Git nem incluídos em fixtures públicas.

### Painel administrativo

Aplicação React, TypeScript e Vite para uso exclusivo do Danilo.

Telas previstas no MVP:

- resumo do funil;
- fila de oportunidades;
- detalhes e evidências do lead;
- central de aprovações;
- previews;
- histórico de contato e bloqueios.

O painel será a fonte completa de detalhes. Mensagens futuras pelo WhatsApp apresentarão somente resumos e links temporários.
O registro de interações no painel não envia mensagens; integrações comerciais
continuam separadas e só poderão atuar após consentimento e aprovação.
O backend centraliza gates de contato, proposta, publicação e cobrança. A
decisão mais recente governa cada ação e permanece auditável; integrações não
devem reproduzir essa regra fora da API.
O acesso ocorre por uma sessão administrativa em cookie `HttpOnly`, com duração
limitada, proteção contra CSRF e invalidação após troca de senha. Não há cadastro
público nem credenciais persistidas no frontend.

### Automações

O n8n será responsável por:

- execuções diárias;
- importação de fontes permitidas;
- disparo de verificações;
- acionamento ou monitoramento da retenção quando necessário;
- lembretes e aprovações futuras;
- integração comercial após autorização.

O ETL de CNPJ em `infrastructure/cnpj-etl` filtra o snapshot oficial antes de chamar a API e nunca envia
arquivos de sócios. OpenStreetMap e busca licenciada são consultas humanas pelo
painel, retornam candidatos transitórios e não substituem a confirmação oficial.

A lógica central e as decisões de segurança permanecerão no backend. O worker do
backend aplica a expiração de leads e previews; o n8n não substituirá essas
regras de negócio.

### Templates e previews

Templates controlados para:

- climatização e refrigeração;
- serviços elétricos;
- oficinas e autoelétricas.

Marcenarias poderão utilizar uma variação de reconstrução quando houver conteúdo autorizado suficiente.

Todo preview deverá ser:

- privado;
- identificado como demonstração não oficial;
- não indexável;
- sem formulário ativo;
- baseado somente em informações confirmadas ou marcadas como provisórias;
- submetido a testes e aprovação humana.

### Infraestrutura

O ambiente local será orquestrado com Docker Compose, inicialmente contendo:

- PostgreSQL;
- backend;
- painel administrativo;
- n8n;
- serviço ou aplicação de templates.

Produção será definida somente depois da validação local.

O perfil de homologação mantém esse limite: apenas o Caddy recebe tráfego do
host nas portas 80/443 e termina TLS. Painel, preview e n8n usam hosts distintos;
backend e n8n recebem credenciais de bancos diferentes por arquivos de segredo.
PostgreSQL fica somente na rede interna de dados. Os volumes de certificados,
proteção de dados e estado do n8n integram o conjunto de backup porque contêm
material criptográfico necessário para uma restauração funcional.

## Fluxo principal

1. O n8n importa empresas de fontes permitidas.
2. O backend valida, normaliza e remove duplicidades.
3. O sistema procura e avalia a presença digital.
4. A oportunidade recebe pontuação e evidências.
5. O enriquecimento resolve fontes permitidas e bloqueia fatos conflitantes.
6. Somente leads aprovados entram na geração ou recomposição de preview.
7. O preview passa por testes automáticos.
8. Danilo aprova, recusa ou adia.
9. O primeiro contato ocorre somente após aprovação humana.
10. Publicação, proposta e cobrança também exigem aprovação.

## Pontos obrigatórios de aprovação humana

- domínio oficial provável;
- canal comercial público;
- pontuação de capacidade e necessidade;
- diagnóstico apresentado ao negócio;
- uso de conteúdo existente;
- geração e versão final do preview;
- primeiro contato;
- proposta;
- publicação;
- cobrança.

## Segurança e privacidade

- Não usar scraping do Google Maps.
- Não armazenar CPF, quadro societário ou dados sensíveis.
- Não reutilizar fotos, logos, avaliações ou textos sem autorização.
- Guardar fonte, data, confiança e responsável pela verificação.
- Aplicar prazos de retenção e bloqueio operacional.
- Manter segredos em variáveis de ambiente ou cofres de credenciais.
- Separar sessão do painel, chave das automações e tokens públicos de preview;
  nenhuma dessas fronteiras autoriza automaticamente as demais.
- Limitar tentativas de login e falhar fechado quando a senha administrativa
  não estiver configurada com o requisito mínimo.
- Usar logs de auditoria para ações críticas.

## Decisões de simplicidade do MVP

- Monorepositório em vez de vários repositórios.
- Aplicação modular em vez de microsserviços.
- Um único banco PostgreSQL.
- Um único usuário interno.
- Templates controlados em vez de geração irrestrita de código por lead.
- Integrações externas atrás de interfaces para permitir troca de fornecedor.
