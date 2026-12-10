"""Generate raw SHATTERDAY audio via ElevenLabs.

usage: python3 gen.py music|sfx|vo [id ...] [--force]
Raw files go to <repo>/audio/raw/<kind>/. Existing files are skipped (generate once)
unless --force is given together with explicit ids.
"""
import os, sys
from concurrent.futures import ThreadPoolExecutor
import el, spec

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
RAW = os.path.join(ROOT, "audio", "raw")
VO_MODEL = "eleven_v3"


def sfx_files(s):
    if s["variants"] == 1:
        return [s["id"]]
    return [f"{s['id']}_{i+1}" for i in range(s["variants"])]


def jobs(kind):
    if kind == "music":
        for m in spec.MUSIC:
            secs = m["secs"] + (10 if m["loop"] and m["secs"] > 30 else 0)  # spare tail to cut for loops
            body = {"prompt": m["prompt"] + " Style: " + spec.STYLE + ".",
                    "music_length_ms": int(secs * 1000), "model_id": "music_v1", "force_instrumental": True}
            yield m["id"], "/v1/music?output_format=mp3_44100_192", body, f"{RAW}/music/{m['id']}.mp3"
    elif kind == "sfx":
        for s in spec.SFX:
            for name in sfx_files(s):
                body = {"text": s["prompt"], "prompt_influence": s["infl"], "model_id": "eleven_text_to_sound_v2"}
                if s["secs"]:
                    body["duration_seconds"] = max(0.5, s["secs"])
                if s["loop"]:
                    body["loop"] = True
                yield name, "/v1/sound-generation?output_format=mp3_44100_128", body, f"{RAW}/sfx/{name}.mp3"
    elif kind == "vo":
        for l in spec.vo_lines():
            v = spec.VOICES[l["speaker"]]
            body = {"text": l["tts"], "model_id": VO_MODEL, "voice_settings": v["settings"]}
            yield l["id"], f"/v1/text-to-speech/{v['voice_id']}?output_format=mp3_44100_128", body, f"{RAW}/vo/{l['id']}.mp3"


def main():
    kind = sys.argv[1]
    only = [a for a in sys.argv[2:] if not a.startswith("--")]
    force = "--force" in sys.argv
    todo = []
    for name, path, body, out in jobs(kind):
        if only and name not in only:
            continue
        if os.path.exists(out) and not (force and only):
            continue
        todo.append((name, path, body, out))
    print(f"{kind}: {len(todo)} to generate", flush=True)
    workers = 2 if kind == "music" else 4
    with ThreadPoolExecutor(workers) as ex:
        res = list(ex.map(lambda j: el.post_audio(j[1], j[2], j[3], f"{kind}.{j[0]}"), todo))
    fails = [t[0] for t, ok in zip(todo, res) if not ok]
    print(f"{kind}: done, {len(fails)} failed {fails}")


if __name__ == "__main__":
    main()
