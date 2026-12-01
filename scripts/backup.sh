#!/usr/bin/env bash
# Partnerly backup (V4b E4): the PostgreSQL database AND the uploaded-files volume, taken together.
#
#   scripts/backup.sh [compose-file] [output-dir]          e.g. scripts/backup.sh compose.prod.yaml /srv/backups
#
# Writes db-<stamp>.dump (pg_dump custom format), files-<stamp>.tgz (the files volume: blobs AND the quarantine folder)
# and SHA256SUMS-<stamp>. File records in the database point at blobs by key, so always keep both halves of one stamp.
# Environment: PARTNERLY_DB (default partnerly), PARTNERLY_DB_OWNER (default partnerly),
#              PARTNERLY_FILES_VOLUME (default <compose project name>_files).
# Copy the output off the host (and encrypt it there); retention is a hosting decision (see docs/security.md).
# Stop ALL web instances and other database/file writers before capture; restart after completion.
# These copies are sequential, not an atomic snapshot. See docs/security.md.
set -euo pipefail
export MSYS_NO_PATHCONV=1   # Git Bash on Windows: keep container paths as written

COMPOSE=${1:-compose.yaml}
OUT=${2:-backups}
DB=${PARTNERLY_DB:-partnerly}
OWNER=${PARTNERLY_DB_OWNER:-partnerly}
PROJECT=$(sed -n 's/^name: *//p' "$COMPOSE" | head -1)
VOLUME=${PARTNERLY_FILES_VOLUME:-${PROJECT}_files}
STAMP=$(date -u +%Y%m%dT%H%M%SZ)

mkdir -p "$OUT"
ABS_OUT=$(cd "$OUT" && (pwd -W 2>/dev/null || pwd))

echo "Dumping database $DB ..."
docker compose -f "$COMPOSE" exec -T db pg_dump -U "$OWNER" -d "$DB" -Fc -f "/tmp/partnerly-$STAMP.dump"
docker compose -f "$COMPOSE" cp "db:/tmp/partnerly-$STAMP.dump" "$OUT/db-$STAMP.dump"
docker compose -f "$COMPOSE" exec -T db rm -f "/tmp/partnerly-$STAMP.dump"

echo "Archiving volume $VOLUME ..."
docker run --rm -v "$VOLUME:/files:ro" -v "$ABS_OUT:/backup" alpine:3.20 tar czf "/backup/files-$STAMP.tgz" -C /files .

(cd "$OUT" && sha256sum "db-$STAMP.dump" "files-$STAMP.tgz" > "SHA256SUMS-$STAMP")
echo "Backup $STAMP written to $OUT"
echo "$STAMP"
