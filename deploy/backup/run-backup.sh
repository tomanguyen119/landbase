#!/usr/bin/env bash
# Host-side entry point for cron (ADR-101): one command per schedule line, each step logged; exit code ≠ 0 on any failure.
#   deploy/backup/run-backup.sh full|diff|log|files|prune|restore-test
# Suggested crontab (root, server time Asia/Ho_Chi_Minh) – see RUNBOOK §6:
#   */15 * * * *  /opt/landcore/deploy/backup/run-backup.sh log          >> /var/log/landcore-backup.log 2>&1
#   15 1 * * *    /opt/landcore/deploy/backup/run-backup.sh full         >> /var/log/landcore-backup.log 2>&1
#   15 7,13,19 * * * /opt/landcore/deploy/backup/run-backup.sh diff      >> /var/log/landcore-backup.log 2>&1
#   40 * * * *    /opt/landcore/deploy/backup/run-backup.sh files        >> /var/log/landcore-backup.log 2>&1
#   30 3 * * *    /opt/landcore/deploy/backup/run-backup.sh prune        >> /var/log/landcore-backup.log 2>&1
#   30 4 * * 0    /opt/landcore/deploy/backup/run-backup.sh restore-test >> /var/log/landcore-backup.log 2>&1
set -euo pipefail
cd "$(dirname "$0")/.."
COMPOSE=(docker compose -f docker-compose.prod.yml --profile tools)
run_sql()     { "${COMPOSE[@]}" run --rm -T backup-sql /opt/landcore/backup/"$@"; }
run_offsite() { "${COMPOSE[@]}" run --rm -T backup-offsite /opt/landcore/backup/offsite.sh "$@"; }
# Serialise: a 15-minute log backup never overlaps a long full backup.
exec 9>/tmp/landcore-backup.lock
flock -w 3600 9

case "${1:-}" in
  full|diff|log) run_sql sql-backup.sh "$1"; run_offsite push-sql ;;
  files)         run_offsite push-files ;;
  prune)         run_offsite prune ;;
  restore-test)  run_sql restore-test.sh ;;
  *) echo "Cách dùng: run-backup.sh full|diff|log|files|prune|restore-test" >&2; exit 2 ;;
esac
