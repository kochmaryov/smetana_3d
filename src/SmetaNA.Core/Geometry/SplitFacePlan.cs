namespace SmetaNA.Core.Geometry;

/// <summary>
/// План разрезания грани внутренним замкнутым контуром — чистый результат
/// <see cref="MeshEditOps.PlanSplitFace"/>. <see cref="MeshEditOps.Apply(SplitFacePlan)"/>
/// снимает исходную грань и строит вершины контура, внутреннюю грань и триангулированный
/// ободок; <see cref="MeshEditOps.Revert(SplitFacePlan)"/> возвращает исходную грань с
/// прежней идентичностью. Apply → Revert → Apply тождественны (проверяется тестами).
/// </summary>
public sealed class SplitFacePlan
{
    private readonly HalfEdgeMesh _mesh;
    private readonly MeshFace _face;
    private readonly IReadOnlyList<MeshVertex> _outerRing;
    private readonly Vector3d _normal;
    private readonly Vector3d[] _contour;
    private readonly int _materialIndex;
    private readonly double _tolerance;

    private List<MeshVertex>? _createdVertices;
    private List<MeshFace>? _createdFaces;

    internal SplitFacePlan(
        HalfEdgeMesh mesh,
        MeshFace face,
        IReadOnlyList<MeshVertex> outerRing,
        Vector3d normal,
        Vector3d[] contour,
        int materialIndex,
        double tolerance)
    {
        _mesh = mesh;
        _face = face;
        _outerRing = outerRing;
        _normal = normal;
        _contour = contour;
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

        _mesh.RemoveFace(_face);

        var vertices = new List<MeshVertex>(_contour.Length);
        foreach (Vector3d point in _contour)
        {
            vertices.Add(_mesh.AddVertex(point));
        }

        MeshFace inner = _mesh.AddFace(vertices);
        inner.MaterialIndex = _materialIndex;

        List<MeshFace> rim = FaceSplitGeometry.TriangulateRim(_mesh, _outerRing, vertices, _normal, _materialIndex, _tolerance);

        _createdVertices = vertices;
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

        for (int i = _createdVertices!.Count - 1; i >= 0; i--)
        {
            _mesh.RemoveVertex(_createdVertices[i]);
        }

        _mesh.RestoreFace(_face);
        _createdFaces = null;
        _createdVertices = null;
    }
}
