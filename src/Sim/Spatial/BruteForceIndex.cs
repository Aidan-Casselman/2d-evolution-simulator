using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Spatial;

/// <summary>Checks everything. Reference implementation for the future grid.</summary>
public sealed class BruteForceIndex : INeighbourIndex
{
    private readonly World _world;

    public BruteForceIndex(World world)
    {
        _world = world;
    }

    public void Rebuild()
    {
    }

    // Reads the world's lists directly, so new items are always visible.
    public void Add(Organism organism)
    {
    }

    public void Add(Food food)
    {
    }

    public void QueryOrganisms(Vec2 position, double radius, List<Organism> results)
    {
        results.Clear();
        double r2 = radius * radius;
        foreach (var organism in _world.Organisms)
        {
            if (organism.Alive && _world.Space.DistanceSquared(position, organism.Position) <= r2)
                results.Add(organism);
        }
    }

    public void QueryFood(Vec2 position, double radius, List<Food> results)
    {
        results.Clear();
        double r2 = radius * radius;
        foreach (var food in _world.Food)
        {
            if (!food.Consumed && _world.Space.DistanceSquared(position, food.Position) <= r2)
                results.Add(food);
        }
    }
}
