"""Post-process raw ElevenLabs audio into Unity Resources + write audio_manifest.json.

- trims leading/trailing silence
- music: -16 LUFS; loops get a best-match loop point near the target length (envelope
  similarity search) and the audio that follows the loop point is crossfaded into the head,
  so playback wraps seamlessly
- SFX: max momentary loudness ~ -14 LUFS (works for very short clips), true peak <= -1 dBTP;
  SFX loops (generated with loop=true) are not trimmed
- VO: -16 LUFS integrated, true peak <= -1 dBTP

usage: python3 process.py [music|sfx|vo ...]   (default: all)
"""
import json, os, re, struct, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor
import spec
from gen import RAW, ROOT, sfx_files

OUT = os.path.join(ROOT, "Shatterday", "Assets", "Shatterday", "Resources", "Audio")
SR = 44100
TMP = tempfile.mkdtemp(prefix="sd_audio_")


def run(args):
    r = subprocess.run(args, capture_output=True, text=True)
    if r.returncode:
        raise RuntimeError(" ".join(args) + "\n" + r.stderr[-2000:])
    return r.stderr


def duration(path):
    return float(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path],
                                capture_output=True, text=True).stdout.strip())


def measure(path, pad=False):
    """-> (integrated LUFS, max momentary LUFS, true peak dBTP)"""
    af = ("apad=pad_dur=0.5," if pad else "") + "ebur128=peak=true:framelog=verbose"
    err = run(["ffmpeg", "-hide_banner", "-nostats", "-v", "verbose", "-i", path, "-af", af, "-f", "null", "-"])
    I = re.findall(r"I:\s+(-?[\d.]+|-inf) LUFS", err)
    M = [float(m) for m in re.findall(r"\bM:\s*(-?[\d.]+)", err)]
    P = re.findall(r"Peak:\s+(-?[\d.]+|-inf) dBFS", err)
    tofl = lambda s: -70.0 if "inf" in s else float(s)
    return tofl(I[-1]) if I else -70.0, max(M) if M else -70.0, tofl(P[-1]) if P else -70.0


def finalize(src, dst, gain_db, peak_db, bitrate, extra=""):
    """apply gain (+ limiter if it would exceed -1 dBTP), encode mp3"""
    gain_db = max(-30.0, min(24.0, gain_db))  # safety clamp
    af = f"volume={gain_db:.2f}dB"
    if peak_db + gain_db > -1.5:
        af += ",alimiter=limit=0.79:level=false:attack=1:release=50"
    if extra:
        af += "," + extra
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    run(["ffmpeg", "-y", "-v", "error", "-i", src, "-af", af, "-ar", str(SR), "-c:a", "libmp3lame", "-b:a", bitrate, dst])


TRIM = ("silenceremove=start_periods=1:start_threshold={t}dB:start_silence=0.01,areverse,"
        "silenceremove=start_periods=1:start_threshold={t}dB:start_silence=0.02,areverse")


# ---------------------------------------------------------------- music
def envelope(path, rate=200):
    sr = 8000
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-ac", "1", "-ar", str(sr), "-f", "s16le", "-"],
                         capture_output=True).stdout
    x = struct.unpack(f"<{len(raw)//2}h", raw)
    hop = sr // rate
    env = [sum(abs(v) for v in x[i:i + hop]) / hop for i in range(0, len(x) - hop, hop)]
    # onset-ish: positive difference emphasises beats, plus level term
    return [max(0.0, env[i] - env[i - 1]) + 0.25 * env[i] for i in range(1, len(env))], rate, env


def find_loop_point(path, target, xfade, total):
    env, rate, lvl = envelope(path)
    W = int(min(10, target / 3) * rate)
    head = env[:W]
    hm = sum(head) / W
    hv = [h - hm for h in head]
    hn = sum(v * v for v in hv) ** 0.5 or 1
    head_level = sum(lvl[:W]) / W
    lo = int(max(target * 0.85, target - 8) * rate)
    hi = int(min(target + 6, total - xfade - 0.2) * rate)
    W = max(int(0.8 * rate), min(W, len(env) - hi))
    head = env[:W]
    hm = sum(head) / W
    hv = [h - hm for h in head]
    hn = sum(v * v for v in hv) ** 0.5 or 1
    head_level = sum(lvl[:W]) / W
    best, bestL = -2, None
    for L in range(lo, max(lo + 1, hi)):
        seg = env[L:L + W]
        if len(seg) < W:
            break
        # avoid loop points inside a fade-out
        if sum(lvl[L:L + int(xfade * rate)]) / max(1, int(xfade * rate)) < head_level * 0.4:
            continue
        sm = sum(seg) / W
        c = sum(a * (b - sm) for a, b in zip(hv, seg))
        sn = sum((b - sm) ** 2 for b in seg) ** 0.5 or 1
        score = c / (hn * sn) - 0.004 * abs(L / rate - target)  # mild preference for target length
        if score > best:
            best, bestL = score, L
    return (bestL / rate if bestL else min(target, total - xfade - 0.5)), best


def process_music(m):
    raw = f"{RAW}/music/{m['id']}.mp3"
    dst = f"{OUT}/Music/{m['id']}.mp3"
    trimmed = f"{TMP}/{m['id']}_trim.wav"
    if m["loop"]:
        run(["ffmpeg", "-y", "-v", "error", "-i", raw, "-af",
             "silenceremove=start_periods=1:start_threshold=-50dB", "-ar", str(SR), trimmed])
    else:
        run(["ffmpeg", "-y", "-v", "error", "-i", raw, "-af", TRIM.format(t=-55) + ",afade=t=in:d=0.005,areverse,afade=t=in:d=0.05,areverse", "-ar", str(SR), trimmed])
    total = duration(trimmed)
    info = {"duration": round(total, 2)}
    src = trimmed
    if m["loop"]:
        xfade = (4.0 if not m["bpm"] else 2.0) if m["secs"] >= 45 else 0.6
        L, score = find_loop_point(trimmed, m["secs"], xfade, total)
        Ls, Xs = int(round(L * SR)), int(round(xfade * SR))
        g = (f"[0]asplit=3[a][b][c];"
             f"[a]atrim=end_sample={Xs},afade=t=in:d={xfade}:curve=tri[h];"
             f"[b]atrim=start_sample={Ls}:end_sample={Ls + Xs},asetpts=PTS-STARTPTS,afade=t=out:d={xfade}:curve=tri[t];"
             f"[h][t]amix=inputs=2:normalize=0[x];"
             f"[c]atrim=start_sample={Xs}:end_sample={Ls},asetpts=PTS-STARTPTS[body];"
             f"[x][body]concat=n=2:v=0:a=1[out]")
        src = f"{TMP}/{m['id']}_loop.wav"
        run(["ffmpeg", "-y", "-v", "error", "-i", trimmed, "-filter_complex", g, "-map", "[out]", src])
        info = {"duration": round(L, 2), "loop_match": round(score, 3), "crossfade": xfade}
    I, _, P = measure(src)
    finalize(src, dst, -16 - I, P, "192k")
    return info


# ---------------------------------------------------------------- sfx / vo
def process_sfx_file(name, loop):
    raw = f"{RAW}/sfx/{name}.mp3"
    dst = f"{OUT}/SFX/{name}.mp3"
    w = f"{TMP}/{name}.wav"
    af = "anull" if loop else TRIM.format(t=-50) + ",afade=t=in:d=0.003,areverse,afade=t=in:d=0.02,areverse"
    run(["ffmpeg", "-y", "-v", "error", "-i", raw, "-af", af, "-ar", str(SR), w])
    I, M, P = measure(w, pad=not loop)
    ref = I if loop and I > -60 else M
    finalize(w, dst, -14 - ref, P, "128k")
    return round(duration(dst), 2)


def process_vo(l):
    raw = f"{RAW}/vo/{l['id']}.mp3"
    dst = f"{OUT}/VO/{l['id']}.mp3"
    w = f"{TMP}/{l['id']}.wav"
    run(["ffmpeg", "-y", "-v", "error", "-i", raw, "-af",
         TRIM.format(t=-48) + ",afade=t=in:d=0.005,areverse,afade=t=in:d=0.03,areverse,"
         # cap long dramatic pauses (v3 [pause] tags can produce 2-3 s gaps) at ~0.6 s
         "silenceremove=stop_periods=-1:stop_duration=0.75:stop_threshold=-45dB:stop_silence=0.6",
         "-ar", str(SR), w])
    I, M, P = measure(w, pad=True)
    ref = I if I > -60 else M - 3
    finalize(w, dst, -16 - ref, P, "128k")
    return round(duration(dst), 2)


def main():
    kinds = sys.argv[1:] or ["music", "sfx", "vo"]
    man_path = f"{OUT}/audio_manifest.json"
    manifest = json.load(open(man_path)) if os.path.exists(man_path) else {}
    with ThreadPoolExecutor(12) as ex:
        if "music" in kinds:
            infos = list(ex.map(process_music, spec.MUSIC))
            manifest["music"] = []
            for m, info in zip(spec.MUSIC, infos):
                e = {"id": m["id"], "file": f"Audio/Music/{m['id']}", "loop": m["loop"]}
                if m["bpm"]:
                    e["bpm"] = m["bpm"]
                e["mood"] = m["mood"]
                e["duration"] = info["duration"]
                manifest["music"].append(e)
                print("music", m["id"], info, flush=True)
        if "sfx" in kinds:
            jobs = [(n, s["loop"]) for s in spec.SFX for n in sfx_files(s)]
            durs = dict(zip([j[0] for j in jobs], ex.map(lambda j: process_sfx_file(*j), jobs)))
            manifest["sfx"] = []
            for s in spec.SFX:
                files = [f"Audio/SFX/{n}" for n in sfx_files(s)]
                manifest["sfx"].append({"id": s["id"], "file": files[0], "volume": s["volume"], "variants": files,
                                        "loop": s["loop"],
                                        "duration": max(durs[n] for n in sfx_files(s))})
            print("sfx", len(jobs), "files", flush=True)
        if "vo" in kinds:
            lines = [l for l in spec.vo_lines() if os.path.exists(f"{RAW}/vo/{l['id']}.mp3")]
            durs = list(ex.map(process_vo, lines))
            manifest["voices"] = {k: {"voice_id": v["voice_id"], "name": v["name"], "model_id": "eleven_v3"}
                                  for k, v in spec.VOICES.items()}
            manifest["vo"] = [{"id": l["id"], "speaker": l["speaker"], "file": f"Audio/VO/{l['id']}",
                               "text": l["text"], "trigger": l["trigger"], "voice_id": spec.VOICES[l["speaker"]]["voice_id"],
                               "duration": d} for l, d in zip(lines, durs)]
            print("vo", len(lines), "lines", flush=True)
    order = ["music", "sfx", "voices", "vo"]
    manifest = {k: manifest[k] for k in order if k in manifest}
    with open(man_path, "w") as f:
        json.dump(manifest, f, indent=2, ensure_ascii=False)
        f.write("\n")
    print("wrote", man_path)


if __name__ == "__main__":
    main()
