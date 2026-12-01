#!/usr/bin/env bash
# Self-test of tools/ci/install-browser-deps.sh with a stub installer
# (WI-0214). The stub's first run starts a child in its own session that holds
# a file lock for ten minutes (as sudo's apt-get did) and then outlives its
# timeout; the script must end that child, so the second run can take the lock,
# run the dpkg-configure step in between, and succeed.
#
#   tools/ci/test-install-browser-deps.sh
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
lock="$work/lock-frontend"
: > "$lock"

cat > "$work/stub.sh" <<STUB
#!/usr/bin/env bash
n=\$(cat "$work/n" 2>/dev/null || echo 0); n=\$((n + 1)); echo "\$n" > "$work/n"
if [ "\$n" -eq 1 ]; then
  # A child in a session of its own, holding the lock, that a timeout of this
  # process does not reach.
  setsid python3 -I -c 'import fcntl,os,time,sys
f=open(sys.argv[1]); fcntl.flock(f, fcntl.LOCK_EX)
open(sys.argv[2],"w").write(str(os.getpid()))
time.sleep(600)' "$lock" "$work/holder.pid" &
  sleep 600
else
  flock -n -E 99 "$lock" true || exit 99   # 99: the lock is still held
  echo "attempt \$n took the lock"
fi
STUB
chmod +x "$work/stub.sh"

fail() { echo "FAIL  $*" >&2; exit 1; }

APT_ARCHIVE_CACHE="$work/cache" DEPS_ATTEMPTS=3 DEPS_ATTEMPT_SECONDS=4 DEPS_RETRY_DELAY=1 DEPS_LOCK_WAIT=20 \
  DEPS_LOCK_FILE="$lock" DEPS_CONFIGURE_COMMAND="touch $work/configured" DEPS_COMMAND="$work/stub.sh" \
  "$here/install-browser-deps.sh" firefox || fail "the installer did not recover (exit $?)"

holder="$(cat "$work/holder.pid" 2>/dev/null)"
[ -n "$holder" ] || fail "the stub never started its lock-holding child"
if kill -0 "$holder" 2>/dev/null; then kill -KILL "$holder" 2>/dev/null; fail "the lock-holding child $holder survived"; fi
[ "$(cat "$work/n")" = 2 ] || fail "expected two attempts, saw $(cat "$work/n")"
[ -e "$work/configured" ] || fail "dpkg --configure -a was not run between attempts"
[ -e "$lock" ] || fail "the lock file was deleted"
echo "PASS  a timed-out attempt's lock-holding child was ended, dpkg was configured, and the retry took the lock"
