using System.Diagnostics;
using SmetaNA.Core.Geometry;
using Xunit;
using Xunit.Abstractions;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Бенчмарк склейки после пространственного индекса (волна 4, задача M): путь коммита
/// push/pull (PlanFaceMoveAlongNormal + Apply + Revert) на демо-сцене 500k треугольников
/// против норматива DoD §5.6 (≤ 16 мс). Индекс устраняет O(N)-сканирование всех вершин
/// на каждый коммит: кандидаты склейки берутся из ячеек вокруг позиций семян.
/// </summary>
[Collection("benchmarks")]
public sealed class GlueDoDBenchmarkTests
{
    /// <summary>DoD §5.6: отклик push/pull ≤ 16 мс.</summary>
    private const double DodBudgetMs = 16;

    private const int WarmupIterations = 5;
    private const int MeasuredIterations = 30;

    private readonly ITestOutputHelper _output;

    public GlueDoDBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void PushPullCommit_DemoScene500k_MedianWithinDodBudget()
    {
        HalfEdgeMesh mesh = GridMesh(500); // 500 000 треугольников, 251 001 вершина
        MeshFace face = mesh.Faces[0];

        for (int i = 0; i < WarmupIterations; i++)
        {
            IReadOnlyList<VertexMove> warm = MeshEditOps.PlanFaceMoveAlongNormal(mesh, face, 5);
            MeshEditOps.Apply(warm);
            MeshEditOps.Revert(warm);
        }

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            IReadOnlyList<VertexMove> moves = MeshEditOps.PlanFaceMoveAlongNormal(mesh, face, 5);
            MeshEditOps.Apply(moves);
            MeshEditOps.Revert(moves);
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        _output.WriteLine(
            $"[BENCH] push/pull коммит со склейкой по индексу, 500k треугольников: мин={samples.Min():F3} мс, " +
            $"медиана={Median(samples):F3} мс, p95={Percentile(samples, 0.95):F3} мс, макс={samples.Max():F3} мс, " +
            $"итераций={samples.Length}");
        Assert.True(
            Median(samples) <= DodBudgetMs,
            $"Медиана коммита {Median(samples):F2} мс превышает бюджет DoD {DodBudgetMs} мс.");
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

    /// <summary>Сетка-рельеф Q×Q квадов (детерминированные высоты) — как в PushPullLatencyBenchmarkTests.</summary>
    private static HalfEdgeMesh GridMesh(int quadsPerSide)
    {
        var mesh = new HalfEdgeMesh();
        double step = 2000.0 / quadsPerSide;
        var vertices = new MeshVertex[(quadsPerSide + 1) * (quadsPerSide + 1)];
        for (int j = 0; j <= quadsPerSide; j++)
        {
            for (int i = 0; i <= quadsPerSide; i++)
            {
                double x = -1000.0 + (i * step);
                double y = -1000.0 + (j * step);
                double z = 60.0 * Math.Sin(x * 0.0021) * Math.Cos(y * 0.0017);
                vertices[(j * (quadsPerSide + 1)) + i] = mesh.AddVertex(new Vector3d(x, y, z));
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
}
