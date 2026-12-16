using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Эквивалентность BVH пикинга и полного перебора (волна 6, задача M): на случайных
/// сценах (один и несколько мешей, грани за камерой, лучи мимо, пустые и вырожденные
/// меши) SceneFacePicker даёт тот же ближайший hit, что и перебор всех граней; кэш
/// не устаревает после правок и undo.
/// </summary>
public class FaceBvhEquivalenceTests
{
    private const int Seed = 20261209;

    [Fact]
    public void Bvh_MatchesBruteForce_OnRandomScenes()
    {
        var random = new Random(Seed);
        for (int iteration = 0; iteration < 60; iteration++)
        {
            Scene scene = RandomScene(random);
            Vector3d origin = RandomPoint(random, -80, 80);
            Vector3d direction = RandomPoint(random, -1, 1);
            if (direction.LengthSquared() <= 1e-12)
            {
                continue;
            }

            var ray = new Ray3d(origin, direction);

            bool bvhFound = SceneFacePicker.TryPick(scene, ray, out ToolFaceHit bvhHit);
            bool bruteFound = BrutePick(scene, ray, out ToolFaceHit bruteHit);

            Assert.Equal(bruteFound, bvhFound);
            if (!bruteFound)
            {
                continue;
            }

            Assert.Same(bruteHit.Face, bvhHit.Face);
            Assert.Equal(bruteHit.Distance, bvhHit.Distance, 9);
            GeometryAssert.VectorEqual(bruteHit.Point, bvhHit.Point, 9);
        }
    }

    [Fact]
    public void Bvh_InvalidatesAfterEditsAndUndo_MatchesBruteForce()
    {
        HalfEdgeMesh mesh = ToolsTestSupport.Box(60, 60, 80);
        (Scene scene, MeshNode node) = ToolsTestSupport.SceneWith(mesh);
        var ray = new Ray3d(new Vector3d(30, 30, 200), new Vector3d(0, 0, -1));

        // Исходное состояние.
        Assert.True(SceneFacePicker.TryPick(scene, ray, out ToolFaceHit before));

        // Правка: перенос верхней грани (позиции меняются — BVH перестраивается).
        MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);
        IReadOnlyList<VertexMove> moves = MeshEditOps.PlanFaceMoveAlongNormal(mesh, top, 15);
        MeshEditOps.Apply(moves);

        AssertPickMatchesBruteForce(scene, ray);
        Assert.True(SceneFacePicker.TryPick(scene, ray, out ToolFaceHit afterMove));
        Assert.Equal(before.Distance - 15, afterMove.Distance, 9);

        // Undo (через команду инструмента — позиции возвращаются).
        MeshEditOps.Revert(moves);
        AssertPickMatchesBruteForce(scene, ray);

        // Топологическая правка: разрез верхней грани — BVH перестраивается по топологии.
        SplitFacePlan split = MeshEditOps.PlanSplitFace(mesh, top, [new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 80)]);
        MeshEditOps.Apply(split);
        AssertPickMatchesBruteForce(scene, ray);
        MeshEditOps.Revert(split);
        AssertPickMatchesBruteForce(scene, ray);

        // Стирание грани.
        MeshEditOps.EraseFaces(mesh, [top]);
        AssertPickMatchesBruteForce(scene, ray);
        MeshEditOps.RestoreFaces([new MeshEditOps.FaceEraseRecord(mesh, top)]);
        AssertPickMatchesBruteForce(scene, ray);
    }

    [Fact]
    public void Bvh_EmptyAndDegenerateMeshes_MatchBruteForce()
    {
        // Пустой меш.
        var empty = new HalfEdgeMesh();
        (Scene emptyScene, _) = ToolsTestSupport.SceneWith(empty);
        var ray = new Ray3d(new Vector3d(0, 0, 10), new Vector3d(0, 0, -1));
        Assert.False(SceneFacePicker.TryPick(emptyScene, ray, out _));

        // Вырожденная грань (нулевая площадь) + нормальный бокс в одной сцене.
        var mesh = new HalfEdgeMesh();
        MeshVertex d0 = mesh.AddVertex(new Vector3d(0, 0, 0));
        MeshVertex d1 = mesh.AddVertex(new Vector3d(10, 0, 0));
        MeshVertex d2 = mesh.AddVertex(new Vector3d(5, 0, 0));
        mesh.AddFace([d0, d1, d2]); // коллинеарная — нулевая площадь
        (Scene scene, MeshNode degenerateNode) = ToolsTestSupport.SceneWith(mesh);
        scene.Root.AddChild(new MeshNode { Mesh = ToolsTestSupport.Box(10, 10, 10, new Vector3d(0, 0, 30)), Name = "Box" });

        for (int i = 0; i < 8; i++)
        {
            var probe = new Ray3d(new Vector3d(i * 3, 5, 20), new Vector3d(0, 0, -1));
            AssertPickMatchesBruteForce(scene, probe);
        }
    }

    private static void AssertPickMatchesBruteForce(Scene scene, Ray3d ray)
    {
        bool bvhFound = SceneFacePicker.TryPick(scene, ray, out ToolFaceHit bvhHit);
        bool bruteFound = BrutePick(scene, ray, out ToolFaceHit bruteHit);
        Assert.Equal(bruteFound, bvhFound);
        if (bruteFound)
        {
            Assert.Same(bruteHit.Face, bvhHit.Face);
            Assert.Equal(bruteHit.Distance, bvhHit.Distance, 9);
            GeometryAssert.VectorEqual(bruteHit.Point, bvhHit.Point, 9);
        }
    }

    /// <summary>Эталонный полный перебор — прежняя логика SceneFacePicker до BVH.</summary>
    private static bool BrutePick(Scene scene, Ray3d worldRay, out ToolFaceHit hit, bool includeHidden = false)
    {
        hit = default;
        bool found = false;
        double bestDistance = double.PositiveInfinity;
        foreach (PlacedNode placed in SceneFlattener.Expand(scene, includeHidden))
        {
            if (placed.Node is not MeshNode meshNode)
            {
                continue;
            }

            BoundingBox3d worldBounds = BoundingBox3d.FromMesh(meshNode.Mesh).Transformed(placed.WorldTransform);
            if (!BoundsHit(worldRay, worldBounds, bestDistance))
            {
                continue;
            }

            Ray3d localRay = SceneFacePicker.ToLocalRay(worldRay, placed.WorldTransform);
            MeshFace? bestFace = null;
            Vector3d bestLocal = default;
            double bestT = double.PositiveInfinity;
            foreach (MeshFace face in meshNode.Mesh.Faces)
            {
                Vector3d normal = MeshNormals.ComputeFaceNormal(face).Normalized();
                double denominator = Vector3d.Dot(normal, localRay.Direction);
                if (Math.Abs(denominator) <= 1e-12)
                {
                    continue;
                }

                double t = Vector3d.Dot(face.HalfEdge.Origin.Position - localRay.Origin, normal) / denominator;
                if (t <= 0 || t >= bestT)
                {
                    continue;
                }

                if (!ProjectedInside(face, normal, localRay.PointAt(t)))
                {
                    continue;
                }

                bestT = t;
                bestFace = face;
                bestLocal = localRay.PointAt(t);
            }

            if (bestFace is null)
            {
                continue;
            }

            Vector3d worldPoint = placed.WorldTransform.TransformPoint(bestLocal);
            double distance = (worldPoint - worldRay.Origin).Length();
            if (distance >= bestDistance)
            {
                continue;
            }

            found = true;
            bestDistance = distance;
            hit = new ToolFaceHit(meshNode, bestFace, worldPoint, bestLocal, placed.WorldTransform, distance);
        }

        return found;
    }

    private static bool ProjectedInside(MeshFace face, Vector3d normal, Vector3d point)
    {
        double ax = Math.Abs(normal.X);
        double ay = Math.Abs(normal.Y);
        double az = Math.Abs(normal.Z);
        int drop = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;

        var xs = new List<double>();
        var ys = new List<double>();
        foreach (MeshHalfEdge edge in Ring(face))
        {
            Vector3d p = edge.Origin.Position;
            xs.Add(drop == 0 ? p.Y : p.X);
            ys.Add(drop == 2 ? p.Y : p.Z);
        }

        double px = drop == 0 ? point.Y : point.X;
        double py = drop == 2 ? point.Y : point.Z;

        bool inside = false;
        for (int i = 0, j = xs.Count - 1; i < xs.Count; j = i++)
        {
            if ((ys[i] > py) != (ys[j] > py)
                && px < ((xs[j] - xs[i]) * (py - ys[i]) / (ys[j] - ys[i])) + xs[i])
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static IEnumerable<MeshHalfEdge> Ring(MeshFace face)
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

    private static bool BoundsHit(Ray3d ray, BoundingBox3d bounds, double maxDistance)
    {
        if (bounds.IsEmpty)
        {
            return false;
        }

        double tMin = 0;
        double tMax = maxDistance;
        return Axis(ray.Origin.X, ray.Direction.X, bounds.Min.X, bounds.Max.X, ref tMin, ref tMax)
            && Axis(ray.Origin.Y, ray.Direction.Y, bounds.Min.Y, bounds.Max.Y, ref tMin, ref tMax)
            && Axis(ray.Origin.Z, ray.Direction.Z, bounds.Min.Z, bounds.Max.Z, ref tMin, ref tMax);
    }

    private static bool Axis(double origin, double direction, double min, double max, ref double tMin, ref double tMax)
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

    private static Scene RandomScene(Random random)
    {
        var scene = new Scene();
        int meshes = 1 + random.Next(3);
        for (int m = 0; m < meshes; m++)
        {
            HalfEdgeMesh mesh = random.Next(2) == 0
                ? RandomGrid(random, 4 + random.Next(8))
                : ToolsTestSupport.Box(20, 20, 20, RandomPoint(random, -60, 60));
            scene.Root.AddChild(new MeshNode
            {
                Mesh = mesh,
                Name = $"M{m}",
                LocalTransform = Transform3d.CreateTranslation(RandomPoint(random, -40, 40)),
            });
        }

        return scene;
    }

    private static HalfEdgeMesh RandomGrid(Random random, int quadsPerSide)
    {
        var mesh = new HalfEdgeMesh();
        double step = 60.0 / quadsPerSide;
        var vertices = new MeshVertex[(quadsPerSide + 1) * (quadsPerSide + 1)];
        for (int j = 0; j <= quadsPerSide; j++)
        {
            for (int i = 0; i <= quadsPerSide; i++)
            {
                vertices[(j * (quadsPerSide + 1)) + i] = mesh.AddVertex(new Vector3d(
                    i * step,
                    j * step,
                    random.NextDouble() * 6));
            }
        }

        for (int j = 0; j < quadsPerSide; j++)
        {
            for (int i = 0; i < quadsPerSide; i++)
            {
                mesh.AddFace(
                [
                    vertices[(j * (quadsPerSide + 1)) + i],
                    vertices[(j * (quadsPerSide + 1)) + i + 1],
                    vertices[((j + 1) * (quadsPerSide + 1)) + i + 1],
                    vertices[((j + 1) * (quadsPerSide + 1)) + i],
                ]);
            }
        }

        return mesh;
    }

    private static Vector3d RandomPoint(Random random, double min, double max)
        => new(
            min + (random.NextDouble() * (max - min)),
            min + (random.NextDouble() * (max - min)),
            min + (random.NextDouble() * (max - min)));
}
