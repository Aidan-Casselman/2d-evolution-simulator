using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Terrain walls (E12), behind <c>walls.enabled</c>. <c>walls.count</c> vertical walls, each <c>thickness</c> wide,
/// run the full height of the arena at x = (i + 0.5) * width / count, so two walls split the wrap-around arena
/// into two halves (one wall alone would not: organisms could walk round the other way). Each wall has
/// <c>gaps</c> openings ("bridges") of height <c>gapWidth</c>, evenly spaced; 0 gaps seals the halves off.
///
/// Walls block movement (an organism slides along a wall, or bounces off it head-on), sight (food, prey, mates
/// and opponents behind solid wall are invisible, so nobody gets stuck pushing against a wall towards food on
/// the other side), and spawning (no food or organism starts inside a wall). Nothing else changes: no
/// pathfinding, organisms find the gaps by wandering. Every method returns at once when walls are off, so runs
/// without walls are bit-identical to before.
/// </summary>
public static class Walls
{
    public static bool Enabled(World world) => world.Config.Walls.Enabled;

    /// <summary>x of the centre of wall i.</summary>
    public static double WallX(WallsConfig cfg, double width, int i) => (i + 0.5) * width / cfg.Count;

    /// <summary>y of the centre of gap j (the same on every wall).</summary>
    public static double GapY(WallsConfig cfg, double height, int j) => (j + 0.5) * height / cfg.Gaps;

    /// <summary>Is <paramref name="y"/> inside one of the gaps?</summary>
    public static bool InGap(WallsConfig cfg, double height, double y)
    {
        double half = cfg.GapWidth / 2;
        for (int j = 0; j < cfg.Gaps; j++)
            if (Math.Abs(y - GapY(cfg, height, j)) < half) return true;
        return false;
    }

    /// <summary>Is this point inside solid wall (not in a gap)?</summary>
    public static bool IsSolid(World world, Vec2 p)
    {
        var cfg = world.Config.Walls;
        if (!cfg.Enabled) return false;
        double half = cfg.Thickness / 2;
        for (int i = 0; i < cfg.Count; i++)
            if (Math.Abs(p.X - WallX(cfg, world.Space.Width, i)) < half)
                return !InGap(cfg, world.Space.Height, p.Y);
        return false;
    }

    /// <summary>Region (0 .. count-1) between walls that x lies in; region 0 wraps across the arena's edge.</summary>
    public static int Side(World world, double x)
    {
        var cfg = world.Config.Walls;
        int passed = 0;
        for (int i = 0; i < cfg.Count; i++)
            if (x >= WallX(cfg, world.Space.Width, i)) passed++;
        return passed % cfg.Count;
    }

    /// <summary>
    /// Does solid wall lie on the straight (shortest, wrap-around) path from a to b? Checked where the path enters
    /// and leaves each wall's band, which is exact for paths that cross a band and conservative enough otherwise
    /// (the path can only bend through a gap if both of those points are in it).
    /// </summary>
    public static bool Blocked(World world, Vec2 a, Vec2 b)
    {
        var cfg = world.Config.Walls;
        if (!cfg.Enabled) return false;
        var d = world.Space.Delta(a, b);
        double x0 = a.X, x1 = a.X + d.X;
        double lo = Math.Min(x0, x1), hi = Math.Max(x0, x1);
        double half = cfg.Thickness / 2, width = world.Space.Width, height = world.Space.Height;
        for (int i = 0; i < cfg.Count; i++)
        {
            for (int k = -1; k <= 1; k++) // the shortest path may cross the arena's edge
            {
                double wx = WallX(cfg, width, i) + k * width;
                double left = wx - half, right = wx + half;
                if (hi <= left || lo >= right) continue;
                if (Math.Abs(d.X) < 1e-12)
                {
                    if (!InGap(cfg, height, Wrap(a.Y, height)) || !InGap(cfg, height, Wrap(a.Y + d.Y, height))) return true;
                    continue;
                }
                double tEnter = Math.Clamp(((d.X > 0 ? left : right) - x0) / d.X, 0, 1);
                double tLeave = Math.Clamp(((d.X > 0 ? right : left) - x0) / d.X, 0, 1);
                if (!InGap(cfg, height, Wrap(a.Y + d.Y * tEnter, height))
                    || !InGap(cfg, height, Wrap(a.Y + d.Y * tLeave, height)))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Move the organism to <paramref name="target"/> (unwrapped), unless that is inside a wall. Then it slides:
    /// keeps the movement along the wall and turns its heading away (a bounce), or stays put if it can't move at
    /// all. Speed is at most the wall thickness (checked in config), so a single step can never jump a wall.
    /// </summary>
    public static void MoveTo(World world, Organism organism, Vec2 target)
    {
        var space = world.Space;
        var next = space.Wrap(target);
        if (!world.Config.Walls.Enabled)
        {
            organism.Position = next;
            return;
        }

        var old = organism.Position;
        if (IsSolid(world, next))
        {
            var slideY = space.Wrap(new Vec2(old.X, target.Y));
            var slideX = space.Wrap(new Vec2(target.X, old.Y));
            if (!IsSolid(world, slideY))
            {
                next = slideY; // hit the wall's face: keep the vertical part, bounce horizontally
                organism.Heading = Math.Atan2(Math.Sin(organism.Heading), -Math.Cos(organism.Heading));
            }
            else if (!IsSolid(world, slideX))
            {
                next = slideX; // hit a gap's edge: keep the horizontal part, bounce vertically
                organism.Heading = Math.Atan2(-Math.Sin(organism.Heading), Math.Cos(organism.Heading));
            }
            else
            {
                next = old;
                organism.Heading = Math.IEEERemainder(organism.Heading + Math.PI, 2 * Math.PI);
            }
            world.Stats.WallBumps++;
        }

        if (Side(world, next.X) != Side(world, old.X)) world.Stats.WallCrossings++;
        organism.Position = next;
    }

    /// <summary>Where a new organism goes if its intended spot is inside a wall: its parent's spot, or out of the wall sideways.</summary>
    internal static Vec2 PlaceOrganism(World world, Vec2 position, Organism? parent)
    {
        var p = world.Space.Wrap(position);
        if (!IsSolid(world, p)) return p;
        if (parent != null) return parent.Position;
        return PushOut(world, p);
    }

    /// <summary>Nearest point beside the wall, same y. Deterministic, no random draws.</summary>
    internal static Vec2 PushOut(World world, Vec2 p)
    {
        var cfg = world.Config.Walls;
        double half = cfg.Thickness / 2;
        for (int i = 0; i < cfg.Count; i++)
        {
            double wx = WallX(cfg, world.Space.Width, i);
            if (Math.Abs(p.X - wx) >= half) continue;
            double x = p.X < wx ? wx - half - 1e-6 : wx + half + 1e-6;
            return world.Space.Wrap(new Vec2(x, p.Y));
        }
        return p;
    }

    private static double Wrap(double v, double size)
    {
        v %= size;
        return v < 0 ? v + size : v;
    }
}
