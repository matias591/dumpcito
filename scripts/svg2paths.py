#!/usr/bin/env python3
"""Turn the Orcu mascot SVG (onboarding video) into Swift and C# drawing data.

    python3 scripts/svg2paths.py [path/to/index.html] [pose]

Reads the inline <svg> of one pose (default: the `idle` pose of the onboarding video), flattens every shape to
absolute M/L/C/Z path data in Dumpcito design units (ground at y = 0, body grows to negative y, ~58 wide) and rewrites
the block between `// ART-BEGIN` and `// ART-END` in Sources/BuddyUI/OrcuSkin.swift and
windows/src/Dumpcito.Core/Buddy/OrcuPainter.cs. Handles M L H V C S Q T A Z (abs + rel), path/ellipse/circle/rect and
translate/rotate/scale/matrix transforms; arcs become cubics, quadratics are raised to cubics.
"""
import math, re, sys, xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = Path.home() / "Projects/onboarding-demo/index.html"
NS = "{http://www.w3.org/2000/svg}"
FIT_ID = "-orcu-fit"
HEIGHT = 56.0  # max design height of the whole figure
WIDTH = 54.0   # max design width (the window is 58 wide)

# ---- matrices: (a, b, c, d, e, f), x' = a x + c y + e, y' = b x + d y + f -------------------------------------------
I = (1, 0, 0, 1, 0, 0)

def mul(m, n):
    a, b, c, d, e, f = m; A, B, C, D, E, F = n
    return (a*A + c*B, b*A + d*B, a*C + c*D, b*C + d*D, a*E + c*F + e, b*E + d*F + f)

def ap(m, x, y):
    return (m[0]*x + m[2]*y + m[4], m[1]*x + m[3]*y + m[5])

def parse_transform(s):
    m = I
    for name, args in re.findall(r"(\w+)\s*\(([^)]*)\)", s or ""):
        v = [float(t) for t in re.findall(r"-?\d*\.?\d+(?:e-?\d+)?", args)]
        if name == "translate": t = (1, 0, 0, 1, v[0], v[1] if len(v) > 1 else 0)
        elif name == "scale": t = (v[0], 0, 0, v[1] if len(v) > 1 else v[0], 0, 0)
        elif name == "rotate":
            r = math.radians(v[0]); c, s_ = math.cos(r), math.sin(r)
            t = (c, s_, -s_, c, 0, 0)
            if len(v) == 3: t = mul(mul((1, 0, 0, 1, v[1], v[2]), t), (1, 0, 0, 1, -v[1], -v[2]))
        elif name == "matrix": t = tuple(v)
        else: raise ValueError(name)
        m = mul(m, t)
    return m

# ---- path parsing -> absolute cubic segments -----------------------------------------------------------------------
def arc_to_cubics(x1, y1, rx, ry, phi, fa, fs, x2, y2):
    if rx == 0 or ry == 0: return [("L", (x2, y2))]
    rx, ry = abs(rx), abs(ry); ph = math.radians(phi); cp, sp = math.cos(ph), math.sin(ph)
    dx, dy = (x1 - x2) / 2, (y1 - y2) / 2
    x1p, y1p = cp*dx + sp*dy, -sp*dx + cp*dy
    lam = x1p**2 / rx**2 + y1p**2 / ry**2
    if lam > 1: rx *= math.sqrt(lam); ry *= math.sqrt(lam)
    num = rx**2*ry**2 - rx**2*y1p**2 - ry**2*x1p**2
    den = rx**2*y1p**2 + ry**2*x1p**2
    co = math.sqrt(max(0, num / den)) * (-1 if fa == fs else 1)
    cxp, cyp = co*rx*y1p/ry, -co*ry*x1p/rx
    cx, cy = cp*cxp - sp*cyp + (x1 + x2)/2, sp*cxp + cp*cyp + (y1 + y2)/2
    def ang(ux, uy, vx, vy):
        a = math.atan2(ux*vy - uy*vx, ux*vx + uy*vy); return a
    th1 = ang(1, 0, (x1p - cxp)/rx, (y1p - cyp)/ry)
    dth = ang((x1p - cxp)/rx, (y1p - cyp)/ry, (-x1p - cxp)/rx, (-y1p - cyp)/ry)
    if not fs and dth > 0: dth -= 2*math.pi
    if fs and dth < 0: dth += 2*math.pi
    n = max(1, math.ceil(abs(dth) / (math.pi/2) - 1e-9)); d = dth / n; t = 4/3*math.tan(d/4)
    out = []; a = th1
    def pt(a):
        return (cx + rx*math.cos(a)*cp - ry*math.sin(a)*sp, cy + rx*math.cos(a)*sp + ry*math.sin(a)*cp)
    def dv(a):
        return (-rx*math.sin(a)*cp - ry*math.cos(a)*sp, -rx*math.sin(a)*sp + ry*math.cos(a)*cp)
    for _ in range(n):
        p0, p3 = pt(a), pt(a + d); d0, d3 = dv(a), dv(a + d)
        out.append(("C", (p0[0] + t*d0[0], p0[1] + t*d0[1]), (p3[0] - t*d3[0], p3[1] - t*d3[1]), p3)); a += d
    return out

def parse_path(d):
    toks = re.findall(r"[MmLlHhVvCcSsQqTtAaZz]|-?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?", d)
    segs = []; i = 0; cmd = None; cur = (0.0, 0.0); start = cur; lastc = None; lastq = None
    def num():
        nonlocal i; v = float(toks[i]); i += 1; return v
    def flag():
        nonlocal i
        t = toks[i]
        if len(t) > 1 and t[0] in "01" and not t.startswith(("0.", "1.")):  # packed flags "01x"
            toks[i] = t[1:]; return int(t[0])
        i += 1; return int(float(t))
    while i < len(toks):
        if re.match(r"[A-Za-z]", toks[i]): cmd = toks[i]; i += 1
        rel = cmd.islower(); C = cmd.upper(); ox, oy = cur if rel else (0, 0)
        if C == "Z":
            segs.append(("Z",)); cur = start; lastc = lastq = None; continue
        if C == "M":
            cur = (ox + num(), oy + num()); start = cur; segs.append(("M", cur)); cmd = "l" if rel else "L"; lastc = lastq = None
        elif C == "L":
            cur = (ox + num(), oy + num()); segs.append(("L", cur)); lastc = lastq = None
        elif C == "H":
            cur = (ox + num(), cur[1]); segs.append(("L", cur)); lastc = lastq = None
        elif C == "V":
            cur = (cur[0], oy + num()); segs.append(("L", cur)); lastc = lastq = None
        elif C == "C":
            p1 = (ox + num(), oy + num()); p2 = (ox + num(), oy + num()); p3 = (ox + num(), oy + num())
            segs.append(("C", p1, p2, p3)); cur = p3; lastc = p2; lastq = None
        elif C == "S":
            p1 = (2*cur[0] - lastc[0], 2*cur[1] - lastc[1]) if lastc else cur
            p2 = (ox + num(), oy + num()); p3 = (ox + num(), oy + num())
            segs.append(("C", p1, p2, p3)); cur = p3; lastc = p2; lastq = None
        elif C in "QT":
            if C == "Q": q = (ox + num(), oy + num())
            else: q = (2*cur[0] - lastq[0], 2*cur[1] - lastq[1]) if lastq else cur
            p3 = (ox + num(), oy + num())
            p1 = (cur[0] + 2/3*(q[0] - cur[0]), cur[1] + 2/3*(q[1] - cur[1]))
            p2 = (p3[0] + 2/3*(q[0] - p3[0]), p3[1] + 2/3*(q[1] - p3[1]))
            segs.append(("C", p1, p2, p3)); cur = p3; lastq = q; lastc = None
        elif C == "A":
            rx, ry, phi = num(), num(), num(); fa, fs = flag(), flag(); p = (ox + num(), oy + num())
            segs += arc_to_cubics(cur[0], cur[1], rx, ry, phi, fa, fs, p[0], p[1]); cur = p; lastc = lastq = None
    return segs

def ellipse_segs(cx, cy, rx, ry):
    k = 0.5522847498307936
    return [("M", (cx + rx, cy)),
            ("C", (cx + rx, cy + ry*k), (cx + rx*k, cy + ry), (cx, cy + ry)),
            ("C", (cx - rx*k, cy + ry), (cx - rx, cy + ry*k), (cx - rx, cy)),
            ("C", (cx - rx, cy - ry*k), (cx - rx*k, cy - ry), (cx, cy - ry)),
            ("C", (cx + rx*k, cy - ry), (cx + rx, cy - ry*k), (cx + rx, cy)), ("Z",)]

def xform(segs, m):
    out = []
    for s in segs:
        out.append((s[0],) + tuple(ap(m, *p) for p in s[1:]))
    return out

# ---- SVG tree -> shapes --------------------------------------------------------------------------------------------
def hexcol(s):
    s = s.strip()
    return int(s[1:], 16) if s.startswith("#") and len(s) == 7 else None

class Doc:
    def __init__(self, svg):
        self.svg = svg; self.ids = {e.get("id"): e for e in svg.iter() if e.get("id")}
    def grad(self, ref):
        g = self.ids[re.search(r"#([^)]+)", ref).group(1)]
        stops = [hexcol(s.get("stop-color")) for s in g.findall(NS + "stop")]
        return stops[0], stops[-1]

    def shapes(self, el, m, clip=False, skip=()):
        """Flatten `el` (and children) with matrix m (parent matrix; el's own transform applied here)."""
        m = mul(m, parse_transform(el.get("transform")))
        tag = el.tag.replace(NS, "")
        clip = clip or bool(el.get("clip-path"))
        if tag == "g":
            out = []
            for ch in el:
                if ch.get("id") in skip: continue
                out += self.shapes(ch, m, clip, skip)
            return out
        if tag == "path": segs = parse_path(el.get("d"))
        elif tag == "ellipse": segs = ellipse_segs(float(el.get("cx", 0)), float(el.get("cy", 0)), float(el.get("rx")), float(el.get("ry")))
        elif tag == "circle": segs = ellipse_segs(float(el.get("cx", 0)), float(el.get("cy", 0)), float(el.get("r")), float(el.get("r")))
        elif tag == "rect":
            x, y, w, h = (float(el.get(k, 0)) for k in "x y width height".split())
            segs = [("M", (x, y)), ("L", (x + w, y)), ("L", (x + w, y + h)), ("L", (x, y + h)), ("Z",)]
        else: return []
        fill = el.get("fill", "#000000"); sh = dict(segs=xform(segs, m), clip=clip, fa=float(el.get("fill-opacity", 1)),
                  fill=-1, stroke=-1, sw=0.0, g2=-1, scale=math.sqrt(abs(m[0]*m[3] - m[1]*m[2])))
        if fill.startswith("url("): sh["fill"], sh["g2"] = self.grad(fill)
        elif fill != "none": sh["fill"] = hexcol(fill)
        if el.get("stroke") and el.get("stroke") != "none":
            sh["stroke"] = hexcol(el.get("stroke")); sh["sw"] = float(el.get("stroke-width", 1)) * sh["scale"]
        return [sh]

def bbox(shapes):
    pts = [p for s in shapes for seg in s["segs"] for p in seg[1:]]
    return min(p[0] for p in pts), min(p[1] for p in pts), max(p[0] for p in pts), max(p[1] for p in pts)

# ---- generation ----------------------------------------------------------------------------------------------------
def fmt(v):
    s = f"{v:.2f}".rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s

def path_string(segs, D):
    out = []
    for s in segs:
        pts = [D(*p) for p in s[1:]]
        out.append(s[0] + " ".join(f"{fmt(x)} {fmt(y)}" for x, y in pts) if pts else "Z")
    return " ".join(out)

def main():
    src = Path(sys.argv[1]) if len(sys.argv) > 1 else SRC
    pose = sys.argv[2] if len(sys.argv) > 2 else "idle"
    html = src.read_text()
    m = re.search(r'<div id="p-%s"[^>]*>(<svg.*?</svg>)' % pose, html, re.S)
    doc = Doc(ET.fromstring(m.group(1)))
    P = lambda suffix: doc.ids[f"{pose}-orcu-{suffix}"]
    fit = mul(I, parse_transform(P("fit").get("transform")))
    fs = fit[0]

    # Parts: (name, element, mode). local mode keeps the element's own transform out of the path so it can be animated.
    def child_g(e): return e.find(NS + "g")
    parts = {}
    def add(name, shapes, **extra): parts[name] = dict(shapes=shapes, **extra)
    for nm in ("flipper-back", "flipper-front"):
        g = child_g(P(nm)); t = parse_transform(g.get("transform"))
        ang = math.degrees(math.atan2(t[1], t[0])); sc = math.hypot(t[0], t[1])
        posed = doc.shapes(g, fit)
        # local coords: strip the translate+rotate, keep the scale
        inner = mul((sc, 0, 0, sc, 0, 0), I)
        loc = []
        for ch in g:
            loc += doc.shapes(ch, mul((fs, 0, 0, fs, 0, 0), inner))
        add(nm, loc, posed=posed, pivot=ap(fit, t[4], t[5]), angle=ang)
    tg = child_g(P("tail")); tt = parse_transform(tg.get("transform"))
    rc = re.findall(r"-?[\d.]+", tg.get("transform"))
    add("tail", doc.shapes(P("tail"), fit), posed=None, pivot=ap(fit, float(rc[1]), float(rc[2])), angle=0)
    add("dorsal", doc.shapes(P("dorsal"), fit))
    body = doc.shapes(P("body"), fit); add("body", body)
    head = P("head")
    statics = []
    for ch in head:
        if ch.get("id") is None: statics += doc.shapes(ch, fit)
    add("head", statics)
    eye = {}
    for side in ("l", "r"):
        e = P(f"eye-{side}"); et = parse_transform(e.get("transform"))
        pupil = child_g(e)
        base = [s for ch in e if ch is not pupil for s in doc.shapes(ch, mul(fit, et))]
        add(f"eye-{side}", base, center=ap(fit, et[4], et[5]))
        add(f"pupil-{side}", doc.shapes(pupil, mul(fit, et)))
    add("blink", doc.shapes(P("blink"), fit))
    add("mouth-closed", doc.shapes(P("mouth-closed"), fit))
    add("mouth-open", doc.shapes(P("mouth-open"), fit))
    add("scarf", doc.shapes(P("scarf"), fit))

    # figure bbox in 800-fit space (posed flippers; hidden mouth/blink parts excluded)
    allshapes = []
    for n, p in parts.items():
        if n in ("blink", "mouth-open"): continue
        allshapes += (p.get("posed") if p.get("posed") else p["shapes"])
    x0, y0, x1, y1 = bbox(allshapes)
    k = min(HEIGHT / (y1 - y0), WIDTH / (x1 - x0))
    cx = (x0 + x1) / 2
    D = lambda x, y: ((x - cx) * k, (y - y1) * k)
    wdesign = (x1 - x0) * k
    sys.stderr.write(f"figure {wdesign:.1f} x {(y1 - y0) * k:.1f} design units, k={k:.4f}\n")

    def shape_lines(shapes, local=False, lang="swift"):
        rows = []
        for s in shapes:
            d = path_string(s["segs"], (lambda x, y: (x * k, y * k)) if local else D)
            args = [f'"{d}"']
            named = []
            if s["fill"] >= 0: named.append(("fill", f"0x{s['fill']:06X}"))
            if s["fa"] != 1: named.append(("fa", fmt(s["fa"])))
            if s["stroke"] >= 0: named.append(("stroke", f"0x{s['stroke']:06X}")); named.append(("sw", fmt(s["sw"] * k)))
            if s["g2"] >= 0:
                ys = [p[1] for seg in s["segs"] for p in seg[1:]]
                named += [("g2", f"0x{s['g2']:06X}"), ("gy0", fmt(D(0, min(ys))[1])), ("gy1", fmt(D(0, max(ys))[1]))]
            if s["clip"]: named.append(("clip", "true"))
            rows.append("new S(" + ", ".join(args + [f"{a.capitalize()}: {b}" for a, b in named]) + ")" if lang == "cs"
                        else "S(d: " + ", ".join([f'"{d}"'] + [f"{a}: {b}" for a, b in named]) + ")")
        return rows

    def swift_block():
        o = ["    // Generated by scripts/svg2paths.py from the onboarding video's Orcu art. Do not edit by hand.",
             "    struct S { var d: String; var fill = -1; var fa = 1.0; var stroke = -1; var sw = 0.0; var g2 = -1; var gy0 = 0.0; var gy1 = 0.0; var clip = false }"]
        for n, p in parts.items():
            ident = re.sub(r"-(\w)", lambda mm: mm.group(1).upper(), n)
            rows = shape_lines(p["shapes"], local=p.get("posed") is not None and n.startswith("flipper"))
            o.append(f"    static let {ident}: [S] = [")
            o += [f"        {r}," for r in rows]
            o.append("    ]")
        o += anchors("swift")
        return "\n".join(o)

    def cs_block():
        o = ["    // Generated by scripts/svg2paths.py from the onboarding video's Orcu art. Do not edit by hand.",
             "    public sealed record S(string D, int Fill = -1, double Fa = 1, int Stroke = -1, double Sw = 0, int G2 = -1, double Gy0 = 0, double Gy1 = 0, bool Clip = false);"]
        for n, p in parts.items():
            ident = "".join(w.capitalize() for w in n.split("-"))
            rows = shape_lines(p["shapes"], local=p.get("posed") is not None and n.startswith("flipper"), lang="cs")
            o.append(f"    public static readonly S[] {ident} = {{")
            o += [f"        {r}," for r in rows]
            o.append("    };")
        o += anchors("cs")
        return "\n".join(o)

    def anchors(lang):
        a = {}
        for nm in ("flipper-back", "flipper-front", "tail"):
            px, py = D(*parts[nm]["pivot"]); a[nm + "-pivot"] = (px, py)
        a["flipper-back-angle"] = parts["flipper-back"]["angle"]; a["flipper-front-angle"] = parts["flipper-front"]["angle"]
        a["eye-l-center"] = D(*parts["eye-l"]["center"]); a["eye-r-center"] = D(*parts["eye-r"]["center"])
        mc = bbox(parts["mouth-open"]["shapes"]); a["mouth"] = D((mc[0] + mc[2]) / 2, mc[1])
        a["mouth-start"] = D(502 * fs + fit[4], 458 * fs + fit[5]); a["mouth-end"] = D(668 * fs + fit[4], 426 * fs + fit[5])
        a["top"] = D(0, y0)
        a["wide"] = wdesign
        o = []
        for n, v in a.items():
            if lang == "swift":
                ident = re.sub(r"-(\w)", lambda mm: mm.group(1).upper(), n)
                o.append(f"    static let {ident}: " + (f"Double = {fmt(v)}" if isinstance(v, float) else f"(x: Double, y: Double) = ({fmt(v[0])}, {fmt(v[1])})"))
            else:
                ident = "".join(w.capitalize() for w in n.split("-"))
                o.append(f"    public static readonly " + (f"double {ident} = {fmt(v)};" if isinstance(v, float) else f"(double X, double Y) {ident} = ({fmt(v[0])}, {fmt(v[1])});"))
        return o

    for path, block in (("Sources/BuddyUI/OrcuSkin.swift", swift_block()), ("windows/src/Dumpcito.Core/Buddy/OrcuPainter.cs", cs_block())):
        f = ROOT / path; txt = f.read_text()
        pat = re.compile(r"(// ART-BEGIN\n)(?:.*?\n)?([ \t]*// ART-END)", re.S)
        if not pat.search(txt): sys.exit(f"{path}: no ART-BEGIN/ART-END markers")
        f.write_text(pat.sub(lambda mm: mm.group(1) + block + "\n" + mm.group(2), txt))
        print("updated", path, f"({len(block)} bytes of art)")

if __name__ == "__main__":
    main()
