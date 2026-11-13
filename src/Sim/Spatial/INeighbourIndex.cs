using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Spatial;

/// <summary>
/// All neighbour lookups go through this, so brute force can later be swapped for a spatial hash grid.
/// Implementations must return results in a deterministic order and only living organisms / uneaten food.
/// Distances use live positions; an index may assume nothing moved more than its cell size since Rebuild().
/// </summary>
public interface INeighbourIndex
{
    /// <summary>Called after positions change, before queries.</summary>
    void Rebuild();

    /// <summary>Called by World whenever an organism is created, so it is visible to queries before the next Rebuild().</summary>
    void Add(Organism organism);

    /// <summary>Called by World whenever food is created, so it is visible to queries before the next Rebuild().</summary>
    void Add(Food food);

    /// <summary>Clears <paramref name="results"/> and fills it with living organisms within radius.</summary>
    void QueryOrganisms(Vec2 position, double radius, List<Organism> results);

    /// <summary>Clears <paramref name="results"/> and fills it with uneaten food within radius.</summary>
    void QueryFood(Vec2 position, double radius, List<Food> results);
}
