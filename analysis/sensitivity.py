#!/usr/bin/env python3
"""One-at-a-time sensitivity analysis: do the headline conclusions survive changes to the model's parameters?

    python analysis/sensitivity.py results/final/S2_sensitivity_full --world full

Reads a batch made by run_experiments.py S1/S2/S3: a 'baseline' condition plus conditions that each change one
parameter (to half and double its default, by convention). Needs the batch's condition_summary.csv
(summarize_batch.py) and, depending on the world, egta.json (analysis/egta.py) or niche.json (analysis/niche.py).

For every perturbed condition it reports
- each outcome metric (mean over seeds), marked '*' when it differs from the baseline: the 95% CI of the
  difference, sqrt(ci_baseline^2 + ci^2), excludes 0;
- whether each headline conclusion still holds: 'holds' / 'fails' when the 95% CI is clearly on one side of the
  criterion, 'holds?' / 'fails?' when only the mean is (the CI crosses it).
Then, per conclusion, in how many perturbations it holds and where it breaks, and per metric which parameters
move it most (the 'swing': the larger change from baseline of the two values).

Writes <batch>/sensitivity.json and one tornado chart per key metric, <batch>/sensitivity_<metric>.svg.
Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import sys
from dataclasses import dataclass, field
from html import escape
from pathlib import Path
from typing import Callable

NAN = math.nan


# ----------------------------------------------------------------------------------------------- data

class Data:
    """Everything the analysis reads from one batch folder."""

    def __init__(self, batch: Path):
        self.batch = batch
        manifest = json.loads((batch / "batch.json").read_text())
        self.conditions: list[dict] = manifest["conditions"]
        self.seeds = len(manifest["seeds"])
        self.summary = self._read_summary(batch / "condition_summary.csv")
        self.niche = self._read_json(batch / "niche.json")
        self.egta = self._read_json(batch / "egta.json")

    @staticmethod
    def _read_summary(path: Path) -> dict[str, dict]:
        if not path.exists():
            sys.exit(f"{path} not found: run experiments/scripts/summarize_batch.py on the batch first.")
        with path.open(newline="", encoding="utf-8") as f:
            return {r["condition"]: r for r in csv.DictReader(f)}

    @staticmethod
    def _read_json(path: Path) -> dict:
        return json.loads(path.read_text()) if path.exists() else {}

    def baseline_config(self, condition: str) -> dict:
        """The resolved config of the condition's first finished run (holds the true default of every key)."""
        for seed_dir in sorted((self.batch / condition).glob("seed_*")):
            resolved = seed_dir / "config.resolved.json"
            if resolved.exists():
                return json.loads(resolved.read_text())
        return {}


def lookup(config: dict, dotted: str) -> float:
    """config['food']['value'] for 'food.value', matching keys case-insensitively."""
    node: object = config
    for part in dotted.split("."):
        if not isinstance(node, dict):
            return NAN
        match = next((k for k in node if k.lower() == part.lower()), None)
        if match is None:
            return NAN
        node = node[match]
    if isinstance(node, bool) or not isinstance(node, (int, float, str)):
        return NAN  # a section, a list, a flag or null: not a numeric parameter
    try:
        return float(node)
    except ValueError:
        return NAN


def num(text) -> float:
    try:
        return float(text)
    except (TypeError, ValueError):
        return NAN


def from_summary(column: str) -> Callable[[Data, str], tuple[float, float]]:
    def get(data: Data, cond: str) -> tuple[float, float]:
        row = data.summary.get(cond, {})
        return num(row.get(column)), num(row.get(f"{column}_ci"))
    return get


def from_niche(key: str) -> Callable[[Data, str], tuple[float, float]]:
    def get(data: Data, cond: str) -> tuple[float, float]:
        value = data.niche.get(cond, {}).get(key)
        if not value:
            return NAN, NAN
        m, ci = value[0], value[1]
        return (NAN if m is None else m), (NAN if ci is None else ci)
    return get


# ----------------------------------------------------------------------------------------------- worlds

@dataclass
class Metric:
    key: str
    label: str
    digits: int
    get: Callable[[Data, str], tuple[float, float]]
    threshold: float | None = None  # drawn as a dashed line on the tornado chart


@dataclass
class Check:
    key: str
    text: str
    test: Callable[[Data, str], tuple[str, str]]  # -> (status, detail)


def above(get, limit: float, digits: int = 3):
    """Holds when the metric is above `limit`; confident when its whole 95% CI is."""
    def test(data: Data, cond: str) -> tuple[str, str]:
        m, ci = get(data, cond)
        if math.isnan(m):
            return "n/a", "no data"
        ci = 0.0 if math.isnan(ci) else ci
        ok = m > limit
        confident = (m - ci > limit) if ok else (m + ci < limit)
        return ("holds" if ok else "fails") + ("" if confident else "?"), f"{m:.{digits}f} +/- {ci:.{digits}f}"
    return test


def below(get, limit: float, digits: int = 3):
    def test(data: Data, cond: str) -> tuple[str, str]:
        m, ci = get(data, cond)
        if math.isnan(m):
            return "n/a", "no data"
        ci = 0.0 if math.isnan(ci) else ci
        ok = m < limit
        confident = (m + ci < limit) if ok else (m - ci > limit)
        return ("holds" if ok else "fails") + ("" if confident else "?"), f"{m:.{digits}f} +/- {ci:.{digits}f}"
    return test


def game_is(prefix: str):
    """Holds when EGTA classifies the Hawk/Dove sub-game as `prefix`; 'holds?' when its CIs make it ambiguous."""
    def test(data: Data, cond: str) -> tuple[str, str]:
        hd = data.egta.get(cond, {}).get("hawk_dove")
        if not hd:
            return "n/a", "no Hawk/Dove sub-game (too few contests of some type pair)"
        ok = hd["game"].startswith(prefix)
        detail = f"{hd['game']} (R={hd['R']:.1f} S={hd['S']:.1f} T={hd['T']:.1f} P={hd['P']:.1f})"
        return ("holds" if ok else "fails") + ("?" if hd.get("ambiguous") else ""), detail
    return test


SIZE = from_summary("late_mean_size")
CORR = from_niche("corr_size_aggression")
CARNIVORES = from_niche("carnivores")
DIET = from_niche("diet_mean")

WORLDS: dict[str, dict] = {
    "physical": {
        "title": "S1: physical food fights only (no predation, no body size)",
        "metrics": [
            Metric("population", "population", 0, from_summary("late_population")),
            Metric("p_hold", "P(hold)", 3, from_summary("late_mean_fight_tendency"), 0.5),
            Metric("speed", "speed", 2, from_summary("late_mean_speed")),
            Metric("sensing", "sensing", 1, from_summary("late_mean_sensing")),
            Metric("fight_deaths", "food-fight death share", 3, from_summary("share_foodFightDeaths")),
        ],
        "checks": [Check("prisoners_dilemma", "Physical food fights are a prisoner's dilemma (EGTA)",
                         game_is("Prisoner"))],
        "tornado": ["p_hold"],
    },
    "full": {
        "title": "S2: full model (physical fights, predation, body size)",
        "metrics": [
            Metric("population", "population", 0, from_summary("late_population")),
            Metric("p_hold", "P(hold)", 3, from_summary("late_mean_fight_tendency")),
            Metric("aggression", "aggression", 3, from_summary("late_mean_aggression")),
            Metric("size", "body size", 3, SIZE, 1.0),
            Metric("corr", "size~aggression corr", 2, CORR, 0.0),
            Metric("predated", "predation death share", 3, from_summary("share_predatedDeaths")),
        ],
        "checks": [
            # E3: without predation size shrinks (0.88), with it size grows; this checks the 'grows' half.
            Check("bigger_bodies", "With predation, bodies grow (mean size > 1, the founders' size)", above(SIZE, 1.0)),
            Check("hunters_are_big", "Hunters are the larger organisms (size~aggression correlation > 0)",
                  above(CORR, 0.0, 2)),
        ],
        "tornado": ["size", "corr"],
    },
    "diet": {
        "title": "S3: diet world (energy-conserving kills, generalist founders)",
        "metrics": [
            Metric("population", "population", 0, from_summary("late_population")),
            Metric("diet", "mean diet", 3, DIET, 0.2),
            Metric("carnivores", "carnivore share", 3, CARNIVORES, 0.05),
            Metric("aggression", "aggression", 3, from_summary("late_mean_aggression")),
            Metric("size", "body size", 3, SIZE),
        ],
        "checks": [
            Check("no_carnivores", "No carnivore niche (carnivores, diet > 0.8, under 5%)", below(CARNIVORES, 0.05)),
            Check("herbivory", "Populations stay herbivorous (mean diet < 0.2)", below(DIET, 0.2)),
        ],
        "tornado": ["diet", "carnivores"],
    },
}


# ----------------------------------------------------------------------------------------------- analysis

@dataclass
class Row:
    condition: str
    param: str | None  # None for the baseline
    value: float = NAN
    default: float = NAN
    metrics: dict[str, tuple[float, float]] = field(default_factory=dict)
    checks: dict[str, tuple[str, str]] = field(default_factory=dict)
    runs: int = 0
    extinct: int = 0

    @property
    def label(self) -> str:
        if self.param is None:
            return "baseline"
        if math.isnan(self.default) or self.default == 0:
            return f"{self.param} = {self.value:g}"
        return f"{self.param} = {self.value:g} (x{self.value / self.default:.3g})"


def build_rows(data: Data, world: dict) -> tuple[Row, list[Row]]:
    base_cond = next((c for c in data.conditions if not c["sets"]), None)
    if base_cond is None:
        sys.exit("No baseline condition (a condition with no overrides) in batch.json.")
    defaults = data.baseline_config(base_cond["name"])

    def make(cond: dict) -> Row:
        sets = cond["sets"]
        if len(sets) > 1:
            print(f"Note: {cond['name']} changes {len(sets)} parameters; reported under the first.")
        param, value = (next(iter(sets.items())) if sets else (None, NAN))
        row = Row(cond["name"], param, num(value), lookup(defaults, param) if param else NAN)
        summary = data.summary.get(cond["name"], {})
        row.runs, row.extinct = int(num(summary.get("runs")) or 0), int(num(summary.get("extinct")) or 0)
        row.metrics = {m.key: m.get(data, cond["name"]) for m in world["metrics"]}
        row.checks = {c.key: c.test(data, cond["name"]) for c in world["checks"]}
        return row

    baseline = make(base_cond)
    rows = [make(c) for c in data.conditions if c["sets"]]
    rows = [r for r in rows if r.condition in data.summary]  # conditions with no finished runs are skipped
    return baseline, rows


def difference(base: tuple[float, float], other: tuple[float, float]) -> tuple[float, bool]:
    """Change from baseline and whether its 95% CI excludes 0."""
    (m0, c0), (m1, c1) = base, other
    if math.isnan(m0) or math.isnan(m1):
        return NAN, False
    c0, c1 = (0.0 if math.isnan(c0) else c0), (0.0 if math.isnan(c1) else c1)
    d = m1 - m0
    return d, abs(d) > math.sqrt(c0 ** 2 + c1 ** 2)


def swings(baseline: Row, rows: list[Row], metric: str) -> list[tuple[str, float, Row | None, Row | None]]:
    """Per parameter: largest |change| from baseline over its values, and its low and high rows. Biggest first."""
    by_param: dict[str, list[Row]] = {}
    for r in rows:
        if r.param is not None:  # the baseline has no parameter and is never in `rows`
            by_param.setdefault(r.param, []).append(r)
    out = []
    for param, group in by_param.items():
        group.sort(key=lambda r: r.value)
        changes = [abs(difference(baseline.metrics[metric], r.metrics[metric])[0]) for r in group]
        changes = [c for c in changes if not math.isnan(c)]
        out.append((param, max(changes) if changes else NAN, group[0], group[-1] if len(group) > 1 else None))
    out.sort(key=lambda t: -1 if math.isnan(t[1]) else t[1], reverse=True)
    return out


# ----------------------------------------------------------------------------------------------- report

def fmt(m: float, digits: int) -> str:
    return "-" if math.isnan(m) else f"{m:.{digits}f}"


def report(world: dict, data: Data, baseline: Row, rows: list[Row]) -> dict:
    metrics, checks = world["metrics"], world["checks"]
    print(f"== {world['title']}")
    print(f"   {data.seeds} seeds per condition, one parameter changed at a time; '*' = differs from baseline "
          f"(95% CI of the difference excludes 0)\n")

    print("   Baseline:")
    for m in metrics:
        mean, ci = baseline.metrics[m.key]
        print(f"     {m.label:<24}{fmt(mean, m.digits)} +/- {fmt(ci, m.digits)}")
    for c in checks:
        status, detail = baseline.checks[c.key]
        print(f"     [{status:<6}] {c.text}: {detail}")
    print()

    label_w = max([len(r.label) for r in rows] + [8]) + 2
    col_w = [max(len(m.label), 8) + 2 for m in metrics]
    header = "   " + "parameter".ljust(label_w) + "".join(m.label.rjust(w) for m, w in zip(metrics, col_w))
    header += "   " + "  ".join(c.key for c in checks)
    print(header)
    print("   " + "-" * (len(header) - 3))
    for r in [baseline] + rows:
        line = "   " + r.label.ljust(label_w)
        for m, w in zip(metrics, col_w):
            mean = r.metrics[m.key][0]
            star = "*" if r is not baseline and difference(baseline.metrics[m.key], r.metrics[m.key])[1] else " "
            line += (fmt(mean, m.digits) + star).rjust(w)
        line += "   " + "  ".join(r.checks[c.key][0].ljust(len(c.key)) for c in checks)
        if r.extinct:
            line += f"   ({r.extinct}/{r.runs} runs extinct)"
        print(line)
    print()

    robustness = {}
    print("   Robustness of the headline conclusions:")
    for c in checks:
        statuses = {r.label: r.checks[c.key][0] for r in rows}
        holds = [k for k, s in statuses.items() if s == "holds"]
        weak = [k for k, s in statuses.items() if s == "holds?"]
        fails = [k for k, s in statuses.items() if s.startswith("fails")]
        missing = [k for k, s in statuses.items() if s == "n/a"]
        robustness[c.key] = {"text": c.text, "baseline": baseline.checks[c.key][0], "holds": holds,
                             "holds_weakly": weak, "fails": fails, "no_data": missing}
        print(f"     {c.text}")
        print(f"       baseline: {baseline.checks[c.key][0]} ({baseline.checks[c.key][1]})")
        print(f"       holds in {len(holds)}/{len(rows)} perturbations, weakly (CI crosses the line) in {len(weak)}, "
              f"fails in {len(fails)}" + (f", no data in {len(missing)}" if missing else ""))
        for k in fails:
            r = next(r for r in rows if r.label == k)
            print(f"         fails: {k}: {r.checks[c.key][0]}, {r.checks[c.key][1]}")
        for k in weak:
            r = next(r for r in rows if r.label == k)
            print(f"         weak:  {k}: {r.checks[c.key][1]}")
    print()

    influence = {}
    print("   Most influential parameters (largest change from baseline over the two values):")
    for m in metrics:
        ranked = [(p, s) for p, s, _, _ in swings(baseline, rows, m.key) if not math.isnan(s)]
        influence[m.key] = ranked
        top = ", ".join(f"{p} {s:.{m.digits}f}" for p, s in ranked[:3])
        print(f"     {m.label:<24}{top or '-'}")
    print()

    def row_json(r: Row) -> dict:
        out = {"condition": r.condition, "param": r.param, "value": r.value, "default": r.default,
               "runs": r.runs, "extinct": r.extinct, "metrics": {}, "checks": {}}
        for m in metrics:
            mean, ci = r.metrics[m.key]
            d, sig = difference(baseline.metrics[m.key], r.metrics[m.key])
            out["metrics"][m.key] = {"mean": mean, "ci": ci, "change": d, "significant": sig}
        out["checks"] = {c.key: {"status": r.checks[c.key][0], "detail": r.checks[c.key][1]} for c in checks}
        return out

    return {"world": world["title"], "seeds": data.seeds, "baseline": row_json(baseline),
            "perturbations": [row_json(r) for r in rows], "robustness": robustness, "influence": influence}


# ----------------------------------------------------------------------------------------------- tornado chart

LOW_COLOR, HIGH_COLOR, FAIL_COLOR = "#2f6db5", "#d9622b", "#b5452f"
FONT = "font-family='Helvetica, Arial, sans-serif'"


def tornado(world: dict, metric: Metric, baseline: Row, rows: list[Row], failing: set[str], path: Path) -> None:
    """One bar per parameter from the baseline to the outcome at the lower (blue) and higher (orange) value,
    with 95% CI whiskers; parameters sorted by how much they move the metric; red labels where a headline
    conclusion fails."""
    ranked = swings(baseline, rows, metric.key)
    base_m, base_ci = baseline.metrics[metric.key]
    if math.isnan(base_m):
        return

    values = [base_m - (base_ci or 0), base_m + (base_ci or 0)]
    for _, _, lo, hi in ranked:
        for r in (lo, hi):
            if r is not None and not math.isnan(r.metrics[metric.key][0]):
                m, ci = r.metrics[metric.key]
                ci = 0.0 if math.isnan(ci) else ci
                values += [m - ci, m + ci]
    if metric.threshold is not None:
        values.append(metric.threshold)
    lo_v, hi_v = min(values), max(values)
    pad = (hi_v - lo_v) * 0.06 or 0.05
    lo_v, hi_v = lo_v - pad, hi_v + pad

    left, right, top, row_h = 250, 40, 78, 30
    width = 820
    plot_w = width - left - right
    height = top + row_h * len(ranked) + 50

    def x(v: float) -> float:
        return left + (v - lo_v) / (hi_v - lo_v) * plot_w

    s = [f"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}' viewBox='0 0 {width} {height}' {FONT}>",
         f"<rect width='{width}' height='{height}' fill='white'/>",
         f"<text x='16' y='26' font-size='17' font-weight='bold'>{escape(world['title'])}</text>",
         f"<text x='16' y='47' font-size='13' fill='#444'>Sensitivity of {escape(metric.label)}: one parameter at a time, "
         f"mean over seeds with 95% CI</text>",
         f"<rect x='{left}' y='56' width='12' height='10' fill='{LOW_COLOR}'/>"
         f"<text x='{left + 16}' y='65' font-size='12'>lower value</text>",
         f"<rect x='{left + 100}' y='56' width='12' height='10' fill='{HIGH_COLOR}'/>"
         f"<text x='{left + 116}' y='65' font-size='12'>higher value</text>",
         f"<text x='{left + 210}' y='65' font-size='12' fill='{FAIL_COLOR}'>red label = a headline conclusion fails</text>"]

    # Baseline band and line, threshold, axis.
    plot_bottom = top + row_h * len(ranked)
    if base_ci and not math.isnan(base_ci):
        s.append(f"<rect x='{x(base_m - base_ci):.1f}' y='{top - 6}' width='{x(base_m + base_ci) - x(base_m - base_ci):.1f}' "
                 f"height='{plot_bottom - top + 6}' fill='#000' fill-opacity='0.07'/>")
    s.append(f"<line x1='{x(base_m):.1f}' y1='{top - 6}' x2='{x(base_m):.1f}' y2='{plot_bottom}' stroke='#222' stroke-width='1.5'/>")
    if metric.threshold is not None:
        s.append(f"<line x1='{x(metric.threshold):.1f}' y1='{top - 6}' x2='{x(metric.threshold):.1f}' y2='{plot_bottom}' "
                 f"stroke='{FAIL_COLOR}' stroke-width='1.2' stroke-dasharray='5,4'/>")
    s.append(f"<line x1='{left}' y1='{plot_bottom}' x2='{left + plot_w}' y2='{plot_bottom}' stroke='#888'/>")
    for i in range(6):
        v = lo_v + (hi_v - lo_v) * i / 5
        s.append(f"<line x1='{x(v):.1f}' y1='{plot_bottom}' x2='{x(v):.1f}' y2='{plot_bottom + 4}' stroke='#888'/>"
                 f"<text x='{x(v):.1f}' y='{plot_bottom + 17}' font-size='11' text-anchor='middle' fill='#444'>"
                 f"{v:.{max(metric.digits, 1)}f}</text>")
    s.append(f"<text x='{x(base_m):.1f}' y='{plot_bottom + 34}' font-size='11' text-anchor='middle'>"
             f"baseline {base_m:.{metric.digits}f}</text>")

    for i, (param, _, lo, hi) in enumerate(ranked):
        cy = top + row_h * i + row_h / 2
        red = param in failing
        s.append(f"<text x='{left - 10}' y='{cy + 4:.1f}' font-size='12' text-anchor='end' "
                 f"fill='{FAIL_COLOR if red else '#222'}'>{escape(param)}</text>")
        for r, color, dy in ((lo, LOW_COLOR, -5), (hi, HIGH_COLOR, 5)):
            if r is None:
                continue
            m, ci = r.metrics[metric.key]
            if math.isnan(m):
                s.append(f"<text x='{x(base_m) + 6:.1f}' y='{cy + dy + 4:.1f}' font-size='10' fill='{color}'>"
                         f"{r.value:g}: no data{' (extinct)' if r.extinct else ''}</text>")
                continue
            x0, x1 = sorted((x(base_m), x(m)))
            s.append(f"<rect x='{x0:.1f}' y='{cy + dy - 4:.1f}' width='{max(x1 - x0, 1):.1f}' height='8' fill='{color}'/>")
            if not math.isnan(ci) and ci > 0:
                s.append(f"<line x1='{x(m - ci):.1f}' y1='{cy + dy:.1f}' x2='{x(m + ci):.1f}' y2='{cy + dy:.1f}' "
                         f"stroke='#222' stroke-width='1'/>")
            anchor, tx = ("start", x(max(m, base_m) + (ci if not math.isnan(ci) else 0)) + 4) if m >= base_m \
                else ("end", x(min(m, base_m) - (ci if not math.isnan(ci) else 0)) - 4)
            s.append(f"<text x='{tx:.1f}' y='{cy + dy + 3.5:.1f}' font-size='9.5' text-anchor='{anchor}' fill='{color}'>"
                     f"{r.value:g}</text>")
    s.append("</svg>")
    path.write_text("\n".join(s), encoding="utf-8")


# ----------------------------------------------------------------------------------------------- main

def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("batch", type=Path, help="a sensitivity batch folder (run_experiments.py S1, S2 or S3)")
    parser.add_argument("--world", choices=list(WORLDS), required=True, help="which headline conclusions to test")
    args = parser.parse_args()

    if not (args.batch / "batch.json").exists():
        sys.exit(f"No batch.json in {args.batch}")
    world = WORLDS[args.world]
    data = Data(args.batch)
    baseline, rows = build_rows(data, world)
    if not rows:
        sys.exit("No perturbed conditions with finished runs.")

    result = report(world, data, baseline, rows)
    out = args.batch / "sensitivity.json"
    out.write_text(json.dumps(result, indent=2, default=lambda _: None))
    print(f"Wrote {out}")

    failing = {r.param for r in rows
               if r.param is not None and any(r.checks[c.key][0].startswith("fails") for c in world["checks"])}
    for key in world["tornado"]:
        metric = next(m for m in world["metrics"] if m.key == key)
        svg = args.batch / f"sensitivity_{key}.svg"
        tornado(world, metric, baseline, rows, failing, svg)
        print(f"Wrote {svg}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
