using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Spatial;

/// <summary>
/// All neighbour lookups go through this, so brute force can later be swapped for a spatial hash grid.
/// Implementations must return results in a deterministic order and only living organisms / uneaten food.
/// </summary>
public interface INeighbourIndex
{
    /// <summary>Called after positions change, before queries.</summary>
    void Rebuild();

    /// <summary>Clears <paramref name="results"/> and fills it with living organisms within radius.</summary>
    void QueryOrganisms(Vec2 position, double radius, List<Organism> results);

    /// <summary>Clears <paramref name="results"/> and fills it with uneaten food within radius.</summary>
    void QueryFood(Vec2 position, double radius, List<Food> results);
}
