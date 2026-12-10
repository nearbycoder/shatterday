#!/usr/bin/env python3
"""Model correctness audit for every .glb the game ships.

For each model under Shatterday/Assets/Shatterday/Models it welds the flat-shaded export,
then asks Hullyeah for topology, orientation, contact and size facts and renders a
4-view clay preview. Writes audit.json, audit.md and the previews to the output folder.

    python3 tools/models/audit.py <out_dir>

Checks (each failing check is listed per model):
  winding     faces wound against their neighbours (a flipped face shows as a hole in toon shading)
  inverted    negative volume: the whole part is inside out
  holes       open edges left after welding (a gap you can see through)
  nonmanifold edges shared by more than two faces
  degenerate  zero-area triangles
  floating    parts that touch nothing else (a hat hovering above a head)
  selfx       a single part that cuts through itself
  ground      props that should stand on the floor but float or sink
  size        bounding box outside the expected size for its folder
  tris        triangle count over the budget for its folder
"""
import json, os, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MODELS = ROOT / "Shatterday/Assets/Shatterday/Models"

# expected longest side (m) and triangle budget per folder
BUDGET = {
    "Buddies":    (0.3, 1.6, 6000),
    "Cannons":    (0.8, 4.0, 8000),
    "Characters": (0.05, 3.0, 12000),
    "Curios":     (0.1, 1.2, 3000),
    "Ores":       (0.1, 1.5, 2500),
    "Poppers":    (0.1, 1.2, 3000),
    "Station":    (0.2, 30.0, 20000),
    "Tools":      (0.15, 1.6, 4000),
    "Vehicles":   (1.5, 8.0, 15000),
    "World":      (0.3, 12.0, 6000),
}
# props that must sit on the floor (min z == 0 within 1 cm)
GROUNDED = {"Curios", "Station", "Cannons", "Vehicles", "Buddies", "Poppers"}
# parts that are meant to hover or attach to something else at runtime
FLOAT_OK = {"GrumbleBrow", "GrumbleEye", "GrumbleMouth", "TurnipRoom", "TurnipExterior"}


def run(model: Path, out: Path):
    rel = model.relative_to(MODELS)
    name = model.name[:-4].replace(".unity", "")
    png = out / "png" / (name + ".png")
    code = f'm = load("{model}") | weld(eps=1e-4, preserve_parts=true) | audit(gap_tol=0.006)'
    p = subprocess.run(["hullyeah", "eval", "--no-strict", "--json", "-e", code, "--render", str(png)],
                       capture_output=True, text=True, timeout=180)
    try:
        j = json.loads(p.stdout.strip().splitlines()[0])
    except Exception:
        return {"name": name, "folder": rel.parts[0], "error": (p.stdout + p.stderr)[-400:]}
    raw = subprocess.run(["hullyeah", "inspect", "--json", str(model)], capture_output=True, text=True, timeout=60)
    try:
        rj = json.loads(raw.stdout)
    except Exception:
        rj = {}
    a = j.get("audit", {})
    folder = rel.parts[0]
    lo, hi, tri_budget = BUDGET.get(folder, (0.01, 50, 50000))
    size = j["bbox"]["size"]
    longest = max(size)
    issues = []
    if j.get("winding_conflicts", 0) > 0: issues.append(f"winding {j['winding_conflicts']}")
    if j.get("volume", 0) < 0: issues.append(f"inverted vol {j['volume']:.4f}")
    if j.get("boundary_edges", 0) > 0: issues.append(f"holes {j['boundary_edges']} open edges")
    if j.get("non_manifold_edges", 0) > 0: issues.append(f"nonmanifold {j['non_manifold_edges']}")
    if rj.get("zero_area_tris", 0) > 0: issues.append(f"degenerate {rj['zero_area_tris']}")
    if a.get("floating_parts", 0) > 0 and name not in FLOAT_OK:
        issues.append(f"floating {a['floating_parts']} (gap {a.get('min_floating_gap', 0):.3f} m, {a.get('floating_vol_frac', 0)*100:.1f}% vol)")
    if a.get("within_intersections", 0) > 0: issues.append(f"selfx {a['within_intersections']}")
    if folder in GROUNDED and abs(j["bbox"]["min"][2]) > 0.01 and name not in FLOAT_OK:
        issues.append(f"ground min z {j['bbox']['min'][2]:+.3f}")
    if not (lo <= longest <= hi): issues.append(f"size {longest:.2f} m (expect {lo}-{hi})")
    tris = rj.get("tris", j.get("tris", 0))
    if tris > tri_budget: issues.append(f"tris {tris} > {tri_budget}")
    if not j.get("materials"): issues.append("no materials")
    return {
        "name": name, "folder": folder, "file": str(rel), "tris": tris, "verts": rj.get("verts"),
        "size": [round(s, 3) for s in size], "min": [round(s, 3) for s in j["bbox"]["min"]],
        "parts": j.get("parts", []), "materials": [m["name"] for m in j.get("materials", [])],
        "components": j.get("components"), "contact_islands": a.get("contact_islands"),
        "floating_parts": a.get("floating_parts"), "cross_intersections": a.get("cross_intersections"),
        "watertight": j.get("watertight"), "issues": issues,
    }


def main():
    out = Path(sys.argv[1] if len(sys.argv) > 1 else "builds/model_audit").resolve()
    (out / "png").mkdir(parents=True, exist_ok=True)
    models = sorted(p for p in MODELS.rglob("*.glb") if not p.name.endswith("_Collision.glb"))
    rows = [run(m, out) for m in models]
    (out / "audit.json").write_text(json.dumps(rows, indent=1))
    bad = [r for r in rows if r.get("issues") or r.get("error")]
    lines = [f"# Model audit", "", f"{len(rows)} models, {len(bad)} with findings.", "",
             "| Model | Folder | Tris | Size (m) | Findings |", "|---|---|---|---|---|"]
    for r in rows:
        if "error" in r:
            lines.append(f"| {r['name']} | {r['folder']} | – | – | **load error** |")
            continue
        s = " × ".join(f"{v:.2f}" for v in r["size"])
        lines.append(f"| {r['name']} | {r['folder']} | {r['tris']} | {s} | {'; '.join(r['issues']) or 'ok'} |")
    (out / "audit.md").write_text("\n".join(lines) + "\n")
    print(f"{len(rows)} models, {len(bad)} with findings -> {out}/audit.md")


if __name__ == "__main__":
    main()
