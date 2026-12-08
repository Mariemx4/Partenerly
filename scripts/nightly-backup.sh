#!/usr/bin/env bash
# Partnerly nightly off-site backup: stop web, backup.sh, start web, then an encrypted restic copy off the host.
#
#   scripts/nightly-backup.sh [compose-file] [local-dir]     e.g. from cron: 0 2 * * * cd /srv/partnerly && scripts/nightly-backup.sh compose.prod.yaml /srv/partnerly-backups
#
# Environment (put it in a root-only file and `source` it from cron):
#   RESTIC_REPOSITORY        e.g. sftp:u123456@u123456.your-storagebox.de:/partnerly   (the off-site Storage Box)
#   RESTIC_PASSWORD_FILE     file holding the restic password; keep a second copy OFF this server or the backups are unreadable
#   PARTNERLY_KEEP           restic forget flags (default: --keep-daily 7 --keep-weekly 4 --keep-monthly 3)
#   PARTNERLY_HEARTBEAT_URL  optional; pinged only after a fully successful run, so a missed ping raises the alert
# Run `restic init` once before the first night.
set -euo pipefail

COMPOSE=${1:-compose.prod.yaml}
OUT=${2:-/srv/partnerly-backups}
HERE=$(cd "$(dirname "$0")" && pwd)
: "${RESTIC_REPOSITORY:?Set RESTIC_REPOSITORY}"
read -r -a KEEP <<< "${PARTNERLY_KEEP:---keep-daily 7 --keep-weekly 4 --keep-monthly 3}"

# backup.sh needs every writer stopped (docs/security.md); the trap restarts web even when the capture fails.
docker compose -f "$COMPOSE" stop web
trap 'docker compose -f "$COMPOSE" start web' EXIT
"$HERE/backup.sh" "$COMPOSE" "$OUT"
docker compose -f "$COMPOSE" start web
trap - EXIT

restic backup --tag partnerly "$OUT"
restic forget --tag partnerly --prune "${KEEP[@]}"
# The local copies are only a staging area for restic: keep two days.
find "$OUT" -maxdepth 1 -type f \( -name 'db-*.dump' -o -name 'files-*.tgz' -o -name 'SHA256SUMS-*' \) -mtime +1 -delete

if [ -n "${PARTNERLY_HEARTBEAT_URL:-}" ]; then curl -fsS -m 10 --retry 3 "$PARTNERLY_HEARTBEAT_URL" > /dev/null; fi
echo "Nightly backup done"
