#!/usr/bin/env bash
# Restore drill (V4b E4): back up, restore into a scratch database, compare every table's row count with the source,
# check that the files archive is complete, then drop the scratch database (KEEP=1 keeps it).
#
#   scripts/restore-check.sh [compose-file] [output-dir]
set -euo pipefail
export MSYS_NO_PATHCONV=1

COMPOSE=${1:-compose.yaml}
OUT=${2:-backups}
DB=${PARTNERLY_DB:-partnerly}
OWNER=${PARTNERLY_DB_OWNER:-partnerly}
PROJECT=$(sed -n 's/^name: *//p' "$COMPOSE" | head -1)
VOLUME=${PARTNERLY_FILES_VOLUME:-${PROJECT}_files}
HERE=$(dirname "$0")

STAMP=$("$HERE/backup.sh" "$COMPOSE" "$OUT" | tail -1)
(cd "$OUT" && sha256sum -c "SHA256SUMS-$STAMP")
SCRATCH="partnerly_restore_check_$(echo "$STAMP" | tr 'A-Z' 'a-z')"
"$HERE/restore.sh" "$OUT/db-$STAMP.dump" "$SCRATCH" "" "$COMPOSE"

counts() {
  docker compose -f "$COMPOSE" exec -T db psql -U "$OWNER" -d "$1" -tA -c \
    "SELECT string_agg(format('%s=%s', t, (xpath('/row/c/text()', query_to_xml(format('SELECT count(*) AS c FROM public.%I', t), false, true, '')))[1]::text), ' ' ORDER BY t)
     FROM (SELECT table_name AS t FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE') x"
}
SOURCE=$(counts "$DB")
RESTORED=$(counts "$SCRATCH")
if [ "$SOURCE" != "$RESTORED" ]; then
  echo "Row counts differ between $DB and $SCRATCH" >&2
  diff <(tr ' ' '\n' <<<"$SOURCE") <(tr ' ' '\n' <<<"$RESTORED") >&2 || true
  exit 5
fi
TABLES=$(tr ' ' '\n' <<<"$SOURCE" | wc -l)

IN_VOLUME=$(docker run --rm -v "$VOLUME:/files:ro" alpine:3.20 sh -c 'find /files -type f | wc -l')
ABS_OUT=$(cd "$OUT" && (pwd -W 2>/dev/null || pwd))
IN_ARCHIVE=$(docker run --rm -v "$ABS_OUT:/backup:ro" alpine:3.20 sh -c "tar tzf /backup/files-$STAMP.tgz | grep -v '/\$' | wc -l")
if [ "$IN_VOLUME" != "$IN_ARCHIVE" ]; then
  echo "Files archive has $IN_ARCHIVE files, the volume $IN_VOLUME" >&2
  exit 6
fi

if [ "${KEEP:-0}" != "1" ]; then
  docker compose -f "$COMPOSE" exec -T db dropdb -U "$OWNER" "$SCRATCH"
fi
echo "Restore check passed: $TABLES tables with identical row counts, $IN_ARCHIVE files in the archive ($STAMP)."
