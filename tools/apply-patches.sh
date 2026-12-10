#!/bin/sh
# Apply the Android patches to the pinned upstream checkout (idempotent).
set -e
ROOT=$(cd "$(dirname "$0")/.." && pwd)
U=$ROOT/upstream/YgoMaster
for p in "$ROOT"/patches/*.patch; do
  if git -C "$U" apply --reverse --check "$p" 2>/dev/null; then echo "already applied: $(basename "$p")"
  else git -C "$U" apply "$p" && echo "applied: $(basename "$p")"; fi
done
