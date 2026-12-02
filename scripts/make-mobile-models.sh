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
# Per-tier unique models (tiers 16-19): raw exports live in assets/models/raw/<kind>_<tier>.glb (gitignored, ~150 MB each)
for m in torpedo missile jet; do for t in 16 17 18 19; do
  [ -f "assets/models/raw/${m}_$t.glb" ] || continue
  "$G" -i "assets/models/raw/${m}_$t.glb" -o "assets/models/mobile/${m}_$t.glb" -si 0.03 -se 0.02 -noq
  "$G" -i "assets/models/raw/${m}_$t.glb" -o "assets/models/high/${m}_$t.glb" -si 0.12 -se 0.01 -noq
done; done
# Cinematic models (ICBM + orbital satellite): raw exports in assets/models/raw/{icbm,satellite}.glb
for m in icbm satellite; do
  [ -f "assets/models/raw/$m.glb" ] || continue
  "$G" -i "assets/models/raw/$m.glb" -o "assets/models/mobile/$m.glb" -si 0.04 -se 0.02 -noq
  "$G" -i "assets/models/raw/$m.glb" -o "assets/models/high/$m.glb" -si 0.15 -se 0.01 -noq
done
