using SmetaNA.Core.Geometry;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Эквивалентность индекса склейки и эталонного полного скана (волны 4–5, задача M):
/// на случайных одно- и многомешевых сценах пути PlanMove дают те же переносы —
/// для подготовленных групп (CollectGlueScope) — в том же порядке, что и скан.
/// </summary>
public class GlueIndexEquivalenceTests
{
    private const int Seed = 20261201;

    [Fact]
    public void SingleMesh_IndexPath_MatchesReferenceScan_Elementwise()
    {
        HalfEdgeMesh mesh = GridWithDuplicates(quadsPerSide: 20, seedVertices: 4, noiseVertices: 8);
        MeshFace face = CenterQuad(mesh);
        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);

        IReadOnlyList<VertexMove> indexed = MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0,7));
        IReadOnlyList<VertexMove> scanned = ReferenceScan(seeds, mesh.Vertices, new Vector3d(0, 0, 7));

        AssertEqualElementwise(indexed, scanned);
        Assert.Equal(seeds.Count + 4, indexed.Count); // семена + 4 дубликата
    }

    [Fact]
    public void PreparedGroups_MatchReferenceScan_Elementwise()
    {
        (HalfEdgeMesh a, HalfEdgeMesh b, HalfEdgeMesh c) = ThreeMeshesWithBoundaryDuplicates();
        MeshFace face = CenterQuad(a);
        IReadOnlyList<MeshVertex> seeds = a.GetRing(face);

        var scope = new GlueScopeGroups(
        [
            (a, a.Vertices),
            (b, b.Vertices),
            (c, c.Vertices),
        ]);
        var flat = new List<MeshVertex>(a.Vertices.Count + b.Vertices.Count + c.Vertices.Count);
        flat.AddRange(a.Vertices);
        flat.AddRange(b.Vertices);
        flat.AddRange(c.Vertices);

        IReadOnlyList<VertexMove> indexed = MeshEditOps.PlanMove(seeds, scope, new Vector3d(0, 0, 7));
        IReadOnlyList<VertexMove> scanned = ReferenceScan(seeds, flat, new Vector3d(0, 0, 7));

        AssertEqualElementwise(indexed, scanned);
    }

    [Fact]
    public void OnTheFlyGrouping_MatchesReferenceScan_AsSet()
    {
        HalfEdgeMesh mesh = GridWithDuplicates(quadsPerSide: 20, seedVertices: 4, noiseVertices: 8);
        MeshFace face = CenterQuad(mesh);
        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);

        // Копия списка — группировка по Owner на лету; порядок может отличаться,
        // набор переносов обязан совпасть.
        IReadOnlyList<VertexMove> grouped = MeshEditOps.PlanMove(seeds, new List<MeshVertex>(mesh.Vertices), new Vector3d(0, 0, 7));
        IReadOnlyList<VertexMove> scanned = ReferenceScan(seeds, mesh.Vertices, new Vector3d(0, 0, 7));

        AssertSameMovesAsSet(grouped, scanned);
    }

    [Fact]
    public void IndexPath_AfterApplyRevert_StillMatchesScan()
    {
        HalfEdgeMesh mesh = GridWithDuplicates(quadsPerSide: 20, seedVertices: 4, noiseVertices: 8);
        MeshFace face = CenterQuad(mesh);
        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);

        IReadOnlyList<VertexMove> first = MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7));
        MeshEditOps.Apply(first);
        MeshEditOps.Revert(first);

        AssertEqualElementwise(
            MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7)),
            ReferenceScan(seeds, mesh.Vertices, new Vector3d(0, 0, 7)));

        MeshEditOps.Apply(first);
        AssertEqualElementwise(
            MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 3)),
            ReferenceScan(seeds, mesh.Vertices, new Vector3d(0, 0, 3)));
        MeshEditOps.Revert(first);
    }

    [Fact]
    public void IndexPath_AfterDirectPositionWrite_RebuildsAndMatchesScan()
    {
        HalfEdgeMesh mesh = GridWithDuplicates(quadsPerSide: 20, seedVertices: 4, noiseVertices: 0);
        MeshFace face = CenterQuad(mesh);
        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);

        _ = MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7));

        MeshVertex moved = seeds[0];
        moved.Position = new Vector3d(moved.Position.X, moved.Position.Y, moved.Position.Z + 0.5);

        AssertEqualElementwise(
            MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7)),
            ReferenceScan(seeds, mesh.Vertices, new Vector3d(0, 0, 7)));
    }

    /// <summary>Эталонный полный скан (прежняя семантика PlanMove), включая порядок.</summary>
    private static List<VertexMove> ReferenceScan(
        IReadOnlyList<MeshVertex> seeds,
        IEnumerable<MeshVertex> scope,
        Vector3d delta,
        double tolerance = MeshEditOps.DefaultToleranceMm)
    {
        var moves = new List<VertexMove>();
        var included = new HashSet<MeshVertex>();
        var seedPositions = new List<Vector3d>();
        foreach (MeshVertex seed in seeds)
        {
            if (!included.Add(seed))
            {
                continue;
            }

            seedPositions.Add(seed.Position);
            moves.Add(new VertexMove(seed, seed.Position, seed.Position + delta));
        }

        double toleranceSquared = tolerance * tolerance;
        foreach (MeshVertex vertex in scope)
        {
            if (vertex is null || included.Contains(vertex))
            {
                continue;
            }

            if (!seedPositions.Any(position => (vertex.Position - position).LengthSquared() <= toleranceSquared))
            {
                continue;
            }

            included.Add(vertex);
            moves.Add(new VertexMove(vertex, vertex.Position, vertex.Position + delta));
        }

        return moves;
    }

    private static void AssertEqualElementwise(IReadOnlyList<VertexMove> actual, IReadOnlyList<VertexMove> expected)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.True(
                ReferenceEquals(expected[i].Vertex, actual[i].Vertex)
                && expected[i].From == actual[i].From
                && expected[i].To == actual[i].To,
                $"Порядок/содержимое переносов различаются на позиции {i}.");
        }
    }

    private static void AssertSameMovesAsSet(IReadOnlyList<VertexMove> actual, IReadOnlyList<VertexMove> expected)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (VertexMove move in expected)
        {
            Assert.Contains(actual, candidate =>
                ReferenceEquals(candidate.Vertex, move.Vertex)
                && candidate.From == move.From
                && candidate.To == move.To);
        }
    }

    /// <summary>Три меша: b смещён на +7 мм по Z, c совпадает по позиции с a (граница мешей).</summary>
    private static (HalfEdgeMesh A, HalfEdgeMesh B, HalfEdgeMesh C) ThreeMeshesWithBoundaryDuplicates()
    {
        HalfEdgeMesh a = GridWithDuplicates(quadsPerSide: 12, seedVertices: 4, noiseVertices: 4);
        HalfEdgeMesh b = OffsetCopy(a, new Vector3d(0, 0, 7));
        HalfEdgeMesh c = OffsetCopy(a, Vector3d.Zero);
        return (a, b, c);
    }

    private static HalfEdgeMesh OffsetCopy(HalfEdgeMesh source, Vector3d offset)
    {
        var copy = new HalfEdgeMesh();
        var map = new Dictionary<MeshVertex, MeshVertex>();
        foreach (MeshVertex vertex in source.Vertices)
        {
            map[vertex] = copy.AddVertex(vertex.Position + offset);
        }

        foreach (MeshFace face in source.Faces)
        {
            copy.AddFace(source.GetRing(face).Select(vertex => map[vertex]).ToArray());
        }

        return copy;
    }

    /// <summary>
    /// Плоская сетка с дубликатами: <paramref name="seedVertices"/> вершин, совпадающих
    /// по позиции с кольцом центрального квада, и <paramref name="noiseVertices"/>
    /// изолированных дубликатов в случайных узлах сетки.
    /// </summary>
    private static HalfEdgeMesh GridWithDuplicates(int quadsPerSide, int seedVertices, int noiseVertices)
    {
        var random = new Random(Seed);
        var mesh = new HalfEdgeMesh();
        double step = 10.0 / quadsPerSide;
        var vertices = new MeshVertex[(quadsPerSide + 1) * (quadsPerSide + 1)];
        for (int j = 0; j <= quadsPerSide; j++)
        {
            for (int i = 0; i <= quadsPerSide; i++)
            {
                vertices[(j * (quadsPerSide + 1)) + i] = mesh.AddVertex(new Vector3d(i * step, j * step, 0));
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

        int center = quadsPerSide / 2;
        Vector3d[] seedPositions =
        [
            vertices[(center * (quadsPerSide + 1)) + center].Position,
            vertices[(center * (quadsPerSide + 1)) + center + 1].Position,
            vertices[((center + 1) * (quadsPerSide + 1)) + center + 1].Position,
            vertices[((center + 1) * (quadsPerSide + 1)) + center].Position,
        ];
        for (int i = 0; i < seedVertices; i++)
        {
            mesh.AddVertex(seedPositions[i]);
        }

        for (int i = 0; i < noiseVertices; i++)
        {
            int r = random.Next(1, quadsPerSide);
            int c = random.Next(1, quadsPerSide);
            mesh.AddVertex(vertices[(r * (quadsPerSide + 1)) + c].Position);
        }

        return mesh;
    }

    private static MeshFace CenterQuad(HalfEdgeMesh mesh)
    {
        int side = (int)Math.Round(Math.Sqrt(mesh.Faces.Count));
        return mesh.Faces[((side / 2) * side) + (side / 2)];
    }
}
