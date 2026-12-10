"""Minimal ElevenLabs REST helper (python3 stdlib only).

The API key is read at runtime from the ELEVENLABS_API_KEY environment variable, or from the
file named by ELEVEN_KEY_FILE. It is never printed or written anywhere.
"""
import json, os, sys, time, urllib.request, urllib.error

KEY_FILE = os.environ.get("ELEVEN_KEY_FILE", "")
API = "https://api.elevenlabs.io"
LOG = os.path.join(os.path.dirname(os.path.abspath(__file__)), "generation_log.jsonl")


def _key():
    env = os.environ.get("ELEVENLABS_API_KEY", "").strip()
    if env:
        return env
    if not KEY_FILE:
        sys.exit("el.py: set ELEVENLABS_API_KEY (or ELEVEN_KEY_FILE=/path/to/key) first")
    with open(KEY_FILE) as f:
        return f.read().strip()


def request(method, path, body=None, accept="application/json", timeout=600):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(API + path, data=data, method=method)
    req.add_header("xi-api-key", _key())
    req.add_header("accept", accept)
    if data is not None:
        req.add_header("content-type", "application/json")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.status, dict(r.headers), r.read()
    except urllib.error.HTTPError as e:
        return e.code, dict(e.headers or {}), e.read()


def post_audio(path, body, out_file, tag, retries=2):
    """POST and save binary audio. Logs cost headers. Returns True on success."""
    for attempt in range(retries + 1):
        t0 = time.time()
        status, headers, content = request("POST", path, body, accept="audio/mpeg")
        ok = status == 200 and len(content) > 1000
        h = {k.lower(): v for k, v in headers.items()}
        entry = {"tag": tag, "status": status, "bytes": len(content),
                 "secs": round(time.time() - t0, 1),
                 "character_cost": h.get("character-cost") or h.get("x-character-count"),
                 "request_id": h.get("request-id")}
        if not ok:
            entry["error"] = content[:400].decode("utf-8", "replace")
        with open(LOG, "a") as f:
            f.write(json.dumps(entry) + "\n")
        if ok:
            os.makedirs(os.path.dirname(out_file), exist_ok=True)
            with open(out_file, "wb") as f:
                f.write(content)
            print(f"ok   {tag} ({len(content)//1024} KB, cost={entry['character_cost']})", flush=True)
            return True
        print(f"FAIL {tag}: {status} {entry.get('error','')[:200]}", file=sys.stderr, flush=True)
        if status in (400, 401, 403, 404, 422):
            return False
        time.sleep(5 * (attempt + 1))
    return False
