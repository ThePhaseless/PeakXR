#!/bin/bash
# usage: batch_render.sh name...  (renders today's plane and the best mesh planes from $PEAKXR_MESH_DATA/all.jsonl)
DATA=${PEAKXR_MESH_DATA:-${TMPDIR:-/tmp}/peakxr-mesh}
cd "$(dirname "$0")"
export DATA
for n in "$@"; do
  specs=$(python3 -I - "$n" <<'PY'
import json, sys
import os
for l in open(os.environ["DATA"] + "/all.jsonl"):
    r = json.loads(l)
    if r["name"] != sys.argv[1]: continue
    ps = [r["today"]] + r["whole"][:1] + r["region"][:1]
    out = []
    for p in ps:
        s = " ".join(f"{x:.4f}" for x in p["plane"])
        if s not in out: out.append(s)
    print("\n".join(out))
PY
)
  mapfile -t arr <<< "$specs"
  safe=$(echo "$n" | tr ' ' '_')
  uv run --offline --no-project --with numpy python -I render.py "$n" "$DATA/r_$safe.png" "${arr[@]}" &
done
wait
