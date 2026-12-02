#!/usr/bin/env bash
# Builds the reduced mobile copies (assets/models/mobile) from the full-HD Tripo GLBs with meshoptimizer's gltfpack.
# The originals are never modified. Usage: scripts/make-mobile-models.sh  (needs node/npm; installs gltfpack into a temp dir)
set -euo pipefail
cd "$(dirname "$0")/.."
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
(cd "$tmp" && npm init -y >/dev/null && npm install gltfpack >/dev/null)
G="$tmp/node_modules/.bin/gltfpack"
mkdir -p assets/models/mobile assets/models/high
for m in cruiser jet torpedo missile; do "$G" -i "assets/models/$m.glb" -o "assets/models/mobile/$m.glb" -si 0.03 -se 0.02 -noq; done
"$G" -i assets/models/carrier.glb -o assets/models/mobile/carrier.glb -si 0.35 -noq   # -noq: the loader does not read KHR_mesh_quantization
# High tier: ~12% of the triangles, full textures (the raw Tripo meshes are ~150 MB each and run at ~30 fps)
for m in cruiser jet torpedo missile; do "$G" -i "assets/models/$m.glb" -o "assets/models/high/$m.glb" -si 0.12 -se 0.01 -noq; done
