#!/bin/bash
# Remakes Assets/Resources/MapGenThumbs: one 512 m 1v1 per style and biome
# (seed 4242), its preview.png scaled to 160 px. The previews are drawn from
# the generator's own colours, so no game data goes into them.
set -e
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
dotnet build Tools~/SanMapGen -c Release -v q
for st in Highlands Canyons Rift Crater Lakes Coast; do
  for bi in Highlands Desert Winter; do
    dotnet run --no-build -c Release --project Tools~/SanMapGen -- --seed 4242 --size 512 --players 2 \
      --style $st --biome $bi --name T_${st}_${bi} --out "$tmp" | tail -1 &
  done
  wait
done
mkdir -p Assets/Resources/MapGenThumbs
python - "$tmp" <<'PY'
import sys
from PIL import Image
for st in ['Highlands','Canyons','Rift','Crater','Lakes','Coast']:
    for bi in ['Highlands','Desert','Winter']:
        im = Image.open(f'{sys.argv[1]}/T_{st}_{bi}/preview.png').convert('RGB').resize((160, 160), Image.LANCZOS)
        im.save(f'Assets/Resources/MapGenThumbs/{st}_{bi}.png', optimize=True)
PY
rm -rf "$tmp"
