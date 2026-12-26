#!/usr/bin/env bash
# deploy/upgrade.sh against a fake docker (no containers, no network): bash tests/deploy/upgrade.test.sh
# The fake keeps image tags as files and logs every call; FAIL_AT makes one step fail.
set -uo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
mkdir -p "$tmp/bin" "$tmp/tags" "$tmp/repo/deploy/secrets"
cp "$root/deploy/upgrade.sh" "$tmp/repo/deploy/"

cat > "$tmp/bin/docker" <<'FAKE'
#!/usr/bin/env bash
a="$*"; echo "$a" >> "$FAKE/log"
tagfile() { printf '%s/tags/%s' "$FAKE" "$(printf '%s' "$1" | tr '/:' '__')"; }
case "$a" in
  "image tag "*) if [ -f "$(tagfile "$3")" ]; then cat "$(tagfile "$3")"; else echo "$3"; fi > "$FAKE/t"; mv "$FAKE/t" "$(tagfile "$4")" ;;
  "image rm "*) rm "$(tagfile "$3")" ;;
  "image inspect -f"*) cat "$(tagfile "$5")" ;;
  "image inspect "*) [ -f "$(tagfile "$3")" ] ;;
  "inspect -f {{.Image}}"*) echo old-image ;;
  "inspect -f"*) echo "running 0" ;;
  *" ps -aq api") echo api-id ;;
  *" ps -q api") [ "${API:-up}" = stopped ] || echo api-id ;;
  *" ps -q postgres") echo pg-id ;;
  *pg_isready*) [ "${FAIL_AT:-}" != postgres ] ;;
  *pg_database_size*) echo 1000000 ;;
  *pg_dump*) printf dump; [ "${FAIL_AT:-}" != dump ] ;;
  *"pg_restore -f -"*) cat > /dev/null ;;
  *"pg_restore -U"*) cat > /dev/null; [ "${FAIL_AT:-}" != restore ] ;;
  *" build --pull api"*) [ "${FAIL_AT:-}" != build ] && echo new-image > "$(tagfile blueadmin/api:latest)" ;;
  *"api migrations"*)
    if [ "${FAIL_AT:-}" = migrations ]; then echo "Npgsql.PostgresException: password authentication failed" >&2; exit 134; fi
    echo '{"known":[]}' ;;
  *" exec -T caddy "*) exit 1 ;; # not running on a shared host
  *healthz*) [ "${FAIL_AT:-}" != health ] && echo OPERATIONAL ;;
esac
FAKE
chmod +x "$tmp/bin/docker"
export FAKE="$tmp" PATH="$tmp/bin:$PATH" GITHUB_PACKAGES_TOKEN=x BA_HEALTH_TIMEOUT=1
cd "$tmp/repo"

failed=0
reset() {
  rm -rf "$tmp/tags" "$tmp/log" deploy/backups; mkdir "$tmp/tags"; echo old-image > "$tmp/tags/blueadmin_api_latest"
  printf '%s\n' '-----BEGIN PRIVATE KEY-----' > deploy/secrets/blueadmin-client.key.pem
  echo 'BA_SITE=localhost' > deploy/.env
}
run() { out="$(bash deploy/upgrade.sh "$@" 2>&1)"; code=$?; }
expect() { # description, command…
  local what="$1"; shift
  if "$@"; then echo "ok    $what"; else echo "FAIL  $what"; printf '%s\n' "$out" | sed 's/^/      /'; failed=1; fi
}
latest() { [ "$(cat "$tmp/tags/blueadmin_api_latest")" = "$1" ]; }
says() { printf '%s' "$out" | grep -qF -- "$1"; }
exits() { [ "$code" = "$1" ]; }
called() { grep -qF -- "$1" "$tmp/log"; }
not() { ! "$@"; }
stamp() { bash deploy/upgrade.sh list | head -1 | cut -d' ' -f1; }
before() { [ "$(grep -nF -- "$1" "$tmp/log" | head -1 | cut -d: -f1)" -lt "$(grep -nF -- "$2" "$tmp/log" | head -1 | cut -d: -f1)" ]; }

reset; run upgrade
expect "upgrade works without this stack's Caddy" exits 0
expect "the backup is taken after the build" before " build --pull" pg_dump
expect "the backup is readable by its owner only" [ "$(stat -c %a "deploy/backups/blueadmin-$(stamp).dump")" = 600 ]
expect "the previous image is kept" grep -q old-image "$tmp/tags/blueadmin_api_pre-$(stamp)"

for step in build migrations dump; do
  reset; FAIL_AT=$step run upgrade
  expect "failure at $step: exit 1" exits 1
  expect "failure at $step: api is not started" not called " up -d"
  expect "failure at $step: a later 'up -d' still runs the old image" latest old-image
  expect "failure at $step: no half backup is listed" [ -z "$(stamp)" ]
  [ $step != migrations ] || expect "the reason is shown" says "password authentication failed"
done

reset; FAIL_AT=health run upgrade
expect "unhealthy new image: says how to roll back" says "rollback $(stamp)"
run rollback "$(stamp)"
expect "and that rollback works" exits 0
expect "and brings the old image back" latest old-image

reset; API=stopped run upgrade
expect "a stopped api still leaves a rollback" [ -f "deploy/backups/blueadmin-$(stamp).image" ]

reset; run upgrade; s="$(stamp)"; : > "$tmp/log"; FAIL_AT=restore run rollback "$s"
expect "failed restore: exit 1" exits 1
expect "failed restore: api keeps running" not called "stop api"
expect "failed restore: the database is not dropped" not called "DROP DATABASE IF EXISTS blueadmin WITH"
expect "failed restore: the image is not changed" latest new-image
FAIL_AT=postgres run rollback "$s"
expect "postgres down is not reported as a bad backup" says "postgres is not running"

reset; echo garbage > deploy/secrets/blueadmin-client.key.pem; run check
expect "a key file that is no key is refused" says "is not a PEM private key"

reset
for line in "BA_CLIENT_KEY_FILE='./secrets/k.pem' # note" 'BA_CLIENT_KEY_FILE="./secrets/k.pem"' $'BA_CLIENT_KEY_FILE=./secrets/k.pem\r'; do
  cp deploy/secrets/blueadmin-client.key.pem deploy/secrets/k.pem; echo "$line" > deploy/.env; run check
  expect "reads $(printf '%q' "$line")" exits 0
done
exit $failed
