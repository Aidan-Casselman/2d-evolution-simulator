#!/usr/bin/env python3
"""Figures for the presentation and paper, drawn from the finished experiment folders.

    python analysis/figures.py [--results results/final] [--out results/figures]

Writes one SVG per figure (open in a browser, or drop into slides / LaTeX via svg or inkscape). Every line is the
mean over seeds with a shaded 95% CI band; every bar is the mean with a 95% CI whisker. Missing experiments are
skipped with a note, so it runs on a partial results folder too.

  fig1_validation        E1   hawk share over time vs the Hawk-Dove ESS V/C
  fig2_ablation          E2/E2b/E2c  late hawk share per mechanism, three mutation regimes
  fig3a_ladder_deaths    E3   causes of death as mechanisms are added
  fig3b_size_aggression  E3   size-aggression correlation within populations, with vs without predation
  fig4_environment       E4   late escalation and population over food rate x clumping
  fig5_diet              E5/E5b  mean diet over time (0 = herbivore, 1 = carnivore)
  fig6_invasion          E6   invader lineage share over time vs its neutral control

Standard library only (no matplotlib), like the rest of analysis/.
"""

from __future__ import annotations

import argparse
import csv
import gzip
import json
import math
import statistics as st
import sys
from html import escape
from pathlib import Path

PALETTE = ["#2f6db5", "#d9622b", "#3a9e5c", "#a64ca6", "#c9a227", "#5b5b5b", "#2bb3c0", "#b5452f"]
FONT = "font-family='Helvetica, Arial, sans-serif'"


# ----------------------------------------------------------------------------------------------- data loading

def read_csv(path: Path) -> list[dict]:
    if not path.exists() and Path(str(path) + ".gz").exists():
        path = Path(str(path) + ".gz")
    opener = gzip.open if path.suffix == ".gz" else open
    with opener(path, "rt", newline="", encoding="utf-8") as f:
        return list(csv.DictReader(f))


def seeds(cond: Path) -> list[Path]:
    return sorted(p for p in cond.glob("seed_*") if (p / "summary.json").exists())


def series(cond: Path, column: str, every: int = 1, ratio_to: str | None = None):
    """Mean and 95% CI over seeds of one timeseries column (optionally column / ratio_to), per logged tick."""
    per_tick: dict[int, list[float]] = {}
    for run in seeds(cond):
        for i, r in enumerate(read_csv(run / "timeseries.csv")):
            if i % every or r.get(column) in (None, ""):
                continue
            v = float(r[column])
            if ratio_to:
                d = float(r[ratio_to])
                if d == 0:
                    continue
                v /= d
            per_tick.setdefault(int(r["tick"]), []).append(v)
    ticks = sorted(per_tick)
    means = [st.mean(per_tick[t]) for t in ticks]
    cis = [1.96 * st.stdev(per_tick[t]) / math.sqrt(len(per_tick[t])) if len(per_tick[t]) > 1 else 0 for t in ticks]
    return ticks, means, cis


def condition_summary(exp: Path) -> dict[str, dict]:
    return {r["condition"]: r for r in read_csv(exp / "condition_summary.csv")}


def num(row: dict, key: str) -> float:
    v = row.get(key, "")
    return float(v) if v not in ("", None) else math.nan


# ----------------------------------------------------------------------------------------------- svg drawing

class Svg:
    def __init__(self, w: int, h: int):
        self.w, self.h, self.parts = w, h, []

    def add(self, s: str):
        self.parts.append(s)

    def text(self, x, y, s, size=13, anchor="start", weight="normal", color="#222", rotate=None):
        rot = f" transform='rotate({rotate} {x:.1f} {y:.1f})'" if rotate else ""
        self.add(f"<text x='{x:.1f}' y='{y:.1f}' font-size='{size}' text-anchor='{anchor}' font-weight='{weight}' "
                 f"fill='{color}' {FONT}{rot}>{escape(str(s))}</text>")

    def line(self, x1, y1, x2, y2, color="#222", width=1, dash=None):
        d = f" stroke-dasharray='{dash}'" if dash else ""
        self.add(f"<line x1='{x1:.1f}' y1='{y1:.1f}' x2='{x2:.1f}' y2='{y2:.1f}' stroke='{color}' stroke-width='{width}'{d}/>")

    def rect(self, x, y, w, h, color, opacity=1.0):
        self.add(f"<rect x='{x:.1f}' y='{y:.1f}' width='{max(w, 0):.1f}' height='{max(h, 0):.1f}' fill='{color}' "
                 f"fill-opacity='{opacity}'/>")

    def save(self, path: Path):
        body = "\n".join(self.parts)
        path.write_text(f"<svg xmlns='http://www.w3.org/2000/svg' width='{self.w}' height='{self.h}' "
                        f"viewBox='0 0 {self.w} {self.h}'>\n<rect width='100%' height='100%' fill='white'/>\n{body}\n</svg>\n",
                        encoding="utf-8")


def nice_ticks(lo: float, hi: float, n: int = 5) -> list[float]:
    span = hi - lo or 1
    step = 10 ** math.floor(math.log10(span / n))
    for m in (1, 2, 2.5, 5, 10):
        if span / (step * m) <= n:
            step *= m
            break
    start = math.ceil(lo / step - 1e-9) * step
    out, v = [], start
    while v <= hi + 1e-9:
        out.append(round(v, 10))
        v += step
    return out


def fmt_tick(v: float) -> str:
    if abs(v) >= 1000:
        return f"{v / 1000:g}k"
    return f"{v:g}"


class Panel:
    """One set of axes inside an Svg."""

    def __init__(self, svg: Svg, x, y, w, h, xlim, ylim, title="", xlabel="", ylabel="", xticks=True):
        self.svg, self.x, self.y, self.w, self.h = svg, x, y, w, h
        self.xlim, self.ylim = xlim, ylim
        for t in nice_ticks(*ylim):
            py = self.py(t)
            svg.line(x, py, x + w, py, "#e6e6e6")
            svg.text(x - 6, py + 4, fmt_tick(t), 11, "end", color="#555")
        if xticks:
            for t in nice_ticks(*xlim, 6):
                px = self.px(t)
                svg.line(px, y + h, px, y + h + 4, "#555")
                svg.text(px, y + h + 17, fmt_tick(t), 11, "middle", color="#555")
        svg.line(x, y + h, x + w, y + h, "#555")
        svg.line(x, y, x, y + h, "#555")
        if title:
            svg.text(x, y - 10, title, 14, weight="bold")
        if xlabel:
            svg.text(x + w / 2, y + h + 36, xlabel, 12, "middle", color="#333")
        if ylabel:
            svg.text(x - 44, y + h / 2, ylabel, 12, "middle", color="#333", rotate=-90)

    def px(self, v):
        lo, hi = self.xlim
        return self.x + (v - lo) / (hi - lo) * self.w

    def py(self, v):
        lo, hi = self.ylim
        v = min(max(v, lo), hi)
        return self.y + self.h - (v - lo) / (hi - lo) * self.h

    def band_line(self, xs, means, cis, color, width=2, dash=None):
        if not xs:
            return
        upper = " ".join(f"{self.px(x):.1f},{self.py(m + c):.1f}" for x, m, c in zip(xs, means, cis))
        lower = " ".join(f"{self.px(x):.1f},{self.py(m - c):.1f}" for x, m, c in reversed(list(zip(xs, means, cis))))
        self.svg.add(f"<polygon points='{upper} {lower}' fill='{color}' fill-opacity='0.15' stroke='none'/>")
        pts = " ".join(f"{self.px(x):.1f},{self.py(m):.1f}" for x, m in zip(xs, means))
        d = f" stroke-dasharray='{dash}'" if dash else ""
        self.svg.add(f"<polyline points='{pts}' fill='none' stroke='{color}' stroke-width='{width}'{d}/>")

    def hline(self, v, label, color="#222"):
        py = self.py(v)
        self.svg.line(self.x, py, self.x + self.w, py, color, 1.5, "6,4")
        self.svg.text(self.x + self.w - 4, py - 5, label, 11, "end", color=color)

    def vline(self, v, label, color="#222"):
        px = self.px(v)
        self.svg.line(px, self.y, px, self.y + self.h, color, 1.5, "6,4")
        self.svg.text(px + 4, self.y + 12, label, 11, color=color)


def legend(svg: Svg, x, y, items: list[tuple[str, str]], cols: int = 3, col_w: int = 230, dash: dict | None = None):
    for i, (label, color) in enumerate(items):
        lx, ly = x + (i % cols) * col_w, y + (i // cols) * 20
        d = f" stroke-dasharray='{dash[label]}'" if dash and label in dash else ""
        svg.add(f"<line x1='{lx}' y1='{ly - 4}' x2='{lx + 22}' y2='{ly - 4}' stroke='{color}' stroke-width='3'{d}/>")
        svg.text(lx + 28, ly, label, 12)


def bars(panel: Panel, groups: list[str], series_: list[tuple[str, list[float], list[float]]], colors: list[str]):
    """Grouped bars: series_ = [(name, means per group, cis per group)]."""
    n = len(series_)
    gw = panel.w / len(groups)
    bw = gw * 0.75 / n
    for gi, g in enumerate(groups):
        gx = panel.x + gi * gw + gw * 0.125
        for si, (_, ms, cs) in enumerate(series_):
            m, c = ms[gi], cs[gi]
            if math.isnan(m):
                continue
            bx = gx + si * bw
            top, base = panel.py(m), panel.py(max(panel.ylim[0], 0))
            panel.svg.rect(bx + 1, min(top, base), bw - 2, abs(base - top), colors[si], 0.85)
            if not math.isnan(c) and c > 0:
                cx = bx + bw / 2
                panel.svg.line(cx, panel.py(m - c), cx, panel.py(m + c), "#222", 1.3)
                panel.svg.line(cx - 4, panel.py(m - c), cx + 4, panel.py(m - c), "#222", 1.3)
                panel.svg.line(cx - 4, panel.py(m + c), cx + 4, panel.py(m + c), "#222", 1.3)
        for k, line in enumerate(g.split("\n")):
            panel.svg.text(panel.x + gi * gw + gw / 2, panel.y + panel.h + 17 + 14 * k, line, 11, "middle", color="#333")


# ----------------------------------------------------------------------------------------------- figures

def vc(exp: Path) -> float:
    """The Hawk-Dove ESS hawk share V/C, as the runner computed it (summary.json essPrediction)."""
    return json.loads(next(exp.glob("*/seed_*/summary.json")).read_text())["essPrediction"]


def fig1(results: Path, out: Path):
    exp = results / "E1_validation"
    ess = vc(exp)
    svg = Svg(900, 470)
    panels = []
    for i, (patches, title) in enumerate([("0", "Uniform food"), ("32", "Clumped food (32 patches)")]):
        p = Panel(svg, 80 + i * 420, 70, 360, 290, (0, 20000), (0, 1), title, "tick",
                  "mean hawkishness" if i == 0 else "")
        panels.append(p)
        for j, init in enumerate(["0.1", "0.5", "0.9"]):
            cond = exp / f"validation_hawkdove__food.patchCount-{patches}__genes.initialHawkFraction-{init}"
            p.band_line(*series(cond, "mean_hawkishness", every=4), PALETTE[j])
        p.hline(ess, f"ESS V/C = {ess:.2f}")
    legend(svg, 80, 420, [(f"start {int(float(f) * 100)}% hawks", PALETTE[j]) for j, f in enumerate(["0.1", "0.5", "0.9"])])
    svg.text(80, 25, "E1  Hawk-Dove validation: every start converges to V/C", 16, weight="bold")
    svg.save(out / "fig1_validation.svg")


ABLATION = ["baseline", "traits", "depletion", "digestion", "all"]
ABLATION_LABEL = {"baseline": "baseline", "traits": "+ evolving\nspeed/sensing", "depletion": "+ patch\ndepletion",
                  "digestion": "+ digestion\npause", "all": "all\nmechanisms"}


def fig2(results: Path, out: Path):
    regimes = [("E2_ablation", "E2  5% mutation"), ("E2b_ablation_lowmut", "E2b  1% mutation"),
               ("E2c_ablation_pergene", "E2c  1% hawk, 5% movement, start at V/C")]
    regimes = [(results / d, n) for d, n in regimes if (results / d).exists()]
    svg = Svg(900, 470)
    p = Panel(svg, 80, 50, 790, 300, (0, 1), (0, 0.8), "", "", "late mean hawkishness", xticks=False)
    s = []
    for exp, name in regimes:
        cs = condition_summary(exp)
        rows = [cs.get(f"ablation_matrix__{a}", {}) for a in ABLATION]
        s.append((name, [num(r, "late_mean_hawkishness") for r in rows], [num(r, "late_mean_hawkishness_ci") for r in rows]))
    bars(p, [ABLATION_LABEL[a] for a in ABLATION], s, PALETTE)
    p.hline(vc(regimes[0][0]), "ESS V/C")
    legend(svg, 80, 430, [(n, PALETTE[i]) for i, (n, _, _) in enumerate(s)], cols=3, col_w=260)
    svg.text(80, 25, "E2  Which mechanisms shift escalation? (Hawk-Dove matrix, late = last 25% of the run)", 16, weight="bold")
    svg.save(out / "fig2_ablation.svg")


LADDER = [("physical", "physical\ncontests"), ("predation", "+ predation"), ("size", "+ body size"), ("full", "full model")]
CAUSES = [("share_starvationDeaths", "starvation", "#8c8c8c"), ("share_foodFightDeaths", "food fight", "#d9622b"),
          ("share_predatedDeaths", "predated", "#b5452f"), ("share_killedByPreyDeaths", "killed by prey", "#a64ca6")]


def fig3(results: Path, out: Path):
    exp = results / "E3_ladder"
    cs = condition_summary(exp)
    rungs = [(k, lbl) for k, lbl in LADDER if f"full__{k}" in cs]
    svg = Svg(900, 470)
    p = Panel(svg, 80, 50, 600, 330, (0, 1), (0, 1), "", "", "share of deaths", xticks=False)
    gw = p.w / len(rungs)
    for gi, (k, lbl) in enumerate(rungs):
        row, acc = cs[f"full__{k}"], 0.0
        x = p.x + gi * gw + gw * 0.2
        for key, _, color in CAUSES:
            v = num(row, key)
            v = 0 if math.isnan(v) else v
            svg.rect(x, p.py(acc + v), gw * 0.6, p.py(acc) - p.py(acc + v), color, 0.9)
            if v >= 0.05:
                svg.text(x + gw * 0.3, p.py(acc + v / 2) + 4, f"{100 * v:.0f}%", 11, "middle", color="white", weight="bold")
            acc += v
        for j, line in enumerate(lbl.split("\n")):
            svg.text(p.x + gi * gw + gw / 2, p.y + p.h + 17 + 14 * j, line, 11, "middle", color="#333")
    for i, (_, name, color) in enumerate(reversed(CAUSES)):
        svg.rect(710, 70 + i * 24, 14, 14, color, 0.9)
        svg.text(732, 82 + i * 24, name, 12)
    svg.text(80, 25, "E3  How organisms die as mechanisms are added (30 seeds each)", 16, weight="bold")
    svg.save(out / "fig3a_ladder_deaths.svg")

    # Within-population size-aggression correlation per run (late half, from niche.py), with vs without predation.
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import niche
    conds = [("size", "body size,\nno predation"), ("full", "body size\n+ predation")]
    rs = {k: [r["corr_size_aggression"] for r in (niche.analyse_run(d, 0.5) for d in seeds(exp / f"full__{k}"))
              if r and not math.isnan(r["corr_size_aggression"])] for k, _ in conds}
    if not any(rs.values()):
        return
    svg = Svg(620, 470)
    p = Panel(svg, 90, 60, 480, 320, (0, 1), (-0.4, 0.8), "", "", "size-aggression correlation within a population",
              xticks=False)
    p.hline(0, "")
    gw = p.w / len(conds)
    for gi, (k, lbl) in enumerate(conds):
        cx, vals = p.x + gw * (gi + 0.5), rs[k]
        for j, v in enumerate(vals):
            jitter = ((j * 37) % 21 - 10) * 3
            svg.add(f"<circle cx='{cx + jitter:.1f}' cy='{p.py(v):.1f}' r='4.5' fill='{PALETTE[gi]}' fill-opacity='0.6'/>")
        if len(vals) > 1:
            m, c = st.mean(vals), 1.96 * st.stdev(vals) / math.sqrt(len(vals))
            svg.line(cx - 50, p.py(m), cx + 50, p.py(m), "#222", 2.5)
            svg.text(cx + 56, p.py(m) + 4, f"{m:+.2f} ± {c:.2f}", 12)
        for j, line in enumerate(lbl.split("\n")):
            svg.text(cx, p.y + p.h + 17 + 14 * j, line, 11, "middle", color="#333")
    svg.text(20, 25, "E3  With predation, the bigger organisms are the aggressive ones", 16, weight="bold")
    svg.text(20, 45, "one dot per run (r over organisms in the last half), bar = mean ± 95% CI", 12, color="#555")
    svg.save(out / "fig3b_size_aggression.svg")


def fig4(results: Path, out: Path):
    exp = results / "E4_environment"
    cs = condition_summary(exp)
    rates = ["1.5", "3", "4.5"]
    layouts = [("0", "uniform"), ("32", "32 patches"), ("8", "8 patches")]
    svg = Svg(900, 470)
    for pi, (key, ylab, ylim, title) in enumerate([
            ("late_mean_fight_tendency", "late P(hold) in an even fight", (0.5, 1.0), "Escalation"),
            ("late_population", "late population", (0, 350), "Population")]):
        p = Panel(svg, 80 + pi * 430, 60, 360, 290, (0, 1), ylim, title, "food spawn rate", ylab, xticks=False)
        s = []
        for _, (pc, name) in enumerate(layouts):
            rows = [cs.get(f"full__food.spawnRate-{r}__food.patchCount-{pc}", {}) for r in rates]
            s.append((name, [num(r, key) for r in rows], [num(r, key + "_ci") for r in rows]))
        bars(p, rates, s, PALETTE)
    legend(svg, 80, 440, [(f"food {n}", PALETTE[i]) for i, (_, n) in enumerate(layouts)], cols=3, col_w=200)
    svg.text(80, 25, "E4  Food scarcity vs clumping (physical contests, full model; fewer patches = more clumped)", 16,
             weight="bold")
    svg.save(out / "fig4_environment.svg")


def fig5(results: Path, out: Path):
    sets = []
    if (results / "E5_diet").exists():
        sets.append(("E5  diet trade-off", [(results / "E5_diet" / f"full__{k}", lbl) for k, lbl in
                                            [("herbivore_start", "herbivore start"), ("generalist_start", "generalist start"),
                                             ("specialist_tradeoff", "stronger trade-off"), ("no_size", "no body size")]]))
    if (results / "E5b_diet_conserving").exists():
        sets.append(("E5b  energy-conserving kills (herbivore start)",
                     [(results / "E5b_diet_conserving" / f"full__aggression.killEnergyMultiplier-{m}__genes.diet.initial-0",
                       f"meat efficiency {m}") for m in ["0.5", "0.8", "1"]]))
    if not sets:
        return
    svg = Svg(900, 490)
    for i, (title, conds) in enumerate(sets):
        p = Panel(svg, 80 + i * 430, 60, 360, 290, (0, 20000), (0, 1), title, "tick", "mean diet" if i == 0 else "")
        for j, (cond, _) in enumerate(conds):
            if cond.exists():
                p.band_line(*series(cond, "mean_diet", every=4), PALETTE[j])
        legend(svg, 80 + i * 430, 410, [(lbl, PALETTE[j]) for j, (_, lbl) in enumerate(conds)], cols=2, col_w=180)
    svg.text(80, 25, "E5  No carnivore niche: diet stays herbivorous (0 = plants only, 1 = meat only)", 16, weight="bold")
    svg.save(out / "fig5_diet.svg")


def fig6(results: Path, out: Path):
    exp = results / "E6_invasion"
    cfg = json.loads(next(exp.glob("*/seed_*/config.resolved.json")).read_text())
    t0, frac = cfg["invasion"]["tick"], cfg["invasion"]["fraction"]
    groups = [("Physical world: hold rules", [("phys_neutral", "neutral control"), ("phys_hawk", "pure Hawk"),
                                              ("phys_dove", "pure Dove"), ("phys_bourgeois", "Bourgeois")]),
              ("Diet world: carnivores", [("diet_neutral", "neutral control"), ("diet_carnivore", "carnivore")])]
    colors = {"neutral control": "#5b5b5b", "pure Hawk": PALETTE[1], "pure Dove": PALETTE[0], "Bourgeois": PALETTE[2],
              "carnivore": PALETTE[7]}
    svg = Svg(900, 470)
    for i, (title, conds) in enumerate(groups):
        p = Panel(svg, 80 + i * 430, 60, 360, 290, (t0 - 500, 20000), (0, 0.14), title, "tick",
                  "invader lineage share of population" if i == 0 else "")
        for k, lbl in conds:
            ticks, m, c = series(exp / f"full__{k}", "invaders", every=2, ratio_to="population")
            keep = [j for j, t in enumerate(ticks) if t >= t0 - 500]
            p.band_line([ticks[j] for j in keep], [m[j] for j in keep], [c[j] for j in keep], colors[lbl],
                        dash="5,4" if "neutral" in lbl else None)
        p.vline(t0, "invasion")
        p.hline(frac, f"{frac:.0%} seeded", "#888")
    legend(svg, 80, 430, [(l, c) for l, c in colors.items()], cols=5, col_w=165, dash={"neutral control": "5,4"})
    svg.text(80, 25, "E6  Do rare strategies invade the evolved population? (30 seeds each)", 16, weight="bold")
    svg.save(out / "fig6_invasion.svg")


FIGURES = [("E1_validation", fig1), ("E2_ablation", fig2), ("E3_ladder", fig3), ("E4_environment", fig4),
           (None, fig5), ("E6_invasion", fig6)]


def main() -> int:
    repo = Path(__file__).resolve().parent.parent
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--results", type=Path, default=repo / "results" / "final")
    ap.add_argument("--out", type=Path, default=repo / "results" / "figures")
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    for needed, fn in FIGURES:
        if needed and not (args.results / needed).exists():
            print(f"skip {fn.__name__}: {needed} not found in {args.results}")
            continue
        fn(args.results, args.out)
        print(f"done {fn.__name__}")
    print(f"Figures in {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
