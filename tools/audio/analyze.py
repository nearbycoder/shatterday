"""Quick objective checks of audio files (no listening needed):
duration, integrated loudness, median pitch (F0 via autocorrelation), silence ratio.
usage: python3 analyze.py file.mp3 [...]"""
import subprocess, sys, struct, re, statistics

def pcm(path, sr=16000):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-ac", "1", "-ar", str(sr), "-f", "s16le", "-"],
                         capture_output=True).stdout
    return [s / 32768 for s in struct.unpack(f"<{len(raw)//2}h", raw)], sr

def f0(x, sr):
    win, hop, out = 1024, 512, []
    for i in range(0, len(x) - win, hop):
        fr = x[i:i + win]
        e = sum(v * v for v in fr) / win
        if e < 1e-3:
            continue
        best, bl = 0, 0
        for lag in range(sr // 900, sr // 60):
            c = sum(fr[j] * fr[j + lag] for j in range(0, win - lag, 2))
            if c > best:
                best, bl = c, lag
        if bl:
            out.append(sr / bl)
    return statistics.median(out) if out else 0

def lufs(path):
    r = subprocess.run(["ffmpeg", "-hide_banner", "-i", path, "-af", "ebur128=peak=true", "-f", "null", "-"],
                       capture_output=True, text=True).stderr
    I = re.findall(r"I:\s+(-?[\d.]+) LUFS", r)
    P = re.findall(r"Peak:\s+(-?[\d.]+) dBFS", r)
    return (float(I[-1]) if I else None, float(P[-1]) if P else None)

for p in sys.argv[1:]:
    x, sr = pcm(p)
    dur = len(x) / sr
    sil = sum(1 for v in x if abs(v) < 0.005) / max(1, len(x))
    pitch = f0(x[: sr * 8], sr) if "--pitch" in sys.argv or True else 0
    I, P = lufs(p)
    print(f"{p.split('/')[-1]:40s} dur={dur:6.2f}s  I={I} LUFS  peak={P}  F0~{pitch:5.0f}Hz  quiet={sil:.0%}")
