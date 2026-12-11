// The section cap (pass 100): where the tunnel cut-away slices solid rock, a flat cut face of stone.
//
// Eval20: "Tunnels are dark grey extruded slabs floating in a purple speckled void ... a stray dark grid mesh ... Fix: a
// cleanly outlined section cap, and far less noise in the see-through layer." Since pass 92 the cut takes away all the
// terrain on the lens's side of one plane. Where that plane ran through solid rock, the picture showed whatever lay
// beyond it: the inside of the Grumble's far crust, tens of metres off, painted as crust (lilac, pockmarked, in the
// deep's blue shade: the purple void), the landing pad's steel plates seen from below (the grid), and the buried roots
// of crystals and stones poking through.
//
// Now that rock is drawn as a cut face lying on the plane itself:
//  - the terrain's own outline pass counts, per pixel, how many terrain surfaces lie beyond the plane (stencil bit 0,
//    inverted per surface): odd means the plane is inside rock there (Toon.shader, pass "Outline");
//  - after the opaque geometry, one quad laid on the plane (Resources/Shaders/CutCap.shader, Visual/CutCap.cs) paints
//    the cut face where the count is odd, at the plane's depth, so nothing beyond it in the rock shows through;
//  - the cut face is the rock at that depth: its depth band, ragged strata, grain, speckle and a few angular stones,
//    evenly lit, with an ink line round it (on the cap, from the depth texture: CutCap.shader; on the cave side, by the
//    terrain just past the plane: CutawayClip).
// The terrain's back faces, which the cap covers, take the cap's plain depth band in shadow, as a cheap fallback
// (shading them in full cost once per hidden back face, under a cap that paints over them all).
//
// Needs _CutCam and _CutPip (Toon.shader's cut-away globals) declared before it. The look (CUTCAP_LOOK) also needs
// _GrumbleCenter, _PipLampCol and DeepLight.hlsl.
#ifndef SHATTERDAY_CUTCAP_CORE
#define SHATTERDAY_CUTCAP_CORE

// x = the first surface's radius over Pip (m from the Grumble's centre: the cap's depth bands), y = on (in a shift),
// z = ink the cap's own edge (the depth texture is ready before the opaque pass), w = mode: 0 the cap, 1 the cut as it
// was before pass 100 (-cutcap-off, CutLab), 2 debug tints, 3 the cap in its plain band only (CutLab's timing)
float4 _CutCapRef;
// x = brightness, y = unused, z = stones, w = focus (the cap a shade lighter round Pip)
float4 _CutCapLook;

// the pass-100 cap is drawing this frame (a cut is open, in a shift, not the old look)
bool CutCapLive() { return _CutCapRef.y > 0.5 && abs(_CutCapRef.w - 1.0) > 0.5 && _CutCam.w >= 0.01; }
// debug tints (CutLab's "_cutdebug"): the cap quad magenta, any back face it misses red
bool CutCapDebug() { return abs(_CutCapRef.w - 2.0) < 0.5; }
bool CutCapPlain() { return _CutCapRef.w > 2.5; }

// the cut's axis (the lens to Pip) and how far along it the section lies (as CutawayClip has it)
float3 CutAxis()
{
    float3 ab = _CutPip.xyz - _CutCam.xyz;
    return ab / max(length(ab), 1e-4);
}
float CutDist() { return _CutPip.w * saturate(_CutCam.w * 1.25); }

// where the view ray through posWS crosses the section
float3 CutPlanePoint(float3 posWS)
{
    float3 ax = CutAxis();
    float3 d = normalize(posWS - _WorldSpaceCameraPos);
    float s = (CutDist() - dot(_WorldSpaceCameraPos - _CutCam.xyz, ax)) / max(dot(d, ax), 0.05);
    return _WorldSpaceCameraPos + d * s;
}

// Loose things anchored on the lens's side of the section (gem clusters and stones on the rock the cut took away) go
// with that rock: they shrink into their base instead of hanging sliced in the air. 1 = keep, 0 = gone.
float CutShrinkK(float3 aWS, float rad)
{
    if (!CutCapLive()) return 1.0;
    float t = dot(aWS - _CutCam.xyz, CutAxis());
    return saturate((t - CutDist() + 0.1 + rad * 0.25) / 0.35);
}

#endif

#if defined(CUTCAP_LOOK) && !defined(SHATTERDAY_CUTCAP_LOOK)
#define SHATTERDAY_CUTCAP_LOOK

float CapHash(float3 p) { p = frac(p * 0.1031); p += dot(p, p.yzx + 33.33); return frac((p.x + p.y) * p.z); }
float CapNoise(float3 p)
{
    float3 i = floor(p); float3 f = frac(p); f = f * f * (3.0 - 2.0 * f);
    float n000 = CapHash(i), n100 = CapHash(i + float3(1,0,0)), n010 = CapHash(i + float3(0,1,0)), n110 = CapHash(i + float3(1,1,0));
    float n001 = CapHash(i + float3(0,0,1)), n101 = CapHash(i + float3(1,0,1)), n011 = CapHash(i + float3(0,1,1)), n111 = CapHash(i + float3(1,1,1));
    return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y), lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
}

// The rock under the skin, a new one about every 5 m (the same colours as Toon.shader's RockBandColor, the dug walls)
half3 CapBand(float dd, float fw)
{
    half3 c = half3(0.45h, 0.25h, 0.18h);                                                          // 0-5 m: terracotta subsoil
    c = lerp(c, half3(0.19h, 0.23h, 0.38h), (half)smoothstep(5.0 - fw, 5.0 + fw, dd));           // 5-10: slate blue
    c = lerp(c, half3(0.11h, 0.30h, 0.26h), (half)smoothstep(10.0 - fw, 10.0 + fw, dd));         // 10-15: verdigris
    c = lerp(c, half3(0.28h, 0.11h, 0.28h), (half)smoothstep(15.0 - fw, 15.0 + fw, dd));         // 15-20: plum
    c = lerp(c, half3(0.32h, 0.07h, 0.08h), (half)smoothstep(20.0 - fw, 20.0 + fw, dd));         // 20-25: oxblood
    c = lerp(c, half3(0.42h, 0.15h, 0.05h), (half)smoothstep(25.0 - fw, 25.0 + fw, dd));         // 25-30: rust
    c = lerp(c, half3(0.13h, 0.06h, 0.055h), (half)smoothstep(30.0 - fw, 30.0 + fw, dd));        // 30 m on: ember basalt
    return c;
}

// one stratum's tint: its tone, and a little warmer or cooler than its neighbours
half3 CapLayerTint(float li)
{
    half lh = (half)CapHash(float3(li, 7.1, 3.3));
    half lt = (half)CapHash(float3(li, 1.9, 8.4));
    half tone = lh < 0.3h ? 1.0h : (lh < 0.55h ? 0.85h : (lh < 0.8h ? 0.72h : 1.1h));
    half3 hue = lt < 0.33h ? half3(1.06h, 1.0h, 0.9h) : (lt < 0.66h ? half3(0.93h, 0.97h, 1.08h) : half3(1.0h, 1.0h, 1.0h));
    return tone * hue;
}

// The rock's depth band at P alone, lit as the cap is (no noise): the back faces' fallback, and CutLab's timing base
half3 CutCapPlainColor(float3 P)
{
    float depth = _CutCapRef.x - length(P - _GrumbleCenter.xyz);
    half3 band = CapBand(depth, 0.05);
    band = lerp(band, (half3)dot(band, half3(0.3h, 0.59h, 0.11h)), 0.25h);
    return band * (half)_CutCapLook.x * (1.0h - (half)_CutCapLook.w * 0.5h);
}

// The cut face at P (a point on the section): flat, crisp, and plainly stone.
half3 CutCapColor(float3 P)
{
    if (CutCapPlain()) return CutCapPlainColor(P);
    float3 cam = _WorldSpaceCameraPos;
    float3 ax = CutAxis();
    float3 toP = P - cam;
    float camD = max(length(toP), 1e-3);
    // a pixel's size on the section (m): the edges of every line here are cut to it (no derivatives: the terrain's
    // fallback calls this inside a branch)
    float pix = 2.0 * camD / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y) / max(dot(toP / camD, ax), 0.25);

    // depth under the first surface: the Grumble's first surface taken as the sphere through the surface over Pip,
    // so the bands and strata on the cap meet the ones on the dug walls next to Pip
    float3 rv = P - _GrumbleCenter.xyz;
    float r = max(length(rv), 1e-3);
    float depth = _CutCapRef.x - r;
    float across = sqrt(saturate(1.0 - dot(rv / r, ax) * dot(rv / r, ax)));    // depth's change per metre on the cap
    half mott = (half)CapNoise(P * 0.11 + 14.6);
    half grit = (half)CapNoise(P * 1.7 + 6.2);
    float dd = depth + (mott - 0.5) * 1.4 + (grit - 0.5) * 0.25;
    float ddFw = max(pix * (across + 0.25), 1e-3);

    // the band's own colour, a quarter of the way to grey (stone, not paint: at full colour the slate band read as
    // water beside the terracotta), mottled
    half3 band = CapBand(dd, ddFw);
    band = lerp(band, (half3)dot(band, half3(0.3h, 0.59h, 0.11h)), 0.25h);
    half3 col = band * (0.88h + 0.24h * mott);

    // strata: layers 45-90 cm thick along the first surface, ragged, each its own tone, a little warmer or cooler than
    // the next; about half of them meet the next along a dark seam. (Even, smooth, wavy lines with round pebbles in
    // them read as wood grain.)
    half rag = (half)CapNoise(P * 2.6 + 3.3);
    float lay = dd * 1.45 + mott * 2.4 + (rag - 0.5) * 0.45 + grit * 0.2;
    float layW = pix * (1.45 * across + 1.0);
    float li = floor(lay);
    float lf = frac(lay);
    col *= lerp(CapLayerTint(li - 1.0), CapLayerTint(li), (half)smoothstep(0.0, layW, lf));
    half seam = (1.0h - (half)smoothstep(0.0, 0.045 + layW, lf)) * step(0.45h, (half)CapHash(float3(li, 5.5, 2.2)));
    col *= 1.0h - seam * 0.55h;

    // where one rock meets the next (every 5 m), a dark contact line
    float bd = abs(dd - round(dd / 5.0) * 5.0);
    half bseam = (dd > 2.5) ? 1.0h - (half)smoothstep(0.03, 0.06 + ddFw, bd) : 0.0h;
    col *= 1.0h - bseam * 0.6h;

    // grain
    col *= 0.92h + grit * 0.16h;

    // speckle: grains a centimetre or two across, darker and lighter, like granite (they fade out where a grain would
    // be under a couple of pixels, and where the plane is so near the lens that they'd be polka dots)
    half spk = (half)(saturate(1.0 - (pix - 0.006) / 0.008) * saturate((pix - 0.0007) / 0.0011));
    if (spk > 0.01h)
    {
        float3 q = P * 16.0;
        half h = (half)CapHash(floor(q) + 9.3);
        if (h > 0.5h)
        {
            float3 cc = 0.25 + 0.5 * frac(float3(h * 13.7, h * 71.3, h * 37.1));
            float pr = 0.18 + 0.16 * frac(h * 91.7);
            float aa = pix * 12.0 + 0.02;
            half g = 1.0h - (half)smoothstep(pr - aa, pr + aa, length(frac(q) - cc));
            col *= 1.0h + g * (h > 0.75h ? 0.2h : -0.24h) * spk;
        }
    }

    // stones set in the rock: angular (a tilted block, cut by the plane, is a polygon), grey, lighter or darker than the
    // rock round them, with a dark edge (cells of 50 cm, three in ten hold one, 5-12 cm across)
    if (_CutCapLook.z > 0.001)
    {
        float3 q = P * 2.0;
        float3 cell = floor(q);
        half hh = (half)CapHash(cell + 41.7);
        if (hh > 0.7h)
        {
            float3 jit = frac(float3(hh * 13.7, hh * 71.3, hh * 37.1));
            float3 r3 = (frac(q) - (0.35 + 0.3 * jit)) * 0.5;          // metres from the stone's heart
            float3 a = normalize(jit - 0.5 + float3(0.01, 0.0, 0.0));
            float3 b = normalize(cross(a, float3(0.3, 0.9, 0.2)));
            float3 c = cross(a, b);
            float3 sz = float3(0.065, 0.045, 0.035) * (0.75 + 0.6 * frac(hh * 91.7));
            float3 l = abs(float3(dot(r3, a), dot(r3, b), dot(r3, c))) / sz;
            float em = (max(l.x, max(l.y, l.z)) - 1.0) * sz.z;       // about how far outside the stone (m)
            half stone = 1.0h - (half)smoothstep(-pix * 0.7, pix * 0.7, em);
            half edge = 1.0h - (half)smoothstep(pix * 0.6, pix * 2.0, abs(em));
            half3 grey = (half3)dot(col, half3(0.3h, 0.59h, 0.11h)) * (frac(hh * 17.3h) > 0.5h ? 1.35h : 0.7h);
            half3 sc = lerp(col, grey, 0.7h);
            col = lerp(col, lerp(col, sc, stone) * (1.0h - edge * 0.55h), (half)_CutCapLook.z);
        }
    }

    // lit evenly, like the face of a model cut open; a touch cooler deeper down, and a shade lighter round Pip
    float3 pv = P - _CutPip.xyz;
    pv -= ax * dot(pv, ax);
    half focus = 1.0h - (half)smoothstep(1.5, 9.0, length(pv));
    half3 cool = lerp(half3(1.0h, 1.0h, 1.0h), half3(0.84h, 0.9h, 1.0h), (half)saturate(depth / 30.0));
    col *= (half)_CutCapLook.x * cool * lerp(1.0h - (half)_CutCapLook.w, 1.0h, focus);
    col *= 1.0h + _PipLampCol.rgb * (0.14h * focus * focus);
    return col;
}

// The terrain's back faces in a cut (the rock past the plane, seen from inside): the cut face's plain band at the point
// on the plane in front of them, in shadow, and darker still along the edge where the plane meets a surface (cutRim,
// CutawayClip). The cap quad covers them all where the plane is in rock. What still shows is a stray face of the voxel
// mesh turned away from the lens inside a tunnel (CutLab's debug tints: one wedge, 0.7% of bot_c3's d1_s016): dark, it
// sits in with the cave's walls. (In the cap's own colour it was a pale wedge.)
half4 CutBackFace(float3 posWS, half cutRim)
{
    if (CutCapDebug()) return half4(1.0h, 0.0h, 0.0h, 1.0h);
    half3 col = CutCapPlainColor(CutPlanePoint(posWS)) * 0.38h;
    col *= 1.0h - cutRim * 0.85h;
    return half4(col, 1.0h);
}

// Where the plane meets a surface, the line round the cut: an ink line on the cave side of the cap's edge (before pass
// 100, half a shade darker)
half3 CutEdgeInk(half3 col, half cutRim)
{
    if (!CutCapLive()) return col * (1.0h - cutRim * 0.5h);
    return lerp(col, half3(0.022h, 0.018h, 0.032h), cutRim * 0.92h);
}

#endif
