#!/usr/bin/env bash
# Restore a backup chain (newest full ≤ point in time, then the newest diff after it, then the logs) into a database (ADR-101).
#   sql-restore.sh --target LandBase_restore [--stopat 2026-12-19T08:30:00Z] [--dry-run]
#   sql-restore.sh --target LandBase --force-overwrite ...      # overwrite production: only during an incident, with sign-off (RUNBOOK §6.4)
# Files are read from BACKUP_DIR (fetch them first with offsite.sh pull-sql when restoring on a new server).
# --stopat is UTC; it is converted to the SQL Server's local time for STOPAT.
# Restoring needs more than the backup login has: RESTORE + DBCC CHECKDB on the copy need sysadmin (the copy's dbo still maps to the
# source's owner). Use a separate login for drills / restores: RESTORE_SQL_USER / RESTORE_SQL_PASSWORD (fall back to SQL_USER).
SQL_USER=${RESTORE_SQL_USER:-${SQL_USER:-}}; SQL_PASSWORD=${RESTORE_SQL_PASSWORD:-${SQL_PASSWORD:-}}
source "$(dirname "$0")/lib.sh"

TARGET=""; STOPAT=""; DRY=0; FORCE=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --target) TARGET=${2:-}; shift 2 ;;
    --stopat) STOPAT=${2:-}; shift 2 ;;
    --dry-run) DRY=1; shift ;;
    --force-overwrite) FORCE=1; shift ;;
    *) die "Tham số không hợp lệ: $1" ;;
  esac
done
DB_NAME=${DB_NAME:-LandBase}; check_name "$DB_NAME"
[[ -n "$TARGET" ]] || die "Thiếu --target <tên CSDL đích>."
check_name "$TARGET"

exists=$(sq_value "SELECT COUNT(*) FROM sys.databases WHERE name = N'$TARGET';")
if [[ "$exists" != "0" && $FORCE -ne 1 ]]; then
  die "CSDL $TARGET đã tồn tại. Chọn tên khác, hoặc dùng --force-overwrite (ghi đè – chỉ khi sự cố, có phê duyệt)."
fi

limit="99999999T999999Z"
if [[ -n "$STOPAT" ]]; then
  [[ "$STOPAT" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$ ]] || die "--stopat phải có dạng 2026-12-19T08:30:00Z (UTC)."
  limit=$(echo "$STOPAT" | tr -d ':-')
fi

shopt -s nullglob
pick_last() { local best=""; for f in "$@"; do [[ "$(stamp_of "$f")" > "$limit" ]] && continue; best=$f; done; echo "$best"; }
FULL=$(pick_last $(printf '%s\n' "$BACKUP_DIR/${DB_NAME}"_full_*.bak | sort))
[[ -n "$FULL" ]] || die "Không có bản full nào của $DB_NAME trong $BACKUP_DIR trước thời điểm đã chọn."
base_stamp=$(stamp_of "$FULL")
DIFF=""
for f in $(printf '%s\n' "$BACKUP_DIR/${DB_NAME}"_diff_*.dif | sort); do
  s=$(stamp_of "$f"); [[ "$s" > "$base_stamp" && ! "$s" > "$limit" ]] && DIFF=$f
done
[[ -z "$DIFF" ]] || base_stamp=$(stamp_of "$DIFF")
LOGS=()
for f in $(printf '%s\n' "$BACKUP_DIR/${DB_NAME}"_log_*.trn | sort); do
  s=$(stamp_of "$f"); [[ "$s" > "$base_stamp" ]] || continue
  LOGS+=("$f")
  [[ "$s" > "$limit" ]] && break   # the first log after the point in time contains it
done
if [[ -n "$STOPAT" && ${#LOGS[@]} -gt 0 && ! "$(stamp_of "${LOGS[-1]}")" > "$limit" ]]; then
  log "CẢNH BÁO: chưa có bản log nào sau $STOPAT – dữ liệu khôi phục chỉ tới bản log cuối cùng."
fi

log "Kế hoạch khôi phục vào $TARGET:"
log "  full: $(basename "$FULL")"
[[ -z "$DIFF" ]] || log "  diff: $(basename "$DIFF")"
for f in "${LOGS[@]}"; do log "  log : $(basename "$f")"; done
for f in "$FULL" $DIFF "${LOGS[@]}"; do
  if [[ -f "$f.sha256" ]]; then ( cd "$(dirname "$f")" && sha256sum -c --quiet "$(basename "$f").sha256" ) || die "Sai checksum: $(basename "$f")"; fi
done
[[ $DRY -eq 0 ]] || { log "--dry-run: không khôi phục."; exit 0; }

srv() { echo "$SERVER_BACKUP_DIR/$(basename "$1")"; }
stopat_local=""
if [[ -n "$STOPAT" ]]; then
  stopat_local=$(sq_value "SELECT CONVERT(varchar(23), DATEADD(MINUTE, DATEDIFF(MINUTE, SYSUTCDATETIME(), SYSDATETIME()), CONVERT(datetime2(0), '${STOPAT%Z}', 126)), 126);")
fi
replace=""; [[ $FORCE -eq 1 ]] && replace=", REPLACE"
started=$(date +%s)
if [[ $FORCE -eq 1 && "$exists" != "0" ]]; then
  log "Ngắt kết nối khỏi $TARGET để ghi đè."
  sq -Q "ALTER DATABASE [$TARGET] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;" >&2
fi
# New physical file names per logical file, in the server's default data / log folders.
sq -Q "
SET NOCOUNT ON;
DECLARE @full nvarchar(4000) = N'$(srv "$FULL")';
DECLARE @files TABLE (LogicalName nvarchar(128), PhysicalName nvarchar(260), Type char(1), FileGroupName nvarchar(128), Size numeric(20,0),
  MaxSize numeric(20,0), FileId bigint, CreateLSN numeric(25,0), DropLSN numeric(25,0), UniqueId uniqueidentifier, ReadOnlyLSN numeric(25,0),
  ReadWriteLSN numeric(25,0), BackupSizeInBytes bigint, SourceBlockSize int, FileGroupId int, LogGroupGUID uniqueidentifier,
  DifferentialBaseLSN numeric(25,0), DifferentialBaseGUID uniqueidentifier, IsReadOnly bit, IsPresent bit, TDEThumbprint varbinary(32),
  SnapshotUrl nvarchar(360));
INSERT @files EXEC (N'RESTORE FILELISTONLY FROM DISK = N''' + @full + N'''');
DECLARE @data nvarchar(260) = CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(260));
DECLARE @logp nvarchar(260) = CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(260));
DECLARE @move nvarchar(max) = N'';
SELECT @move += N', MOVE N''' + REPLACE(LogicalName, '''', '''''') + N''' TO N''' +
  CASE WHEN Type = 'L' THEN @logp ELSE @data END + N'$TARGET' + N'_' + CAST(FileId AS nvarchar(10)) +
  CASE WHEN Type = 'L' THEN N'.ldf' WHEN FileId = 1 THEN N'.mdf' ELSE N'.ndf' END + N''''
FROM @files;
DECLARE @sql nvarchar(max) = N'RESTORE DATABASE [$TARGET] FROM DISK = @full WITH NORECOVERY, CHECKSUM, STATS = 25$replace' + @move + N';';
EXEC sys.sp_executesql @sql, N'@full nvarchar(4000)', @full = @full;
" >&2
log "Đã khôi phục bản full."
if [[ -n "$DIFF" ]]; then
  sq -Q "RESTORE DATABASE [$TARGET] FROM DISK = N'$(srv "$DIFF")' WITH NORECOVERY, CHECKSUM;" >&2
  log "Đã áp bản diff."
fi
for f in "${LOGS[@]}"; do
  if [[ -n "$stopat_local" ]]; then
    sq -Q "RESTORE LOG [$TARGET] FROM DISK = N'$(srv "$f")' WITH NORECOVERY, CHECKSUM, STOPAT = N'$stopat_local';" >&2
  else
    sq -Q "RESTORE LOG [$TARGET] FROM DISK = N'$(srv "$f")' WITH NORECOVERY, CHECKSUM;" >&2
  fi
done
[[ ${#LOGS[@]} -eq 0 ]] || log "Đã áp ${#LOGS[@]} bản log."
sq -Q "RESTORE DATABASE [$TARGET] WITH RECOVERY;" >&2
[[ $FORCE -eq 1 ]] && sq -Q "ALTER DATABASE [$TARGET] SET MULTI_USER;" >&2
log "Khôi phục $TARGET xong sau $(( $(date +%s) - started )) giây."
