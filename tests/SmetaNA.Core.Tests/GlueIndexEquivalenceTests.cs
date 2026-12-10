using SmetaNA.Core.Geometry;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Эквивалентность индекса склейки и полного сканирования (волна 4, задача M):
/// на случайных мешах с совпадающими по позиции вершинами оба пути
/// <see cref="MeshEditOps.PlanMove"/> дают одни и те же переносы — до и после
/// циклов Apply/Revert (инкрементальная синхронизация индекса).
/// </summary>
public class GlueIndexEquivalenceTests
{
    private const int Seed = 20261201;

    [Fact]
    public void IndexPath_MatchesScanPath_OnRandomGridWithDuplicates()
    {
        HalfEdgeMesh mesh = GridWithDuplicates(quadsPerSide: 20, seedVertices: 4, noiseVertices: 8);
        MeshFace face = CenterQuad(mesh);
        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);

        // Путь индекса: glueScope — список вершин этого же меша (та же ссылка).
        IReadOnlyList<VertexMove> indexed = MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7));

        // Путь сканирования: копия списка — другая ссылка.
        IReadOnlyList<VertexMove> scanned = MeshEditOps.PlanMove(seeds, new List<MeshVertex>(mesh.Vertices), new Vector3d(0, 0, 7));

        AssertSameMoves(indexed, scanned);

        // Склейка действительно нашла совпадающие вершины (семена + 4 дубликата).
        Assert.Equal(seeds.Count + 4, indexed.Count);
    }

    [Fact]
    public void IndexPath_AfterApplyRevert_StillMatchesScan()
    {
        HalfEdgeMesh mesh = GridWithDuplicates(quadsPerSide: 20, seedVertices: 4, noiseVertices: 8);
        MeshFace face = CenterQuad(mesh);
        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);

        // Первый план строит индекс; Apply/Revert синхронизируют его инкрементально.
        IReadOnlyList<VertexMove> first = MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7));
        MeshEditOps.Apply(first);
        MeshEditOps.Revert(first);

        // После цикла состояние исходное — оба пути снова должны совпасть.
        AssertSameMoves(
            MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7)),
            MeshEditOps.PlanMove(seeds, new List<MeshVertex>(mesh.Vertices), new Vector3d(0, 0, 7)));

        // И на перенесённом состоянии (индекс обновлён Apply).
        MeshEditOps.Apply(first);
        AssertSameMoves(
            MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 3)),
            MeshEditOps.PlanMove(seeds, new List<MeshVertex>(mesh.Vertices), new Vector3d(0, 0, 3)));
        MeshEditOps.Revert(first);
    }

    [Fact]
    public void IndexPath_AfterDirectPositionWrite_RebuildsAndMatchesScan()
    {
        HalfEdgeMesh mesh = GridWithDuplicates(quadsPerSide: 20, seedVertices: 4, noiseVertices: 0);
        MeshFace face = CenterQuad(mesh);
        IReadOnlyList<MeshVertex> seeds = mesh.GetRing(face);

        // Строим индекс первым планом.
        _ = MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7));

        // Прямая запись позиции (минуя Apply/Revert) делает индекс устаревшим —
        // следующий план обязан перестроить его и дать тот же результат, что и скан.
        MeshVertex moved = seeds[0];
        moved.Position = new Vector3d(moved.Position.X, moved.Position.Y, moved.Position.Z + 0.5);

        AssertSameMoves(
            MeshEditOps.PlanMove(seeds, mesh.Vertices, new Vector3d(0, 0, 7)),
            MeshEditOps.PlanMove(seeds, new List<MeshVertex>(mesh.Vertices), new Vector3d(0, 0, 7)));
    }

    private static void AssertSameMoves(IReadOnlyList<VertexMove> indexed, IReadOnlyList<VertexMove> scanned)
    {
        Assert.Equal(scanned.Count, indexed.Count);
        foreach (VertexMove move in indexed)
        {
            Assert.Contains(scanned, candidate =>
                ReferenceEquals(candidate.Vertex, move.Vertex)
                && candidate.From == move.From
                && candidate.To == move.To);
        }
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

        // Дубликаты в позициях кольца центрального квада (склеиваются с семенами).
        int center = quadsPerSide / 2;
        MeshVertex v00 = vertices[(center * (quadsPerSide + 1)) + center];
        MeshVertex v10 = vertices[(center * (quadsPerSide + 1)) + center + 1];
        MeshVertex v11 = vertices[((center + 1) * (quadsPerSide + 1)) + center + 1];
        MeshVertex v01 = vertices[((center + 1) * (quadsPerSide + 1)) + center];
        Vector3d[] seedPositions = [v00.Position, v10.Position, v11.Position, v01.Position];
        for (int i = 0; i < seedVertices; i++)
        {
            mesh.AddVertex(seedPositions[i]);
        }

        // Изолированные дубликаты в случайных узлах (не совпадают с семенами).
        for (int i = 0; i < noiseVertices; i++)
        {
            int r = random.Next(1, quadsPerSide); // не центр
            int c = random.Next(1, quadsPerSide);
            MeshVertex source = vertices[(r * (quadsPerSide + 1)) + c];
            mesh.AddVertex(source.Position);
        }

        return mesh;
    }

    private static MeshFace CenterQuad(HalfEdgeMesh mesh)
    {
        int side = (int)Math.Round(Math.Sqrt(mesh.Faces.Count));
        return mesh.Faces[((side / 2) * side) + (side / 2)];
    }
}
