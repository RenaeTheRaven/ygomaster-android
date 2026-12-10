#!/bin/sh
# Apply the Android patches to the pinned upstream checkout (idempotent).
set -e
ROOT=$(cd "$(dirname "$0")/.." && pwd)
U=$ROOT/upstream/YgoMaster
for p in "$ROOT"/patches/*.patch; do
  if git -C "$U" apply --reverse --check "$p" 2>/dev/null; then echo "already applied: $(basename "$p")"
  elif git -C "$U" apply "$p"; then echo "applied: $(basename "$p")"
  else
    echo "cannot apply $(basename "$p"): upstream has an older version of the patches applied." >&2
    echo "reset it with: git -C upstream/YgoMaster checkout -- . && $0" >&2
    exit 1
  fi
done
