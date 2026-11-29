#!/usr/bin/env python3
"""Empirical game-theoretic analysis (EGTA) of simulation runs.

    python analysis/egta.py results/<batch or run> [--late 0.5] [--min-n 5] [--json out.json]

Answers "which game are the organisms actually playing?" from the logs, without assuming a payoff table.
Needs runs made with the contest log on (--contest-log) and the life log on (births.csv, default).

Method
1. Strategy types. Every organism is typed from its genome (births.csv), using theory-defined types:
   - physical contests: P(hold) as owner and as intruder at the start of an even fight (both organisms at half
     the reproduction threshold), each compared with 0.5:
       Hawk       holds in both roles          Dove        leaves in both roles
       Bourgeois  holds only as owner          AntiBourg   holds only as intruder
   - matrix contests: Hawk if the hawkishness gene >= 0.5, else Dove.
   - attacks: attacker "Press" / "Quit" from P(fight) as attacker; defender "FightBack" / "Flee" from P(fight)
     as defender (same even-fight inputs).
2. Payoffs. Each contest in the late part of a run gives one observation per participant: (own type, opponent
   type, own payoff), where payoff is the logged energy change over the contest (minus its start energy if it
   died). Roles are averaged, as in Maynard Smith's treatment of the Bourgeois strategy. The death probability
   is tabulated the same way.
3. Matrix. Each run gives a mean payoff per (type, type) cell; cells are then averaged over runs (seeds) with a
   95% CI. A cell needs at least --min-n observations in a run to count for that run.
4. Game. The Hawk/Dove 2x2 sub-game is classified by payoff ordering (Dove = cooperate):
   R = D vs D, S = D vs H, T = H vs D, P = H vs H. Hawk-Dove/snowdrift: T>R>S>P; prisoner's dilemma: T>R>P>S;
   stag hunt: R>T>=P>S; harmony: R>T and S>P; deadlock: T>R and P>S and P>=R. An ordering is flagged ambiguous
   when the CIs of two payoffs that decide it overlap. For a Hawk-Dove game the mixed equilibrium hawk share is
   (T-R)/((T-R)+(S-P)).
5. Full game. On the full type matrix: which pure strategies are ESS, and where the replicator dynamics end up
   (from an even start), compared with the type frequencies actually observed in the late population.
6. Attacks. Attacker type x defender type bimatrix of mean payoffs and death rates, with its pure Nash equilibria.

Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import gzip
import json
import math
import statistics as st
import sys
from collections import defaultdict
from pathlib import Path

PHYSICAL_TYPES = ["Hawk", "Dove", "Bourgeois", "AntiBourg"]
MATRIX_TYPES = ["Hawk", "Dove"]
ATTACKER_TYPES = ["Press", "Quit"]
DEFENDER_TYPES = ["FightBack", "Flee"]


def find_log(run: Path, name: str) -> Path | None:
    """A run's log, plain (x.csv) or gzip-compressed by run_batch.py (x.csv.gz)."""
    for candidate in (run / name, run / (name + ".gz")):
        if candidate.exists():
            return candidate
    return None


def open_log(path: Path):
    """Open a plain or .gz CSV log as text."""
    if path.suffix == ".gz":
        return gzip.open(path, "rt", newline="", encoding="utf-8")
    return path.open(newline="", encoding="utf-8")


# ----------------------------------------------------------------------------- typing

def sigmoid(x: float) -> float:
    return 1 / (1 + math.exp(-x)) if x > -700 else 0.0


def even_fight_probability(bias: float, own: float, opp: float, role_weight: float, role: int) -> float:
    """P(hold/fight) at the start of a fight between two organisms at half the reproduction threshold.
    Energies enter the rule divided by the threshold, so both energy inputs are 0.5; t = 0."""
    return sigmoid(bias + 0.5 * own + 0.5 * opp + role_weight * role)


def physical_type(g: dict) -> str:
    owner = even_fight_probability(g["h_bias"], g["h_own_energy"], g["h_opp_energy"], g["h_owner"], +1) >= 0.5
    intruder = even_fight_probability(g["h_bias"], g["h_own_energy"], g["h_opp_energy"], g["h_owner"], -1) >= 0.5
    if owner and intruder:
        return "Hawk"
    if not owner and not intruder:
        return "Dove"
    return "Bourgeois" if owner else "AntiBourg"


def matrix_type(g: dict) -> str:
    return "Hawk" if g["hawkishness"] >= 0.5 else "Dove"


def attacker_type(g: dict) -> str:
    p = even_fight_probability(g["c_bias"], g["c_own_energy"], g["c_opp_energy"], g["c_attacker"], +1)
    return "Press" if p >= 0.5 else "Quit"


def defender_type(g: dict) -> str:
    p = even_fight_probability(g["c_bias"], g["c_own_energy"], g["c_opp_energy"], g["c_attacker"], -1)
    return "FightBack" if p >= 0.5 else "Flee"


# ----------------------------------------------------------------------------- statistics

def mean_ci(values: list[float]) -> tuple[float, float, int]:
    values = [v for v in values if not math.isnan(v)]
    if not values:
        return math.nan, math.nan, 0
    if len(values) == 1:
        return values[0], math.nan, 1
    return st.mean(values), 1.96 * st.stdev(values) / math.sqrt(len(values)), len(values)


def fmt(m: float, ci: float, digits: int = 1) -> str:
    if math.isnan(m):
        return "-"
    return f"{m:.{digits}f}" if math.isnan(ci) else f"{m:.{digits}f}±{ci:.{digits}f}"


# ----------------------------------------------------------------------------- one run

def load_run(run: Path, late: float) -> dict | None:
    """Per-run cell observations for the late part of the run."""
    contests_path, births_path = find_log(run, "contests.csv"), find_log(run, "births.csv")
    if contests_path is None or births_path is None:
        return None

    config = json.loads((run / "config.resolved.json").read_text())
    summary = json.loads((run / "summary.json").read_text())
    physical = config["contest"]["mode"].lower() == "physical"
    cutoff = summary["ticksRun"] * (1 - late)

    genomes: dict[int, dict] = {}
    with open_log(births_path) as f:
        for row in csv.DictReader(f):
            genomes[int(row["id"])] = {k: float(v) for k, v in row.items() if k not in ("tick", "id", "parent_id", "generation")}

    type_of = physical_type if physical else matrix_type
    contest_kind = "fight" if physical else "food"

    # cell -> list of (payoff, died)
    food: dict[tuple[str, str], list[tuple[float, bool]]] = defaultdict(list)
    attack: dict[tuple[str, str], list[tuple[float, float, bool, bool]]] = defaultdict(list)
    with open_log(contests_path) as f:
        for row in csv.DictReader(f):
            if int(row["tick"]) < cutoff:
                continue
            ga, gb = genomes.get(int(row["a_id"])), genomes.get(int(row["b_id"]))
            if ga is None or gb is None:
                continue
            a_pay, b_pay = float(row["a_payoff"]), float(row["b_payoff"])
            a_died, b_died = row["a_died"] == "1", row["b_died"] == "1"
            if row["kind"] == contest_kind:
                ta, tb = type_of(ga), type_of(gb)
                food[(ta, tb)].append((a_pay, a_died))
                food[(tb, ta)].append((b_pay, b_died))
            elif row["kind"] == "attack":
                attack[(attacker_type(ga), defender_type(gb))].append((a_pay, b_pay, a_died, b_died))

    # Type frequencies of the living population in the late part of the run (organisms.csv snapshots).
    freq: dict[str, float] = defaultdict(float)
    snapshots = find_log(run, "organisms.csv")
    if snapshots is not None:
        with open_log(snapshots) as f:
            rows = [r for r in csv.DictReader(f) if int(r["tick"]) >= cutoff]
        for r in rows:
            g = genomes.get(int(r["id"]))
            if g is not None:
                freq[type_of(g)] += 1
        total = sum(freq.values())
        freq = {k: v / total for k, v in freq.items()} if total else {}

    return {"physical": physical, "food": food, "attack": attack, "freq": freq, "config": config}


# ----------------------------------------------------------------------------- game analysis

def classify_2x2(R, S, T, P, ci: dict) -> tuple[str, bool]:
    """Name of the symmetric 2x2 game with Dove = cooperate; second value is True if CIs make it ambiguous."""
    def gt(a: str, b: str) -> bool:
        return vals[a] > vals[b]

    def close(a: str, b: str) -> bool:
        ca, cb = ci.get(a, math.nan), ci.get(b, math.nan)
        if math.isnan(ca) or math.isnan(cb):
            return False
        return abs(vals[a] - vals[b]) < ca + cb

    vals = {"R": R, "S": S, "T": T, "P": P}
    if gt("T", "R") and gt("R", "S") and gt("S", "P"):
        name, deciding = "Hawk-Dove (snowdrift/chicken)", [("T", "R"), ("S", "P")]
    elif gt("T", "R") and gt("R", "P") and gt("P", "S"):
        name, deciding = "Prisoner's dilemma", [("T", "R"), ("P", "S"), ("R", "P")]
    elif gt("R", "T") and vals["T"] >= vals["P"] and gt("P", "S"):
        name, deciding = "Stag hunt", [("R", "T"), ("P", "S")]
    elif gt("R", "T") and gt("S", "P"):
        name, deciding = "Harmony (doves dominate)", [("R", "T"), ("S", "P")]
    elif gt("T", "R") and gt("P", "S") and vals["P"] >= vals["R"]:
        name, deciding = "Deadlock (hawks dominate)", [("T", "R"), ("P", "S"), ("P", "R")]
    else:
        order = " > ".join(sorted(vals, key=vals.get, reverse=True))
        name, deciding = f"Other ({order})", []
    return name, any(close(a, b) for a, b in deciding)


def replicator(matrix: list[list[float]], start: list[float], steps: int = 200_000, dt: float = 0.01) -> list[float]:
    """Continuous replicator dynamics x_i' = x_i (f_i - f_bar), Euler-integrated to (near) convergence."""
    x = start[:]
    n = len(x)
    for _ in range(steps):
        f = [sum(matrix[i][j] * x[j] for j in range(n)) for i in range(n)]
        fbar = sum(x[i] * f[i] for i in range(n))
        new = [max(0.0, x[i] + dt * x[i] * (f[i] - fbar)) for i in range(n)]
        total = sum(new)
        new = [v / total for v in new]
        if max(abs(a - b) for a, b in zip(new, x)) < 1e-10:
            return new
        x = new
    return x


def pure_ess(matrix: list[list[float]], names: list[str]) -> list[str]:
    """Pure strategies that are ESS: E(i,i) > E(j,i), or equal and E(i,j) > E(j,j), for every j != i."""
    out = []
    for i in range(len(names)):
        ok = True
        for j in range(len(names)):
            if j == i:
                continue
            if matrix[i][i] < matrix[j][i] or (matrix[i][i] == matrix[j][i] and matrix[i][j] <= matrix[j][j]):
                ok = False
                break
        if ok:
            out.append(names[i])
    return out


def analyse(runs: list[dict], min_n: int) -> dict:
    physical = runs[0]["physical"]
    types = PHYSICAL_TYPES if physical else MATRIX_TYPES

    # Per-run cell means, then mean +/- CI over runs.
    payoff, death, counts = {}, {}, {}
    for a in types:
        for b in types:
            run_pay, run_death, total = [], [], 0
            for r in runs:
                obs = r["food"].get((a, b), [])
                total += len(obs)
                if len(obs) >= min_n:
                    run_pay.append(st.mean(p for p, _ in obs))
                    run_death.append(sum(1 for _, d in obs if d) / len(obs))
            payoff[(a, b)] = mean_ci(run_pay)
            death[(a, b)] = mean_ci(run_death)
            counts[(a, b)] = total

    result = {"mode": "physical" if physical else "matrix", "runs": len(runs), "types": types,
              "payoff": {f"{a}|{b}": payoff[(a, b)][:2] for a in types for b in types},
              "death": {f"{a}|{b}": death[(a, b)][:2] for a in types for b in types},
              "n": {f"{a}|{b}": counts[(a, b)] for a in types for b in types}}

    # Observed type frequencies (mean over runs).
    observed = {t: st.mean(r["freq"].get(t, 0.0) for r in runs) for t in types}
    result["observed_frequency"] = observed

    # Hawk/Dove 2x2 sub-game.
    R, S, T, P = (payoff[("Dove", "Dove")], payoff[("Dove", "Hawk")], payoff[("Hawk", "Dove")], payoff[("Hawk", "Hawk")])
    if not any(math.isnan(v[0]) for v in (R, S, T, P)):
        name, ambiguous = classify_2x2(R[0], S[0], T[0], P[0], {"R": R[1], "S": S[1], "T": T[1], "P": P[1]})
        sub = {"R": R[0], "S": S[0], "T": T[0], "P": P[0], "game": name, "ambiguous": ambiguous}
        if T[0] > R[0] and S[0] > P[0]:
            sub["mixed_equilibrium_hawk_share"] = (T[0] - R[0]) / ((T[0] - R[0]) + (S[0] - P[0]))
        hd = observed.get("Hawk", 0) + observed.get("Dove", 0)
        sub["observed_hawk_share_among_hawks_and_doves"] = observed.get("Hawk", 0) / hd if hd else math.nan
        result["hawk_dove"] = sub

    # Full game over types with every cell estimated.
    usable = [t for t in types if all(not math.isnan(payoff[(t, u)][0]) and not math.isnan(payoff[(u, t)][0]) for u in types)]
    if len(usable) < len(types):
        # Drop types until the remaining matrix is complete (rare types first).
        usable = [t for t in sorted(types, key=lambda t: -observed.get(t, 0))]
        while usable and not all(not math.isnan(payoff[(a, b)][0]) for a in usable for b in usable):
            usable.pop()
    if len(usable) >= 2:
        m = [[payoff[(a, b)][0] for b in usable] for a in usable]
        result["full_game"] = {
            "types": usable,
            "pure_ess": pure_ess(m, usable),
            "replicator_from_even_start": dict(zip(usable, replicator(m, [1 / len(usable)] * len(usable)))),
        }

    # Attacks (asymmetric bimatrix).
    attack = {}
    for a in ATTACKER_TYPES:
        for d in DEFENDER_TYPES:
            pa, pd, da, dd, total = [], [], [], [], 0
            for r in runs:
                obs = r["attack"].get((a, d), [])
                total += len(obs)
                if len(obs) >= min_n:
                    pa.append(st.mean(o[0] for o in obs))
                    pd.append(st.mean(o[1] for o in obs))
                    da.append(sum(1 for o in obs if o[2]) / len(obs))
                    dd.append(sum(1 for o in obs if o[3]) / len(obs))
            if total:
                attack[f"{a}|{d}"] = {"attacker_payoff": mean_ci(pa)[:2], "defender_payoff": mean_ci(pd)[:2],
                                      "attacker_death": mean_ci(da)[:2], "defender_death": mean_ci(dd)[:2], "n": total}
    if attack:
        result["attack"] = attack
        if len(attack) == 4 and all(not math.isnan(c["attacker_payoff"][0]) for c in attack.values()):
            ne = []
            for a in ATTACKER_TYPES:
                for d in DEFENDER_TYPES:
                    best_a = all(attack[f"{a}|{d}"]["attacker_payoff"][0] >= attack[f"{x}|{d}"]["attacker_payoff"][0] for x in ATTACKER_TYPES)
                    best_d = all(attack[f"{a}|{d}"]["defender_payoff"][0] >= attack[f"{a}|{y}"]["defender_payoff"][0] for y in DEFENDER_TYPES)
                    if best_a and best_d:
                        ne.append(f"{a}/{d}")
            result["attack_pure_nash"] = ne
    return result


# ----------------------------------------------------------------------------- report

def print_report(name: str, res: dict) -> None:
    types = res["types"]
    print(f"== {name}   ({res['mode']} contests, {res['runs']} runs)")
    width = max(len(t) for t in types) + 2
    print("   mean payoff to ROW type vs COLUMN type (energy change over the contest), 95% CI over runs")
    print("   " + " " * width + "".join(f"{t:>14}" for t in types))
    for a in types:
        print("   " + f"{a:<{width}}" + "".join(f"{fmt(*res['payoff'][f'{a}|{b}']):>14}" for b in types))
    print("   death probability of ROW type")
    for a in types:
        print("   " + f"{a:<{width}}" + "".join(f"{fmt(*res['death'][f'{a}|{b}'], digits=2):>14}" for b in types))
    print("   observations: " + ", ".join(f"{a}v{b} {res['n'][f'{a}|{b}']}" for a in types for b in types))
    print("   observed late type frequency: " + ", ".join(f"{t} {res['observed_frequency'].get(t, 0):.2f}" for t in types))

    hd = res.get("hawk_dove")
    if hd:
        print(f"   Hawk/Dove sub-game: R={hd['R']:.1f} S={hd['S']:.1f} T={hd['T']:.1f} P={hd['P']:.1f}  ->  {hd['game']}"
              f"{'  (AMBIGUOUS: CIs overlap)' if hd['ambiguous'] else ''}")
        if "mixed_equilibrium_hawk_share" in hd:
            print(f"   predicted hawk share {hd['mixed_equilibrium_hawk_share']:.3f}   observed "
                  f"{hd['observed_hawk_share_among_hawks_and_doves']:.3f} (among hawks and doves)")
    fg = res.get("full_game")
    if fg:
        rep = ", ".join(f"{t} {v:.2f}" for t, v in fg["replicator_from_even_start"].items())
        print(f"   full game over {', '.join(fg['types'])}: pure ESS = {', '.join(fg['pure_ess']) or 'none'}; "
              f"replicator dynamics end at {rep}")
    if "attack" in res:
        print("   attacks (attacker type x defender type): attacker payoff / defender payoff, death rates, n")
        for key, c in res["attack"].items():
            print(f"     {key:<18} {fmt(*c['attacker_payoff']):>12} / {fmt(*c['defender_payoff']):<12} "
                  f"deaths {fmt(*c['attacker_death'], digits=2)} / {fmt(*c['defender_death'], digits=2)}   n {c['n']}")
        if "attack_pure_nash" in res:
            print(f"   attack game pure Nash equilibria: {', '.join(res['attack_pure_nash']) or 'none'}")
    print()


def find_conditions(path: Path) -> dict[str, list[Path]]:
    if (path / "summary.json").exists():
        return {path.name: [path]}
    manifest = path / "batch.json"
    if manifest.exists():
        names = [c["name"] for c in json.loads(manifest.read_text())["conditions"]]
    else:
        names = sorted(p.name for p in path.iterdir() if p.is_dir())
    return {n: sorted(p for p in (path / n).glob("seed_*") if (p / "summary.json").exists()) for n in names}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("path", type=Path, help="a batch folder (from run_batch.py) or a single run folder")
    parser.add_argument("--late", type=float, default=0.5, help="analyse contests in the last fraction of each run (default 0.5)")
    parser.add_argument("--min-n", type=int, default=5, help="observations a cell needs in a run to count (default 5)")
    parser.add_argument("--json", type=Path, help="write all results to this JSON file (default: <path>/egta.json)")
    args = parser.parse_args()

    results = {}
    for name, run_dirs in find_conditions(args.path).items():
        runs = [r for r in (load_run(d, args.late) for d in run_dirs) if r is not None]
        if not runs:
            print(f"== {name}: no runs with contests.csv and births.csv (run with --contest-log)\n")
            continue
        res = analyse(runs, args.min_n)
        print_report(name, res)
        results[name] = res

    out = args.json or (args.path / "egta.json")
    out.write_text(json.dumps(results, indent=2, default=lambda v: None))
    print(f"Wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
