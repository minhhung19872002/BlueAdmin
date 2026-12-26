#!/usr/bin/env bash
# BlueAdmin production upgrade and rollback (docs/06-van-hanh.md section 6).
#
#   deploy/upgrade.sh check              checks only, changes nothing
#   deploy/upgrade.sh backup             PostgreSQL backup into deploy/backups/
#   deploy/upgrade.sh upgrade            check, build, show pending migrations, back up, start, wait for /healthz; nothing changes if it stops before "start"
#   deploy/upgrade.sh rollback <stamp>   restore the backup of <stamp>, run the image kept at <stamp>, wait for /healthz
#   deploy/upgrade.sh list               backups and kept images
#
# Environment: BA_ENV_FILE (default deploy/.env), BA_COMPOSE_FILES (default deploy/docker-compose.yml; separate several with ':',
# e.g. deploy/docker-compose.yml:deploy/docker-compose.blueid-dev.yml), BA_PROJECT (compose project, default blueadmin),
# BA_BACKUP_DIR (default deploy/backups), BA_HEALTH_TIMEOUT (seconds, default 180). GITHUB_PACKAGES_TOKEN is needed to build.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
env_file="${BA_ENV_FILE:-deploy/.env}"
project="${BA_PROJECT:-blueadmin}"
backup_dir="${BA_BACKUP_DIR:-deploy/backups}"
health_timeout="${BA_HEALTH_TIMEOUT:-180}"

compose_args=(-p "$project" --env-file "$env_file")
IFS=':' read -r -a files <<< "${BA_COMPOSE_FILES:-deploy/docker-compose.yml}"
for f in "${files[@]}"; do compose_args+=(-f "$f"); done
dc() { docker compose "${compose_args[@]}" "$@"; }

say() { printf '%s\n' "$*"; }
fail() { printf 'upgrade: %s\n' "$*" >&2; exit 1; }

# Value of a variable as compose sees it (env file, then environment).
env_value() {
  local v
  v="$(grep -E "^$1=" "$env_file" 2>/dev/null | tail -1 | cut -d= -f2- || true)"
  v="${v%$'\r'}"
  case "$v" in
    \"*) v="${v#\"}"; v="${v%%\"*}" ;;
    \'*) v="${v#\'}"; v="${v%%\'*}" ;;
    *) v="${v%%[[:space:]]#*}"; v="${v%"${v##*[![:space:]]}"}" ;;
  esac
  printf '%s' "${!1:-$v}"
}

image="$(env_value BA_IMAGE)"; image="${image:-blueadmin/api:latest}"
repo="${image%:*}"
site="$(env_value BA_SITE)"; site="${site:-localhost}"

# Also of a stopped or crashed api: its image is what a rollback needs.
running_image_id() {
  local id
  id="$(dc ps -aq api 2>/dev/null || true)"
  [ -n "$id" ] && docker inspect -f '{{.Image}}' "$id" 2>/dev/null || true
}

wait_healthy() {
  # Asked from the postgres container: a shared host runs without this stack's Caddy (docker-compose.vm.yml).
  local deadline=$((SECONDS + health_timeout)) state
  say "Waiting up to ${health_timeout}s for /healthz…"
  while [ $SECONDS -lt $deadline ]; do
    state="$(docker inspect -f '{{.State.Status}} {{.RestartCount}}' "$(dc ps -aq api)" 2>/dev/null || echo "missing 0")"
    if [ "${state%% *}" = running ] && dc exec -T postgres wget -qO- --header "Host: $site" http://api:8080/healthz 2>/dev/null | grep -q OPERATIONAL; then
      say "api is up: /healthz OPERATIONAL"
      return 0
    fi
    sleep 3
  done
  say "api did not come up. Last log lines:"
  dc logs --tail 40 api || true
  return 1
}

postgres_answers() { dc exec -T postgres pg_isready -U blueadmin >/dev/null 2>&1; }

check() {
  local ok=1 key free_kb need_kb size
  command -v docker >/dev/null || fail "docker is not installed"
  [ -f "$env_file" ] || fail "no $env_file (docs/06 sections 2 and 3)"
  dc config -q || fail "compose configuration is not valid (missing BA_DB_PASSWORD, BA_BLUEID_ISSUER or BA_BLUEID_RESOURCE?)"
  key="$(env_value BA_CLIENT_KEY_FILE)"; key="${key:-./secrets/blueadmin-client.key.pem}"
  case "$key" in /* | [A-Za-z]:*) ;; *) key="deploy/${key#./}" ;; esac
  if [ ! -f "$key" ]; then
    say "FAIL  client key $key is missing (B-01)"; ok=0
  elif ! grep -q -- '-----BEGIN .*PRIVATE KEY-----' "$key"; then
    say "FAIL  client key $key is not a PEM private key (docs/06 section 2)"; ok=0
  fi
  if [ -z "$(dc ps -q postgres 2>/dev/null)" ]; then
    say "FAIL  postgres is not running: start the stack first (docs/06 section 3)"; ok=0
  elif ! postgres_answers; then
    say "FAIL  postgres does not answer"; ok=0
  else
    size="$(dc exec -T postgres psql -U blueadmin -d blueadmin -Atc "SELECT pg_database_size('blueadmin')" | tr -d '\r')"
    mkdir -p "$backup_dir"
    free_kb="$(df -Pk "$backup_dir" | awk 'NR==2 {print $4}')"
    need_kb=$(( size / 1024 * 2 + 102400 ))
    if [ "$free_kb" -lt "$need_kb" ]; then
      say "FAIL  $backup_dir has $((free_kb / 1024)) MB free, the backup needs about $((need_kb / 1024)) MB"; ok=0
    else
      say "ok    database $((size / 1024 / 1024)) MB, $((free_kb / 1024)) MB free for backups"
    fi
  fi
  if [ -n "$(running_image_id)" ]; then say "ok    current api image $(running_image_id | cut -c1-19)"; else say "note  there is no api container (first install?)"; fi
  if [ -z "${GITHUB_PACKAGES_TOKEN:-}" ]; then
    if [ "${1:-}" = build ]; then say "FAIL  GITHUB_PACKAGES_TOKEN is not set (read:packages, needed to build)"; ok=0; else say "note  GITHUB_PACKAGES_TOKEN is not set (needed to upgrade)"; fi
  fi
  git diff --quiet HEAD 2>/dev/null || say "note  the working tree has uncommitted changes; they go into the image"
  say "ok    source $(git rev-parse --short HEAD 2>/dev/null || echo unknown)"
  [ $ok = 1 ] || fail "checks failed, nothing was changed"
}

# Reads the whole file: "pg_restore -l" only reads the table of contents at its start, so it accepts a backup that was cut off.
readable() { dc exec -T postgres pg_restore -f - < "$1" > /dev/null; }

backup() {
  local dump="$backup_dir/blueadmin-$1.dump" try
  mkdir -p "$backup_dir"
  # A backup that cannot be read back is no backup; on a busy machine the end of the stream can get lost although pg_dump succeeds.
  for try in 1 2 3; do
    # Customer data: readable by the account that runs this only.
    (umask 077; dc exec -T postgres pg_dump -U blueadmin -Fc blueadmin > "$dump.part") && readable "$dump.part" && break
    rm -f "$dump.part"
    if [ $try = 3 ]; then
      say "The backup could not be written completely (free space in $backup_dir?)"
      return 1
    fi
    say "The backup is not complete, writing it again"
  done
  mv "$dump.part" "$dump" || return 1
  say "Backup $dump ($(du -k "$dump" | cut -f1) KB)"
}

migrations_report() {
  # Read-only: this build's migrations against the database (dotnet BlueAdmin.Api.dll migrations).
  local out reason code=0
  out="$(dc run --rm --no-deps -T api migrations 2>&1)" || code=$?
  printf '%s\n' "$out" | grep -E '^\{"known"' || true
  # A wrong password or an unreadable key says so only in the error output.
  if [ $code != 0 ] && [ $code != 3 ]; then
    reason="$(printf '%s\n' "$out" | grep -E 'Exception|[Ee]rror' | grep -vE '^ +at ' | head -4 || true)"
    printf '%s\n' "${reason:-$(printf '%s\n' "$out" | tail -4)}" | cut -c1-300 >&2
  fi
  return $code
}

upgrade() {
  local stamp kept="" old new code=0
  check build
  stamp="$(date +%Y%m%d-%H%M%S)"
  old="$(running_image_id)"
  if [ -n "$old" ]; then
    kept="$repo:pre-$stamp"
    docker image tag "$old" "$kept"
  fi
  # Until the new image starts, a failure leaves the tag compose runs on the old image: a later plain "up -d" must not start the new one.
  not_started() {
    if [ -n "$kept" ]; then
      docker image tag "$kept" "$image"
      docker image rm "$kept" > /dev/null
    fi
    fail "$1: nothing started, api was not changed"
  }
  # --pull: the runtime image gets its security fixes too.
  dc build --pull api || not_started "the build failed"
  new="$(docker image inspect -f '{{.Id}}' "$image")"
  say "Migrations of the new build against the database:"
  migrations_report || code=$?
  if [ $code = 3 ]; then
    not_started "the database is newer than this build (see unknown above), check out a newer version"
  elif [ $code != 0 ]; then
    not_started "the new build could not read the database (exit $code)"
  fi
  # After the build, which takes minutes: a rollback loses what was written since the backup.
  backup "$stamp" || not_started "no backup"
  if [ -n "$kept" ]; then
    printf '%s\n' "$kept" > "$backup_dir/blueadmin-$stamp.image"
    say "Kept the previous image as $kept"
  fi
  docker image tag "$image" "$repo:$(git rev-parse --short HEAD 2>/dev/null || echo "$stamp")"
  if ! dc up -d --no-build api || ! wait_healthy; then
    say "Upgrade failed. Roll back with: deploy/upgrade.sh rollback $stamp"
    exit 1
  fi
  say "Upgraded to $(git rev-parse --short HEAD 2>/dev/null || echo "$new"). Roll back if needed: deploy/upgrade.sh rollback $stamp"
}

restore_sql() { dc exec -T postgres psql -q -U blueadmin -d postgres -v ON_ERROR_STOP=1 "$@"; }

rollback() {
  local stamp="${1:-}" dump kept
  [ -n "$stamp" ] || fail "usage: deploy/upgrade.sh rollback <stamp>   (deploy/upgrade.sh list)"
  dump="$backup_dir/blueadmin-$stamp.dump"
  [ -f "$dump" ] || fail "no backup $dump"
  [ -f "$backup_dir/blueadmin-$stamp.image" ] || fail "no image kept at $stamp (first install): restore by hand, docs/06 section 5"
  kept="$(cat "$backup_dir/blueadmin-$stamp.image")"
  docker image inspect "$kept" > /dev/null 2>&1 || fail "image $kept is gone"
  postgres_answers || fail "postgres is not running or does not answer: nothing changed (start it: docs/06 section 3)"
  readable "$dump" || fail "backup $dump cannot be read to its end: nothing changed"
  say "Rolling back to $kept with $dump: changes made since the upgrade are lost."
  # Restored next to the current database first: a restore that fails (full disk) leaves api and its data as they are.
  if ! { restore_sql -c "DROP DATABASE IF EXISTS blueadmin_restore WITH (FORCE)" -c "CREATE DATABASE blueadmin_restore OWNER blueadmin" &&
    dc exec -T postgres pg_restore -U blueadmin -d blueadmin_restore --no-owner --exit-on-error < "$dump"; }; then
    restore_sql -c "DROP DATABASE IF EXISTS blueadmin_restore WITH (FORCE)" || true
    fail "the backup could not be restored (free space for postgres?): nothing changed"
  fi
  dc stop api
  restore_sql -c "DROP DATABASE IF EXISTS blueadmin WITH (FORCE)" -c "ALTER DATABASE blueadmin_restore RENAME TO blueadmin" ||
    fail "the restored database could not take its place; api is stopped, run the rollback again"
  # The kept image becomes the one compose runs, so a later plain "up -d" does not bring the new build back.
  docker image tag "$kept" "$image"
  { dc up -d --no-build --force-recreate api && wait_healthy; } || fail "the old image did not come up either; see the log above"
  say "Rolled back to $kept. Check the audit chain: GET /api/audit/verify (docs/06 section 5)."
}

list() {
  mkdir -p "$backup_dir"
  ls -1 "$backup_dir" | sed -n 's/^blueadmin-\(.*\)\.dump$/\1/p' | while read -r s; do
    printf '%s  %s KB  %s\n' "$s" "$(du -k "$backup_dir/blueadmin-$s.dump" | cut -f1)" "$(cat "$backup_dir/blueadmin-$s.image" 2>/dev/null || echo '(no image kept)')"
  done
}

case "${1:-}" in
  check) check build ;;
  backup) check; backup "$(date +%Y%m%d-%H%M%S)" || fail "no backup" ;;
  upgrade) upgrade ;;
  rollback) rollback "${2:-}" ;;
  list) list ;;
  *) sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//'; exit 2 ;;
esac
