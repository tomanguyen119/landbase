#!/usr/bin/env bash
# Shared helpers for the SQL backup scripts (ADR-101). Sourced, not run.
# Inputs: SQL_SERVER, SQL_USER, SQL_PASSWORD (never on the command line: sqlcmd reads SQLCMDPASSWORD), DB_NAME, BACKUP_DIR.
set -euo pipefail
umask 027

SQLCMD=${SQLCMD:-/opt/mssql-tools18/bin/sqlcmd}
BACKUP_DIR=${BACKUP_DIR:-/var/opt/mssql/backup}
# Folder as SQL Server sees it (same as BACKUP_DIR when both mount the same volume at the same path).
SERVER_BACKUP_DIR=${SERVER_BACKUP_DIR:-$BACKUP_DIR}

: "${SQL_SERVER:?SQL_SERVER is not set}"
: "${SQL_USER:?SQL_USER is not set}"
: "${SQL_PASSWORD:?SQL_PASSWORD is not set}"
export SQLCMDPASSWORD="$SQL_PASSWORD"

log() { printf '%s [%s] %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "${0##*/}" "$*" >&2; }
die() { log "LỖI: $*"; exit 1; }

# Database names are interpolated into T-SQL: allow only plain identifiers.
check_name() { [[ "$1" =~ ^[A-Za-z][A-Za-z0-9_]{0,99}$ ]] || die "Tên CSDL không hợp lệ: '$1' (chỉ chữ, số, '_')."; }

# sqlcmd: trust the server certificate (internal network), stop on the first error, bare output (no headers / counts).
sq() { "$SQLCMD" -C -S "$SQL_SERVER" -U "$SQL_USER" -b -h -1 -W -s '|' -d master "$@"; }
sq_value() { sq -Q "SET NOCOUNT ON; $1" | sed -e 's/[[:space:]]*$//' | grep -v '^$' | head -n 1; }

utc_stamp() { date -u +%Y%m%dT%H%M%SZ; }
# Stamp of a backup file name: <db>_<type>_<yyyymmddThhmmssZ>.<ext>
stamp_of() { local b; b=$(basename "$1"); b=${b%.*}; echo "${b##*_}"; }
