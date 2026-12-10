#!/usr/bin/env python3
"""Generates the 9 Garden Deck cannon .sculta sources (shared Base/Turret/Barrel rig layout)."""
import json, os
HERE = os.path.dirname(os.path.abspath(__file__))

COMMON = '''S = %(S)s
TH = %(TH)s
Base = m_cream(cyl(0.75 * S, 0.35 * S, segs=10, z0=0) | bevel(top_rim, 0.05 * S))
BaseRing = m_tangerine(torus(0.76 * S, 0.05 * S, segs=10, rings=4, at=(0, 0, 0.3 * S)))
BaseLights = m_glowteal([sphere(0.05 * S, segs=6, rings=3, at=(0.78 * S * cos(pi / 4 + pi / 2 * i), 0.78 * S * sin(pi / 4 + pi / 2 * i), 0.15 * S)) for i in range(4)])
Turret = m_plum(cyl(0.6 * S, 0.22 * S, segs=10, z0=0.34 * S) | bevel(top_rim, 0.04 * S) | add([box(0.14 * S, 0.36 * S, TH - 0.4 * S, at=((0.42 + 0.0 * i) * S * (2 * i - 1), 0, 0.5 * S + (TH - 0.4 * S) / 2)) | bevel(all, 0.03 * S) for i in range(2)]))
Trunnions = m_tangerine([cyl(0.13 * S, 0.1 * S, segs=8, axis=x, at=(0.5 * S * (2 * i - 1), 0, TH)) for i in range(2)])
Axle = m_steel(cyl(0.05 * S, 0.98 * S, segs=8, axis=x, at=(0, 0, TH)))
'''

CANNONS = {
 "PeaShooter": dict(S=0.75, TH=1.05, muzzle=[0, 1.45, 1.05], notes="$500 starter: leafy pea-pod barrel that pops glowing peas.",
   barrel='''Barrel = m_leaf(cone(0.13, 0.1, 1.4, segs=8) | rot(-90, 0, 0) | move(0, 0.4, TH))
Pod = m_moss([sphere(0.15, segs=8, rings=5, at=(0, 0.15 + 0.3 * i, TH)) | scale(1, 1, 1) for i in range(3)])
MuzzlePea = m_glowteal(sphere(0.1, segs=8, rings=5, at=(0, 1.13, TH)))
PodLeaves = m_leaf([sphere(1, segs=6, rings=3) | scale(0.06, 0.3, 0.02) | rot(0, 0, 20 * (2 * i - 1)) | move(0.15 * (2 * i - 1), -0.1, TH + 0.12) for i in range(2)])
''', battach=["Pod", "MuzzlePea", "PodLeaves"]),
 "AcornAutocannon": dict(S=0.9, TH=1.25, muzzle=[0, 1.62, 1.25], notes="Rapid nuts: acorn-cap housing with a 3-barrel rotary gun (Barrel spins visually via code if wanted).",
   barrel='''Barrel = m_steel([cyl(0.06, 1.1, segs=6, axis=y, at=(0.11 * cos(pi / 2 + 2 * pi * i / 3), 0.95, TH + 0.11 * sin(pi / 2 + 2 * pi * i / 3))) for i in range(3)] | add(cyl(0.2, 0.08, segs=6, axis=y, at=(0, 1.3, TH))))
AcornBody = m_wood(sphere(1, segs=10, rings=6) | scale(0.36, 0.48, 0.36) | move(0, 0.05, TH))
AcornCap = m_brown(sphere(1, segs=10, rings=5) | scale(0.42, 0.42, 0.4) | cut(box(1, 1, 1, at=(0, 0.5, 0))) | rot(90, 0, 0) | move(0, -0.08, TH) | add(cyl(0.05, 0.22, segs=6, axis=y, at=(0, -0.55, TH))))
MuzzleGlow = m_glowtan(cyl(0.16, 0.02, segs=6, axis=y, at=(0, 1.55, TH)))
''', battach=["AcornBody", "AcornCap", "MuzzleGlow"]),
 "RootDriller": dict(S=0.9, TH=1.25, muzzle=[0, 2.0, 1.25], notes="Burrows in, bursts from inside: twisting taproot drill barrel with leaf fins.",
   barrel='''_rp = [(0.22 * cos(2 * pi * i / 8) * (1 - 0.35 * (i % 2)), 0.22 * sin(2 * pi * i / 8) * (1 - 0.35 * (i % 2))) for i in range(8)]
Barrel = mat(sweep(_rp, [(0, 0.2 + 1.8 * i / 12, TH) for i in range(13)], scale_end=0.1, twist=420), "Taproot", color=(0.93, 0.80, 0.62), roughness=0.85)
RootCollar = m_tangerine(cyl(0.28, 0.25, segs=8, axis=y, at=(0, 0.1, TH)) | bevel(sharp, 0.03))
RootLeaves = m_leaf([sphere(1, segs=6, rings=3) | scale(0.1, 0.35, 0.025) | rot(-35, 0, 0) | move(0, -0.25, 0.2) | rot(0, 120 * i, 0) | move(0, 0, TH) for i in range(3)])
RootGlow = m_glowtan(torus(0.25, 0.03, segs=8, rings=4) | rot(90, 0, 0) | move(0, 0.24, TH))
''', battach=["RootCollar", "RootLeaves", "RootGlow"]),
 "RhubarbRailgun": dict(S=1.0, TH=1.35, muzzle=[0, 3.2, 1.35], notes="Long straight shaft: twin rhubarb-stalk rails with glowing teal coils; leafy breech.",
   barrel='''Barrel = mat([box(0.12, 3.0, 0.16, at=(0.14 * (2 * i - 1), 1.65, TH)) | bevel(all, 0.04) for i in range(2)], "Rhubarb", color=(0.86, 0.25, 0.36), roughness=0.75)
RailCoils = m_glowteal([torus(0.24, 0.035, segs=8, rings=4) | rot(90, 0, 0) | move(0, 0.6 + 0.55 * i, TH) for i in range(5)])
Breech = m_leaf(box(0.5, 0.5, 0.45, at=(0, -0.05, TH)) | bevel(all, 0.08))
BreechLeaf = m_leaf(sphere(1, segs=8, rings=3) | scale(0.45, 0.55, 0.04) | rot(-25, 0, 0) | move(0, -0.55, TH + 0.35))
RailCore = m_glowteal(cyl(0.05, 2.8, segs=6, axis=y, at=(0, 1.75, TH)))
''', battach=["RailCoils", "Breech", "BreechLeaf", "RailCore"]),
 "PumpkinMortar": dict(S=1.0, TH=1.25, muzzle=[0, 1.05, 1.25], notes="Big round craters: ribbed pumpkin housing with a short fat mortar tube; stem + curly vine.",
   barrel='''Barrel = m_dark(pipe(0.3, 0.22, 0.6, segs=10) | rot(-90, 0, 0) | move(0, 0.72, TH) | bevel(sharp, 0.02))
Pumpkin = m_tangerine(union([sphere(1, segs=10, rings=6) | scale(0.24, 0.5, 0.5) | move(0.28 * cos(pi / 3 * i), 0.1, TH + 0.28 * sin(pi / 3 * i)) | rot(0, 0, 0) for i in range(6)]))
PumpkinStem = m_leaf(cyl(0.07, 0.3, segs=6, at=(0, -0.05, TH + 0.6)) | rot(-15, 0, 0))
MortarGlow = m_glowtan(cyl(0.22, 0.04, segs=10, axis=y, at=(0, 0.75, TH)))
''', battach=["Pumpkin", "PumpkinStem", "MortarGlow"]),
 "CarrotRockets": dict(S=1.0, TH=1.35, muzzle=[0, 0.75, 1.35], notes="Salvo: launcher pod with 6 carrot rockets (Tube_0..5 empties at each rocket nose).",
   locs={"Tube_%d" % i: [-0.3 + 0.3 * (i % 3), 0.85, 1.35 - 0.14 + 0.28 * (i // 3)] for i in range(6)},
   barrel='''Barrel = m_cream(box(1.0, 1.1, 0.62, at=(0, 0.2, TH)) | bevel(all, 0.06) | cut(cyl(0.11, 0.6, segs=8, axis=y), at=[(-0.3 + 0.3 * (i % 3), 0.65, TH - 0.14 + 0.28 * floor(i / 3)) for i in range(6)]))
Carrots = m_tangerine([cone(0.1, 0.0, 0.42, segs=6) | rot(-90, 0, 0) | move(-0.3 + 0.3 * (i % 3), 0.62, TH - 0.14 + 0.28 * floor(i / 3)) for i in range(6)])
PodStripes = m_teal([box(1.02, 0.08, 0.64, at=(0, -0.15 + 0.5 * i, TH)) for i in range(2)])
CarrotTops = m_leaf([cone(0.06, 0.0, 0.25, segs=4) | rot(90, 0, 0) | move(-0.3 + 0.3 * (i % 3), -0.4, TH - 0.14 + 0.28 * floor(i / 3)) for i in range(6)])
''', battach=["Carrots", "PodStripes", "CarrotTops"]),
 "SunflowerBeam": dict(S=1.1, TH=1.75, muzzle=[0, 0.8, 1.75], notes="Sweeping orbital laser: sunflower-head dish (petals + seed face) with a glowing sun core emitter, on a short neck clear of the yoke.",
   barrel='''Barrel = m_brown(cyl(0.6, 0.18, segs=12, axis=y, at=(0, 0.5, TH)) | bevel(sharp, 0.05) | add(cyl(0.16, 0.5, segs=8, axis=y, at=(0, 0.2, TH))))
Petals = m_hazard([sphere(1, segs=6, rings=3) | scale(0.17, 0.03, 0.4) | move(0, 0.47, 0.85) | rot(0, 30 * i, 0) | move(0, 0, TH) for i in range(12)])
SeedFace = m_wood([sphere(0.06, segs=5, rings=3, at=(0.38 * cos(pi / 4 * i), 0.6, TH + 0.38 * sin(pi / 4 * i))) for i in range(8)])
SunCore = mat(sphere(0.2, segs=8, rings=5, at=(0, 0.62, TH)), "GlowSun", color=(1.0, 0.86, 0.35), emissive=(1.0, 0.78, 0.25), emissive_strength=3.0, roughness=0.6)
''', battach=["Petals", "SeedFace", "SunCore"]),
 "SkyRake": dict(S=1.1, TH=1.4, muzzle=[0, 1.9, 1.4], notes="Carpet bombardment: garden-rake barrel, 7 tine tubes on a wide crossbar (Tine_0..6 empties at each tine tip).",
   locs={"Tine_%d" % i: [-0.9 + 0.3 * i, 1.95, 1.4] for i in range(7)},
   barrel='''Barrel = m_wood(cyl(0.09, 1.5, segs=6, axis=y, at=(0, 0.6, TH)))
RakeHead = m_steel(box(2.0, 0.16, 0.2, at=(0, 1.4, TH)) | bevel(all, 0.04) | add([cyl(0.07, 0.5, segs=6, axis=y, at=(-0.9 + 0.3 * i, 1.7, TH)) for i in range(7)]))
TineGlow = m_glowtan([cyl(0.05, 0.02, segs=6, axis=y, at=(-0.9 + 0.3 * i, 1.95, TH)) for i in range(7)])
RakeGrip = m_tangerine(cyl(0.13, 0.3, segs=6, axis=y, at=(0, -0.05, TH)))
''', battach=["RakeHead", "TineGlow", "RakeGrip"]),
 "SeedOfNight": dict(S=1.1, TH=1.5, muzzle=[0, 1.75, 1.5], notes="$1.2M mini black hole: dark seed-pod projector with swirling void rings and a glowing violet muzzle.",
   barrel='''Barrel = m_dark(revolve([(0, -0.5), (0.22, -0.4), (0.38, 0.0), (0.35, 0.6), (0.22, 1.1), (0.16, 1.5), (0, 1.55)], segs=10) | rot(-90, 0, 0) | move(0, 0.1, TH))
PodStripes = m_plum([sphere(1, segs=6, rings=3) | scale(0.03, 0.8, 0.12) | move(0, 0.4, 0.33) | rot(0, 72 * i, 0) | move(0, 0, TH) for i in range(5)])
VoidRings = mat([torus(0.42 - 0.08 * i, 0.025, segs=12, rings=4) | rot(90 + 12 * (i - 1), 0, 0) | move(0, 1.0 + 0.3 * i, TH) for i in range(3)], "GlowVoid", color=(0.55, 0.3, 1.0), emissive=(0.45, 0.2, 0.9), emissive_strength=3.0, roughness=0.6)
VoidMuzzle = mat(sphere(0.13, segs=8, rings=5, at=(0, 1.66, TH)), "GlowVoid", color=(0.55, 0.3, 1.0), emissive=(0.45, 0.2, 0.9), emissive_strength=3.0, roughness=0.6)
''', battach=["PodStripes", "VoidRings", "VoidMuzzle"]),
}

for name, c in CANNONS.items():
    S, TH = c["S"], c["TH"]
    pt = [0, 0, round(0.34 * S, 4)]
    pb = [0, 0, TH]
    attach = {"Trunnions": "Turret"}
    attach.update({p: "Barrel" for p in c["battach"] + ["Axle"]})
    locs = {"Muzzle": {"at": c["muzzle"], "parent": "Barrel"}}
    for k, v in c.get("locs", {}).items():
        locs[k] = {"at": [round(x, 4) for x in v], "parent": "Barrel"}
    meta = {"budget": 2500, "kind": "ground", "allow_offcentre": True, "require": ["Base", "Turret", "Barrel", "Muzzle"],
            "pivots": dict({"Turret": pt, "Barrel": pb, "Trunnions": pb, "Axle": pb}, **{p: pb for p in c["battach"]}),
            "parents": {"Barrel": "Turret"},
            "locators": locs,
            "rig": {"root": "Base", "attach": attach,
                    "joints": [{"name": "j_yaw", "parent": "Base", "child": "Turret", "type": "hinge", "anchor": pt, "axis": [0, 0, 1]},
                               {"name": "j_pitch", "parent": "Turret", "child": "Barrel", "type": "hinge", "anchor": pb, "axis": [-1, 0, 0]}],
                    "clip": {"name": "Fire", "duration": 0.4, "fps": 30, "loop": False,
                             "actuate": [{"joint": "j_pitch", "from": 0, "to": -7, "ease": "smoothstep", "cyclic": True}]}},
            "notes": c["notes"] + " Hierarchy: Base -> Turret (yaw about local Y) -> Barrel (pitch about local X, fires along local +Z) -> Muzzle. Bonedry 'Fire' kick clip (barrel pitch only)."}
    head = "\n".join("#@ " + l for l in json.dumps(meta, indent=1).splitlines())
    body = "# %s — Garden Deck cannon (generated by _gen.py). Front = +Y, up = +Z, origin = mount base centre.\n" % name
    open(os.path.join(HERE, name + ".sculta"), "w").write(head + "\n" + body + COMMON % c + c["barrel"])
print("ok")
