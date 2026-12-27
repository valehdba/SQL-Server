#!/usr/bin/env bash
# Run every scenario in order on a freshly built lab. Logs go to lab/out/.
set -euo pipefail
cd "$(dirname "$0")"
for s in scenarios/${1:-s}*.sh; do
    [[ "$s" == scenarios/lib.sh ]] && continue
    name="$(basename "$s" .sh)"
    if "$s" > "out/${name}.log" 2>&1; then echo "PASS $name"; else echo "FAIL $name"; fi
done
