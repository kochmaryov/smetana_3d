namespace SmetaNA.Core.Geometry;

/// <summary>
/// Перенос вершины: снимок позиции до/после — атомарное изменение меша,
/// из которого строятся команды истории (<c>Undo</c> возвращает <see cref="From"/>).
/// </summary>
/// <param name="Vertex">Перемещаемая вершина.</param>
/// <param name="From">Позиция до переноса.</param>
/// <param name="To">Позиция после переноса.</param>
public readonly record struct VertexMove(MeshVertex Vertex, Vector3d From, Vector3d To)
{
    public Vector3d Delta => To - From;
}

/// <summary>
/// Правки меша: перенос вершин/граней со склеиванием (stickiness, спека M2).
/// <para>
/// Склеивание — ключевое поведение SketchUp: при деформации грани прилегающие грани
/// и рёбра остаются присоединёнными к деформируемой геометрии, угол остаётся замкнутым.
/// Механизм: (1) топологическое склеивание — соседние грани делят вершины с кольцом
/// деформируемой грани, поэтому перенос вершин автоматически тянет соседей;
/// (2) позиционное склеивание — вершины, совпадающие с переносимыми по позиции
/// (вплоть до допуска), переносятся вместе с ними, даже если принадлежат другим
/// мешам одного контекста (несваренная геометрия, соседние объекты).
/// </para>
/// </summary>
public static class MeshEditOps
{
    /// <summary>Допуск совпадения позиций при склеивании, мм.</summary>
    public const double DefaultToleranceMm = 1e-6;

    /// <summary>
    /// План переноса вершин: семена (<paramref name="seeds"/>) переносятся всегда,
    /// к ним добавляются «склеенные» вершины из <paramref name="glueScope"/>,
    /// позиции которых совпадают с позициями семян (см. <paramref name="tolerance"/>).
    /// </summary>
    public static IReadOnlyList<VertexMove> PlanMove(
        IReadOnlyList<MeshVertex> seeds,
        IEnumerable<MeshVertex> glueScope,
        Vector3d delta,
        double tolerance = DefaultToleranceMm)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        ArgumentNullException.ThrowIfNull(glueScope);
        if (tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Допуск не может быть отрицательным.");
        }

        var moves = new List<VertexMove>();
        var included = new HashSet<MeshVertex>();
        var seedPositions = new List<Vector3d>();

        foreach (MeshVertex seed in seeds)
        {
            if (seed is null)
            {
                throw new ArgumentException("Семена не содержат null.", nameof(seeds));
            }

            if (!included.Add(seed))
            {
                continue;
            }

            seedPositions.Add(seed.Position);
            moves.Add(new VertexMove(seed, seed.Position, seed.Position + delta));
        }

        double toleranceSquared = tolerance * tolerance;

        // Группы мешей (DoD §5.6, 500k): подготовленные от CollectGlueScope — без
        // дополнительных проходов; произвольный scope группируется по Owner.
        // Вершины без владельца — полный скан (прежнее поведение).
        IReadOnlyList<(HalfEdgeMesh Mesh, IReadOnlyList<MeshVertex> Vertices)>? groups = null;
        if (glueScope is GlueScopeGroups prepared)
        {
            groups = prepared.Groups;
        }
        else
        {
            HalfEdgeMesh? single = seeds.Count > 0 ? seeds[0].Owner : null;
            if (single is not null && ReferenceEquals(glueScope, single.Vertices))
            {
                groups = [(single, single.Vertices)];
            }
            else
            {
                var byMesh = new Dictionary<HalfEdgeMesh, List<MeshVertex>>();
                foreach (MeshVertex vertex in glueScope)
                {
                    if (vertex is null)
                    {
                        continue;
                    }

                    if (vertex.Owner is not { } owner)
                    {
                        byMesh.Clear();
                        break; // нет владельца — группировка невозможна, дальше скан
                    }

                    if (!byMesh.TryGetValue(owner, out List<MeshVertex>? list))
                    {
                        list = [];
                        byMesh[owner] = list;
                    }

                    list.Add(vertex);
                }

                if (byMesh.Count > 0)
                {
                    groups = byMesh.Select(pair => (pair.Key, (IReadOnlyList<MeshVertex>)pair.Value)).ToArray();
                }
            }
        }

        if (groups is not null)
        {
            foreach ((HalfEdgeMesh groupMesh, IReadOnlyList<MeshVertex> groupVertices) in groups)
            {
                // Индекс группы (перестраивается при смене допуска или версии позиций).
                GlueGrid? cached = groupMesh.GlueIndex;
                GlueGrid grid = cached is not null && cached.CellSize == tolerance
                    ? cached
                    : GlueGrid.Build(groupMesh, tolerance);
                if (grid.Version != groupMesh.PositionVersion)
                {
                    grid = GlueGrid.Build(groupMesh, tolerance);
                }

                groupMesh.GlueIndex = grid;

                // Кандидаты группы вокруг позиций семян; сортировка по порядку вершин
                // меша даёт порядок переносов, совпадающий с полным сканом.
                var candidates = new List<(MeshVertex Vertex, int Order)>();
                foreach (MeshVertex seed in seeds)
                {
                    foreach ((MeshVertex Vertex, int Order) candidate in grid.Candidates(seed.Position))
                    {
                        if (included.Contains(candidate.Vertex))
                        {
                            continue;
                        }

                        if ((candidate.Vertex.Position - seed.Position).LengthSquared() > toleranceSquared)
                        {
                            continue;
                        }

                        if (candidates.Any(existing => ReferenceEquals(existing.Vertex, candidate.Vertex)))
                        {
                            continue;
                        }

                        candidates.Add(candidate);
                    }
                }

                candidates.Sort((left, right) => left.Order.CompareTo(right.Order));
                foreach ((MeshVertex Vertex, int Order) candidate in candidates)
                {
                    included.Add(candidate.Vertex);
                    moves.Add(new VertexMove(candidate.Vertex, candidate.Vertex.Position, candidate.Vertex.Position + delta));
                }
            }

            return moves;
        }

        foreach (MeshVertex vertex in glueScope)
        {
            if (vertex is null || included.Contains(vertex))
            {
                continue;
            }

            if (!IsNearAny(vertex.Position, seedPositions, toleranceSquared))
            {
                continue;
            }

            included.Add(vertex);
            moves.Add(new VertexMove(vertex, vertex.Position, vertex.Position + delta));
        }

        return moves;
    }

    /// <summary>План переноса вершин без позиционного склеивания.</summary>
    public static IReadOnlyList<VertexMove> PlanMove(IReadOnlyList<MeshVertex> seeds, Vector3d delta)
        => PlanMove(seeds, Array.Empty<MeshVertex>(), delta, 0);

    /// <summary>
    /// Грань со свободной границей: ни одно её ребро не разделено со смежной
    /// гранью. Выдавливание такой грани строит призму (стенки + вторая крышка),
    /// а не просто переносит вершины.
    /// </summary>
    public static bool IsBoundaryFace(MeshFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        foreach (MeshHalfEdge edge in MeshTraversal.EnumerateRing(face))
        {
            if (edge.Twin is { Face: not null })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Внутренняя грань разреза: у неё есть соседи по всем рёбрам, и все соседи
    /// копланарны ей (грань лежит в общей плоскости ободка). Такая грань — кандидат
    /// на выдавливание полости с вертикальными стенками (ExtrudeCavityCommand):
    /// в отличие от граней тела, соседи которых не лежат в её плоскости.
    /// </summary>
    public static bool IsCoplanarInteriorFace(MeshFace face, double tolerance = DefaultToleranceMm)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Допуск не может быть отрицательным.");
        }

        Vector3d normal = MeshNormals.ComputeFaceNormal(face).Normalized();
        if (normal.LengthSquared() <= 0)
        {
            return false;
        }

        Vector3d origin = face.HalfEdge.Origin.Position;
        foreach (MeshHalfEdge edge in MeshTraversal.EnumerateRing(face))
        {
            MeshFace? neighbor = edge.Twin?.Face;
            if (neighbor is null)
            {
                return false; // свободная граница — не внутренняя грань
            }

            Vector3d neighborNormal = MeshNormals.ComputeFaceNormal(neighbor).Normalized();
            if (neighborNormal.LengthSquared() <= 0)
            {
                return false;
            }

            if (Math.Abs(Vector3d.Dot(normal, neighborNormal)) < 1 - 1e-9)
            {
                return false; // нормаль соседа не параллельна
            }

            foreach (MeshHalfEdge neighborEdge in MeshTraversal.EnumerateRing(neighbor))
            {
                if (Math.Abs(Vector3d.Dot(neighborEdge.Origin.Position - origin, normal)) > tolerance)
                {
                    return false; // сосед не в плоскости грани
                }
            }
        }

        return true;
    }

    /// <summary>
    /// План переноса грани вдоль её нормали на расстояние (push/pull) со склеиванием:
    /// кольцо грани — семена, склеенные вершины берутся из <paramref name="glueScope"/>
    /// (по умолчанию — весь меш).
    /// </summary>
    public static IReadOnlyList<VertexMove> PlanFaceMoveAlongNormal(
        HalfEdgeMesh mesh,
        MeshFace face,
        double distance,
        IEnumerable<MeshVertex>? glueScope = null,
        double tolerance = DefaultToleranceMm)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(face);
        if (!double.IsFinite(distance))
        {
            throw new ArgumentOutOfRangeException(nameof(distance), "Расстояние должно быть конечным.");
        }

        Vector3d normal = MeshNormals.ComputeFaceNormal(face).Normalized();
        if (normal.LengthSquared() <= 0)
        {
            throw new InvalidOperationException("Нормаль грани не определена (вырожденная грань).");
        }

        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);
        return PlanMove(seeds, glueScope ?? mesh.Vertices, normal * distance, tolerance);
    }

    /// <summary>Применить план (позиции → <see cref="VertexMove.To"/>).</summary>
    public static void Apply(IReadOnlyList<VertexMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        foreach (VertexMove move in moves)
        {
            GlueGrid? grid = move.Vertex.Owner?.GlueIndex;
            if (grid is not null && grid.Version == move.Vertex.Owner!.PositionVersion)
            {
                grid.Move(move.Vertex, move.From, move.To);
                move.Vertex.Position = move.To;
                grid.Version = move.Vertex.Owner.PositionVersion;
            }
            else
            {
                move.Vertex.Position = move.To;
            }
        }
    }

    /// <summary>Откатить план (позиции → <see cref="VertexMove.From"/>).</summary>
    public static void Revert(IReadOnlyList<VertexMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        foreach (VertexMove move in moves)
        {
            GlueGrid? grid = move.Vertex.Owner?.GlueIndex;
            if (grid is not null && grid.Version == move.Vertex.Owner!.PositionVersion)
            {
                grid.Move(move.Vertex, move.To, move.From);
                move.Vertex.Position = move.From;
                grid.Version = move.Vertex.Owner.PositionVersion;
            }
            else
            {
                move.Vertex.Position = move.From;
            }
        }
    }

    /// <summary>
    /// План разрезания грани замкнутым контуром (рисование по грани, задача M):
    /// чистая валидация без мутаций. Контур обязан быть копланарным грани и без
    /// самопересечений; точки контура могут быть строго внутри грани (новые вершины),
    /// на её вершинах (переиспользование) и на её рёбрах (расщепление ребра с twin-парой,
    /// <see cref="HalfEdgeMesh.SplitEdge"/>). Обход приводится к CCW (нормаль внутренней
    /// грани — наружу). <see cref="Apply(SplitFacePlan)"/> строит внутреннюю грань и
    /// триангулированный ободок, <see cref="Revert(SplitFacePlan)"/> возвращает исходную
    /// грань с прежней идентичностью.
    /// </summary>
    public static SplitFacePlan PlanSplitFace(
        HalfEdgeMesh mesh,
        MeshFace face,
        IReadOnlyList<Vector3d> contour,
        double tolerance = DefaultToleranceMm)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(face);
        ArgumentNullException.ThrowIfNull(contour);
        if (tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Допуск не может быть отрицательным.");
        }

        (Vector3d[] Contour, FaceSplitGeometry.ContourAnchor[] Anchors) plan = FaceSplitGeometry.ValidateAndNormalize(
            mesh, face, contour, tolerance, out _, out Vector3d normal);
        return new SplitFacePlan(mesh, face, normal, plan.Contour, plan.Anchors, face.MaterialIndex, tolerance);
    }

    /// <summary>Применить план разрезания: создаёт вершины контура, внутреннюю грань и ободок.</summary>
    public static void Apply(SplitFacePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        plan.Apply();
    }

    /// <summary>Откатить план разрезания: возвращает исходную грань с прежней идентичностью.</summary>
    public static void Revert(SplitFacePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        plan.Revert();
    }

    /// <summary>
    /// Грани, зависящие от переносимых вершин (каскадное обновление соседних граней):
    /// каждая грань, кольцо которой содержит переносимую вершину, деформируется
    /// вместе с ней.
    /// </summary>
    public static IReadOnlyList<MeshFace> CollectDependentFaces(
        HalfEdgeMesh mesh,
        IEnumerable<MeshVertex> vertices)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(vertices);

        var set = new HashSet<MeshVertex>(vertices);
        var faces = new List<MeshFace>();
        foreach (MeshFace face in mesh.Faces)
        {
            foreach (MeshVertex vertex in mesh.GetRing(face))
            {
                if (set.Contains(vertex))
                {
                    faces.Add(face);
                    break;
                }
            }
        }

        return faces;
    }

    /// <summary>Центроид грани (среднее кольца вершин).</summary>
    public static Vector3d FaceCentroid(MeshFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        Vector3d sum = Vector3d.Zero;
        int count = 0;
        MeshHalfEdge edge = face.HalfEdge;
        do
        {
            sum += edge.Origin.Position;
            count++;
            edge = edge.Next!;
        }
        while (edge != face.HalfEdge);
        return count == 0 ? Vector3d.Zero : sum * (1.0 / count);
    }

    /// <summary>
    /// План трансформации вершин: семена (<paramref name="seeds"/>) и «склеенные»
    /// с ними по позиции вершины из <paramref name="glueScope"/> отображаются
    /// функцией <paramref name="map"/> (например, вращение/масштаб вокруг точки).
    /// </summary>
    public static IReadOnlyList<VertexMove> PlanTransform(
        IReadOnlyList<MeshVertex> seeds,
        IEnumerable<MeshVertex> glueScope,
        Func<Vector3d, Vector3d> map,
        double tolerance = DefaultToleranceMm)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        ArgumentNullException.ThrowIfNull(glueScope);
        ArgumentNullException.ThrowIfNull(map);
        if (tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Допуск не может быть отрицательным.");
        }

        var moves = new List<VertexMove>();
        var included = new HashSet<MeshVertex>();
        var seedPositions = new List<Vector3d>();

        foreach (MeshVertex seed in seeds)
        {
            if (seed is null)
            {
                throw new ArgumentException("Семена не содержат null.", nameof(seeds));
            }

            if (!included.Add(seed))
            {
                continue;
            }

            seedPositions.Add(seed.Position);
            moves.Add(new VertexMove(seed, seed.Position, map(seed.Position)));
        }

        double toleranceSquared = tolerance * tolerance;
        foreach (MeshVertex vertex in glueScope)
        {
            if (vertex is null || included.Contains(vertex))
            {
                continue;
            }

            if (!IsNearAny(vertex.Position, seedPositions, toleranceSquared))
            {
                continue;
            }

            included.Add(vertex);
            moves.Add(new VertexMove(vertex, vertex.Position, map(vertex.Position)));
        }

        return moves;
    }

    /// <summary>Снимок стёртой грани для восстановления (undo).</summary>
    /// <param name="Mesh">Меш, из которого удалена грань.</param>
    /// <param name="Face">Удалённая грань (полуребра сохранены как есть).</param>
    public readonly record struct FaceEraseRecord(HalfEdgeMesh Mesh, MeshFace Face);

    /// <summary>
    /// Стирание граней (Eraser): грани убираются из меша, возвращается набор
    /// записей для <see cref="RestoreFaces"/>. Повторяющиеся и чужие грани игнорируются.
    /// </summary>
    public static IReadOnlyList<FaceEraseRecord> EraseFaces(HalfEdgeMesh mesh, IEnumerable<MeshFace> faces)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(faces);

        var records = new List<FaceEraseRecord>();
        var seen = new HashSet<MeshFace>();
        foreach (MeshFace face in faces)
        {
            if (face is null || !seen.Add(face))
            {
                continue;
            }

            if (mesh.RemoveFace(face))
            {
                records.Add(new FaceEraseRecord(mesh, face));
            }
        }

        return records;
    }

    /// <summary>Восстановление стёртых граней (обратная операция к <see cref="EraseFaces"/>).</summary>
    public static void RestoreFaces(IReadOnlyList<FaceEraseRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        foreach (FaceEraseRecord record in records)
        {
            record.Mesh.RestoreFace(record.Face);
        }
    }

    /// <summary>
    /// Стирание рёбер: удаляются все грани, инцидентные каждому ребру
    /// (обе стороны twin-пары) — грань без замкнутого контура не сохраняется.
    /// </summary>
    public static IReadOnlyList<FaceEraseRecord> EraseEdges(HalfEdgeMesh mesh, IEnumerable<MeshHalfEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(edges);

        var faces = new List<MeshFace>();
        var seen = new HashSet<MeshFace>();
        foreach (MeshHalfEdge edge in edges)
        {
            if (edge is null)
            {
                continue;
            }

            if (edge.Face is { } face && seen.Add(face))
            {
                faces.Add(face);
            }

            if (edge.Twin?.Face is { } twinFace && seen.Add(twinFace))
            {
                faces.Add(twinFace);
            }
        }

        return EraseFaces(mesh, faces);
    }

    /// <summary>
    /// Уникальные рёбра граней: по одному полуребру на ребро (twin-пара не дублируется).
    /// </summary>
    public static IReadOnlyList<MeshHalfEdge> CollectEdges(IEnumerable<MeshFace> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);

        var result = new List<MeshHalfEdge>();
        var seen = new HashSet<MeshHalfEdge>();
        foreach (MeshFace face in faces)
        {
            if (face is null)
            {
                continue;
            }

            MeshHalfEdge start = face.HalfEdge;
            MeshHalfEdge edge = start;
            do
            {
                if (edge.Twin is { } twin)
                {
                    if (seen.Add(edge) && seen.Add(twin))
                    {
                        result.Add(edge);
                    }
                }
                else if (seen.Add(edge))
                {
                    result.Add(edge);
                }

                edge = edge.Next!;
            }
            while (edge != start);
        }

        return result;
    }

    /// <summary>
    /// Двугранный угол между гранями ребра в градусах (0 — сонаправлены,
    /// 180 — вывернуты); <c>false</c> — ребро на границе (нет пары граней).
    /// </summary>
    public static bool TryGetDihedralAngleDegrees(MeshHalfEdge edge, out double degrees)
    {
        ArgumentNullException.ThrowIfNull(edge);
        degrees = 0;
        if (edge.Face is not { } own || edge.Twin?.Face is not { } other)
        {
            return false;
        }

        Vector3d n1 = MeshNormals.ComputeFaceNormal(own).Normalized();
        Vector3d n2 = MeshNormals.ComputeFaceNormal(other).Normalized();
        double cosine = Math.Clamp(Vector3d.Dot(n1, n2), -1.0, 1.0);
        degrees = Math.Acos(cosine) * (180.0 / Math.PI);
        return true;
    }

    private static bool IsNearAny(Vector3d position, List<Vector3d> candidates, double toleranceSquared)
    {
        foreach (Vector3d candidate in candidates)
        {
            if ((position - candidate).LengthSquared() <= toleranceSquared)
            {
                return true;
            }
        }

        return false;
    }
}
