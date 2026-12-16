namespace SmetaNA.Core.Geometry;

/// <summary>
/// Дополнения топологии меша для инструментов рисования (задача 2.1):
/// проволочные рёбра (wire — не принадлежат ни одной грани), «надевание» грани
/// на замкнутый контур и обратные операции для команд истории (undo/redo).
/// <para>
/// Проволочное ребро — пара полуребёр «туда/обратно», связанных как twin и
/// образующих 2-цикл <see cref="MeshHalfEdge.Next"/>/<see cref="MeshHalfEdge.Prev"/>:
/// конец каждого полуребра — <c>Next.Origin</c>, поэтому рёбра участвуют в
/// каркасной отрисовке и в привязках (см. <c>InferenceSceneBuilder</c>).
/// Грань заполняет контур: его «прямые» полуребра становятся кольцом грани,
/// «обратные» остаются внешней границей. Снять грань — <see cref="DetachFace"/>,
/// удалить ребро — <see cref="RemoveWireEdge"/>.
/// </para>
/// </summary>
public sealed partial class HalfEdgeMesh
{
    /// <summary>
    /// Проволочное ребро между двумя вершинами: пара полуребёр без граней.
    /// Оба направления заносятся в регистр рёбер (повтор — ошибка).
    /// </summary>
    /// <param name="from">Начало «прямого» полуребра.</param>
    /// <param name="to">Конец «прямого» полуребра.</param>
    /// <returns>Пара полуребёр: прямое и обратное.</returns>
    public (MeshHalfEdge Forward, MeshHalfEdge Reverse) AddWireEdge(MeshVertex from, MeshVertex to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (ReferenceEquals(from, to))
        {
            throw new ArgumentException("Проволочное ребро требует двух разных вершин.", nameof(to));
        }

        if (!_vertices.Contains(from) || !_vertices.Contains(to))
        {
            throw new ArgumentException("Вершины ребра должны принадлежать мешу.");
        }

        if (_directedEdges.ContainsKey((from, to)) || _directedEdges.ContainsKey((to, from)))
        {
            throw new InvalidOperationException("Ребро между вершинами уже существует — меш не 2-манифолден.");
        }

        var forward = new MeshHalfEdge { Origin = from };
        var reverse = new MeshHalfEdge { Origin = to };
        forward.Twin = reverse;
        reverse.Twin = forward;
        forward.Next = reverse;
        forward.Prev = reverse;
        reverse.Next = forward;
        reverse.Prev = forward;

        _halfEdges.Add(forward);
        _halfEdges.Add(reverse);
        _directedEdges[(from, to)] = forward;
        _directedEdges[(to, from)] = reverse;
        from.HalfEdge ??= forward;
        to.HalfEdge ??= reverse;
        OnTopologyChanged();
        return (forward, reverse);
    }

    /// <summary>
    /// Надеть грань на замкнутый контур проволочных полуребёр: кольцо грани
    /// образуют переданные полуребра в порядке обхода (конец каждого — начало
    /// следующего), обратные полуребра становятся внешней границей.
    /// </summary>
    /// <param name="ring">Кольцо полуребёр «туда» (минимум 3, без повторов).</param>
    /// <returns>Созданная грань.</returns>
    public MeshFace FillLoop(IReadOnlyList<MeshHalfEdge> ring)
    {
        ArgumentNullException.ThrowIfNull(ring);
        if (ring.Count < 3)
        {
            throw new ArgumentException("Контур грани требует минимум трёх полуребёр.", nameof(ring));
        }

        var vertices = new HashSet<MeshVertex>();
        var used = new HashSet<MeshHalfEdge>();
        for (int i = 0; i < ring.Count; i++)
        {
            MeshHalfEdge edge = ring[i] ?? throw new ArgumentException("Контур не может содержать null.", nameof(ring));
            MeshHalfEdge twin = edge.Twin
                ?? throw new ArgumentException("Полуребро контура не имеет пары.", nameof(ring));
            if (edge.Face is not null || twin.Face is not null)
            {
                throw new ArgumentException("Полуребро контура уже принадлежит грани.", nameof(ring));
            }

            if (!used.Add(edge))
            {
                throw new ArgumentException("Контур содержит повторяющиеся полуребра.", nameof(ring));
            }

            if (!vertices.Add(edge.Origin))
            {
                throw new ArgumentException("Контур содержит повторяющиеся вершины.", nameof(ring));
            }

            MeshHalfEdge next = ring[(i + 1) % ring.Count];
            if (!ReferenceEquals(twin.Origin, next.Origin))
            {
                throw new ArgumentException("Полуребра контура идут не по порядку (конец не совпадает с началом следующего).", nameof(ring));
            }
        }

        foreach (MeshHalfEdge edge in used)
        {
            if (used.Contains(edge.Twin!))
            {
                throw new ArgumentException("Контур не может содержать оба направления одного ребра.", nameof(ring));
            }
        }

        var face = new MeshFace { HalfEdge = ring[0] };
        for (int i = 0; i < ring.Count; i++)
        {
            MeshHalfEdge edge = ring[i];
            edge.Face = face;
            edge.Next = ring[(i + 1) % ring.Count];
            edge.Prev = ring[(i + ring.Count - 1) % ring.Count];
        }

        // обратные полуребра — внешняя граница, обход в обратном порядке
        for (int i = 0; i < ring.Count; i++)
        {
            MeshHalfEdge twin = ring[i].Twin!;
            twin.Next = ring[(i + ring.Count - 1) % ring.Count].Twin;
            twin.Prev = ring[(i + 1) % ring.Count].Twin;
        }

        _faces.Add(face);
        _faceSet.Add(face);
        OnTopologyChanged();
        return face;
    }

    /// <summary>
    /// Снять грань с контура: полуребра снова становятся проволочными (2-циклы
    /// пар восстанавливаются). Грань, делящая ребро с другой гранью, не
    /// поддерживается — такие рёбра остаются топологией граней.
    /// </summary>
    public void DetachFace(MeshFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (!_faces.Remove(face))
        {
            throw new ArgumentException("Грань не принадлежит мешу.", nameof(face));
        }

        _faceSet.Remove(face);
        OnTopologyChanged();

        var ring = new List<MeshHalfEdge>();
        MeshHalfEdge edge = face.HalfEdge;
        do
        {
            ring.Add(edge);
            edge = edge.Next!;
        }
        while (edge != face.HalfEdge);

        foreach (MeshHalfEdge current in ring)
        {
            if (current.Twin is { Face: not null })
            {
                _faces.Add(face);
                _faceSet.Add(face);
                throw new InvalidOperationException("Грань делит ребро с другой гранью — снятие не поддерживается.");
            }
        }

        foreach (MeshHalfEdge current in ring)
        {
            MeshHalfEdge twin = current.Twin!;
            current.Face = null;
            current.Next = twin;
            current.Prev = twin;
            twin.Next = current;
            twin.Prev = current;
        }
    }

    /// <summary>
    /// Удалить проволочное ребро (пару полуребёр). Ребро, принадлежащее хотя бы
    /// одной грани, удалить нельзя.
    /// </summary>
    public void RemoveWireEdge(MeshHalfEdge forward)
    {
        ArgumentNullException.ThrowIfNull(forward);
        MeshHalfEdge reverse = forward.Twin
            ?? throw new ArgumentException("Полуребро не имеет пары — проволочного ребра нет.", nameof(forward));
        if (forward.Face is not null || reverse.Face is not null)
        {
            throw new ArgumentException("Ребро принадлежит грани — удаление проволочного ребра невозможно.", nameof(forward));
        }

        if (!ReferenceEquals(forward.Next, reverse) || !ReferenceEquals(reverse.Next, forward))
        {
            throw new ArgumentException("Полуребра не образуют проволочную пару.", nameof(forward));
        }

        if (!_halfEdges.Remove(forward) || !_halfEdges.Remove(reverse))
        {
            throw new ArgumentException("Полуребро не принадлежит мешу.", nameof(forward));
        }

        if (_directedEdges.TryGetValue((forward.Origin, reverse.Origin), out MeshHalfEdge? registered)
            && ReferenceEquals(registered, forward))
        {
            _directedEdges.Remove((forward.Origin, reverse.Origin));
        }

        if (_directedEdges.TryGetValue((reverse.Origin, forward.Origin), out registered)
            && ReferenceEquals(registered, reverse))
        {
            _directedEdges.Remove((reverse.Origin, forward.Origin));
        }

        RefreshVertexHalfEdge(forward.Origin);
        RefreshVertexHalfEdge(reverse.Origin);
        OnTopologyChanged();
    }

    /// <summary>
    /// Пара «полуребро грани — снятое обратное проволочное полуребро» границы:
    /// снимок для <see cref="RestoreBoundary"/>.
    /// </summary>
    /// <param name="FaceEdge">Полуребро кольца грани.</param>
    /// <param name="WireEdge">Обратное проволочное полуребро (внешняя граница).</param>
    public readonly record struct BoundaryEdgePair(MeshHalfEdge FaceEdge, MeshHalfEdge WireEdge);

    /// <summary>
    /// Снять с грани свободную границу: обратные проволочные полуребра кольца
    /// убираются из меша, освобождая обратные направления рёбер. Нужно для
    /// выдавливания: стенки занимают обратные направления, поэтому висящая
    /// проволочная граница нарисованной фигуры более не нужна.
    /// </summary>
    /// <returns>Снятые пары — для восстановления (<see cref="RestoreBoundary"/>).</returns>
    public IReadOnlyList<BoundaryEdgePair> DetachBoundary(MeshFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        var pairs = new List<BoundaryEdgePair>();
        foreach (MeshHalfEdge edge in MeshTraversal.EnumerateRing(face))
        {
            if (edge.Twin is not { } twin)
            {
                continue;
            }

            if (twin.Face is not null)
            {
                throw new InvalidOperationException("Ребро грани разделено со смежной гранью — граница не свободна.");
            }

            var key = (twin.Origin, edge.Origin);
            if (_directedEdges.TryGetValue(key, out MeshHalfEdge? registered) && ReferenceEquals(registered, twin))
            {
                _directedEdges.Remove(key);
            }

            if (!_halfEdges.Remove(twin))
            {
                throw new ArgumentException("Проволочное полуребро границы не принадлежит мешу.", nameof(face));
            }

            edge.Twin = null;
            RefreshVertexHalfEdge(twin.Origin);
            pairs.Add(new BoundaryEdgePair(edge, twin));
        }

        OnTopologyChanged();
        return pairs;
    }

    /// <summary>
    /// Вернуть снятую границу грани (обратная операция к <see cref="DetachBoundary"/>).
    /// Обратные направления рёбер должны быть свободны (стенки выдавливания уже удалены).
    /// </summary>
    public void RestoreBoundary(IReadOnlyList<BoundaryEdgePair> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        foreach (BoundaryEdgePair pair in pairs)
        {
            MeshHalfEdge faceEdge = pair.FaceEdge;
            MeshHalfEdge wire = pair.WireEdge;
            var key = (wire.Origin, faceEdge.Origin);
            if (_directedEdges.ContainsKey(key))
            {
                throw new InvalidOperationException("Обратное направление ребра занято — меш невалиден.");
            }

            _directedEdges[key] = wire;
            _halfEdges.Add(wire);
            faceEdge.Twin = wire;
            wire.Twin = faceEdge;
            if (wire.Origin.HalfEdge is null)
            {
                wire.Origin.HalfEdge = wire;
            }
        }

        OnTopologyChanged();
    }

    /// <summary>Исходящее полуребро вершины после удалений (или <c>null</c>).</summary>
    private void RefreshVertexHalfEdge(MeshVertex vertex)
    {
        MeshHalfEdge? replacement = null;
        foreach (MeshHalfEdge edge in _halfEdges)
        {
            if (ReferenceEquals(edge.Origin, vertex))
            {
                replacement = edge;
                break;
            }
        }

        vertex.HalfEdge = replacement;
    }

    /// <summary>
    /// Расщепить ребро грани точкой (посадка контура на ребро, задача M): ребро
    /// e = (A→B) кольца грани заменяется парой (A→P)+(P→B), twin-ребро — парой
    /// (B→P)+(P→A) в кольце соседней грани (или проволочной границы). Новая вершина
    /// вставляется в кольца обеих граней, реестр направленных рёбер обновляется,
    /// флаги сглаживания наследуются. Обратная операция — <see cref="MergeEdge"/>.
    /// </summary>
    /// <param name="edge">Полуребро кольца грани (A→B); после вызова оно же — (A→P).</param>
    /// <param name="position">Позиция точки расщепления — обязана лежать на отрезке A–B.</param>
    /// <returns>Созданная вершина P.</returns>
    public MeshVertex SplitEdge(MeshHalfEdge edge, Vector3d position)
    {
        ArgumentNullException.ThrowIfNull(edge);
        if (edge.Face is null)
        {
            throw new ArgumentException("Ребро не принадлежит грани.", nameof(edge));
        }

        if (edge.Next is null || edge.Prev is null)
        {
            throw new ArgumentException("Ребро не входит в кольцо грани.", nameof(edge));
        }

        MeshHalfEdge twin = edge.Twin
            ?? throw new ArgumentException("Ребро без пары — расщепление невозможно.", nameof(edge));
        if (twin.Next is null || twin.Prev is null)
        {
            throw new ArgumentException("Twin-ребро не входит в кольцо.", nameof(edge));
        }

        MeshVertex a = edge.Origin;
        MeshVertex b = edge.Next.Origin;
        if (ReferenceEquals(a, b))
        {
            throw new InvalidOperationException("Ребро вырождено.");
        }

        double edgeLength = (b.Position - a.Position).Length();
        if (edgeLength <= 0
            || DistanceToSegment(position, a.Position, b.Position) > MeshEditOps.DefaultToleranceMm
            || (position - a.Position).Length() <= MeshEditOps.DefaultToleranceMm
            || (position - b.Position).Length() <= MeshEditOps.DefaultToleranceMm)
        {
            throw new ArgumentException("Точка расщепления должна лежать строго внутри ребра.", nameof(position));
        }

        MeshVertex p = AddVertex(position);

        // Сторона грани: e = (A→B) → e = (A→P), e2 = (P→B).
        MeshHalfEdge e2 = new MeshHalfEdge { Origin = p, Face = edge.Face, Next = edge.Next, Prev = edge };
        e2.IsSmooth = edge.IsSmooth;
        e2.IsSoft = edge.IsSoft;
        edge.Next.Prev = e2;
        edge.Next = e2;

        // Сторона twin: t = (B→A) → t = (B→P), t2 = (P→A).
        MeshHalfEdge t2 = new MeshHalfEdge { Origin = p, Face = twin.Face, Next = twin.Next, Prev = twin };
        t2.IsSmooth = twin.IsSmooth;
        t2.IsSoft = twin.IsSoft;
        twin.Next.Prev = t2;
        twin.Next = t2;

        // Twin-пары: (A→P) ↔ (P→A), (B→P) ↔ (P→B).
        edge.Twin = t2;
        t2.Twin = edge;
        twin.Twin = e2;
        e2.Twin = twin;

        // Реестр направленных рёбер.
        if (_directedEdges.TryGetValue((a, b), out MeshHalfEdge? mapped) && ReferenceEquals(mapped, edge))
        {
            _directedEdges.Remove((a, b));
        }

        if (_directedEdges.TryGetValue((b, a), out mapped) && ReferenceEquals(mapped, twin))
        {
            _directedEdges.Remove((b, a));
        }

        _directedEdges[(a, p)] = edge;
        _directedEdges[(p, b)] = e2;
        _directedEdges[(b, p)] = twin;
        _directedEdges[(p, a)] = t2;

        _halfEdges.Add(e2);
        _halfEdges.Add(t2);
        p.HalfEdge = e2;
        return p;
    }

    /// <summary>
    /// Слить вершину расщепления обратно (обратная операция к <see cref="SplitEdge"/>):
    /// пары (A→P)+(P→B) и (B→P)+(P→A) в кольцах двух граней заменяются рёбрами
    /// (A→B)/(B→A), вершина P удаляется из меша, реестр обновляется.
    /// </summary>
    /// <param name="vertex">Вершина расщепления с ровно двумя исходящими полуребрами.</param>
    public void MergeEdge(MeshVertex vertex)
    {
        ArgumentNullException.ThrowIfNull(vertex);

        // Быстрый путь O(1): SplitEdge выставляет vertex.HalfEdge = e2 = (P→B),
        // второй исходящий полуребер t2 = (P→A) — это u.Twin.Next (инвариант кольца).
        MeshHalfEdge? u = vertex.HalfEdge is { } candidate && ReferenceEquals(candidate.Origin, vertex)
            ? candidate
            : null;
        MeshHalfEdge? v = u?.Twin?.Next;
        if (u is null || v is null
            || u.Twin is null || v.Twin is null
            || !ReferenceEquals(u.Twin.Next, v) || !ReferenceEquals(v.Twin.Next, u))
        {
            (u, v) = FindOutgoingPair(vertex);
        }

        if (u.Twin is not { } tu || v.Twin is not { } tv || u.Next is null || v.Next is null)
        {
            throw new InvalidOperationException("Расщеплённое ребро не образует twin-пар.");
        }

        // Инвариант расщепления (SplitEdge): u.Twin.Next == v и v.Twin.Next == u —
        // u = (P→B), v = (P→A), tv = (A→P) в кольце грани, tu = (B→P) в twin-кольце.
        if (!ReferenceEquals(u.Twin.Next, v) || !ReferenceEquals(v.Twin.Next, u))
        {
            throw new InvalidOperationException("Вершина не является точкой расщепления ребра (кольца не соответствуют SplitEdge).");
        }

        MeshVertex tvOrigin = tv.Origin;        // A
        MeshVertex tuOrigin = tu.Origin;        // B
        MeshVertex uNextOrigin = u.Next.Origin; // B (после (P→B) в кольце грани)
        MeshVertex vNextOrigin = v.Next.Origin; // A (после (P→A) в twin-кольце)

        // tv = (A→P) → (A→B): Next = u.Next;  tu = (B→P) → (B→A): Next = v.Next.
        tv.Next = u.Next;
        u.Next.Prev = tv;
        tu.Next = v.Next;
        v.Next.Prev = tu;
        tv.Twin = tu;
        tu.Twin = tv;

        if (_directedEdges.TryGetValue((tvOrigin, vertex), out MeshHalfEdge? mapped) && ReferenceEquals(mapped, tv))
        {
            _directedEdges.Remove((tvOrigin, vertex));
        }

        if (_directedEdges.TryGetValue((tuOrigin, vertex), out mapped) && ReferenceEquals(mapped, tu))
        {
            _directedEdges.Remove((tuOrigin, vertex));
        }

        if (_directedEdges.TryGetValue((vertex, uNextOrigin), out mapped) && ReferenceEquals(mapped, u))
        {
            _directedEdges.Remove((vertex, uNextOrigin));
        }

        if (_directedEdges.TryGetValue((vertex, vNextOrigin), out mapped) && ReferenceEquals(mapped, v))
        {
            _directedEdges.Remove((vertex, vNextOrigin));
        }

        if (tv.Face is null || _faceSet.Contains(tv.Face))
        {
            _directedEdges[(tvOrigin, uNextOrigin)] = tv;
        }

        if (tu.Face is null || _faceSet.Contains(tu.Face))
        {
            _directedEdges[(tuOrigin, vNextOrigin)] = tu;
        }

        _halfEdges.Remove(u);
        _halfEdges.Remove(v);
        RemoveVertex(vertex);
    }

    /// <summary>Два исходящих полуребра вершины расщепления (запасной поиск сканированием).</summary>
    private (MeshHalfEdge, MeshHalfEdge) FindOutgoingPair(MeshVertex vertex)
    {
        var outgoing = new List<MeshHalfEdge>(2);
        foreach (MeshHalfEdge edge in _halfEdges)
        {
            if (ReferenceEquals(edge.Origin, vertex))
            {
                outgoing.Add(edge);
            }
        }

        if (outgoing.Count != 2)
        {
            throw new InvalidOperationException("Вершина не является точкой расщепления ребра (ожидается ровно два исходящих полуребра).");
        }

        return (outgoing[0], outgoing[1]);
    }

    private static double DistanceToSegment(Vector3d point, Vector3d a, Vector3d b)
    {
        Vector3d ab = b - a;
        double lengthSquared = ab.LengthSquared();
        if (lengthSquared <= 0)
        {
            return (point - a).Length();
        }

        double t = Vector3d.Dot(point - a, ab) / lengthSquared;
        t = Math.Clamp(t, 0, 1);
        return (point - (a + ab * t)).Length();
    }
}
