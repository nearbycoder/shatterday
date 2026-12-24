#!/usr/bin/env bash
# Build the browser version and pack it for a plain static host (GitHub Pages: no Content-Encoding, no threads).
#   tools/build-web.sh              → builds/web/ from a release build
#   tools/build-web.sh --pack       → packs the last builds/web-raw again (page or audio changes only)
# Unity's files are gzipped here and unpacked by the page itself (shell.js, DecompressionStream). Each one is named after
# its contents, so a page never mixes files of two versions. The music and voices go in audio/, streamed as needed.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
RAW="$ROOT/builds/web-raw"; OUT="$ROOT/builds/web"
[ "${1:-}" = "--pack" ] || "$ROOT/tools/unity-batch.sh" -buildTarget WebGL -executeMethod Shatterday.EditorTools.CI.BuildWeb
[ -f "$RAW/Build/web-raw.wasm" ] || { echo "no build in $RAW" >&2; exit 1; }

rm -rf "$OUT"; mkdir -p "$OUT/build" "$OUT/audio"
# the page comes from the project, so --pack picks up its edits
cp -r "$ROOT/Shatterday/Assets/WebGLTemplates/Shatterday/shell" "$OUT/shell"
find "$OUT/shell" -name '*.meta' -delete
for d in Music VO; do
  mkdir -p "$OUT/audio/$d"; cp "$ROOT/Shatterday/Assets/Shatterday/Resources/Audio/$d"/*.mp3 "$OUT/audio/$d/"
done

python3 - "$ROOT" "$RAW" "$OUT" <<'PY'
import gzip, hashlib, json, os, re, sys, zlib
root, raw, out = sys.argv[1:]
def pack(name, short):
    data = open(f"{raw}/Build/web-raw.{name}", "rb").read()
    if name == "framework.js":      # the engine tells the console about every sound it hasn't decoded yet
        data, n = re.subn(rb'console\.log\("Trying to get [a-z ]*of sound which is not loaded[^"]*"\);?', b"", data)
        assert n, "the engine's sound messages have changed"
    h = hashlib.sha256(data).hexdigest()[:10]
    c = zlib.compressobj(9, zlib.DEFLATED, 31, 9)       # gzip wrapper, no time stamp
    z = c.compress(data) + c.flush()
    path = f"build/{short}.{h}.gz"
    open(f"{out}/{path}", "wb").write(z)
    print(f"  {name:13} {len(data)/1e6:7.1f} MB → {len(z)/1e6:6.1f} MB")
    return {"url": path, "size": len(z)}
b = {"framework": pack("framework.js", "framework"), "code": pack("wasm", "code"), "data": pack("data", "data")}
loader = open(f"{raw}/Build/web-raw.loader.js", "rb").read()
b["loader"] = f"build/loader.{hashlib.sha256(loader).hexdigest()[:10]}.js"
open(f"{out}/{b['loader']}", "wb").write(loader)
version = re.search(r"bundleVersion: (\S+)", open(f"{root}/Shatterday/ProjectSettings/ProjectSettings.asset").read()).group(1)
b["version"] = version; b["audio"] = "audio/"
html = open(f"{root}/Shatterday/Assets/WebGLTemplates/Shatterday/index.html").read()
html, n = re.subn(r"/\*BUILD\*/.*?/\*END\*/", lambda m: json.dumps(b), html, flags=re.S)
assert n == 1 and "{{{" not in html
for f in ("shell.css", "shell.js"):
    h = hashlib.sha256(open(f"{out}/shell/{f}", "rb").read()).hexdigest()[:10]
    html = html.replace(f"shell/{f}\"", f"shell/{f}?v={h}\"")
open(f"{out}/index.html", "w").write(html)
first = sum(b[k]["size"] for k in ("framework", "code", "data")) + len(loader) + sum(os.path.getsize(f"{out}/shell/{f}") for f in os.listdir(f"{out}/shell"))
print(f"  first visit downloads {first/1e6:.1f} MB")
PY
big=$(find "$OUT" -type f -size +95M)
[ -z "$big" ] || { echo "too big for GitHub: $big" >&2; exit 1; }
du -sh "$OUT" "$OUT"/*
