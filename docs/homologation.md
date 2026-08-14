# Homologação segura

Este perfil prepara uma validação remota controlada sem transformar o servidor
em produção. Nenhum deploy é executado automaticamente pelo repositório.

## Fronteiras do ambiente

| Camada | Exposição | Credencial |
| --- | --- | --- |
| Caddy | únicas portas publicadas: TCP 80/443 e UDP 443 | conta ACME identificada por e-mail |
| Painel | `https://ADMIN_HOST` por meio do Caddy | senha administrativa exclusiva |
| Preview | `https://PREVIEW_HOST` por meio do Caddy | tokens privados persistidos no banco |
| n8n | `https://N8N_HOST` por meio do Caddy | conta própria do n8n e chave de criptografia exclusiva |
| Backend | somente redes Docker | usuário PostgreSQL, chave de automação e chave CNPJ próprias |
| PostgreSQL | somente rede interna `data` | admin, backend e n8n com senhas distintas |

O [HTTPS automático do Caddy](https://caddyserver.com/docs/automatic-https)
provisiona e renova certificados e redireciona HTTP para HTTPS. Para um domínio
público, os registros DNS precisam apontar para o servidor, as portas 80/443
precisam chegar ao container e o volume `caddy_data` deve persistir.

## Pré-requisitos

- servidor Linux atualizado com Docker Engine e Docker Compose v2;
- três nomes DNS controlados e distintos para painel, preview e n8n;
- TCP 80/443 e UDP 443 liberados somente para o gateway;
- acesso SSH restrito por chave e firewall do host;
- destino externo criptografado para backups e segredos;
- PowerShell 7 para os runbooks, inclusive em Linux (`pwsh`).

Não aponte o DNS nem abra o firewall antes de concluir o preflight local do
servidor. Não use IP público como substituto dos hosts configurados.

## 1. Configuração e segredos

No servidor, a partir da raiz do repositório:

```powershell
Copy-Item .env.homologation.example .env.homologation
pwsh ./infrastructure/scripts/New-HomologationSecrets.ps1
```

Edite `.env.homologation` e substitua os três domínios `.example.com` e o e-mail
ACME. O arquivo contém apenas configuração operacional; as credenciais ficam em
`secrets/homologation/`, ignorada pelo Git. O Compose monta cada arquivo em
`/run/secrets`, conforme o
[modelo oficial de secrets do Docker Compose](https://docs.docker.com/reference/compose-file/services/#secrets).

Os arquivos obrigatórios são:

- `postgres_admin_password`;
- `backend_db_password`;
- `n8n_db_password`;
- `admin_password`;
- `automation_api_key`;
- `cnpj_import_api_key`;
- `suppression_hash_key`, usada somente pelo backend para HMAC versionado da
  lista de não contato;
- `n8n_encryption_key`;
- `search_api_key`, que permanece vazio enquanto não houver contrato de busca;
- `google_places_api_key`, que permanece vazio enquanto a integração estiver desativada.

O gerador preserva arquivos existentes por padrão. `-Force` gira todos os
segredos e não deve ser usado em um ambiente já inicializado: mudar senhas do
PostgreSQL somente nos arquivos não altera os usuários existentes; girar
`suppression_hash_key` sem uma migração coordenada também impede reconhecer
hashes de supressão anteriores. Guarde uma
cópia criptografada da pasta de segredos fora do servidor e restrinja sua leitura
ao operador.

O gerador aplica modo `0700` à pasta e `0600` aos arquivos no Unix; no Windows,
remove herança e concede acesso somente ao operador atual. O preflight exige
essas permissões, rejeita symlinks/reparse points e falha se qualquer arquivo da
pasta estiver mais aberto.

O n8n recebe somente os secrets necessários ao próprio serviço (banco e chave
de criptografia). `N8N_BLOCK_ENV_ACCESS_IN_NODE=true` impede expressions e
Code nodes de ler o ambiente. Para o workflow fictício, crie manualmente uma
credencial **Header Auth** cifrada no n8n, com header
`X-VitrineFlow-Automation-Key` e o valor de `automation_api_key`, e associe-a
aos três nodes HTTP após importar o JSON. A chave `cnpj_import_api_key` pertence
exclusivamente ao ETL externo: ela não é montada no n8n e a chave geral de
automação não autoriza `/sources/cnpj/import`.

## 2. Preflight

Depois de configurar DNS:

```powershell
pwsh ./infrastructure/scripts/Test-Homologation.ps1
```

Para validar somente a máquina antes da propagação DNS:

```powershell
pwsh ./infrastructure/scripts/Test-Homologation.ps1 -SkipDns
```

O preflight falha se encontrar hostname de exemplo, DNS inválido, reutilização
de senha, banco compartilhado, segredo curto ou qualquer porta publicada por um
serviço diferente do gateway. Também verifica `0700/0600` (ou ACL privada),
renderiza o Compose sem imprimir valores secretos e exige que todas as
credenciais tenham valores distintos.

## 3. Inicialização

```powershell
docker compose `
  --env-file .env.homologation `
  -f docker-compose.homologation.yml `
  up --build -d
```

Na primeira inicialização, o PostgreSQL cria bancos e usuários separados. O
backend em `Staging` falha fechado se HTTPS, proxy, senha administrativa, chave
de automação, chave CNPJ ou senha do banco estiverem ausentes, fracos ou
repetidos.

Confira o estado sem revelar o ambiente resolvido:

```powershell
docker compose --env-file .env.homologation -f docker-compose.homologation.yml ps
curl.exe https://SEU_ADMIN_HOST/api/health
curl.exe -I https://SEU_ADMIN_HOST/
```

Critérios de aceite:

- HTTP redireciona para HTTPS;
- certificado público é válido para cada host;
- o painel permite login e envia cookie `Secure`, `HttpOnly` e `SameSite=Strict`;
- `/api/health` responde pelo host do painel;
- `/api/swagger` não é publicado em `Staging`;
- acesso direto às portas 5432, 5678, 8080, 4173 e 5173 falha externamente;
- preview devolve `X-Robots-Tag: noindex, nofollow, noarchive`;
- fontes reais continuam desativadas até revisão própria.

## 4. Backups

Crie o backup em uma janela curta de manutenção:

```powershell
pwsh ./infrastructure/scripts/Backup-Homologation.ps1
```

O script para gateway, backend e n8n, mantém PostgreSQL ativo, e produz:

- dump custom do banco do backend;
- dump custom do banco do n8n;
- arquivo do volume n8n, que inclui seu estado criptográfico;
- chaves ASP.NET Data Protection;
- dados ACME/certificados do Caddy;
- manifesto e checksums SHA-256.

Os serviços são religados em `finally`, inclusive quando o backup falha. O
conjunto não inclui `secrets/homologation`; mantenha a cópia criptografada dos
segredos por um canal separado. Tanto os dumps quanto os arquivos de volumes
contêm dados confidenciais.

Política mínima recomendada:

- backup diário antes de alterações e atualizações;
- cópia criptografada fora do host, em conta/projeto separado;
- retenção alinhada a `BACKUP_RETENTION_DAYS` e à propagação de exclusões;
- teste semanal dos dois dumps;
- teste completo de desastre antes de liberar dados reais.

Este repositório não apaga backups automaticamente. A política de ciclo de vida
deve ficar no armazenamento externo, depois de comprovar que não remove o último
conjunto válido.

## 5. Teste de restauração não destrutivo

Use o nome informado pelo backup:

```powershell
pwsh ./infrastructure/scripts/Test-HomologationRestore.ps1 `
  -SetName vitrineflow-20260807T220000Z `
  -Database backend

pwsh ./infrastructure/scripts/Test-HomologationRestore.ps1 `
  -SetName vitrineflow-20260807T220000Z `
  -Database n8n
```

Cada execução valida checksums, cria um banco descartável, restaura com
`pg_restore --exit-on-error`, executa uma consulta estrutural e remove somente o
banco descartável. O formato custom é produzido e restaurado pelas
[ferramentas oficiais do PostgreSQL](https://www.postgresql.org/docs/current/app-pgrestore.html).
`-KeepDatabase` conserva esse banco para inspeção manual.

Aceite um backup como restaurável apenas depois dos dois testes. Dumps recebidos
de terceiros não devem ser restaurados: o PostgreSQL alerta que um archive pode
executar código escolhido pelo superusuário de origem.

## 6. Recuperação de desastre

O restore completo substitui os dois bancos e os três volumes. Faça primeiro um
backup do estado atual e confira o nome exato do conjunto. Depois execute:

```powershell
pwsh ./infrastructure/scripts/Restore-Homologation.ps1 `
  -SetName vitrineflow-20260807T220000Z `
  -ConfirmDataLoss
```

O parâmetro destrutivo é obrigatório. O script valida o conjunto e os
identificadores antes de parar os serviços, recriar apenas os bancos configurados
e restaurar apenas os volumes nomeados do perfil de homologação.

Após a recuperação, repita todo o checklist de aceite, confirme login, abra um
preview ainda válido e execute o audit do n8n. Não habilite fontes reais nem
ações comerciais como parte do teste.

## Atualizações e promoção

- homologação fixa o n8n `2.32.5`, versão estável validada para este perfil; o
  ambiente local permanece na versão anterior até uma migração deliberada;
- fixe versões de imagens e revise notas de segurança antes de atualizar;
- faça backup e teste de restore antes de cada mudança;
- não reutilize segredos entre local, homologação e futura produção;
- homologação aprovada não é autorização para publicação, contato ou cobrança;
- produção deve ter decisão própria sobre provedor, observabilidade, SLA,
  armazenamento externo e resposta a incidentes.
