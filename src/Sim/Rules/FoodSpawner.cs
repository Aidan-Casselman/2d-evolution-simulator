using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

internal static class FoodSpawner
{
    public static void CreatePatches(World world, List<Vec2> patches)
    {
        for (int i = 0; i < world.Config.Food.PatchCount; i++)
            patches.Add(new Vec2(world.Rng.Range(0, world.Space.Width), world.Rng.Range(0, world.Space.Height)));
    }

    public static void SpawnForTick(World world)
    {
        world.FoodSpawnAccumulator += world.Config.Food.SpawnRate;
        while (world.FoodSpawnAccumulator >= 1)
        {
            world.FoodSpawnAccumulator -= 1;
            TrySpawnOne(world);
        }
    }

    public static bool TrySpawnOne(World world)
    {
        if (world.Food.Count >= world.Config.Food.MaxFood) return false;
        world.AddFood(SamplePosition(world));
        return true;
    }

    private static Vec2 SamplePosition(World world)
    {
        var rng = world.Rng;
        var patches = world.FoodPatches;
        if (patches.Count == 0)
            return new Vec2(rng.Range(0, world.Space.Width), rng.Range(0, world.Space.Height));

        var centre = patches[rng.NextInt(patches.Count)];
        double sigma = world.Config.Food.PatchSigma;
        return new Vec2(centre.X + rng.NextGaussian() * sigma, centre.Y + rng.NextGaussian() * sigma);
    }
}
