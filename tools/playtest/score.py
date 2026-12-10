#!/usr/bin/env python3
"""SHATTERDAY playtest scorecard (rubric v1, frozen at the baseline).

Turns one evaluation run into a 100-point score:
  performance 20  ← playbot telemetry.json (1920x1080, High, every frame rendered and synced)
  stability   15  ← playbot telemetry.json
  game feel   15  ← playbot telemetry.json
  progression 15  ← economy sim summary.md
  visuals     20  ← critic_visual.json (independent critic agent)
  fun         15  ← critic_fun.json    (independent critic agent)

  python3 tools/playtest/score.py <run dir>      (expects playbot/, sim/summary.md, critic_*.json inside)
Writes <run dir>/scorecard.md and scorecard.json. Missing parts score 0 and are flagged.
"""
import json, os, re, sys

RUBRIC_VERSION = 1


def lin(v, good, bad):
    """1.0 at `good`, 0.0 at `bad`, linear between (works for either direction)."""
    if good == bad:
        return 1.0 if v == good else 0.0
    t = (v - bad) / (good - bad)
    return max(0.0, min(1.0, t))


def critic_points(ratings, weight):
    """Each 1-10 rating: 9+ earns its full share, 4 or below earns nothing."""
    if not ratings:
        return 0.0
    return weight * sum(max(0.0, min(1.0, (r - 4) / 5)) for r in ratings) / len(ratings)


def score_telemetry(t):
    rows = []
    play_min = max(1e-6, t.get("playSeconds", 0) / 60)
    per10 = 10 / play_min
    # ── performance (20)
    rows.append(("performance", "Average frame ≤ 8.3 ms (120 fps)", 6, lin(t["avgMs"], 8.33, 16.7), f'{t["avgMs"]:.2f} ms'))
    rows.append(("performance", "99th-percentile frame ≤ 16.7 ms", 5, lin(t["p99Ms"], 16.7, 33.3), f'{t["p99Ms"]:.1f} ms'))
    h10 = t["hitches"] * per10
    rows.append(("performance", "No hitches over 33 ms", 4, lin(h10, 0, 4), f'{t["hitches"]} ({h10:.1f} per 10 min)'))
    g10 = t["gcCollections"] * per10
    rows.append(("performance", "≤ 1 garbage collection per 10 min", 2, lin(g10, 1, 10), f'{t["gcCollections"]} ({g10:.1f} per 10 min)'))
    rows.append(("performance", "New game ready in ≤ 1.5 s", 1.5, lin(t["newGameSeconds"], 1.5, 5), f'{t["newGameSeconds"]:.2f} s'))
    rows.append(("performance", "Landing cinematic ≤ 6 s", 1.5, lin(t["landingSeconds"], 6, 12), f'{t["landingSeconds"]:.1f} s'))
    # ── stability (15)
    ne = len(t.get("errors", []))
    rows.append(("stability", "No errors or exceptions", 5, 1.0 if ne == 0 else (0.4 if ne <= 2 else 0.0), f"{ne}"))
    rows.append(("stability", "Never stuck", 3, 1.0 if t["stuck"] == 0 else (0.5 if t["stuck"] == 1 else 0.0), f'{t["stuck"]}'))
    nui = len(t.get("uiIssues", []))
    rows.append(("stability", "No overlapping, clipped or off-screen text", 4, max(0.0, 1 - nui * 0.25), f"{nui}"))
    rows.append(("stability", "Camera never shows the inside of rock (≤ 0.5%)", 3, lin(t["camInRockPct"], 0.5, 5), f'{t["camInRockPct"]:.2f}%'))
    # ── game feel (15)
    hits = max(1, t["hits"])
    both = min(t["hitsWithFx"], t["hitsWithSfx"]) / hits
    rows.append(("feel", "Every hit has particles and sound (≥ 98%)", 4, lin(both, 0.98, 0.8), f'fx {t["hitsWithFx"]/hits:.0%}, sfx {t["hitsWithSfx"]/hits:.0%}'))
    rows.append(("feel", "Median time between rewards ≤ 5 s", 2, lin(t["rewardGapMedian"], 5, 10), f'{t["rewardGapMedian"]:.1f} s'))
    rows.append(("feel", "90% of reward gaps ≤ 15 s", 2, lin(t["rewardGapP90"], 15, 30), f'{t["rewardGapP90"]:.1f} s'))
    hubs = [h for h in t.get("hubs", []) if h.get("day", 1) > 1]
    good = sum(1 for h in hubs if 1 <= h.get("affordableChoices", 0) <= 8)
    frac = good / len(hubs) if hubs else 0
    rows.append(("feel", "Something worth buying (1–8 choices) on ≥ 75% of mornings", 3, lin(frac, 0.75, 0.25), f"{good}/{len(hubs)} mornings"))
    fh = t.get("firstHitAfterLanding", -1)
    rows.append(("feel", "Digging within 4 s of touchdown", 2, lin(fh, 4, 15) if fh >= 0 else 0, f"{fh:.1f} s"))
    kinds = set(t.get("rewardKinds", {}).keys()) | set(t.get("eventsSeen", []))
    rows.append(("feel", "≥ 6 different kinds of moments", 2, lin(len(kinds), 6, 2), f"{len(kinds)}: {', '.join(sorted(kinds))}"))
    return rows


def parse_sim(path):
    runs = {}
    for line in open(path):
        m = re.match(r"\|\s*([a-z_]+?)(?:_s\d+)?\s*\|\s*(won|lost|playing)\s*\|\s*(\d+)\s*\|\s*([\d.]+)%", line)
        if m:
            runs[m.group(1)] = (m.group(2), int(m.group(3)), float(m.group(4)))
    return runs


def score_sim(runs):
    rows = []
    def won_in(name, lo, hi):
        r = runs.get(name)
        return r is not None and r[0] == "won" and lo <= r[1] <= hi
    def desc(name):
        r = runs.get(name)
        return f"{r[0]} day {r[1]} ({r[2]:.0f}%)" if r else "missing"
    rows.append(("progression", "Balanced player wins on day 55–78", 3, 1.0 if won_in("classic_balanced", 55, 78) else 0.0, desc("classic_balanced")))
    rows.append(("progression", "Casual player wins on day 62–88", 3, 1.0 if won_in("classic_casual", 62, 88) else 0.0, desc("classic_casual")))
    rows.append(("progression", "Novice player wins", 3, 1.0 if won_in("classic_novice", 1, 90) else 0.0, desc("classic_novice")))
    g = runs.get("classic_greedy")
    ok = won_in("classic_coached", 1, 90) and g is not None and (g[0] == "won" or g[2] >= 85)
    rows.append(("progression", "Advice rescues a greedy player; ignoring it is a near miss (≥ 85%)", 3, 1.0 if ok else 0.0, f'coached {desc("classic_coached")}, greedy {desc("classic_greedy")}'))
    b, tb = runs.get("classic_balanced"), runs.get("tough_balanced")
    ok = b and tb and tb[0] == "won" and tb[1] > b[1]
    rows.append(("progression", "Tough is winnable but later than Classic", 3, 1.0 if ok else 0.0, desc("tough_balanced")))
    return rows


def score_critic(path, area, weight):
    if not os.path.exists(path):
        return [(area, f"{area} critic (missing)", weight, 0.0, "not run")], None
    c = json.load(open(path))
    ratings = {k: float(v) for k, v in c["ratings"].items()}
    pts = critic_points(list(ratings.values()), weight)
    detail = ", ".join(f"{k} {v:g}" for k, v in ratings.items())
    return [(area, f"{area} critic: mean {sum(ratings.values())/len(ratings):.1f}/10", weight, pts / weight, detail)], c


def main(run):
    rows = []
    tel_path = os.path.join(run, "playbot", "telemetry.json")
    if os.path.exists(tel_path):
        rows += score_telemetry(json.load(open(tel_path)))
    else:
        rows.append(("performance", "playbot telemetry missing", 50, 0.0, tel_path))
    sim_path = os.path.join(run, "sim", "summary.md")
    rows += score_sim(parse_sim(sim_path)) if os.path.exists(sim_path) else [("progression", "economy sim missing", 15, 0.0, sim_path)]
    vrows, vis = score_critic(os.path.join(run, "critic_visual.json"), "visuals", 20)
    frows, fun = score_critic(os.path.join(run, "critic_fun.json"), "fun", 15)
    rows += vrows + frows

    areas = {}
    for area, _, w, f, _ in rows:
        a = areas.setdefault(area, [0.0, 0.0])
        a[0] += w * f
        a[1] += w
    total = sum(a[0] for a in areas.values())

    out = [f"# Scorecard: {os.path.basename(os.path.abspath(run))}", "",
           f"**Total: {total:.1f} / 100** (rubric v{RUBRIC_VERSION})", "",
           "| Area | Points |", "|---|---|"]
    for area, (p, w) in areas.items():
        out.append(f"| {area} | {p:.1f} / {w:g} |")
    out += ["", "| Area | Check | Points | Measured |", "|---|---|---|---|"]
    for area, name, w, f, m in rows:
        out.append(f"| {area} | {name} | {w*f:.1f} / {w:g} | {m} |")
    for title, c in (("Visual critic", vis), ("Fun critic", fun)):
        if c:
            out += ["", f"## {title}", "", c.get("summary", ""), ""]
            for i in c.get("issues", []):
                out.append(f"- {i}")
    open(os.path.join(run, "scorecard.md"), "w").write("\n".join(out) + "\n")
    json.dump({"total": round(total, 1), "areas": {k: round(v[0], 2) for k, v in areas.items()},
               "rows": [dict(area=a, check=n, weight=w, points=round(w*f, 2), measured=m) for a, n, w, f, m in rows]},
              open(os.path.join(run, "scorecard.json"), "w"), indent=1)
    print("\n".join(out[:4 + len(areas) + 3]))


if __name__ == "__main__":
    main(sys.argv[1])
