#!/usr/bin/env bash
# Partnerly restore (V4b E4).
#
#   scripts/restore.sh <db-dump> <target-database> [files-archive] [compose-file]
#
# Restores a dump into <target-database>, which must NOT exist yet (restore into a new database, check it, then switch
# the connection strings; never restore over the live database while the web app runs). With [files-archive] and
# PARTNERLY_RESTORE_FILES_VOLUME set, the archive is extracted into that volume, which must be empty.
# The dump carries the grants of the runtime role; run the migrate step afterwards so the role and grants are current.
set -euo pipefail
export MSYS_NO_PATHCONV=1

DUMP=${1:?db dump file}
TARGET=${2:?target database}
ARCHIVE=${3:-}
COMPOSE=${4:-compose.yaml}
OWNER=${PARTNERLY_DB_OWNER:-partnerly}

[[ "$TARGET" =~ ^[a-z_][a-z0-9_]{0,62}$ ]] || { echo "Invalid database name: $TARGET" >&2; exit 2; }
STAMP=$(date -u +%Y%m%dT%H%M%SZ)

if docker compose -f "$COMPOSE" exec -T db psql -U "$OWNER" -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = '$TARGET'" | grep -q 1; then
  echo "Database $TARGET already exists; restore into a new database." >&2
  exit 3
fi
docker compose -f "$COMPOSE" cp "$DUMP" "db:/tmp/restore-$STAMP.dump"
docker compose -f "$COMPOSE" exec -T db createdb -U "$OWNER" "$TARGET"
docker compose -f "$COMPOSE" exec -T db pg_restore -U "$OWNER" -d "$TARGET" --exit-on-error "/tmp/restore-$STAMP.dump"
docker compose -f "$COMPOSE" exec -T db rm -f "/tmp/restore-$STAMP.dump"
echo "Database restored into $TARGET."

if [ -n "$ARCHIVE" ]; then
  VOLUME=${PARTNERLY_RESTORE_FILES_VOLUME:?set PARTNERLY_RESTORE_FILES_VOLUME to the (empty) volume to restore files into}
  ABS_DIR=$(cd "$(dirname "$ARCHIVE")" && (pwd -W 2>/dev/null || pwd))
  docker run --rm -v "$VOLUME:/files" -v "$ABS_DIR:/backup:ro" alpine:3.20 sh -c \
    "[ -z \"\$(ls -A /files)\" ] || { echo 'Volume $VOLUME is not empty' >&2; exit 4; }; tar xzf /backup/$(basename "$ARCHIVE") -C /files"
  echo "Files restored into volume $VOLUME."
fi
