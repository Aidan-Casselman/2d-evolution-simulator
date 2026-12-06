using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Strategies;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Predation, behind <c>aggression.enabled</c>. An organism that is hunting (see Behaviour.ChoosePrey: the
/// higher its aggression gene, the more it prefers organisms over food) attacks once its prey is in range.
/// The attack is a multi-tick fight with no food. Each tick both sides decide with their evolved combat
/// weights whether to keep fighting:
/// - both fight: each takes damage scaled by the other's relative energy; anyone at 0 energy dies.
/// - defender flees, attacker fights: the defender takes one last hit, then runs for a few ticks.
/// - attacker gives up: the attack ends; a defender that chose to flee still runs.
/// Whoever kills the other eats the body (killEnergyMultiplier x the value of one food item) and digests.
/// Nothing here says "predator" or "prey": hunting only pays if it evolves to pay.
/// </summary>
internal static class Aggression
{
    public static void Resolve(World world, List<Organism> order)
    {
        Advance(world);
        StartAttacks(world, order);
    }

    private static void StartAttacks(World world, List<Organism> order)
    {
        double range = world.Config.Aggression.Range;
        int tick = world.Tick;

        foreach (var attacker in order)
        {
            if (!attacker.Alive || attacker.Fight != null || attacker.TargetPreyId < 0) continue;
            if (tick < attacker.AttackCooldownEndTick) continue;

            int preyId = attacker.TargetPreyId;
            // With size on, reach grows with the two bodies: range * (z_attacker + z_prey) / 2.
            var prey = world.NearestOrganism(attacker.Position, range * BodySize.MaxScale(world), other =>
                other.Id == preyId && other.Fight == null
                && (!world.Config.Size.Enabled
                    || world.Space.Distance(attacker.Position, other.Position) <= range * (attacker.Genome.Size + other.Genome.Size) / 2));
            if (prey == null) continue;

            var fight = new Fight(FightKind.Attack, attacker, prey, food: null, tick);
            attacker.Fight = fight;
            prey.Fight = fight;
            world.FightList.Add(fight);
            world.Stats.Attacks++;
            // Only possible when the attacker was starving (see Species.Spares).
            if (Species.Recognises(world, attacker, prey)) world.Stats.AttacksWithinSpecies++;
        }
    }

    /// <summary>One round of every attack in progress, in the order they started (deterministic).</summary>
    private static void Advance(World world)
    {
        var fights = world.FightList;
        foreach (var fight in fights)
            if (fight.Kind == FightKind.Attack && !fight.Ended) Round(world, fight);
        fights.RemoveAll(f => f.Ended);
    }

    private static void Round(World world, Fight fight)
    {
        var attacker = fight.Owner;
        var defender = fight.Intruder;
        var cfg = world.Config.Aggression;
        int elapsed = world.Tick - fight.StartTick - 1;

        // Someone died of something else (starvation) since last round: no kill, nothing to eat.
        if (!attacker.Alive || !defender.Alive)
        {
            Finish(world, fight, killer: null, attacker.Alive, defender.Alive);
            return;
        }

        bool attackerFights = Behaviour.DecideCombat(world, attacker, defender, isAttacker: true, elapsed);
        bool defenderFights = Behaviour.DecideCombat(world, defender, attacker, isAttacker: false, elapsed);

        if (attackerFights && defenderFights)
        {
            double aEnergy = attacker.Energy, dEnergy = defender.Energy;
            defender.TakeDamage(PhysicalContests.Damage(cfg.DamagePerTick, cfg.EnergyStrength, aEnergy, dEnergy)
                * BodySize.StrengthFactor(world, attacker, defender), world.Tick);
            attacker.TakeDamage(PhysicalContests.Damage(cfg.DamagePerTick, cfg.EnergyStrength, dEnergy, aEnergy)
                * BodySize.StrengthFactor(world, defender, attacker), world.Tick);
            fight.Exchanges++;
            world.Stats.FightExchanges++;

            bool aDead = attacker.Energy <= 0, dDead = defender.Energy <= 0;
            if (aDead) world.Kill(attacker, DeathCause.KilledByPrey);
            if (dDead) world.Kill(defender, DeathCause.Predated);
            if (!aDead && !dDead) return; // fight goes on

            Finish(world, fight, aDead && dDead ? null : aDead ? defender : attacker, true, true);
            return;
        }

        if (attackerFights)
        {
            // The defender turns to run and takes one hit on the way out.
            defender.TakeDamage(PhysicalContests.Damage(cfg.DamagePerTick, cfg.EnergyStrength, attacker.Energy, defender.Energy)
                * BodySize.StrengthFactor(world, attacker, defender), world.Tick);
            if (defender.Energy <= 0)
            {
                world.Kill(defender, DeathCause.Predated); // parting hit while fleeing
                Finish(world, fight, attacker, true, false);
                return;
            }
        }

        Finish(world, fight, killer: null, attackerFights, defenderFights);
    }

    private static void Finish(World world, Fight fight, Organism? killer, bool attackerFought, bool defenderFought)
    {
        var attacker = fight.Owner;
        var defender = fight.Intruder;
        var cfg = world.Config.Aggression;
        var stats = world.Stats;
        int tick = world.Tick;

        fight.Ended = true;
        attacker.Fight = null;
        defender.Fight = null;
        attacker.AttackCooldownEndTick = tick + cfg.AttackCooldown;

        if (killer != null)
        {
            // How much meat the kill is worth (aggression.killValue); how much of it the killer can use depends on its diet.
            killer.Energy += Diet.MeatGain(world, killer, MeatValue(world, fight, killer == attacker ? defender : attacker));
            Sex.CapEnergy(world, killer);
            FoodContests.StartDigesting(world, killer);
            if (killer == attacker)
            {
                stats.PredationKills++;
                if (Species.Recognises(world, attacker, defender)) stats.WithinSpeciesKills++;
            }
            else stats.DefenderKills++;
        }
        else if (attacker.Alive && defender.Alive)
        {
            if (!defenderFought)
            {
                Flee(world, defender, attacker);
                stats.Escapes++;
            }
            if (!attackerFought) stats.AttacksAbandoned++;
        }

        double aPayoff = attacker.Alive ? attacker.Energy - fight.OwnerStartEnergy : -fight.OwnerStartEnergy;
        double dPayoff = defender.Alive ? defender.Energy - fight.IntruderStartEnergy : -fight.IntruderStartEnergy;
        world.RecordContest(new ContestRecord(
            tick, ContestKind.Attack, -1, defender.Position,
            attacker.Id, defender.Id, attacker.Genome.Hawkishness, defender.Genome.Hawkishness,
            attackerFought, defenderFought, killer?.Id ?? -1, aPayoff, dPayoff, !attacker.Alive, !defender.Alive,
            Duration: tick - fight.StartTick,
            AStartEnergy: fight.OwnerStartEnergy,
            BStartEnergy: fight.IntruderStartEnergy,
            AHold: Behaviour.CombatTendency(attacker.Genome),
            BHold: Behaviour.CombatTendency(defender.Genome),
            AAggression: attacker.Genome.Aggression,
            BAggression: defender.Genome.Aggression));
    }

    /// <summary>Energy in a killed organism, before the killer's diet efficiency (see KillValueMode).</summary>
    internal static double MeatValue(World world, Fight fight, Organism prey)
    {
        var cfg = world.Config.Aggression;
        if (cfg.KillValue == KillValueMode.Fixed)
            return BodySize.KillValue(world, prey);

        // Energy-conserving: at most what the prey actually held, i.e. its energy when the attack began (all of
        // it was lost to damage and metabolism since) plus the reproduction cost really paid to build its body.
        double startEnergy = prey == fight.Intruder ? fight.IntruderStartEnergy : fight.OwnerStartEnergy;
        double bodyValue = BodySize.ReproductionCost(world, prey);
        return cfg.KillEnergyMultiplier * (Math.Max(startEnergy, 0) + bodyValue);
    }

    /// <summary>Run directly away from the attacker in a straight line for a few ticks, ignoring food.</summary>
    private static void Flee(World world, Organism organism, Organism from)
    {
        var away = world.Space.Delta(from.Position, organism.Position);
        organism.Heading = away.Length > 1e-9 ? Math.Atan2(away.Y, away.X) : world.Rng.NextAngle();
        organism.FleeEndTick = world.Tick + world.Config.Aggression.FleeTicks;
        organism.TargetFoodId = -1;
    }
}
