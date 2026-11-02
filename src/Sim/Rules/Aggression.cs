using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Strategies;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Unprovoked attacks, behind <c>aggression.enabled</c> (OFF for the MVP).
/// MVP version: coin-flip fight, the loser pays C. No energy is taken (predation is a later extension).
/// </summary>
internal static class Aggression
{
    public static void Resolve(World world, List<Organism> order)
    {
        double range = world.Config.Aggression.Range;
        double c = world.Config.Contest.FightCost;
        int tick = world.Tick;

        foreach (var attacker in order)
        {
            if (!attacker.Alive || attacker.LastAttackTick == tick) continue;
            if (attacker.Genome.Aggression <= 0) continue;

            var victim = world.NearestOrganism(attacker.Position, range, other =>
                other != attacker && other.LastAttackTick != tick);
            if (victim == null) continue;
            if (!Behaviour.DecideAttack(world, attacker)) continue;

            attacker.LastAttackTick = tick;
            victim.LastAttackTick = tick;

            bool attackerWins = world.Rng.Chance(0.5);
            var loser = attackerWins ? victim : attacker;
            loser.Energy -= c;
            bool loserDied = loser.Energy <= 0;
            if (loserDied) world.Kill(loser, DeathCause.Killed);
            world.Stats.Attacks++;

            world.RecordContest(new ContestRecord(
                tick, ContestKind.Attack, -1, attacker.Position,
                attacker.Id, victim.Id, attacker.Genome.Hawkishness, victim.Genome.Hawkishness,
                true, false, attackerWins ? attacker.Id : victim.Id,
                attackerWins ? 0 : -c, attackerWins ? -c : 0,
                !attackerWins && loserDied, attackerWins && loserDied));
        }
    }
}
