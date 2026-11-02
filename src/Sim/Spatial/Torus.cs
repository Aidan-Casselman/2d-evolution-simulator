using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Spatial;

/// <summary>Geometry of the wrapping arena. All distances in the sim go through here.</summary>
public sealed class Torus
{
    public Torus(double width, double height)
    {
        Width = width;
        Height = height;
    }

    public double Width { get; }
    public double Height { get; }

    public Vec2 Wrap(Vec2 p) => new(WrapCoord(p.X, Width), WrapCoord(p.Y, Height));

    /// <summary>Shortest vector from <paramref name="from"/> to <paramref name="to"/> across the wrap.</summary>
    public Vec2 Delta(Vec2 from, Vec2 to) =>
        new(ShortestDelta(to.X - from.X, Width), ShortestDelta(to.Y - from.Y, Height));

    public double DistanceSquared(Vec2 a, Vec2 b) => Delta(a, b).LengthSquared;

    public double Distance(Vec2 a, Vec2 b) => Math.Sqrt(DistanceSquared(a, b));

    private static double WrapCoord(double v, double size)
    {
        v %= size;
        if (v < 0) v += size;
        if (v >= size) v -= size; // -tiny + size can round up to size
        return v;
    }

    private static double ShortestDelta(double d, double size)
    {
        double half = size / 2;
        if (d > half) d -= size;
        else if (d < -half) d += size;
        return d;
    }
}
