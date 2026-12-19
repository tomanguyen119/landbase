#!/usr/bin/env bash
# SQL Server backup (ADR-101): full | diff | log, with CHECKSUM, compression when the edition allows it, optional encryption,
# RESTORE VERIFYONLY, a .sha256 file and local retention. Off-site copy: offsite.sh push-sql.
#   docker compose -f deploy/docker-compose.prod.yml --profile tools run --rm backup-sql /opt/landcore/backup/sql-backup.sh full
# Env: SQL_SERVER, SQL_USER, SQL_PASSWORD, DB_NAME, BACKUP_DIR, LOCAL_RETENTION_DAYS (7), BACKUP_ENCRYPT_CERT (optional).
source "$(dirname "$0")/lib.sh"

TYPE=${1:-}
case "$TYPE" in
  full) EXT=bak; KIND="DATABASE"; EXTRA="" ;;
  diff) EXT=dif; KIND="DATABASE"; EXTRA="DIFFERENTIAL, " ;;
  log)  EXT=trn; KIND="LOG";      EXTRA="" ;;
  *) die "Cách dùng: sql-backup.sh full|diff|log" ;;
esac
DB_NAME=${DB_NAME:-LandBase}; check_name "$DB_NAME"
CERT=${BACKUP_ENCRYPT_CERT:-}; [[ -z "$CERT" ]] || check_name "$CERT"
RETENTION=${LOCAL_RETENTION_DAYS:-7}
[[ -d "$BACKUP_DIR" && -w "$BACKUP_DIR" ]] || die "Thư mục backup $BACKUP_DIR không tồn tại hoặc không ghi được."

state=$(sq_value "SELECT recovery_model_desc FROM sys.databases WHERE name = N'$DB_NAME';")
[[ -n "$state" ]] || die "Không thấy CSDL $DB_NAME trên $SQL_SERVER."
if [[ "$TYPE" == "log" && "$state" == "SIMPLE" ]]; then
  die "CSDL $DB_NAME ở recovery model SIMPLE: không backup log được. Chạy ALTER DATABASE [$DB_NAME] SET RECOVERY FULL rồi backup full (RUNBOOK §6)."
fi
if [[ "$TYPE" != "full" ]]; then
  has_full=$(sq_value "SELECT COUNT(*) FROM msdb.dbo.backupset WHERE database_name = N'$DB_NAME' AND type = 'D' AND is_copy_only = 0;")
  [[ "${has_full:-0}" -gt 0 ]] || die "Chưa có bản backup full nào của $DB_NAME: chạy sql-backup.sh full trước."
fi

NAME="${DB_NAME}_${TYPE}_$(utc_stamp).${EXT}"
FILE="$SERVER_BACKUP_DIR/$NAME"
log "Bắt đầu backup $TYPE $DB_NAME → $NAME"
started=$(date +%s)
sq -Q "
SET NOCOUNT ON;
DECLARE @opts nvarchar(max) = N'${EXTRA}CHECKSUM, FORMAT, INIT, STATS = 25';
-- Express (EngineEdition 4) supports neither compression nor backup encryption.
IF CAST(SERVERPROPERTY('EngineEdition') AS int) <> 4 SET @opts += N', COMPRESSION';
IF N'$CERT' <> N'' SET @opts += N', ENCRYPTION (ALGORITHM = AES_256, SERVER CERTIFICATE = ' + QUOTENAME(N'$CERT') + N')';
DECLARE @sql nvarchar(max) = N'BACKUP $KIND ' + QUOTENAME(N'$DB_NAME') + N' TO DISK = @file WITH ' + @opts + N';';
EXEC sys.sp_executesql @sql, N'@file nvarchar(4000)', @file = N'$FILE';
RESTORE VERIFYONLY FROM DISK = N'$FILE' WITH CHECKSUM;
" >&2
[[ -f "$BACKUP_DIR/$NAME" ]] || die "SQL Server báo xong nhưng không thấy $BACKUP_DIR/$NAME (SERVER_BACKUP_DIR khác BACKUP_DIR?)."
( cd "$BACKUP_DIR" && sha256sum "$NAME" > "$NAME.sha256" )
log "Xong $NAME ($(du -h "$BACKUP_DIR/$NAME" | cut -f1), $(( $(date +%s) - started )) giây), đã RESTORE VERIFYONLY."

# Local retention: delete files older than RETENTION days, but never the newest full backup or anything after it (the current chain).
newest_full=$(ls -1 "$BACKUP_DIR"/"${DB_NAME}"_full_*.bak 2>/dev/null | sort | tail -n 1 || true)
if [[ -n "$newest_full" ]]; then
  keep_from=$(stamp_of "$newest_full")
  find "$BACKUP_DIR" -maxdepth 1 -type f -name "${DB_NAME}_*" -mtime +"$RETENTION" -print | sort | while read -r f; do
    base=${f%.sha256}
    if [[ "$(stamp_of "$base")" < "$keep_from" ]]; then rm -f -- "$f"; log "Đã xoá bản cũ $(basename "$f")"; fi
  done
fi
echo "$NAME"
# File names carry the time to the second and the restore orders the chain by name: never let two backups share a second.
sleep 1
