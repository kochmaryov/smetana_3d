using System.Runtime.CompilerServices;
using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;

namespace SmetaNA.Core.Tools;

/// <summary>
/// BVH по AABB граней меша для пикинга (волна 6, задача M): листья — небольшие
/// наборы граней, расщепление медианное по коду Мортона центроидов (LBVH-стиль).
/// Ленивая сборка с кэшем по мешу (ConditionalWeakTable) и инвалидацией по
/// <see cref="HalfEdgeMesh.PositionVersion"/> и <see cref="HalfEdgeMesh.TopologyVersion"/>:
/// переносы вершин, правки топологии и undo делают кэш устаревшим — он перестраивается
/// при следующем запросе.
/// <para>
/// Запрос возвращает тот же ближайший hit (грань/точка/дистанция), что и полный
/// перебор: обрезка по tEnter консервативна, в листе — тот же плоскостной тест.
/// </para>
/// </summary>
internal sealed class FaceBvh
{
    /// <summary>Максимум граней в листе.</summary>
    private const int LeafCapacity = 8;

    private static readonly ConditionalWeakTable<HalfEdgeMesh, FaceBvh> Cache = [];

    private readonly record struct Node(BoundingBox3d Bounds, int Left, int Right, int FaceIndex);

    private readonly Node[] _nodes;
    private readonly int _rootIndex;
    private readonly int[] _order;
    private readonly IReadOnlyList<MeshFace> _faces;
    private readonly long _positionVersion;
    private readonly long _topologyVersion;

    private FaceBvh(
        Node[] nodes,
        int rootIndex,
        int[] order,
        IReadOnlyList<MeshFace> faces,
        long positionVersion,
        long topologyVersion,
        BoundingBox3d bounds)
    {
        _nodes = nodes;
        _rootIndex = rootIndex;
        _order = order;
        _faces = faces;
        _positionVersion = positionVersion;
        _topologyVersion = topologyVersion;
        Bounds = bounds;
    }

    /// <summary>Границы меша (корень дерева) — заменяют O(V)-пересчёт на каждый пик.</summary>
    public BoundingBox3d Bounds { get; }

    public static FaceBvh For(HalfEdgeMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (Cache.TryGetValue(mesh, out FaceBvh? cached)
            && cached._positionVersion == mesh.PositionVersion
            && cached._topologyVersion == mesh.TopologyVersion)
        {
            return cached;
        }

        FaceBvh built = Build(mesh);
        Cache.AddOrUpdate(mesh, built);
        return built;
    }

    private static FaceBvh Build(HalfEdgeMesh mesh)
    {
        int faceCount = mesh.Faces.Count;
        var order = new int[faceCount];
        var faceBounds = new BoundingBox3d[faceCount];
        BoundingBox3d meshBounds = BoundingBox3d.Empty;
        for (int i = 0; i < faceCount; i++)
        {
            order[i] = i;
            BoundingBox3d box = FaceBounds(mesh.Faces[i]);
            faceBounds[i] = box;
            meshBounds = meshBounds.Union(box);
        }

        if (faceCount == 0)
        {
            var empty = new Node[1];
            empty[0] = new Node(BoundingBox3d.Empty, -1, -1, -1);
            return new FaceBvh(empty, 0, order, mesh.Faces, mesh.PositionVersion, mesh.TopologyVersion, BoundingBox3d.Empty);
        }

        // Коды Мортона центроидов (по 10 бит на ось внутри границ меша).
        var morton = new ulong[faceCount];
        Vector3d size = meshBounds.Max - meshBounds.Min;
        double invX = size.X > 0 ? 1023.0 / size.X : 0;
        double invY = size.Y > 0 ? 1023.0 / size.Y : 0;
        double invZ = size.Z > 0 ? 1023.0 / size.Z : 0;
        for (int i = 0; i < faceCount; i++)
        {
            Vector3d center = (faceBounds[i].Min + faceBounds[i].Max) * 0.5;
            uint x = (uint)Math.Clamp((long)((center.X - meshBounds.Min.X) * invX), 0, 1023);
            uint y = (uint)Math.Clamp((long)((center.Y - meshBounds.Min.Y) * invY), 0, 1023);
            uint z = (uint)Math.Clamp((long)((center.Z - meshBounds.Min.Z) * invZ), 0, 1023);
            morton[i] = Morton3(x, y, z);
        }

        Array.Sort(order, (a, b) => morton[a].CompareTo(morton[b]));

        // Рекурсивная медианная сборка по отсортированному порядку.
        var nodes = new List<Node>(Math.Max(2, (faceCount / LeafCapacity) * 2) + 16);
        int root = BuildNode(order, faceBounds, nodes, 0, faceCount);
        return new FaceBvh([.. nodes], root, order, mesh.Faces, mesh.PositionVersion, mesh.TopologyVersion, meshBounds);
    }

    private static int BuildNode(int[] order, BoundingBox3d[] faceBounds, List<Node> nodes, int start, int end)
    {
        BoundingBox3d bounds = BoundingBox3d.Empty;
        for (int i = start; i < end; i++)
        {
            bounds = bounds.Union(faceBounds[order[i]]);
        }

        int index = nodes.Count;
        nodes.Add(default);

        if (end - start <= LeafCapacity)
        {
            // Лист: FaceIndex — начало диапазона в order, Left — конец (эксклюзивно).
            nodes[index] = new Node(bounds, end, -1, start);
            return index;
        }

        int middle = start + ((end - start) / 2);
        int left = BuildNode(order, faceBounds, nodes, start, middle);
        int right = BuildNode(order, faceBounds, nodes, middle, end);
        nodes[index] = new Node(bounds, left, right, -1);
        return index;
    }

    private static ulong Morton3(uint x, uint y, uint z)
    {
        ulong result = 0;
        for (int bit = 0; bit < 10; bit++)
        {
            result |= ((x >> bit) & 1UL) << (bit * 3);
            result |= ((y >> bit) & 1UL) << ((bit * 3) + 1);
            result |= ((z >> bit) & 1UL) << ((bit * 3) + 2);
        }

        return result;
    }

    /// <summary>Ближайшая грань по лучу в локальных координатах (или false — промах).</summary>
    public bool TryPick(Ray3d localRay, out MeshFace pickedFace, out Vector3d localPoint)
    {
        pickedFace = null!;
        localPoint = default;
        if (_nodes.Length == 0
            || _nodes[_rootIndex].Bounds.IsEmpty
            || !IntersectsBox(localRay, _nodes[_rootIndex].Bounds, double.PositiveInfinity))
        {
            return false;
        }

        bool found = false;
        double bestT = double.PositiveInfinity;
        var stack = new Stack<int>();
        stack.Push(_rootIndex);
        while (stack.Count > 0)
        {
            int index = stack.Pop();
            Node node = _nodes[index];
            if (node.FaceIndex >= 0)
            {
                for (int i = node.FaceIndex; i < node.Left; i++)
                {
                    MeshFace face = _faces[_order[i]];
                    if (TryPickFaceLocal(face, localRay, bestT, out double t, out Vector3d point))
                    {
                        found = true;
                        bestT = t;
                        pickedFace = face;
                        localPoint = point;
                    }
                }

                continue;
            }

            if (!IntersectsBox(localRay, node.Bounds, bestT))
            {
                continue;
            }

            // Ближний ребёнок — первым (порядок обхода по знаку направления луча).
            bool leftFirst = NearFirst(localRay, _nodes[node.Left].Bounds, _nodes[node.Right].Bounds);
            stack.Push(leftFirst ? node.Right : node.Left);
            stack.Push(leftFirst ? node.Left : node.Right);
        }

        return found;
    }

    private static bool NearFirst(Ray3d ray, BoundingBox3d left, BoundingBox3d right)
    {
        Vector3d leftCenter = (left.Min + left.Max) * 0.5;
        Vector3d rightCenter = (right.Min + right.Max) * 0.5;
        return Vector3d.Dot(leftCenter - ray.Origin, ray.Direction)
            <= Vector3d.Dot(rightCenter - ray.Origin, ray.Direction);
    }

    /// <summary>Тест грани — тот же, что у полного перебора пикинга.</summary>
    internal static bool TryPickFaceLocal(MeshFace face, Ray3d ray, double bestT, out double t, out Vector3d point)
    {
        t = 0;
        point = default;

        Vector3d normal = MeshNormals.ComputeFaceNormal(face).Normalized();
        if (normal.LengthSquared() <= 0)
        {
            return false;
        }

        double denominator = Vector3d.Dot(normal, ray.Direction);
        if (Math.Abs(denominator) <= 1e-12)
        {
            return false;
        }

        double candidateT = Vector3d.Dot(face.HalfEdge.Origin.Position - ray.Origin, normal) / denominator;
        if (candidateT <= 0 || candidateT >= bestT)
        {
            return false;
        }

        Vector3d candidate = ray.PointAt(candidateT);
        if (!ContainsProjected(face, normal, candidate))
        {
            return false;
        }

        t = candidateT;
        point = candidate;
        return true;
    }

    private static bool ContainsProjected(MeshFace face, Vector3d normal, Vector3d point)
    {
        double ax = Math.Abs(normal.X);
        double ay = Math.Abs(normal.Y);
        double az = Math.Abs(normal.Z);
        int drop = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;

        // Кольцо — в список для индексации (без аллокаций для коротких колец).
        Span<double> xs = stackalloc double[RingLength(face)];
        Span<double> ys = stackalloc double[RingLength(face)];
        int count = 0;
        foreach (MeshHalfEdge edge in RingOf(face))
        {
            Vector3d p = edge.Origin.Position;
            xs[count] = drop == 0 ? p.Y : p.X;
            ys[count] = drop == 2 ? p.Y : p.Z;
            count++;
        }

        double px = drop == 0 ? point.Y : point.X;
        double py = drop == 2 ? point.Y : point.Z;

        bool inside = false;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            if ((ys[i] > py) != (ys[j] > py)
                && px < ((xs[j] - xs[i]) * (py - ys[i]) / (ys[j] - ys[i])) + xs[i])
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static int RingLength(MeshFace face)
    {
        int count = 0;
        MeshHalfEdge start = face.HalfEdge;
        MeshHalfEdge edge = start;
        do
        {
            count++;
            edge = edge.Next!;
        }
        while (edge != start);
        return count;
    }

    private static IEnumerable<MeshHalfEdge> RingOf(MeshFace face)
    {
        MeshHalfEdge start = face.HalfEdge;
        MeshHalfEdge edge = start;
        do
        {
            yield return edge;
            edge = edge.Next!;
        }
        while (edge != start);
    }

    private static BoundingBox3d FaceBounds(MeshFace face)
    {
        var box = BoundingBox3d.Empty;
        foreach (MeshHalfEdge edge in RingOf(face))
        {
            box = box.Union(edge.Origin.Position);
        }

        return box;
    }

    private static bool IntersectsBox(Ray3d ray, BoundingBox3d box, double maxDistance)
    {
        if (box.IsEmpty)
        {
            return false;
        }

        double tMin = 0;
        double tMax = maxDistance;
        return ClipAxis(ray.Origin.X, ray.Direction.X, box.Min.X, box.Max.X, ref tMin, ref tMax)
            && ClipAxis(ray.Origin.Y, ray.Direction.Y, box.Min.Y, box.Max.Y, ref tMin, ref tMax)
            && ClipAxis(ray.Origin.Z, ray.Direction.Z, box.Min.Z, box.Max.Z, ref tMin, ref tMax);
    }

    private static bool ClipAxis(double origin, double direction, double min, double max, ref double tMin, ref double tMax)
    {
        if (Math.Abs(direction) < 1e-15)
        {
            return origin >= min && origin <= max;
        }

        double t1 = (min - origin) / direction;
        double t2 = (max - origin) / direction;
        if (t1 > t2)
        {
            (t1, t2) = (t2, t1);
        }

        tMin = Math.Max(tMin, t1);
        tMax = Math.Min(tMax, t2);
        return tMin <= tMax;
    }
}
