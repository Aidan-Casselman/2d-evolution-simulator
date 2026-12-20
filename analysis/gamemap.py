#!/usr/bin/env python3
"""Game-type map: which game do the organisms play under each environment?

    python analysis/gamemap.py results/<batch> [--rows food.spawnRate] [--cols food.patchCount]

For a batch that sweeps two environment settings (by default E4: food spawn rate x number of food patches), lays out
one cell per condition with:
  - the food-fight game, from analysis/egta.py (egta.json must exist: run egta.py on the batch first), and whether
    its classification is clear or borderline (the CIs of the payoffs that decide it overlap);
  - the attack game's pure Nash equilibria, when predation is on;
  - escalation: mean P(hold) in the second half of the runs (summarize_batch.py's condition_summary.csv);
  - realised population and density (organisms per 1000 x 1000 area units). Density is not a setting in this model:
    the population grows until food runs short, so it is an outcome of the food supply and is reported, not varied.

Prisoner's dilemma vs Hawk-Dove hinges on one comparison: P (Hawk vs Hawk) against S (Dove vs Hawk). P > S makes
escalating against a fighter pay (prisoner's dilemma); P < S makes backing down pay (Hawk-Dove). Single cells are
often borderline, so the runs are also pooled per row and per column (all seeds of every condition in it): per-run
P - S, mean with 95% CI over runs. A margin whose CI excludes 0 says that setting decides the game on its own.

Writes gamemap.txt (printed), gamemap.json and gamemap.svg in the batch folder.
Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import statistics as st
import sys
from html import escape
from pathlib import Path

import egta  # same folder: reuses its run loading and strategy typing

# Fixed colour per game (validated categorical slots, light mode); unknown orderings are grey. Colour is never the
# only cue: every cell also names its game in text.
GAME_COLORS = {
    "Prisoner's dilemma": "#257de0",
    "Hawk-Dove (snowdrift/chicken)": "#f47230",
    "Stag hunt": "#00b894",
    "Harmony (doves dominate)": "#f2a600",
    "Deadlock (hawks dominate)": "#ee7fac",
}
OTHER_COLOR = "#9c9c9c"
TEXT = "#1f1f1f"
TEXT_2 = "#5c5c5c"
FONT = "font-family='Helvetica, Arial, sans-serif'"


def num(text) -> float:
    try:
        return float(text)
    except (TypeError, ValueError):
        return math.nan


def axis_label(key: str, value: str) -> str:
    v = num(value)
    if key == "food.patchCount":
        return "uniform food" if v == 0 else f"{v:g} patches"
    if key == "food.spawnRate":
        return f"food rate {v:g}"
    return f"{key.split('.')[-1]} {value}"


def build_map(conditions: list[dict], egta: dict, summary: dict[str, dict], area: float,
              rows_key: str, cols_key: str) -> dict:
    """
    conditions: batch.json conditions (name + sweep dict); egta: egta.json; summary: condition_summary.csv rows by
    condition name; area: arena area in square units. Returns {"rows": [...], "cols": [...], "cells": {...}}, with
    row and column values sorted numerically and one cell per (row value, column value).
    """
    rows, cols, cells = set(), set(), {}
    for c in conditions:
        sweep = dict(c.get("sweep", {}))
        if c.get("variant"):
            sweep["variant"] = c["variant"]  # lets a variant (e.g. E15's population caps) be a row or column
        if rows_key not in sweep or cols_key not in sweep:
            continue
        r, k = str(sweep[rows_key]), str(sweep[cols_key])
        rows.add(r)
        cols.add(k)
        e = egta.get(c["name"], {})
        hd = e.get("hawk_dove", {})
        s = summary.get(c["name"], {})
        pop = num(s.get("late_population"))
        cells[f"{r}|{k}"] = {
            "condition": c["name"],
            "game": hd.get("game", "no data"),
            "ambiguous": bool(hd.get("ambiguous", False)),
            "payoffs": {x: hd.get(x) for x in ("R", "S", "T", "P")} if hd else None,
            "mixed_equilibrium_hawk_share": hd.get("mixed_equilibrium_hawk_share"),
            "attack_pure_nash": e.get("attack_pure_nash"),
            "p_hold": num(s.get("late_mean_fight_tendency")),
            "p_hold_ci": num(s.get("late_mean_fight_tendency_ci")),
            "population": pop,
            "population_ci": num(s.get("late_population_ci")),
            "density_per_1000x1000": pop / (area / 1e6) if area > 0 and not math.isnan(pop) else math.nan,
        }
    key = lambda v: (num(v), v)
    return {"rows_key": rows_key, "cols_key": cols_key,
            "rows": sorted(rows, key=key), "cols": sorted(cols, key=key), "cells": cells}


def p_minus_s(runs: list[dict], min_n: int = 5) -> dict:
    """
    Per-run P - S (mean Hawk payoff against Hawk minus mean Dove payoff against Hawk) for runs loaded by
    egta.load_run, then mean and 95% CI over runs. Runs with fewer than min_n observations in either cell are left out.
    """
    diffs = []
    for r in runs:
        hh, dh = r["food"].get(("Hawk", "Hawk"), []), r["food"].get(("Dove", "Hawk"), [])
        if len(hh) >= min_n and len(dh) >= min_n:
            diffs.append(st.mean(p for p, _ in hh) - st.mean(p for p, _ in dh))
    if not diffs:
        return {"mean": math.nan, "ci": math.nan, "n": 0, "positive": 0, "verdict": "no data"}
    mean = st.mean(diffs)
    ci = 1.96 * st.stdev(diffs) / math.sqrt(len(diffs)) if len(diffs) > 1 else math.nan
    verdict = ("Prisoner's dilemma (P > S)" if mean - ci > 0 else "Hawk-Dove (P < S)" if mean + ci < 0
               else "undecided (CI includes 0)")
    return {"mean": mean, "ci": ci, "n": len(diffs), "positive": sum(d > 0 for d in diffs), "verdict": verdict}


def margins(m: dict, runs_by_condition: dict[str, list[dict]]) -> dict:
    """Pool runs over each row and each column of the map and compute p_minus_s for each pool."""
    out = {"rows": {}, "cols": {}}
    for r in m["rows"]:
        pool = [run for k in m["cols"] if f"{r}|{k}" in m["cells"]
                for run in runs_by_condition.get(m["cells"][f"{r}|{k}"]["condition"], [])]
        out["rows"][r] = p_minus_s(pool)
    for k in m["cols"]:
        pool = [run for r in m["rows"] if f"{r}|{k}" in m["cells"]
                for run in runs_by_condition.get(m["cells"][f"{r}|{k}"]["condition"], [])]
        out["cols"][k] = p_minus_s(pool)
    return out


def cell_p_minus_s(cell: dict) -> float:
    p = cell.get("payoffs") or {}
    return p["P"] - p["S"] if isinstance(p.get("P"), (int, float)) and isinstance(p.get("S"), (int, float)) else math.nan


def fmt_margin(g: dict) -> str:
    return "no data" if g["n"] == 0 else f"P - S {g['mean']:+.2f} ± {g['ci']:.2f} ({g['n']} runs): {g['verdict']}"


def report(m: dict) -> str:
    lines = [f"Game-type map: rows = {m['rows_key']}, columns = {m['cols_key']}", ""]
    for r in m["rows"]:
        for k in m["cols"]:
            c = m["cells"].get(f"{r}|{k}")
            if c is None:
                continue
            p = c["payoffs"] or {}
            pay = " ".join(f"{x}={p[x]:.1f}" for x in ("R", "S", "T", "P") if isinstance(p.get(x), (int, float)))
            ne = c["attack_pure_nash"]
            lines.append(f"{axis_label(m['rows_key'], r)}, {axis_label(m['cols_key'], k)}  [{c['condition']}]")
            lines.append(f"   food-fight game: {c['game']}{' (borderline: deciding CIs overlap)' if c['ambiguous'] else ''}   {pay}"
                         f"   P - S {cell_p_minus_s(c):+.2f}")
            if ne is not None:
                lines.append(f"   attack game pure Nash: {', '.join(ne) if ne else 'none'}")
            lines.append(f"   P(hold) {c['p_hold']:.3f} ± {c['p_hold_ci']:.3f}   population {c['population']:.0f} ± {c['population_ci']:.0f}"
                         f"   density {c['density_per_1000x1000']:.1f} per 1000x1000")
        lines.append("")
    if "margins" in m:
        lines.append("Pooled over each row (all patch layouts at that food rate):")
        for r in m["rows"]:
            lines.append(f"   {axis_label(m['rows_key'], r):<22}{fmt_margin(m['margins']['rows'][r])}")
        lines.append("Pooled over each column (all food rates with that layout):")
        for k in m["cols"]:
            lines.append(f"   {axis_label(m['cols_key'], k):<22}{fmt_margin(m['margins']['cols'][k])}")
        lines.append("")
    games = {}
    for c in m["cells"].values():
        games.setdefault(c["game"], []).append(c["condition"])
    lines.append("Summary: " + "; ".join(f"{g}: {len(v)}/{len(m['cells'])} conditions" for g, v in sorted(games.items())))
    return "\n".join(lines)


def svg(m: dict) -> str:
    cell_w, cell_h, gap = 230, 118, 8
    left, top = 150, 108
    has_margins = "margins" in m
    right = 250 if has_margins else 20
    nr, nc = len(m["rows"]), len(m["cols"])
    games_used = [g for g in GAME_COLORS if any(c["game"] == g for c in m["cells"].values())]
    if any(c["game"] not in GAME_COLORS for c in m["cells"].values()):
        games_used.append("Other / no data")
    width = left + nc * (cell_w + gap) + right
    height = top + nr * (cell_h + gap) + (130 if has_margins else 80)
    out = [f"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}' viewBox='0 0 {width} {height}' {FONT}>",
           "<defs><pattern id='borderline' width='8' height='8' patternUnits='userSpaceOnUse' patternTransform='rotate(45)'>"
           "<line x1='0' y1='0' x2='0' y2='8' stroke='#9c9c9c' stroke-width='1.5' stroke-opacity='0.35'/></pattern></defs>",
           f"<rect width='{width}' height='{height}' fill='#ffffff'/>",
           f"<text x='20' y='30' font-size='17' font-weight='bold' fill='{TEXT}'>Which game do food fights become in each environment?</text>",
           f"<text x='20' y='52' font-size='12' fill='{TEXT_2}'>Food-fight game from the empirical payoff matrix (Dove = cooperate). "
           f"P - S decides it: P &gt; S prisoner's dilemma, P &lt; S Hawk-Dove.</text>",
           f"<text x='20' y='70' font-size='12' fill='{TEXT_2}'>Hatched = borderline (CIs of the deciding payoffs overlap). "
           f"Density = organisms per 1000 x 1000. Margins pool every run in that row or column (mean ± 95% CI).</text>"]
    for j, k in enumerate(m["cols"]):
        x = left + j * (cell_w + gap) + cell_w / 2
        out.append(f"<text x='{x}' y='{top - 10}' font-size='13' font-weight='bold' text-anchor='middle' fill='{TEXT}'>{escape(axis_label(m['cols_key'], k))}</text>")
    for i, r in enumerate(m["rows"]):
        y = top + i * (cell_h + gap)
        out.append(f"<text x='{left - 12}' y='{y + cell_h / 2 + 4}' font-size='13' font-weight='bold' text-anchor='end' fill='{TEXT}'>{escape(axis_label(m['rows_key'], r))}</text>")
        for j, k in enumerate(m["cols"]):
            x = left + j * (cell_w + gap)
            c = m["cells"].get(f"{r}|{k}")
            if c is None:
                continue
            color = GAME_COLORS.get(c["game"], OTHER_COLOR)
            tip = (f"{c['condition']}: {c['game']}{' (borderline)' if c['ambiguous'] else ''}; "
                   f"P(hold) {c['p_hold']:.3f}; population {c['population']:.0f}")
            out.append(f"<g><title>{escape(tip)}</title>")
            out.append(f"<rect x='{x}' y='{y}' width='{cell_w}' height='{cell_h}' rx='4' fill='#ffffff' stroke='#d6d6d6'/>")
            if c["ambiguous"]:
                out.append(f"<rect x='{x}' y='{y}' width='{cell_w}' height='{cell_h}' rx='4' fill='url(#borderline)'/>")
            out.append(f"<rect x='{x}' y='{y}' width='8' height='{cell_h}' rx='4' fill='{color}'/>")
            name = c["game"].split(" (")[0]
            tx = x + 20
            out.append(f"<text x='{tx}' y='{y + 26}' font-size='14' font-weight='bold' fill='{TEXT}'>{escape(name)}</text>")
            out.append(f"<text x='{tx}' y='{y + 44}' font-size='11' fill='{TEXT_2}'>{'borderline' if c['ambiguous'] else 'clear'}"
                       f"   P - S {round(cell_p_minus_s(c), 1) + 0.0:+.1f}</text>")  # + 0.0: no "-0.0"
            out.append(f"<text x='{tx}' y='{y + 66}' font-size='12' fill='{TEXT}'>P(hold) {c['p_hold']:.2f}</text>")
            out.append(f"<text x='{tx}' y='{y + 84}' font-size='12' fill='{TEXT}'>population {c['population']:.0f}  "
                       f"(density {c['density_per_1000x1000']:.0f})</text>")
            ne = c["attack_pure_nash"]
            if ne is not None:
                out.append(f"<text x='{tx}' y='{y + 102}' font-size='11' fill='{TEXT_2}'>attack NE: {escape(', '.join(ne) if ne else 'none')}</text>")
            out.append("</g>")
    if has_margins:
        def margin_text(g: dict) -> tuple[str, str]:
            if g["n"] == 0:
                return "no data", ""
            return f"P - S {g['mean']:+.2f} ± {g['ci']:.2f}", g["verdict"].split(" (")[0]
        for i, r in enumerate(m["rows"]):
            y = top + i * (cell_h + gap)
            a, b = margin_text(m["margins"]["rows"][r])
            mx = left + nc * (cell_w + gap) + 10
            out.append(f"<text x='{mx}' y='{y + cell_h / 2 - 4}' font-size='12' font-weight='bold' fill='{TEXT}'>{escape(a)}</text>")
            out.append(f"<text x='{mx}' y='{y + cell_h / 2 + 13}' font-size='11' fill='{TEXT_2}'>{escape(b)}</text>")
        out.append(f"<text x='{left + nc * (cell_w + gap) + 10}' y='{top - 10}' font-size='12' font-weight='bold' fill='{TEXT_2}'>all layouts pooled</text>")
        fy = top + nr * (cell_h + gap) + 14
        out.append(f"<text x='{left - 12}' y='{fy + 4}' font-size='12' font-weight='bold' text-anchor='end' fill='{TEXT_2}'>all rates pooled</text>")
        for j, k in enumerate(m["cols"]):
            a, b = margin_text(m["margins"]["cols"][k])
            x = left + j * (cell_w + gap) + 20
            out.append(f"<text x='{x}' y='{fy + 4}' font-size='12' font-weight='bold' fill='{TEXT}'>{escape(a)}</text>")
            out.append(f"<text x='{x}' y='{fy + 21}' font-size='11' fill='{TEXT_2}'>{escape(b)}</text>")
    ly = top + nr * (cell_h + gap) + (78 if has_margins else 30)
    lx = left
    for g in games_used:
        color = GAME_COLORS.get(g, OTHER_COLOR)
        out.append(f"<rect x='{lx}' y='{ly - 11}' width='14' height='14' rx='3' fill='{color}'/>")
        label = g.split(" (")[0] if g in GAME_COLORS else g
        out.append(f"<text x='{lx + 20}' y='{ly + 1}' font-size='12' fill='{TEXT}'>{escape(label)}</text>")
        lx += 30 + 7.5 * len(label)
    out.append("</svg>")
    return "\n".join(out)


def load(batch: Path, rows_key: str, cols_key: str) -> dict:
    manifest = json.loads((batch / "batch.json").read_text())
    egta_path = batch / "egta.json"
    if not egta_path.exists():
        sys.exit(f"No egta.json in {batch}: run analysis/egta.py on it first.")
    egta = json.loads(egta_path.read_text())
    with (batch / "condition_summary.csv").open(newline="", encoding="utf-8") as f:
        summary = {r["condition"]: r for r in csv.DictReader(f)}
    area = math.nan
    for c in manifest["conditions"]:
        resolved = next((batch / c["name"]).glob("seed_*/config.resolved.json"), None)
        if resolved is not None:
            world = json.loads(resolved.read_text())["world"]
            area = world["width"] * world["height"]
            break
    return build_map(manifest["conditions"], egta, summary, area, rows_key, cols_key)


def load_margins(batch: Path, m: dict, late: float) -> dict:
    """Load every run of every mapped condition (contest and life logs) and pool them per row and column."""
    runs_by_condition = {}
    for cell in m["cells"].values():
        dirs = sorted(p for p in (batch / cell["condition"]).glob("seed_*") if (p / "summary.json").exists())
        runs_by_condition[cell["condition"]] = [r for r in (egta.load_run(d, late) for d in dirs) if r is not None]
    return margins(m, runs_by_condition)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("batch", type=Path, help="batch folder with batch.json, egta.json and condition_summary.csv")
    parser.add_argument("--rows", default="food.spawnRate", help="sweep key for the rows (default food.spawnRate)")
    parser.add_argument("--cols", default="food.patchCount", help="sweep key for the columns (default food.patchCount)")
    parser.add_argument("--late", type=float, default=0.5, help="contests in the last fraction of each run (default 0.5, as egta.py)")
    parser.add_argument("--no-margins", action="store_true", help="skip the pooled row/column margins (they read every contest log)")
    args = parser.parse_args()

    m = load(args.batch, args.rows, args.cols)
    if not m["cells"]:
        sys.exit(f"No conditions in {args.batch} sweep both {args.rows} and {args.cols}.")
    if not args.no_margins:
        m["margins"] = load_margins(args.batch, m, args.late)
    print(report(m))
    (args.batch / "gamemap.json").write_text(json.dumps(m, indent=2, default=lambda _: None))
    (args.batch / "gamemap.svg").write_text(svg(m), encoding="utf-8")
    print(f"\nWrote {args.batch / 'gamemap.json'} and {args.batch / 'gamemap.svg'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
