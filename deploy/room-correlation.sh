#!/usr/bin/env bash
# Prints the operational correlation id of a room (OWNER decision 18): the value
# the host stores in aevor.fault_log.room_correlation for faults of that room.
#
#   AEVOR__OPERATIONS__CORRELATIONKEY=<the host's key> deploy/room-correlation.sh <room id>
#
# Then: SELECT * FROM aevor.fault_log WHERE room_correlation = '<printed id>';
#
# It is the first 16 bytes, in hex, of HMAC-SHA256 under the key over
# "aevor.operational-correlation.room:<room id>" (Aevor.Session
# OperationalCorrelation). The key is read from the environment only, never an
# argument, so it is not in the process table; it is never printed.
set -euo pipefail
[ "$#" -eq 1 ] && [ -n "$1" ] || { echo "usage: AEVOR__OPERATIONS__CORRELATIONKEY=... $0 <room id>" >&2; exit 2; }
[ -n "${AEVOR__OPERATIONS__CORRELATIONKEY:-}" ] || { echo "room-correlation: AEVOR__OPERATIONS__CORRELATIONKEY is not set" >&2; exit 1; }
python3 -I -c '
import hashlib, hmac, os, sys
key = os.environ["AEVOR__OPERATIONS__CORRELATIONKEY"].strip().encode()
if len(key) < 32:
    sys.exit("room-correlation: the key is shorter than 32 characters")
msg = ("aevor.operational-correlation.room:" + sys.argv[1]).encode()
print(hmac.new(key, msg, hashlib.sha256).digest()[:16].hex())
' "$1"
