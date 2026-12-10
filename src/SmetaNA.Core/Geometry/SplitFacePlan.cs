namespace SmetaNA.Core.Geometry;

/// <summary>
/// План разрезания грани замкнутым контуром — чистый результат
/// <see cref="MeshEditOps.PlanSplitFace"/>. <see cref="MeshEditOps.Apply(SplitFacePlan)"/>
/// снимает исходную грань и строит вершины контура (новые внутренние, переиспользованные
/// и точки расщепления рёбер), внутреннюю грань и триангулированный ободок;
/// <see cref="MeshEditOps.Revert(SplitFacePlan)"/> возвращает исходную грань с прежней
/// идентичностью. Apply → Revert → Apply тождественны (проверяется тестами).
/// </summary>
public sealed class SplitFacePlan
{
    private readonly HalfEdgeMesh _mesh;
    private readonly MeshFace _face;
    private readonly Vector3d _normal;
    private readonly Vector3d[] _contour;
    private readonly FaceSplitGeometry.ContourAnchor[] _anchors;
    private readonly int _materialIndex;
    private readonly double _tolerance;

    private List<MeshVertex>? _createdVertices;
    private List<MeshVertex>? _splitVertices;
    private List<MeshFace>? _createdFaces;

    internal SplitFacePlan(
        HalfEdgeMesh mesh,
        MeshFace face,
        Vector3d normal,
        Vector3d[] contour,
        FaceSplitGeometry.ContourAnchor[] anchors,
        int materialIndex,
        double tolerance)
    {
        _mesh = mesh;
        _face = face;
        _normal = normal;
        _contour = contour;
        _anchors = anchors;
        _materialIndex = materialIndex;
        _tolerance = tolerance;
    }

    /// <summary>План применён к мешу.</summary>
    public bool IsApplied => _createdFaces is not null;

    /// <summary>Разрезаемая грань: после Apply снята с меша, после Revert возвращена.</summary>
    public MeshFace TargetFace => _face;

    /// <summary>Внутренняя грань (регион контура); null до Apply.</summary>
    public MeshFace? InnerFace => _createdFaces is { Count: > 0 } ? _createdFaces[0] : null;

    /// <summary>Грани ободка (триангуляция кольца между границей грани и контуром); пусто до Apply.</summary>
    public IReadOnlyList<MeshFace> RimFaces => _createdFaces is { Count: > 0 } ? _createdFaces.Skip(1).ToArray() : [];

    internal void Apply()
    {
        if (IsApplied)
        {
            throw new InvalidOperationException("План уже применён.");
        }

        bool faceInMesh = false;
        foreach (MeshFace candidate in _mesh.Faces)
        {
            if (ReferenceEquals(candidate, _face))
            {
                faceInMesh = true;
                break;
            }
        }

        if (!faceInMesh)
        {
            throw new InvalidOperationException("Исходная грань не принадлежит мешу.");
        }

        // 1. Расщепление рёбер, на которые посажены точки контура (грань ещё в меше —
        //    реестр и twin-пары согласованы).
        var splitVertices = new List<MeshVertex>();
        foreach (FaceSplitGeometry.ContourAnchor anchor in _anchors)
        {
            if (anchor.Kind != FaceSplitGeometry.ContourAnchorKind.EdgeSplit)
            {
                continue;
            }

            MeshHalfEdge? target = FindRingEdgeContaining(anchor.Position);
            if (target is null)
            {
                throw new InvalidOperationException("Не найдено ребро грани для точки расщепления.");
            }

            splitVertices.Add(_mesh.SplitEdge(target, anchor.Position));
        }

        // 2. Вершины контура: переиспользованные, точки расщепления, новые внутренние.
        var contourVertices = new List<MeshVertex>(_anchors.Length);
        var createdVertices = new List<MeshVertex>();
        int splitIndex = 0;
        foreach (FaceSplitGeometry.ContourAnchor anchor in _anchors)
        {
            switch (anchor.Kind)
            {
                case FaceSplitGeometry.ContourAnchorKind.ExistingVertex:
                    contourVertices.Add(anchor.Vertex!);
                    break;
                case FaceSplitGeometry.ContourAnchorKind.EdgeSplit:
                    contourVertices.Add(splitVertices[splitIndex++]);
                    break;
                default:
                    MeshVertex vertex = _mesh.AddVertex(anchor.Position);
                    contourVertices.Add(vertex);
                    createdVertices.Add(vertex);
                    break;
            }
        }

        // 3. Кольцо грани после расщеплений, затем снятие исходной грани.
        IReadOnlyList<MeshVertex> outerRing = _mesh.GetRing(_face);
        _mesh.RemoveFace(_face);

        // 4. Внутренняя грань и ободок.
        MeshFace inner = _mesh.AddFace(contourVertices);
        inner.MaterialIndex = _materialIndex;
        List<MeshFace> rim = FaceSplitGeometry.TriangulateRim(_mesh, outerRing, contourVertices, _normal, _materialIndex, _tolerance);

        _createdVertices = createdVertices;
        _splitVertices = splitVertices;
        _createdFaces = [inner, .. rim];
    }

    internal void Revert()
    {
        if (!IsApplied)
        {
            throw new InvalidOperationException("План не применён.");
        }

        for (int i = _createdFaces!.Count - 1; i >= 0; i--)
        {
            _mesh.RemoveFace(_createdFaces[i]);
        }

        _mesh.RestoreFace(_face);

        for (int i = _splitVertices!.Count - 1; i >= 0; i--)
        {
            _mesh.MergeEdge(_splitVertices[i]);
        }

        for (int i = _createdVertices!.Count - 1; i >= 0; i--)
        {
            _mesh.RemoveVertex(_createdVertices[i]);
        }

        _createdFaces = null;
        _splitVertices = null;
        _createdVertices = null;
    }

    private MeshHalfEdge? FindRingEdgeContaining(Vector3d position)
    {
        foreach (MeshHalfEdge edge in MeshTraversal.EnumerateRing(_face))
        {
            Vector3d from = edge.Origin.Position;
            Vector3d to = edge.Next!.Origin.Position;
            if (DistanceToSegment(position, from, to) <= _tolerance)
            {
                return edge;
            }
        }

        return null;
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
