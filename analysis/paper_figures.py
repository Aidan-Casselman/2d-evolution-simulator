#!/usr/bin/env python3
"""Figures for the final paper (AAMAS two-column format), as PDF plus a PNG preview of each.

    python analysis/paper_figures.py [--results results/final] [--out paper/figures] [name ...]

Unlike the rest of analysis/, this script needs matplotlib (pip install matplotlib): Overleaf takes PDF figures
directly, while the SVGs from figures.py would need Inkscape. Data come from the finished experiment folders and
the JSON files the analysis scripts write there (run those first: islands.py, capacity.py, egta.py, attrition.py,
walls.py, summarize_batch.py).

Every figure is one column wide (3.33 in). Lines are means over seeds with a shaded 95% CI band; bars and points
are means with 95% CI whiskers. AAMAS asks for figures that stay readable in greyscale and for colour-blind readers,
so every series carries a second cue besides colour (line style, marker or hatching). Colours: the first three slots
of a colour-blind-checked categorical palette, grey for references.

  validation    E1   hawk share converges to V/C from any start
  conventions   E11  owner advantage decides the convention
  cycles        E13  prey and hunter numbers in one run (not in the paper)
  capacity      E16  carnivores and prey swings against plant energy
  islands       E14  carnivores and their turnover on islands
  abundance     E15  escalation under a population cap
  walls         E12  difference between the two halves' conventions (not in the paper; numbers in the text)
  invasion      E6   rare invaders against a neutral control (not in the paper; numbers in the text)
"""

from __future__ import annotations

import argparse
import json
import math
import statistics as st
import sys
from pathlib import Path

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parent))
from figures import condition_summary, num, read_csv, seeds, series  # noqa: E402

C1, C2, C3 = "#257de0", "#f47230", "#00b894"  # categorical slots 1-3
GREY, INK, INK2 = "#8a8a8a", "#191919", "#666666"
COL = 3.33  # AAMAS column width in inches
STYLE = [  # second cue per series slot, for greyscale print
    {"color": C1, "ls": "-", "marker": "o", "hatch": ""},
    {"color": C2, "ls": "--", "marker": "s", "hatch": "////"},
    {"color": C3, "ls": ":", "marker": "^", "hatch": "...."},
]

plt.rcParams.update({
    "font.family": "serif", "font.size": 7.5, "axes.titlesize": 7.5, "axes.labelsize": 7.5,
    "xtick.labelsize": 6.5, "ytick.labelsize": 6.5, "legend.fontsize": 6.5, "legend.frameon": False,
    "axes.spines.top": False, "axes.spines.right": False, "axes.edgecolor": "#b0b0b0", "axes.linewidth": 0.6,
    "xtick.color": INK2, "ytick.color": INK2, "axes.labelcolor": INK, "text.color": INK,
    "axes.grid": True, "axes.grid.axis": "y", "grid.color": "#e6e6e6", "grid.linewidth": 0.5,
    "lines.linewidth": 1.3, "lines.markersize": 3.5, "hatch.linewidth": 0.6, "hatch.color": "white",
    "pdf.fonttype": 42, "savefig.bbox": "tight", "savefig.pad_inches": 0.02,
})


def mean_ci(v: list[float]) -> tuple[float, float]:
    v = [x for x in v if x is not None and not math.isnan(x)]
    if not v:
        return math.nan, math.nan
    return st.fmean(v), (1.96 * st.stdev(v) / math.sqrt(len(v)) if len(v) > 1 else 0.0)


def band(ax, x, m, c, slot, label=None, color=None, ls=None):
    s = STYLE[slot]
    color = color or s["color"]
    ax.fill_between(x, [a - b for a, b in zip(m, c)], [a + b for a, b in zip(m, c)], color=color, alpha=0.18, lw=0)
    ax.plot(x, m, color=color, ls=ls or s["ls"], label=label)


def points(ax, x, m, c, slot, label=None, line=True):
    s = STYLE[slot]
    ax.errorbar(x, m, yerr=c, color=s["color"], ls=s["ls"] if line else "none", marker=s["marker"], capsize=1.5,
                elinewidth=0.7, label=label)


def bars(ax, groups, series_, slots, width=0.8):
    """Grouped bars: series_ = [(label, means, cis)], one bar per group per series."""
    n = len(series_)
    w = width / n
    for i, ((label, m, c), slot) in enumerate(zip(series_, slots)):
        s = STYLE[slot]
        xs = [g + (i - (n - 1) / 2) * w for g in range(len(groups))]
        ax.bar(xs, m, w * 0.9, color=s["color"], hatch=s["hatch"], label=label, yerr=c, ecolor=INK2,
               error_kw={"elinewidth": 0.7, "capsize": 1.5})
    ax.set_xticks(range(len(groups)), groups)
    ax.tick_params(axis="x", length=0)


def save(fig, out: Path, name: str):
    fig.savefig(out / f"{name}.pdf")
    fig.savefig(out / f"{name}.png", dpi=250)
    plt.close(fig)
    print(f"wrote {name}")


# ------------------------------------------------------------------------------------------------- figures

def validation(results: Path, out: Path):
    exp = results / "E1_validation"
    ess = json.loads(next(exp.glob("*/seed_*/summary.json")).read_text())["essPrediction"]
    fig, axes = plt.subplots(1, 2, figsize=(COL, 1.55), sharey=True, gridspec_kw={"wspace": 0.12})
    for ax, (pc, title) in zip(axes, [("0", "uniform food"), ("32", "32 food patches")]):
        for slot, init in enumerate(("0.1", "0.5", "0.9")):
            t, m, c = series(exp / f"validation_hawkdove__food.patchCount-{pc}__genes.initialHawkFraction-{init}",
                             "mean_hawkishness", every=4)
            band(ax, [x / 1000 for x in t], m, c, slot, f"{float(init):.0%}")
        ax.axhline(ess, color=GREY, ls="-", lw=0.7)
        ax.set_title(title)
        ax.set_xlabel("tick (thousands)")
        ax.set_ylim(0, 1)
    axes[1].text(20, ess + 0.05, f"$V/C$ = {ess:.2f}", ha="right", color=INK2, fontsize=6.5)
    axes[0].set_ylabel("Hawk share")
    axes[1].legend(title="start", title_fontsize=6.5, loc="lower right", handlelength=2.2)
    save(fig, out, "validation")


def conventions(results: Path, out: Path):
    a = json.loads((results / "E11_owner_advantage" / "attrition.json").read_text())["conditions"]
    rows = sorted(a.items(), key=lambda kv: float(kv[0].rsplit("-", 1)[1]))
    factors = [k.rsplit("-", 1)[1] for k, _ in rows]
    fig, ax = plt.subplots(figsize=(COL, 1.6))
    bottom = [0] * len(rows)
    for key, label, color, hatch in [("Bourgeois", "Bourgeois (owners win)", C1, ""),
                                     ("anti-Bourgeois", "anti-Bourgeois", C2, "////"),
                                     ("none", "no convention", "#cfcfcf", "")]:
        v = [r["conventions"].get(key, 0) for _, r in rows]
        ax.bar(range(len(rows)), v, 0.7, bottom=bottom, color=color, hatch=hatch, label=label, edgecolor="white",
               linewidth=0.5)
        bottom = [b + x for b, x in zip(bottom, v)]
    ax.set_xticks(range(len(rows)), factors)
    ax.tick_params(axis="x", length=0)
    ax.set_xlabel("owner damage factor (1 = original model)")
    ax.set_ylabel("runs (of 30)")
    ax.set_ylim(0, 30)
    ax.legend(loc="lower left", bbox_to_anchor=(0, 1.0), ncol=3, columnspacing=1.0, handlelength=1.5)
    save(fig, out, "conventions")


def cycles(results: Path, out: Path):
    cond = results / "E13_realistic" / "realistic__base"
    best, best_r = None, -2.0  # the surviving run with the clearest prey-then-hunter lag
    for run in seeds(cond):
        rows = read_csv(run / "timeseries.csv")
        h = [int(r["invaders"]) for r in rows]
        if min(h[len(h) // 2:]) == 0:
            continue
        p = [int(r["population"]) - x for r, x in zip(rows, h)]
        lag = 26  # 1,300 ticks at the 50-tick log interval
        r = st.correlation(p[40:-lag], h[40 + lag:])
        if r > best_r:
            best, best_r = run, r
    if best is None:  # no E13 results, or no run in which the hunters survive
        raise FileNotFoundError(cond)
    rows = read_csv(best / "timeseries.csv")
    t = [int(r["tick"]) / 1000 for r in rows]
    h = [int(r["invaders"]) for r in rows]
    p = [int(r["population"]) - x for r, x in zip(rows, h)]
    fig, (a1, a2) = plt.subplots(2, 1, figsize=(COL, 1.6), sharex=True, gridspec_kw={"hspace": 0.15})
    a1.plot(t, p, color=C1)
    a1.set_ylabel("prey")
    a2.plot(t, h, color=C2, ls="--")
    a2.set_ylabel("hunters")
    a2.set_xlabel("tick (thousands)")
    fig.align_ylabels((a1, a2))
    save(fig, out, "cycles")
    return best.name


def capacity(results: Path, out: Path):
    data = json.loads((results / "E16_carrying_capacity" / "capacity.json").read_text())
    fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(COL, 2.35), sharex=True, gridspec_kw={"hspace": 0.18})
    for slot, (world, label) in enumerate([("big", "big plants"), ("grass", "grass")]):
        conds = sorted((rs for k, rs in data.items() if k.split("__")[1].startswith(world + "_")),
                       key=lambda rs: rs[0]["plant_input"])
        x = [rs[0]["plant_input"] / 60 for rs in conds]
        share = [mean_ci([100 * r["share"] for r in rs]) for rs in conds]
        points(ax1, x, [s[0] for s in share], [s[1] for s in share], slot, label)
        s = STYLE[slot]
        ax2.plot(x, [st.median(r["prey_ratio"] for r in rs) for rs in conds], color=s["color"], ls=s["ls"],
                 marker=s["marker"], label=label)
    ax1.set_ylabel("carnivores (%)")
    ax1.set_ylim(bottom=0)
    ax1.legend(loc="upper left")
    ax2.set_yscale("log")
    ax2.set_yticks([2, 3, 5, 10, 20, 40], ["2", "3", "5", "10", "20", "40"])
    ax2.minorticks_off()
    ax2.set_ylabel("prey max / min")
    ax2.set_xlabel(r"plant energy per tick ($\times$ original world)")
    ax2.set_xticks([1, 2, 3, 5], ["1x", "2x", "3x", "5x"])
    fig.align_ylabels((ax1, ax2))
    save(fig, out, "capacity")


def islands(results: Path, out: Path):
    data = json.loads((results / "E14_islands" / "islands.json").read_text())
    order = [("patches", "patches\n(control)"), ("large_near", "large\nnear"), ("large_far", "large\nfar"),
             ("small_near", "small\nnear"), ("small_far", "small\nfar")]
    get = {k: data[next(n for n in data if n.endswith("__" + k))]["runs"] for k, _ in order}
    fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(COL, 2.1), sharex=True, gridspec_kw={"hspace": 0.2})
    share = [mean_ci([100 * r["carnivore_share"] for r in get[k]]) for k, _ in order]
    occ = [mean_ci([100 * r["occupied"] for r in get[k]]) for k, _ in order]
    bars(ax1, [lbl for _, lbl in order], [("carnivore share", [s[0] for s in share], [s[1] for s in share]),
                                         ("islands with carnivores", [s[0] for s in occ], [s[1] for s in occ])], [0, 1])
    ax1.set_ylabel("% at the end")
    ax1.set_ylim(0, 105)
    ax1.set_yticks([0, 25, 50, 75, 100])
    ax1.legend(loc="lower center", bbox_to_anchor=(0.5, 0.97), ncol=2, columnspacing=1.5, handlelength=1.5)
    ext = [mean_ci([r["extinctions"] for r in get[k]]) for k, _ in order]
    col = [mean_ci([r["colonisations"] for r in get[k]]) for k, _ in order]
    bars(ax2, [lbl for _, lbl in order], [("local extinctions", [s[0] for s in ext], [s[1] for s in ext]),
                                         ("recolonisations", [s[0] for s in col], [s[1] for s in col])], [1, 0])
    ax2.set_ylabel("per 10k ticks")
    ax2.legend(loc="upper left", handlelength=1.5)
    fig.align_ylabels((ax1, ax2))
    save(fig, out, "islands")


def abundance(results: Path, out: Path):
    cs = condition_summary(results / "E15_abundance")
    caps = [("cap4000", "none"), ("cap120", "120"), ("cap60", "60"), ("cap30", "30")]
    fig, ax = plt.subplots(figsize=(COL, 1.55))
    for slot, (shift, pc, label) in enumerate([(-0.05, "0", "uniform food"), (0.05, "8", "8 patches")]):
        names = [f"full__{c}__food.patchCount-{pc}" for c, _ in caps]
        points(ax, [i + shift for i in range(len(caps))], [num(cs[n], "late_mean_fight_tendency") for n in names],
               [num(cs[n], "late_mean_fight_tendency_ci") for n in names], slot, label)
    ax.axhline(0.5, color=GREY, lw=0.7)
    # Between caps 60 and 30, where no line or error bar passes above the start line.
    ax.text(2.5, 0.505, "start", color=INK2, fontsize=6.5, ha="center", va="bottom")
    ax.set_ylabel("P(hold)")
    ax.set_xticks(range(len(caps)), [lbl for _, lbl in caps])
    ax.set_xlabel(r"population cap (more food per organism $\rightarrow$)")
    ax.legend(loc="upper right")
    save(fig, out, "abundance")


def walls(results: Path, out: Path):
    w = json.loads((results / "E12_walls" / "walls.json").read_text())
    order = [("none", "no walls"), ("gap2", "2 gaps"), ("gap1", "1 gap"), ("sealed", "sealed")]
    rs = [w[next(k for k in w if k.endswith(sfx))] for sfx, _ in order]
    fig, ax = plt.subplots(figsize=(COL, 1.7))
    mc = [mean_ci(r["gap"]) for r in rs]
    ax.bar(range(len(order)), [m for m, _ in mc], 0.6, yerr=[c for _, c in mc], color=C1, ecolor=INK2,
           error_kw={"elinewidth": 0.7, "capsize": 1.5})
    unrel = st.fmean(r["unrelated"] for r in rs)
    ax.axhline(unrel, color=GREY, ls="--", lw=0.8)
    ax.text(-0.3, unrel + 0.008, "two unrelated runs", ha="left", va="bottom", color=INK2, fontsize=6.5)
    ax.set_xticks(range(len(order)), [lbl for _, lbl in order])
    ax.tick_params(axis="x", length=0)
    ax.set_ylabel("|owner share left - right|")
    save(fig, out, "walls")


def invasion(results: Path, out: Path):
    exp = results / "E6_invasion"
    cfg = json.loads(next(exp.glob("*/seed_*/config.resolved.json")).read_text())
    t0 = cfg["invasion"]["tick"]
    fig, ax = plt.subplots(figsize=(COL, 1.9))
    for key, label, slot, color, ls in [("phys_neutral", "neutral control", 0, GREY, "-"),
                                        ("phys_hawk", "pure Hawk", 1, None, None),
                                        ("phys_dove", "pure Dove", 0, None, None),
                                        ("phys_bourgeois", "Bourgeois", 2, None, None)]:
        t, m, c = series(exp / f"full__{key}", "invaders", every=2, ratio_to="population")
        keep = [i for i, x in enumerate(t) if x >= t0 - 500]
        band(ax, [t[i] / 1000 for i in keep], [m[i] for i in keep], [c[i] for i in keep], slot, label, color, ls)
    ax.set_xlabel("tick (thousands)")
    ax.set_ylabel("invader lineage share")
    ax.legend(loc="upper right", ncol=2)
    save(fig, out, "invasion")


FIGS = [validation, conventions, cycles, capacity, islands, abundance, walls, invasion]


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--results", type=Path, default=Path("results/final"))
    ap.add_argument("--out", type=Path, default=Path("paper/figures"))
    ap.add_argument("only", nargs="*", help="figure names to draw (default: all)")
    a = ap.parse_args()
    a.out.mkdir(parents=True, exist_ok=True)
    for f in FIGS:
        if a.only and f.__name__ not in a.only:
            continue
        try:
            r = f(a.results, a.out)
            if r:
                print(f"   ({f.__name__}: {r})")
        except (FileNotFoundError, StopIteration, KeyError) as e:
            print(f"skipped {f.__name__}: missing data ({e})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
