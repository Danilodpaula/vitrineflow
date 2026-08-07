#!/bin/sh
set -eu

read_secret() {
  tr -d '\r\n' < "/run/secrets/$1"
}

backend_password="$(read_secret backend_db_password)"
n8n_password="$(read_secret n8n_db_password)"

psql --set ON_ERROR_STOP=1 \
  --username "$POSTGRES_USER" \
  --dbname "$POSTGRES_DB" \
  --set backend_user="$BACKEND_DB_USER" \
  --set backend_database="$BACKEND_DB_NAME" \
  --set backend_password="$backend_password" \
  --set n8n_user="$N8N_DB_USER" \
  --set n8n_database="$N8N_DB_NAME" \
  --set n8n_password="$n8n_password" <<'EOSQL'
SELECT format('CREATE ROLE %I LOGIN PASSWORD %L', :'backend_user', :'backend_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'backend_user') \gexec

SELECT format('CREATE ROLE %I LOGIN PASSWORD %L', :'n8n_user', :'n8n_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'n8n_user') \gexec

SELECT format('CREATE DATABASE %I OWNER %I', :'backend_database', :'backend_user')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'backend_database') \gexec

SELECT format('CREATE DATABASE %I OWNER %I', :'n8n_database', :'n8n_user')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'n8n_database') \gexec
EOSQL
