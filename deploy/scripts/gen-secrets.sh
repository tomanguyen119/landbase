#!/usr/bin/env bash
# Prints freshly generated values for the SECRET settings of deploy/.env and deploy/api.keys.env (ADR-101). Nothing is written to disk:
# paste the output into the files (chmod 600) or into your secret store.
set -euo pipefail
b64() { openssl rand -base64 32; }
pw()  { printf '%s' "$(openssl rand -base64 24 | tr -d '/+=')Aa1!"; }
cat <<OUT
# deploy/.env
AUTH_SIGNING_KEY=$(b64)
DOCUMENTS_URL_SIGNING_KEY=$(b64)
PII_HASH_KEY=$(b64)
MSSQL_SA_PASSWORD=$(pw)
BACKUP_SQL_PASSWORD=$(pw)
GRAFANA_ADMIN_PASSWORD=$(pw)
# passwords for database/security/create-logins.sql (put them in the three DB_*_CONNECTION_STRING values)
#   landbase_api:      $(pw)
#   landbase_worker:   $(pw)
#   landbase_migrator: $(pw)

# deploy/api.keys.env
Pii__ActiveKeyId=k1
Pii__Keys__k1=$(b64)
OUT
