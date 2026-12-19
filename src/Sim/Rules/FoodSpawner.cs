using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

internal static class FoodSpawner
{
    public static void CreatePatches(World world, List<FoodPatch> patches)
    {
        var depletion = world.Config.Food.Depletion;
        for (int i = 0; i < world.Config.Food.PatchCount; i++)
        {
            var patch = new FoodPatch(RandomPosition(world), depletion.Capacity);
            // Random starting supply so patches do not all run out in the same window.
            if (depletion.Enabled && depletion.StaggerStart)
                patch.Remaining = 1 + world.Rng.NextInt(depletion.Capacity);
            patches.Add(patch);
        }
    }

    public static void SpawnForTick(World world)
    {
        if (world.Config.Food.Depletion.Enabled)
            RespawnDormantPatches(world);

        world.FoodSpawnAccumulator += world.Config.Food.SpawnRate * ActiveFraction(world);
        while (world.FoodSpawnAccumulator >= 1)
        {
            world.FoodSpawnAccumulator -= 1;
            TrySpawnOne(world);
        }
    }

    public static bool TrySpawnOne(World world)
    {
        if (world.Food.Count >= world.Config.Food.MaxFood) return false;

        var patches = world.FoodPatches;
        if (patches.Count == 0)
        {
            var spot = RandomPosition(world);
            for (int i = 0; i < 20 && Walls.IsSolid(world, spot); i++) spot = RandomPosition(world); // walls only
            if (Walls.IsSolid(world, spot)) return false;
            world.AddFood(spot);
            return true;
        }

        var patch = PickActivePatch(world);
        if (patch == null) return false; // every patch is dormant

        var rng = world.Rng;
        double sigma = world.Config.Food.PatchSigma;
        var position = world.Space.Wrap(new Vec2(patch.Position.X + rng.NextGaussian() * sigma, patch.Position.Y + rng.NextGaussian() * sigma));
        // Walls only: food never grows inside a wall; redraw around the same patch (a patch on a wall feeds both sides).
        for (int i = 0; i < 20 && Walls.IsSolid(world, position); i++)
            position = world.Space.Wrap(new Vec2(patch.Position.X + rng.NextGaussian() * sigma, patch.Position.Y + rng.NextGaussian() * sigma));
        if (Walls.IsSolid(world, position)) return false;
        world.AddFood(position);

        var depletion = world.Config.Food.Depletion;
        if (depletion.Enabled && --patch.Remaining <= 0)
        {
            patch.Active = false;
            patch.RespawnTick = world.Tick + depletion.RespawnDelay;
            world.Stats.PatchesExhausted++;
        }
        return true;
    }

    /// <summary>
    /// Share of patches currently producing. Each active patch contributes spawnRate / patchCount,
    /// so a dormant patch removes its share instead of handing it to the others. 1 when depletion is off.
    /// </summary>
    private static double ActiveFraction(World world)
    {
        var patches = world.FoodPatches;
        if (!world.Config.Food.Depletion.Enabled || patches.Count == 0) return 1;
        int active = 0;
        foreach (var patch in patches)
            if (patch.Active) active++;
        return (double)active / patches.Count;
    }

    private static FoodPatch? PickActivePatch(World world)
    {
        var patches = world.FoodPatches;
        if (!world.Config.Food.Depletion.Enabled)
            return patches[world.Rng.NextInt(patches.Count)];

        int activeCount = 0;
        foreach (var patch in patches)
            if (patch.Active) activeCount++;
        if (activeCount == 0) return null;

        int pick = world.Rng.NextInt(activeCount);
        foreach (var patch in patches)
        {
            if (!patch.Active) continue;
            if (pick-- == 0) return patch;
        }
        return null;
    }

    private static void RespawnDormantPatches(World world)
    {
        foreach (var patch in world.FoodPatches)
        {
            if (patch.Active || world.Tick < patch.RespawnTick) continue;
            patch.Position = RandomPosition(world);
            patch.Remaining = world.Config.Food.Depletion.Capacity;
            patch.Active = true;
        }
    }

    private static Vec2 RandomPosition(World world) =>
        new(world.Rng.Range(0, world.Space.Width), world.Rng.Range(0, world.Space.Height));
}
