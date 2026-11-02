namespace EvolutionSim.Sim.Core;

/// <summary>
/// The one RNG for a run. Every random decision in the sim goes through this, in a fixed order,
/// so the same seed reproduces the same run exactly.
/// </summary>
public sealed class SimRandom
{
    private readonly Random _random;
    private double? _spareGaussian;

    public SimRandom(int seed)
    {
        // new Random(seed) uses the legacy seeded algorithm, which is stable across .NET versions.
        _random = new Random(seed);
    }

    public double NextDouble() => _random.NextDouble();

    public int NextInt(int maxExclusive) => _random.Next(maxExclusive);

    public double Range(double min, double max) => min + (max - min) * _random.NextDouble();

    public bool Chance(double probability) => _random.NextDouble() < probability;

    public double NextAngle() => _random.NextDouble() * 2 * Math.PI;

    /// <summary>Standard normal sample (Box-Muller, caching the second value).</summary>
    public double NextGaussian()
    {
        if (_spareGaussian is double spare)
        {
            _spareGaussian = null;
            return spare;
        }

        double u1 = 1.0 - _random.NextDouble(); // (0, 1], avoids log(0)
        double u2 = _random.NextDouble();
        double r = Math.Sqrt(-2.0 * Math.Log(u1));
        double theta = 2.0 * Math.PI * u2;
        _spareGaussian = r * Math.Sin(theta);
        return r * Math.Cos(theta);
    }

    /// <summary>Fisher-Yates shuffle in place.</summary>
    public void Shuffle<T>(IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
