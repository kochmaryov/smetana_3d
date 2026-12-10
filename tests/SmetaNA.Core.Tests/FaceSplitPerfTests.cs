using System.Diagnostics;
using SmetaNA.Core.Geometry;
using SmetaNA.Core.Tools.Commands;
using Xunit;
using Xunit.Abstractions;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Производительность разрезания граней на моделях крупнее эталона (волна 3, задача M):
/// плоская сетка ~50k треугольников (разрез + рисование через команду + полость + undo)
/// и большая плоская грань с кольцом из 160 вершин (ушная триангуляция ободка).
/// Бюджеты — регрессионная страховка (машина не эталонная); числа печатаются [BENCH].
/// </summary>
[Collection("benchmarks")]
public sealed class FaceSplitPerfTests
{
    /// <summary>Регрессионные бюджеты: страховка от квадратичных/кубических деградаций.</summary>
    private const double SplitOn50kBudgetMs = 500;
    private const double DrawingOn50kBudgetMs = 500;
    private const double CavityOn50kBudgetMs = 500;
    private const double BigRingSplitBudgetMs = 3000;

    private const int WarmupIterations = 3;
    private const int MeasuredIterations = 10;

    private readonly ITestOutputHelper _output;

    public FaceSplitPerfTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void SplitApplyRevert_FlatGrid50k_WithinBudget()
    {
        HalfEdgeMesh mesh = FlatGrid(158); // ~25k квадов ≈ 50k треугольников, z = 0
        MeshFace face = CenterQuad(mesh);
        Vector3d[] contour = ContourAround(face, margin: 0.25);

        for (int i = 0; i < WarmupIterations; i++)
        {
            SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, face, contour);
            MeshEditOps.Apply(plan);
            MeshEditOps.Revert(plan);
        }

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, face, contour);
            MeshEditOps.Apply(plan);
            MeshEditOps.Revert(plan);
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        Report("разрез (Plan+Apply+Revert), плоская сетка ~50k", samples);
        Assert.True(Median(samples) <= SplitOn50kBudgetMs,
            $"Медиана разреза {Median(samples):F2} мс превышает бюджет {SplitOn50kBudgetMs} мс.");
    }

    [Fact]
    public void DrawingCommand_FlatGrid50k_WithinBudget()
    {
        HalfEdgeMesh mesh = FlatGrid(158);
        MeshFace face = CenterQuad(mesh);
        Vector3d[] contour = ContourAround(face, margin: 0.25);

        for (int i = 0; i < WarmupIterations; i++)
        {
            var command = new AddDrawingShapeCommand(mesh, DrawingShapeSpec.Closed(contour), "Прямоугольник");
            command.Execute();
            command.Undo();
        }

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var command = new AddDrawingShapeCommand(mesh, DrawingShapeSpec.Closed(contour), "Прямоугольник");
            var clock = Stopwatch.StartNew();
            command.Execute();
            command.Undo();
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        Report("рисование по грани (команда) с разрезом, плоская сетка ~50k", samples);
        Assert.True(Median(samples) <= DrawingOn50kBudgetMs,
            $"Медиана рисования {Median(samples):F2} мс превышает бюджет {DrawingOn50kBudgetMs} мс.");
    }

    [Fact]
    public void CavityExtrudeUndo_FlatGrid50k_WithinBudget()
    {
        HalfEdgeMesh mesh = FlatGrid(158);
        MeshFace face = CenterQuad(mesh);
        Vector3d[] contour = ContourAround(face, margin: 0.25);
        SplitFacePlan split = MeshEditOps.PlanSplitFace(mesh, face, contour);
        MeshEditOps.Apply(split);
        MeshFace inner = split.InnerFace!;

        var command = new ExtrudeCavityCommand(mesh, inner, -10);
        for (int i = 0; i < WarmupIterations; i++)
        {
            command.Execute();
            command.Undo();
        }

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            command.Execute();
            command.Undo();
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        Report("полость (Execute+Undo), плоская сетка ~50k", samples);
        Assert.True(Median(samples) <= CavityOn50kBudgetMs,
            $"Медиана полости {Median(samples):F2} мс превышает бюджет {CavityOn50kBudgetMs} мс.");
    }

    [Fact]
    public void Split_BigFlatRing160_WithinBudget()
    {
        HalfEdgeMesh mesh = FlatPrism(160, 80);
        MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);
        Vector3d[] contour = [new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 80)];

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, contour);
            MeshEditOps.Apply(plan);
            MeshEditOps.Revert(plan);
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        Report("разрез, плоская грань с кольцом 160 вершин", samples);
        Assert.True(Median(samples) <= BigRingSplitBudgetMs,
            $"Медиана разреза большого кольца {Median(samples):F2} мс превышает бюджет {BigRingSplitBudgetMs} мс.");
    }

    /// <summary>Плоская сетка Q×Q квадов (z = 0) — ~2·Q² треугольников.</summary>
    private static HalfEdgeMesh FlatGrid(int quadsPerSide)
    {
        var mesh = new HalfEdgeMesh();
        double step = 60.0 / quadsPerSide;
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

        return mesh;
    }

    /// <summary>Центральный квад сетки (внутренняя грань с соседями по всем рёбрам).</summary>
    private static MeshFace CenterQuad(HalfEdgeMesh mesh)
    {
        int side = (int)Math.Round(Math.Sqrt(mesh.Faces.Count));
        return mesh.Faces[((side / 2) * side) + (side / 2)];
    }

    /// <summary>Прямоугольный контур внутри грани с отступом (доля размера ребра).</summary>
    private static Vector3d[] ContourAround(MeshFace face, double margin)
    {
        IReadOnlyList<MeshVertex> ring = Enumerate(face);
        Vector3d min = ring[0].Position;
        Vector3d max = ring[0].Position;
        foreach (MeshVertex vertex in ring)
        {
            min = new Vector3d(Math.Min(min.X, vertex.Position.X), Math.Min(min.Y, vertex.Position.Y), min.Z);
            max = new Vector3d(Math.Max(max.X, vertex.Position.X), Math.Max(max.Y, vertex.Position.Y), max.Z);
        }

        double z = min.Z;
        double inset = (max.X - min.X) * margin;
        return
        [
            new(min.X + inset, min.Y + inset, z),
            new(max.X - inset, min.Y + inset, z),
            new(max.X - inset, max.Y - inset, z),
            new(min.X + inset, max.Y - inset, z),
        ];
    }

    private static IReadOnlyList<MeshVertex> Enumerate(MeshFace face)
    {
        var ring = new List<MeshVertex>();
        MeshHalfEdge start = face.HalfEdge;
        MeshHalfEdge edge = start;
        do
        {
            ring.Add(edge.Origin);
            edge = edge.Next!;
        }
        while (edge != start);
        return ring;
    }

    /// <summary>Плоская призма с кольцом из N вершин (верхняя грань z = height).</summary>
    private static HalfEdgeMesh FlatPrism(int ringSize, double height)
    {
        var mesh = new HalfEdgeMesh();
        var bottom = new MeshVertex[ringSize];
        var top = new MeshVertex[ringSize];
        for (int i = 0; i < ringSize; i++)
        {
            // Обход квадрата 60×60 против часовой (снизу → вправо → вверх → влево).
            double t = (double)i / ringSize;
            double x, y;
            if (t < 0.25)
            {
                x = 60 * (4 * t);
                y = 0;
            }
            else if (t < 0.5)
            {
                x = 60;
                y = 60 * ((4 * t) - 1);
            }
            else if (t < 0.75)
            {
                x = 60 * (3 - (4 * t));
                y = 60;
            }
            else
            {
                x = 0;
                y = 60 * (4 - (4 * t));
            }

            bottom[i] = mesh.AddVertex(new Vector3d(x, y, 0));
            top[i] = mesh.AddVertex(new Vector3d(x, y, height));
        }

        var topRing = new MeshVertex[ringSize];
        var bottomRing = new MeshVertex[ringSize];
        for (int i = 0; i < ringSize; i++)
        {
            topRing[i] = top[i];
            bottomRing[i] = bottom[ringSize - 1 - i];
        }

        mesh.AddFace(topRing);
        mesh.AddFace(bottomRing);
        for (int i = 0; i < ringSize; i++)
        {
            int next = (i + 1) % ringSize;
            mesh.AddFace([bottom[i], bottom[next], top[next], top[i]]);
        }

        return mesh;
    }

    private void Report(string label, double[] samples)
    {
        _output.WriteLine(
            $"[BENCH] {label}: мин={samples.Min():F3} мс, медиана={Median(samples):F3} мс, " +
            $"p95={Percentile(samples, 0.95):F3} мс, макс={samples.Max():F3} мс, " +
            $"итераций={samples.Length}");
    }

    private static double Median(double[] samples) => Percentile(samples, 0.5);

    private static double Percentile(double[] samples, double q)
    {
        var sorted = (double[])samples.Clone();
        Array.Sort(sorted);
        double position = q * (sorted.Length - 1);
        int lower = (int)Math.Floor(position);
        int upper = (int)Math.Ceiling(position);
        if (lower == upper)
        {
            return sorted[lower];
        }

        double weight = position - lower;
        return (sorted[lower] * (1 - weight)) + (sorted[upper] * weight);
    }
}
