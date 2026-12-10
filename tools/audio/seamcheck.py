"""Check loop seams: RMS (dB) of last/first 150 ms of each looping file in the manifest."""
import json, math, struct, subprocess, sys
import os
base = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Shatterday/Assets/Shatterday/Resources/")
m = json.load(open(base + "Audio/audio_manifest.json"))
def pcm(f):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", f, "-ac", "1", "-ar", "22050", "-f", "s16le", "-"], capture_output=True).stdout
    return struct.unpack(f"<{len(raw)//2}h", raw)
def db(x): return 20 * math.log10(max(1e-9, (sum(v * v for v in x) / max(1, len(x))) ** 0.5 / 32768))
for e in m["music"] + m["sfx"]:
    if not e.get("loop"): continue
    for f in e.get("variants", [e["file"]]):
        x = pcm(base + f + ".mp3"); n = int(22050 * 0.15)
        print(f"{f:40s} tail {db(x[-n:]):6.1f} dB  head {db(x[:n]):6.1f} dB  last/first sample {x[-1]:6d} {x[0]:6d}")
