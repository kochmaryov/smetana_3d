using System.Globalization;
using SmetaNA.Core.Geometry;
using SmetaNA.Core.Undo;

namespace SmetaNA.Core.Tools.Commands;

/// <summary>
/// Команда истории: выдавливание внутренней грани разреза (<see cref="MeshEditOps.IsCoplanarInteriorFace"/>)
/// — полость с вертикальными стенками и второй крышкой (задача M, PR4). Исходная грань
/// снимается с меша (её кольцо остаётся границей ободка), строится крышка на расстоянии
/// вдоль нормали и стенки между кольцом ободка и крышкой; <c>DetachBoundary</c> не
/// вызывается — у грани с соседями нет проволочной границы. Материал наследуется.
/// <para>
/// При отрицательном смещении (вдавливание) крышка — дно полости, при положительном
/// (вытягивание) — дальняя крышка. Стенки в обоих случаях — квады между кольцом и
/// крышкой, нормали наружу от материала.
/// </para>
/// <para>
/// <see cref="Undo"/> удаляет крышку и стенки и возвращает исходную грань с прежней
/// идентичностью; повторный <see cref="Execute"/> (redo) воспроизводит построение.
/// </para>
/// </summary>
public sealed class ExtrudeCavityCommand : IEditCommand
{
    private readonly HalfEdgeMesh _mesh;
    private readonly MeshFace _face;
    private readonly double _distance;

    private IReadOnlyList<MeshVertex> _ring = [];
    private List<MeshVertex>? _capRing;
    private List<MeshFace>? _createdFaces;
    private bool _executed;

    public ExtrudeCavityCommand(HalfEdgeMesh mesh, MeshFace face, double distance)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(face);
        if (!double.IsFinite(distance) || Math.Abs(distance) < 1e-9)
        {
            throw new ArgumentOutOfRangeException(nameof(distance), "Смещение должно быть конечным и отличным от нуля.");
        }

        _mesh = mesh;
        _face = face;
        _distance = distance;
    }

    public string Description =>
        string.Create(CultureInfo.InvariantCulture, $"Push/Pull {_distance:0.###} mm");

    /// <summary>Смещение вдоль нормали грани, мм (со знаком).</summary>
    public double Distance => _distance;

    /// <summary>Вершины крышки (создаются при первом выполнении).</summary>
    public IReadOnlyList<MeshVertex> CapVertices => _capRing ?? [];

    /// <summary>Созданные грани: крышка и стенки.</summary>
    public IReadOnlyList<MeshFace> CreatedFaces => _createdFaces ?? [];

    public void Execute()
    {
        if (!_executed)
        {
            Build();
            _executed = true;
            return;
        }

        RestoreCreated();
    }

    public void Undo()
    {
        if (!_executed)
        {
            throw new InvalidOperationException("Команда ещё не выполнялась.");
        }

        MeshEditOps.EraseFaces(_mesh, _createdFaces!);
        foreach (MeshVertex vertex in _capRing!)
        {
            _mesh.RemoveVertex(vertex);
        }

        _mesh.RestoreFace(_face);
    }

    private void Build()
    {
        if (MeshEditOps.IsBoundaryFace(_face))
        {
            throw new InvalidOperationException("Полость требует внутренней грани с соседями.");
        }

        if (!MeshEditOps.IsCoplanarInteriorFace(_face))
        {
            throw new InvalidOperationException("Соседи грани не копланарны — выдавливание полости невозможно.");
        }

        _ring = _mesh.GetRing(_face);
        if (_ring.Count < 3)
        {
            throw new InvalidOperationException("Выдавливание требует грань минимум с тремя вершинами.");
        }

        Vector3d normal = MeshNormals.ComputeFaceNormal(_face).Normalized();
        if (normal.LengthSquared() <= 0)
        {
            throw new InvalidOperationException("Нормаль грани не определена (вырожденная грань).");
        }

        Vector3d delta = normal * _distance;
        int material = _face.MaterialIndex;

        // Снять грань: её кольцо остаётся внутренней границей ободка (twin-пары ободка
        // освобождаются под стенки).
        _mesh.RemoveFace(_face);

        var cap = new List<MeshVertex>(_ring.Count);
        foreach (MeshVertex vertex in _ring)
        {
            cap.Add(_mesh.AddVertex(vertex.Position + delta));
        }

        var faces = new List<MeshFace>(_ring.Count + 1);

        // Крышка — кольцо в порядке исходной грани: нормаль совпадает с нормалью
        // исходной грани (при вдавливании — в полость, при вытягивании — наружу).
        faces.Add(AddFace(cap, material));

        // Стенки между кольцом ободка и крышкой — вертикальные квады.
        for (int i = 0; i < _ring.Count; i++)
        {
            int next = (i + 1) % _ring.Count;
            faces.Add(AddFace([_ring[i], _ring[next], cap[next], cap[i]], material));
        }

        _capRing = cap;
        _createdFaces = faces;
    }

    private void RestoreCreated()
    {
        foreach (MeshVertex vertex in _capRing!)
        {
            _mesh.RestoreVertex(vertex);
        }

        _mesh.RemoveFace(_face);
        MeshEditOps.RestoreFaces(_createdFaces!.Select(face => new MeshEditOps.FaceEraseRecord(_mesh, face)).ToArray());
    }

    private MeshFace AddFace(IReadOnlyList<MeshVertex> ring, int material)
    {
        MeshFace face = _mesh.AddFace(ring);
        face.MaterialIndex = material;
        return face;
    }
}
