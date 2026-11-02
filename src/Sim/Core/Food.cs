namespace EvolutionSim.Sim.Core;

public sealed class Food
{
    internal Food(int id, Vec2 position)
    {
        Id = id;
        Position = position;
    }

    public int Id { get; }
    public Vec2 Position { get; }

    /// <summary>Set when eaten; consumed food is removed at the end of the tick.</summary>
    public bool Consumed { get; internal set; }
}
