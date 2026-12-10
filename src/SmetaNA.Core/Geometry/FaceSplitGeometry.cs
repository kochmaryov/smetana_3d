namespace SmetaNA.Core.Geometry;

/// <summary>
/// Геометрия разрезания грани: проекция плоскости грани в 2D-кадр, предикаты
/// «внутри / на ребре / пересечение», валидация контура (до мутаций), поиск моста
/// между границей грани и внутренним контуром, декомпозиция ободка на регионы и
/// ушная триангуляция. Внутренняя деталь <see cref="MeshEditOps.PlanSplitFace"/> —
/// публичный контракт только у MeshEditOps.
/// </summary>
internal static class FaceSplitGeometry
{
    /// <summary>Порог площади (мм²): контур/ухо с меньшей площадью считается вырожденным.</summary>
    private const double AreaEpsilon = 1e-12;

    /// <summary>Точка в 2D-кадре плоскости грани.</summary>
    private readonly record struct P2(double X, double Y)
    {
        public static P2 operator -(P2 a, P2 b) => new(a.X - b.X, a.Y - b.Y);
    }

    /// <summary>Способ привязки точки контура к грани.</summary>
    internal enum ContourAnchorKind
    {
        /// <summary>Новая вершина строго внутри грани.</summary>
        NewVertex,

        /// <summary>Точка совпадает с существующей вершиной кольца грани (переиспользование).</summary>
        ExistingVertex,

        /// <summary>Точка лежит на ребре кольца грани — ребро расщепляется (<see cref="HalfEdgeMesh.SplitEdge"/>).</summary>
        EdgeSplit,
    }

    /// <summary>Привязка точки контура: способ, переиспользуемая вершина (если есть) и позиция.</summary>
    internal readonly record struct ContourAnchor(ContourAnchorKind Kind, MeshVertex? Vertex, Vector3d Position);

    private static double Cross(P2 a, P2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>
    /// Валидация контура и приведение к обходу CCW в плоскости грани. Чистая функция:
    /// меш не изменяется, при ошибке кидается исключение до любых мутаций.
    /// </summary>
    /// <returns>Нормализованные точки контура (CCW, в плоскости грани) и их привязки.</returns>
    internal static (Vector3d[] Contour, ContourAnchor[] Anchors) ValidateAndNormalize(
        HalfEdgeMesh mesh,
        MeshFace face,
        IReadOnlyList<Vector3d> contour,
        double tolerance,
        out IReadOnlyList<MeshVertex> outerRing,
        out Vector3d normal)
    {
        if (contour.Count < 3)
        {
            throw new ArgumentException("Контур требует минимум трёх точек.", nameof(contour));
        }

        bool faceInMesh = false;
        foreach (MeshFace candidate in mesh.Faces)
        {
            if (ReferenceEquals(candidate, face))
            {
                faceInMesh = true;
                break;
            }
        }

        if (!faceInMesh)
        {
            throw new ArgumentException("Грань не принадлежит мешу.", nameof(face));
        }

        outerRing = mesh.GetRing(face);
        if (outerRing.Count < 3)
        {
            throw new InvalidOperationException("Грань вырождена (менее трёх вершин).");
        }

        normal = MeshNormals.ComputeFaceNormal(face);
        if (normal.LengthSquared() <= 0)
        {
            throw new InvalidOperationException("Грань вырождена (нормаль не определена).");
        }

        Vector3d planeOrigin = outerRing[0].Position;

        // Копланарность: все точки контура в плоскости грани.
        foreach (Vector3d point in contour)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
            {
                throw new ArgumentException("Контур содержит нечисловые координаты.", nameof(contour));
            }

            if (Math.Abs(Vector3d.Dot(point - planeOrigin, normal)) > tolerance)
            {
                throw new InvalidOperationException("Контур не лежит в плоскости грани.");
            }
        }

        // Нулевые сегменты и повторяющиеся точки.
        for (int i = 0; i < contour.Count; i++)
        {
            Vector3d from = contour[i];
            Vector3d to = contour[(i + 1) % contour.Count];
            if ((to - from).Length() <= tolerance)
            {
                throw new InvalidOperationException("Контур содержит нулевой сегмент.");
            }

            for (int j = i + 1; j < contour.Count; j++)
            {
                if ((contour[j] - from).Length() <= tolerance)
                {
                    throw new InvalidOperationException("Контур содержит повторяющиеся точки.");
                }
            }
        }

        (Vector3d Origin, Vector3d U, Vector3d V) frame = PlaneFrame(outerRing, normal);
        List<P2> projRing = ProjectAll(outerRing, frame);

        // Обход контура — CCW в плоскости грани (нормаль внутренней грани наружу).
        var points = new List<Vector3d>(contour);
        List<P2> projected = ProjectPoints(points, frame);
        double area2 = SignedArea2(projected);
        if (Math.Abs(area2) <= AreaEpsilon)
        {
            throw new InvalidOperationException("Контур вырожден (нулевая площадь).");
        }

        if (area2 < 0)
        {
            points.Reverse();
            projected.Reverse();
        }

        // Привязка точек контура: существующая вершина → ребро грани → новая внутренняя вершина.
        var anchors = new ContourAnchor[projected.Count];
        for (int i = 0; i < projected.Count; i++)
        {
            MeshVertex? existing = null;
            foreach (MeshVertex vertex in outerRing)
            {
                if (Distance(projected[i], Project(vertex.Position, frame)) <= tolerance)
                {
                    existing = vertex;
                    break;
                }
            }

            if (existing is not null)
            {
                anchors[i] = new ContourAnchor(ContourAnchorKind.ExistingVertex, existing, points[i]);
                continue;
            }

            if (OnAnyEdge(projected[i], projRing, tolerance))
            {
                anchors[i] = new ContourAnchor(ContourAnchorKind.EdgeSplit, null, points[i]);
                continue;
            }

            if (!StrictlyInside(projected[i], projRing))
            {
                throw new InvalidOperationException("Контур вне грани.");
            }

            anchors[i] = new ContourAnchor(ContourAnchorKind.NewVertex, null, points[i]);
        }

        // Сегменты контура не пересекают границу грани и не проходят через её вершины.
        for (int i = 0; i < projected.Count; i++)
        {
            P2 from = projected[i];
            P2 to = projected[(i + 1) % projected.Count];
            for (int j = 0; j < projRing.Count; j++)
            {
                if (SegmentsIntersect(from, to, projRing[j], projRing[(j + 1) % projRing.Count]))
                {
                    throw new InvalidOperationException("Контур пересекает границу грани.");
                }
            }

            for (int j = 0; j < projRing.Count; j++)
            {
                P2 vertex = projRing[j];
                if (Distance(vertex, from) <= tolerance || Distance(vertex, to) <= tolerance)
                {
                    continue; // вершина — якорь сегмента
                }

                if (DistanceToSegment(vertex, from, to) <= tolerance)
                {
                    throw new InvalidOperationException("Контур проходит через вершину грани.");
                }
            }
        }

        // Самопересечения контура (несмежные сегменты).
        for (int i = 0; i < projected.Count; i++)
        {
            for (int j = i + 1; j < projected.Count; j++)
            {
                if (j == i + 1 || (i == 0 && j == projected.Count - 1))
                {
                    continue;
                }

                if (SegmentsIntersect(projected[i], projected[(i + 1) % projected.Count], projected[j], projected[(j + 1) % projected.Count]))
                {
                    throw new InvalidOperationException("Контур самопересекается.");
                }
            }
        }

        return ([.. points], anchors);
    }

    /// <summary>
    /// Триангуляция ободка: кольцо между границей грани и контуром. Если общих вершин
    /// нет (контур строго внутри) — мост соединяет внешнее кольцо с контуром и
    /// проходится в обе стороны (щель); если контур посажен на границу — ободок
    /// раскладывается на регионы между соседними общими вершинами. Каждый регион —
    /// простой многоугольник, который режется ушами. Создаёт грани через
    /// <see cref="HalfEdgeMesh.AddFace"/> (регистрация направленных рёбер и twin-пар —
    /// в самом меше).
    /// </summary>
    internal static List<MeshFace> TriangulateRim(
        HalfEdgeMesh mesh,
        IReadOnlyList<MeshVertex> outerRing,
        IReadOnlyList<MeshVertex> contourRing,
        Vector3d normal,
        int materialIndex,
        double tolerance)
    {
        (Vector3d Origin, Vector3d U, Vector3d V) frame = PlaneFrame(outerRing, normal);
        List<P2> outerPoints = ProjectAll(outerRing, frame);
        List<P2> contourPoints = ProjectAll(contourRing, frame);

        // Общие вершины (посадка контура на границу) — в порядке внешнего кольца.
        var shared = new List<MeshVertex>();
        foreach (MeshVertex vertex in outerRing)
        {
            if (IndexOfRef(contourRing, vertex) >= 0)
            {
                shared.Add(vertex);
            }
        }

        if (shared.Count == 0)
        {
            return TriangulateAnnulus(mesh, outerRing, contourRing, outerPoints, contourPoints, frame, materialIndex, tolerance);
        }

        var faces = new List<MeshFace>();
        int m = contourRing.Count;
        for (int i = 0; i < shared.Count; i++)
        {
            MeshVertex s = shared[i];
            MeshVertex sNext = shared[(i + 1) % shared.Count];
            var region = new List<MeshVertex>();

            // Внешняя дуга: от s до sNext включительно. При k = 1 дуга — всё кольцо
            // с замыкающей вершиной s (щель в точке касания, как у моста).
            int start = IndexOfRef(outerRing, s);
            int end = IndexOfRef(outerRing, sNext);
            if (ReferenceEquals(s, sNext))
            {
                for (int t = 0; t < outerRing.Count; t++)
                {
                    region.Add(outerRing[(start + t) % outerRing.Count]);
                }

                region.Add(s);
            }
            else
            {
                int steps = 0;
                for (int t = start; steps < outerRing.Count; t = (t + 1) % outerRing.Count)
                {
                    region.Add(outerRing[t]);
                    steps++;
                    if (t == end)
                    {
                        break;
                    }
                }
            }

            // Дуга контура: по часовой от sNext до s, без общих вершин (для k = 1 —
            // весь контур без s).
            int contourStart = (IndexOfRef(contourRing, sNext) - 1 + m) % m;
            int contourSteps = 0;
            for (int c = contourStart; contourSteps < m; c = (c - 1 + m) % m)
            {
                if (ReferenceEquals(contourRing[c], s))
                {
                    break;
                }

                region.Add(contourRing[c]);
                contourSteps++;
            }

            faces.AddRange(EarClip(mesh, region, frame, materialIndex));
        }

        return faces;
    }

    private static List<MeshFace> TriangulateAnnulus(
        HalfEdgeMesh mesh,
        IReadOnlyList<MeshVertex> outerRing,
        IReadOnlyList<MeshVertex> contourRing,
        List<P2> outerPoints,
        List<P2> contourPoints,
        (Vector3d Origin, Vector3d U, Vector3d V) frame,
        int materialIndex,
        double tolerance)
    {
        (int OuterIndex, int ContourIndex) bridge = FindBridge(outerPoints, contourPoints, tolerance);

        // Кольцо ободка: обход внешней границы от next(a) до a, мост a→b, контур по
        // часовой от b, мост b→a. Вершины моста повторяются (щель) — ушная триангуляция
        // обрабатывает копии по ссылке.
        var combined = new List<MeshVertex>(outerRing.Count + contourRing.Count + 2);
        int n = outerRing.Count;
        int m = contourRing.Count;
        for (int k = 1; k <= n; k++)
        {
            combined.Add(outerRing[(bridge.OuterIndex + k) % n]);
        }

        combined.Add(contourRing[bridge.ContourIndex]);
        for (int k = m - 1; k >= 1; k--)
        {
            combined.Add(contourRing[(bridge.ContourIndex + k) % m]);
        }

        combined.Add(contourRing[bridge.ContourIndex]);
        combined.Add(outerRing[bridge.OuterIndex]);

        return EarClip(mesh, combined, frame, materialIndex);
    }

    // --- проекция ---

    private static double Distance(P2 a, P2 b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static int IndexOfRef(IReadOnlyList<MeshVertex> vertices, MeshVertex target)
    {
        for (int i = 0; i < vertices.Count; i++)
        {
            if (ReferenceEquals(vertices[i], target))
            {
                return i;
            }
        }

        return -1;
    }

    private static (Vector3d Origin, Vector3d U, Vector3d V) PlaneFrame(IReadOnlyList<MeshVertex> ring, Vector3d normal)
    {
        Vector3d origin = ring[0].Position;
        Vector3d u = (ring[1].Position - origin).Normalized();
        Vector3d v = Vector3d.Cross(normal, u);
        return (origin, u, v);
    }

    private static P2 Project(Vector3d point, (Vector3d Origin, Vector3d U, Vector3d V) frame)
        => new(Vector3d.Dot(point - frame.Origin, frame.U), Vector3d.Dot(point - frame.Origin, frame.V));

    private static List<P2> ProjectAll(IReadOnlyList<MeshVertex> vertices, (Vector3d Origin, Vector3d U, Vector3d V) frame)
    {
        var result = new List<P2>(vertices.Count);
        foreach (MeshVertex vertex in vertices)
        {
            result.Add(Project(vertex.Position, frame));
        }

        return result;
    }

    private static List<P2> ProjectPoints(IReadOnlyList<Vector3d> points, (Vector3d Origin, Vector3d U, Vector3d V) frame)
    {
        var result = new List<P2>(points.Count);
        foreach (Vector3d point in points)
        {
            result.Add(Project(point, frame));
        }

        return result;
    }

    // --- предикаты ---

    private static double SignedArea2(IReadOnlyList<P2> ring)
    {
        double area = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            P2 a = ring[i];
            P2 b = ring[(i + 1) % ring.Count];
            area += a.X * b.Y - b.X * a.Y;
        }

        return area;
    }

    /// <summary>Строго внутри многоугольника (правило полуоткрытого луча); точки на рёбрах — вне.</summary>
    private static bool StrictlyInside(P2 point, IReadOnlyList<P2> ring)
    {
        bool inside = false;
        for (int i = 0; i < ring.Count; i++)
        {
            P2 a = ring[i];
            P2 b = ring[(i + 1) % ring.Count];
            if ((a.Y > point.Y) != (b.Y > point.Y))
            {
                double x = a.X + (point.Y - a.Y) / (b.Y - a.Y) * (b.X - a.X);
                if (x > point.X)
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }

    private static bool InsideOrOnBoundary(P2 point, IReadOnlyList<P2> ring, double tolerance)
        => OnAnyEdge(point, ring, tolerance) || StrictlyInside(point, ring);

    private static bool OnAnyEdge(P2 point, IReadOnlyList<P2> ring, double tolerance)
    {
        for (int i = 0; i < ring.Count; i++)
        {
            if (DistanceToSegment(point, ring[i], ring[(i + 1) % ring.Count]) <= tolerance)
            {
                return true;
            }
        }

        return false;
    }

    private static double DistanceToSegment(P2 point, P2 a, P2 b)
    {
        double abx = b.X - a.X;
        double aby = b.Y - a.Y;
        double lengthSquared = abx * abx + aby * aby;
        if (lengthSquared <= 0)
        {
            double dx = point.X - a.X;
            double dy = point.Y - a.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        double t = ((point.X - a.X) * abx + (point.Y - a.Y) * aby) / lengthSquared;
        t = Math.Clamp(t, 0, 1);
        double px = point.X - (a.X + t * abx);
        double py = point.Y - (a.Y + t * aby);
        return Math.Sqrt(px * px + py * py);
    }

    /// <summary>Пересечение сегментов: собственное пересечение или коллинеарное перекрытие.</summary>
    private static bool SegmentsIntersect(P2 a1, P2 a2, P2 b1, P2 b2)
    {
        double d1 = Cross(b1 - a1, a2 - a1);
        double d2 = Cross(b2 - a1, a2 - a1);
        double d3 = Cross(a1 - b1, b2 - b1);
        double d4 = Cross(a2 - b1, b2 - b1);

        if (d1 == 0 && d2 == 0 && d3 == 0 && d4 == 0)
        {
            const double overlapTolerance = 1e-9;
            return DistanceToSegment(b1, a1, a2) <= overlapTolerance
                || DistanceToSegment(b2, a1, a2) <= overlapTolerance
                || DistanceToSegment(a1, b1, b2) <= overlapTolerance
                || DistanceToSegment(a2, b1, b2) <= overlapTolerance;
        }

        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0))
            && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    /// <summary>Точка внутри треугольника или на его рёбрах (для проверки пустоты уха).</summary>
    private static bool InTriangleOrBoundary(P2 point, P2 a, P2 b, P2 c, double tolerance)
    {
        double d1 = Cross(b - a, point - a);
        double d2 = Cross(c - b, point - b);
        double d3 = Cross(a - c, point - c);
        bool hasNegative = d1 < 0 || d2 < 0 || d3 < 0;
        bool hasPositive = d1 > 0 || d2 > 0 || d3 > 0;
        if (!(hasNegative && hasPositive))
        {
            return true;
        }

        return DistanceToSegment(point, a, b) <= tolerance
            || DistanceToSegment(point, b, c) <= tolerance
            || DistanceToSegment(point, c, a) <= tolerance;
    }

    // --- мост ---

    private static (int Outer, int Contour) FindBridge(List<P2> outer, List<P2> contour, double tolerance)
    {
        for (int i = 0; i < outer.Count; i++)
        {
            for (int j = 0; j < contour.Count; j++)
            {
                if (IsBridge(outer[i], contour[j], outer, contour, i, j, tolerance))
                {
                    return (i, j);
                }
            }
        }

        throw new InvalidOperationException("Не удалось построить мост между контуром и границей грани.");
    }

    private static bool IsBridge(
        P2 from,
        P2 to,
        List<P2> outer,
        List<P2> contour,
        int outerIndex,
        int contourIndex,
        double tolerance)
    {
        // Не пересекает рёбра колец (касание разрешено только в конечных точках from/to).
        for (int i = 0; i < outer.Count; i++)
        {
            int next = (i + 1) % outer.Count;
            if (i == outerIndex || next == outerIndex)
            {
                continue;
            }

            if (SegmentsIntersect(from, to, outer[i], outer[next]))
            {
                return false;
            }
        }

        for (int j = 0; j < contour.Count; j++)
        {
            int next = (j + 1) % contour.Count;
            if (j == contourIndex || next == contourIndex)
            {
                continue;
            }

            if (SegmentsIntersect(from, to, contour[j], contour[next]))
            {
                return false;
            }
        }

        // Не проходит через другие вершины колец.
        for (int i = 0; i < outer.Count; i++)
        {
            if (i != outerIndex && DistanceToSegment(outer[i], from, to) <= tolerance)
            {
                return false;
            }
        }

        for (int j = 0; j < contour.Count; j++)
        {
            if (j != contourIndex && DistanceToSegment(contour[j], from, to) <= tolerance)
            {
                return false;
            }
        }

        // Середина моста — в кольце (внутри внешней границы и вне контура).
        P2 middle = new((from.X + to.X) / 2, (from.Y + to.Y) / 2);
        if (OnAnyEdge(middle, outer, tolerance) || !StrictlyInside(middle, outer))
        {
            return false;
        }

        if (InsideOrOnBoundary(middle, contour, tolerance))
        {
            return false;
        }

        return true;
    }

    // --- ушная триангуляция ---

    private static List<MeshFace> EarClip(
        HalfEdgeMesh mesh,
        List<MeshVertex> ring,
        (Vector3d Origin, Vector3d U, Vector3d V) frame,
        int materialIndex)
    {
        var faces = new List<MeshFace>();
        while (ring.Count > 3)
        {
            bool clipped = false;
            for (int i = 0; i < ring.Count; i++)
            {
                int prevIndex = (i - 1 + ring.Count) % ring.Count;
                int nextIndex = (i + 1) % ring.Count;
                MeshVertex prev = ring[prevIndex];
                MeshVertex cur = ring[i];
                MeshVertex next = ring[nextIndex];
                P2 pointPrev = Project(prev.Position, frame);
                P2 pointCur = Project(cur.Position, frame);
                P2 pointNext = Project(next.Position, frame);

                // Ухо: левый поворот (CCW) с ненулевой площадью.
                double cross = Cross(pointCur - pointPrev, pointNext - pointCur);
                if (cross <= AreaEpsilon)
                {
                    continue;
                }

                // Ухо пустое: ни одна вершина не внутри и не на рёбрах треугольника.
                bool empty = true;
                for (int j = 0; j < ring.Count; j++)
                {
                    if (j == i || j == prevIndex || j == nextIndex)
                    {
                        continue;
                    }

                    P2 candidate = Project(ring[j].Position, frame);
                    if (ReferenceEquals(ring[j], prev) || ReferenceEquals(ring[j], cur) || ReferenceEquals(ring[j], next))
                    {
                        continue; // копия вершины моста (щель) — тот же объект в кольце дважды
                    }

                    if (InTriangleOrBoundary(candidate, pointPrev, pointCur, pointNext, 1e-9))
                    {
                        empty = false;
                        break;
                    }
                }

                if (!empty)
                {
                    continue;
                }

                MeshFace face = mesh.AddFace([prev, cur, next]);
                face.MaterialIndex = materialIndex;
                faces.Add(face);
                ring.RemoveAt(i);
                clipped = true;
                break;
            }

            if (!clipped)
            {
                throw new InvalidOperationException("Не удалось триангулировать ободок разрезанной грани.");
            }
        }

        P2 final0 = Project(ring[0].Position, frame);
        P2 final1 = Project(ring[1].Position, frame);
        P2 final2 = Project(ring[2].Position, frame);
        if (Cross(final1 - final0, final2 - final1) <= AreaEpsilon)
        {
            throw new InvalidOperationException("Триангуляция ободка вырождена.");
        }

        MeshFace last = mesh.AddFace([ring[0], ring[1], ring[2]]);
        last.MaterialIndex = materialIndex;
        faces.Add(last);
        return faces;
    }
}
