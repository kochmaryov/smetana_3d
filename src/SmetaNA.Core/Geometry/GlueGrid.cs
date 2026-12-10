namespace SmetaNA.Core.Geometry;

/// <summary>
/// Пространственный индекс позиций вершин для склейки (glue-scope): равномерная
/// хеш-решётка с ячейкой = допуску склейки. Кандидаты для позиции — вершины её
/// ячейки и 26 соседних; точное совпадение проверяется по текущей позиции вершины
/// (запись может устареть только при прямом изменении позиции — тогда решётка
/// перестраивается по <see cref="HalfEdgeMesh.PositionVersion"/>).
/// <para>
/// Каждая запись несёт порядковый номер вершины в списке вершин меша: кандидаты
/// сортируются по нему, и порядок склеенных переносов совпадает с полным сканом.
/// Apply/Revert переносят записи перенесённых вершин инкрементально (O(1) на
/// вершину), поэтому на каждый коммит push/pull не требуется ни O(N)-сканирования,
/// ни O(N)-перестроения индекса.
/// </para>
/// </summary>
internal sealed class GlueGrid
{
    private readonly Dictionary<(int X, int Y, int Z), List<(MeshVertex Vertex, int Order)>> _cells = [];
    private readonly double _cellSize;

    private GlueGrid(double cellSize)
    {
        _cellSize = cellSize;
    }

    /// <summary>Версия позиций меша, которой соответствует решётка.</summary>
    public long Version { get; set; }

    /// <summary>Размер ячейки (он же допуск склейки); при смене допуска решётка перестраивается.</summary>
    public double CellSize => _cellSize;

    public static GlueGrid Build(HalfEdgeMesh mesh, double tolerance)
    {
        var grid = new GlueGrid(tolerance);
        int order = 0;
        foreach (MeshVertex vertex in mesh.Vertices)
        {
            grid.AddAt(vertex, order++, vertex.Position);
        }

        grid.Version = mesh.PositionVersion;
        return grid;
    }

    /// <summary>Вершины в ячейке позиции и 26 соседних (в пределах допуска по каждой оси).</summary>
    public IEnumerable<(MeshVertex Vertex, int Order)> Candidates(Vector3d position)
    {
        (int X, int Y, int Z) cell = CellOf(position);
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (_cells.TryGetValue((cell.X + dx, cell.Y + dy, cell.Z + dz), out List<(MeshVertex Vertex, int Order)>? bucket))
                    {
                        foreach ((MeshVertex Vertex, int Order) entry in bucket)
                        {
                            yield return entry;
                        }
                    }
                }
            }
        }
    }

    /// <summary>Инкрементальное обновление записи перенесённой вершины (Apply/Revert).</summary>
    public void Move(MeshVertex vertex, Vector3d from, Vector3d to)
    {
        int order = Remove(vertex, from);
        AddAt(vertex, order, to);
    }

    private void AddAt(MeshVertex vertex, int order, Vector3d position)
    {
        (int X, int Y, int Z) cell = CellOf(position);
        if (!_cells.TryGetValue(cell, out List<(MeshVertex Vertex, int Order)>? bucket))
        {
            bucket = [];
            _cells[cell] = bucket;
        }

        bucket.Add((vertex, order));
    }

    private int Remove(MeshVertex vertex, Vector3d position)
    {
        (int X, int Y, int Z) cell = CellOf(position);
        if (_cells.TryGetValue(cell, out List<(MeshVertex Vertex, int Order)>? bucket))
        {
            int index = bucket.FindIndex(entry => ReferenceEquals(entry.Vertex, vertex));
            if (index >= 0)
            {
                int order = bucket[index].Order;
                bucket.RemoveAt(index);
                if (bucket.Count == 0)
                {
                    _cells.Remove(cell);
                }

                return order;
            }
        }

        return int.MaxValue; // вершины не было в ячейке — порядок неизвестен (устаревшая решётка)
    }

    private (int X, int Y, int Z) CellOf(Vector3d position) => (
        (int)Math.Floor(position.X / _cellSize),
        (int)Math.Floor(position.Y / _cellSize),
        (int)Math.Floor(position.Z / _cellSize));
}
