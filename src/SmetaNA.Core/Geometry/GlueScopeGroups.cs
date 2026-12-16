using System.Collections;

namespace SmetaNA.Core.Geometry;

/// <summary>
/// Подготовленный glue-scope по мешам: плоский перечислитель вершин (совместимость
/// с <see cref="MeshEditOps.PlanMove"/>) плюс группы «меш → его список вершин» в
/// порядке перечисления. PlanMove берёт группы напрямую и склеивает через индексы
/// мешей — без O(N)-сканирования и без повторной группировки по владельцу.
/// </summary>
internal sealed class GlueScopeGroups : IEnumerable<MeshVertex>
{
    private readonly IReadOnlyList<(HalfEdgeMesh Mesh, IReadOnlyList<MeshVertex> Vertices)> _groups;

    public GlueScopeGroups(IReadOnlyList<(HalfEdgeMesh Mesh, IReadOnlyList<MeshVertex> Vertices)> groups)
    {
        _groups = groups;
    }

    public IReadOnlyList<(HalfEdgeMesh Mesh, IReadOnlyList<MeshVertex> Vertices)> Groups => _groups;

    public IEnumerator<MeshVertex> GetEnumerator()
    {
        foreach ((HalfEdgeMesh Mesh, IReadOnlyList<MeshVertex> Vertices) group in _groups)
        {
            foreach (MeshVertex vertex in group.Vertices)
            {
                yield return vertex;
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
