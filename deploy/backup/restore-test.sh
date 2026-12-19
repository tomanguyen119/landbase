#!/usr/bin/env bash
# Restore drill (ADR-101): restore the newest chain into a scratch database, run sanity checks, record the result and the duration (RTO
# evidence), then drop the scratch database. Never touches DB_NAME itself.
#   docker compose -f deploy/docker-compose.prod.yml --profile tools run --rm backup-sql /opt/landcore/backup/restore-test.sh [--stopat <UTC>]
# Env: as sql-backup.sh; KEEP_RESTORED=1 keeps the scratch database for inspection (drop it afterwards!).
# Restoring needs more than the backup login has: RESTORE + DBCC CHECKDB on the copy need sysadmin (the copy's dbo still maps to the
# source's owner). Use a separate login for drills / restores: RESTORE_SQL_USER / RESTORE_SQL_PASSWORD (fall back to SQL_USER).
SQL_USER=${RESTORE_SQL_USER:-${SQL_USER:-}}; SQL_PASSWORD=${RESTORE_SQL_PASSWORD:-${SQL_PASSWORD:-}}
source "$(dirname "$0")/lib.sh"

DB_NAME=${DB_NAME:-LandBase}; check_name "$DB_NAME"
SCRATCH="${DB_NAME}_restoretest_$(date -u +%Y%m%d%H%M%S)"
REPORT="$BACKUP_DIR/restore-test-$(utc_stamp).log"
started=$(date +%s)
fail=0

cleanup() {
  if [[ "${KEEP_RESTORED:-0}" != "1" ]]; then
    sq -Q "IF DB_ID(N'$SCRATCH') IS NOT NULL BEGIN ALTER DATABASE [$SCRATCH] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$SCRATCH]; END" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

{
  echo "Diễn tập khôi phục $(date -u +%Y-%m-%dT%H:%M:%SZ) – nguồn $DB_NAME trên $SQL_SERVER → $SCRATCH"
  "$(dirname "$0")/sql-restore.sh" --target "$SCRATCH" "$@" 2>&1
  restored=$(date +%s)
  # Nobody but administrators may use the copy (the application logins exist in it with the same SIDs).
  sq -Q "ALTER DATABASE [$SCRATCH] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;"

  echo "== 1. DBCC CHECKDB"
  if sq -Q "DBCC CHECKDB([$SCRATCH]) WITH NO_INFOMSGS, ALL_ERRORMSGS;" 2>&1; then echo "OK: không phát hiện hỏng dữ liệu"; else echo "LỖI: CHECKDB báo lỗi"; fail=1; fi

  echo "== 2. Phiên bản schema (dbo.SchemaVersion)"
  v_restored=$(sq_value "SELECT ISNULL(MAX(Version), 0) FROM [$SCRATCH].dbo.SchemaVersion;")
  v_source=$(sq_value "SELECT ISNULL(MAX(Version), 0) FROM [$DB_NAME].dbo.SchemaVersion;" 2>/dev/null || echo "?")
  echo "bản khôi phục: V$v_restored – CSDL nguồn hiện tại: V$v_source"
  [[ "${v_restored:-0}" -gt 0 ]] || { echo "LỖI: không có migration nào trong bản khôi phục"; fail=1; }
  [[ "$v_restored" == "$v_source" ]] || echo "CHÚ Ý: khác phiên bản – bình thường nếu đã nâng cấp sau thời điểm backup."

  echo "== 3. Số bảng và số dòng (sys.partitions – không phụ thuộc RLS)"
  counts_for() { echo "SELECT s.name + '.' + t.name AS TableName, SUM(p.rows) AS RowCnt FROM [$1].sys.tables t
    JOIN [$1].sys.schemas s ON s.schema_id = t.schema_id JOIN [$1].sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
    GROUP BY s.name, t.name"; }
  t_restored=$(sq_value "SELECT COUNT(*) FROM [$SCRATCH].sys.tables;")
  t_source=$(sq_value "SELECT COUNT(*) FROM [$DB_NAME].sys.tables;" 2>/dev/null || echo "?")
  echo "số bảng: khôi phục $t_restored – nguồn $t_source"
  [[ "${t_restored:-0}" -gt 0 ]] || { echo "LỖI: bản khôi phục không có bảng"; fail=1; }
  echo "15 bảng nhiều dòng nhất: bảng | dòng (khôi phục) | dòng (nguồn hiện tại)"
  sq -Q "SET NOCOUNT ON; SELECT TOP 15 LEFT(r.TableName, 40), r.RowCnt, s.RowCnt FROM ($(counts_for "$SCRATCH")) r
    LEFT JOIN ($(counts_for "$DB_NAME")) s ON s.TableName = r.TableName ORDER BY r.RowCnt DESC, r.TableName;" || true
  for t in core.Tenant core.LegalEntity core.AppUser; do
    n=$(sq_value "SELECT SUM(p.rows) FROM [$SCRATCH].sys.partitions p WHERE p.object_id = OBJECT_ID(N'[$SCRATCH].$t') AND p.index_id IN (0, 1);")
    echo "$t: ${n:-không có bảng}"
  done

  total=$(( $(date +%s) - started )); restore_s=$(( restored - started ))
  echo "== Kết quả: $([[ $fail -eq 0 ]] && echo ĐẠT || echo KHÔNG ĐẠT) – khôi phục ${restore_s}s, tổng ${total}s"
  exit $fail
} 2>&1 | tee "$REPORT"
status=${PIPESTATUS[0]}
log "Biên bản: $REPORT"
exit "$status"
