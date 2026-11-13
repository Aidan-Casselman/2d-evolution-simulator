using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Spatial;

/// <summary>
/// Wrapping uniform grid. Positions stay continuous; the grid is only a lookup table so a query
/// visits the cells overlapping its radius instead of every organism. Distances are still checked
/// exactly, so the result set is identical to <see cref="BruteForceIndex"/> (order may differ, and
/// every consumer picks nearest-with-id-tiebreak, so runs are identical too).
/// </summary>
public sealed class SpatialHashGrid : INeighbourIndex
{
    private readonly World _world;
    private readonly int _cols;
    private readonly int _rows;
    private readonly double _cellWidth;
    private readonly double _cellHeight;
    private readonly List<Organism>[] _organismCells;
    private readonly List<Food>[] _foodCells;
    private readonly List<int> _colScratch = new();
    private readonly List<int> _rowScratch = new();

    public SpatialHashGrid(World world, double cellSize)
    {
        _world = world;
        _cols = Math.Max(1, (int)Math.Floor(world.Space.Width / cellSize));
        _rows = Math.Max(1, (int)Math.Floor(world.Space.Height / cellSize));
        _cellWidth = world.Space.Width / _cols;
        _cellHeight = world.Space.Height / _rows;

        _organismCells = new List<Organism>[_cols * _rows];
        _foodCells = new List<Food>[_cols * _rows];
        for (int i = 0; i < _organismCells.Length; i++)
        {
            _organismCells[i] = new List<Organism>();
            _foodCells[i] = new List<Food>();
        }
    }

    public void Rebuild()
    {
        foreach (var cell in _organismCells) cell.Clear();
        foreach (var cell in _foodCells) cell.Clear();

        foreach (var organism in _world.Organisms)
            if (organism.Alive) _organismCells[CellOf(organism.Position)].Add(organism);
        foreach (var food in _world.Food)
            if (!food.Consumed) _foodCells[CellOf(food.Position)].Add(food);
    }

    public void Add(Organism organism) => _organismCells[CellOf(organism.Position)].Add(organism);

    public void Add(Food food) => _foodCells[CellOf(food.Position)].Add(food);

    public void QueryOrganisms(Vec2 position, double radius, List<Organism> results)
    {
        results.Clear();
        double r2 = radius * radius;
        CollectRange(position, radius);
        foreach (int row in _rowScratch)
        foreach (int col in _colScratch)
        foreach (var organism in _organismCells[row * _cols + col])
        {
            if (organism.Alive && _world.Space.DistanceSquared(position, organism.Position) <= r2)
                results.Add(organism);
        }
    }

    public void QueryFood(Vec2 position, double radius, List<Food> results)
    {
        results.Clear();
        double r2 = radius * radius;
        CollectRange(position, radius);
        foreach (int row in _rowScratch)
        foreach (int col in _colScratch)
        foreach (var food in _foodCells[row * _cols + col])
        {
            if (!food.Consumed && _world.Space.DistanceSquared(position, food.Position) <= r2)
                results.Add(food);
        }
    }

    private int CellOf(Vec2 p)
    {
        int col = Math.Clamp((int)(p.X / _cellWidth), 0, _cols - 1);
        int row = Math.Clamp((int)(p.Y / _cellHeight), 0, _rows - 1);
        return row * _cols + col;
    }

    private void CollectRange(Vec2 p, double radius)
    {
        FillAxis(_colScratch, p.X, radius, _cellWidth, _cols);
        FillAxis(_rowScratch, p.Y, radius, _cellHeight, _rows);
    }

    /// <summary>
    /// Cell indices (wrapped, distinct) that can hold anything within radius of coord.
    /// Padded by one cell each side so float rounding at cell borders can never drop a result.
    /// </summary>
    private static void FillAxis(List<int> cells, double coord, double radius, double cellSize, int count)
    {
        cells.Clear();
        int first = (int)Math.Floor((coord - radius) / cellSize) - 1;
        int last = (int)Math.Floor((coord + radius) / cellSize) + 1;
        if (last - first + 1 >= count)
        {
            for (int i = 0; i < count; i++) cells.Add(i);
            return;
        }
        for (int i = first; i <= last; i++)
            cells.Add(((i % count) + count) % count);
    }
}
