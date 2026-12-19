#!/usr/bin/env bash
# Off-site copies to any S3-compatible bucket (ADR-101), run in the amazon/aws-cli container (service backup-offsite).
#   offsite.sh push-sql      upload new SQL backup files (+ .sha256)           → s3://$BACKUP_S3_BUCKET/${BACKUP_S3_PREFIX}sql/
#   offsite.sh push-files    upload new document files (Documents__Storage=Local) → .../documents/
#   offsite.sh prune         delete remote SQL backups older than REMOTE_RETENTION_DAYS, never the newest full or anything after it
#   offsite.sh pull-sql [dir]    download SQL backups (disaster recovery on a new server)
#   offsite.sh pull-files <dir>  download document files
# Never uses --delete: stored files and backups are immutable, a deletion upstream must not propagate. Prefer a bucket with versioning /
# object lock so the backup key cannot destroy history (RUNBOOK §6).
set -euo pipefail
: "${BACKUP_S3_BUCKET:?BACKUP_S3_BUCKET is not set}"
PREFIX=${BACKUP_S3_PREFIX:-landcore/}
BACKUP_DIR=${BACKUP_DIR:-/backup/sql}
DOCUMENTS_DIR=${DOCUMENTS_DIR:-/backup/documents}
DB_NAME=${DB_NAME:-LandBase}
# S3-compatible providers: path-style addressing, no trailing checksums (several reject them).
export AWS_REQUEST_CHECKSUM_CALCULATION=when_required AWS_RESPONSE_CHECKSUM_VALIDATION=when_required
aws configure set default.s3.addressing_style path
ENDPOINT=(); [[ -z "${BACKUP_S3_ENDPOINT:-}" ]] || ENDPOINT=(--endpoint-url "$BACKUP_S3_ENDPOINT")
s3() { aws "${ENDPOINT[@]}" s3 "$@"; }
log() { printf '%s [offsite] %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*" >&2; }
REMOTE="s3://$BACKUP_S3_BUCKET/${PREFIX}"

case "${1:-}" in
  push-sql)
    s3 sync "$BACKUP_DIR" "${REMOTE}sql/" --only-show-errors --exclude '*' \
      --include "${DB_NAME}_*.bak" --include "${DB_NAME}_*.dif" --include "${DB_NAME}_*.trn" --include "${DB_NAME}_*.sha256"
    log "Đã đồng bộ backup SQL lên ${REMOTE}sql/" ;;
  push-files)
    s3 sync "$DOCUMENTS_DIR" "${REMOTE}documents/" --only-show-errors
    log "Đã đồng bộ tệp tài liệu lên ${REMOTE}documents/" ;;
  prune)
    days=${REMOTE_RETENTION_DAYS:-35}
    cutoff=$(date -u -d "-${days} days" +%Y%m%dT%H%M%SZ)
    listing=$(s3 ls "${REMOTE}sql/" | awk '{print $4}')
    newest_full=$(echo "$listing" | grep -E "^${DB_NAME}_full_.*\.bak$" | sort | tail -n 1 || true)
    [[ -n "$newest_full" ]] || { log "Không có bản full nào trên kho – không xoá gì."; exit 0; }
    keep_from=$(basename "$newest_full" .bak); keep_from=${keep_from##*_}
    echo "$listing" | grep -E "^${DB_NAME}_(full|diff|log)_" | while read -r key; do
      stamp=${key%.sha256}; stamp=${stamp%.*}; stamp=${stamp##*_}
      if [[ "$stamp" < "$cutoff" && "$stamp" < "$keep_from" ]]; then s3 rm "${REMOTE}sql/$key" --only-show-errors; log "Đã xoá $key"; fi
    done ;;
  pull-sql)
    dest=${2:-$BACKUP_DIR}
    s3 sync "${REMOTE}sql/" "$dest" --only-show-errors
    log "Đã tải backup SQL về $dest" ;;
  pull-files)
    dest=${2:?offsite.sh pull-files <thư mục đích>}
    s3 sync "${REMOTE}documents/" "$dest" --only-show-errors
    log "Đã tải tệp tài liệu về $dest" ;;
  *) echo "Cách dùng: offsite.sh push-sql|push-files|prune|pull-sql [dir]|pull-files <dir>" >&2; exit 2 ;;
esac
