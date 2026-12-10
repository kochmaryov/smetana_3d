using System.Diagnostics;
using SmetaNA.Core.Geometry;
using Xunit;
using Xunit.Abstractions;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Бенчмарк многомешевой склейки (волна 5, задача M): путь коммита
/// (PlanMove по подготовленным группам + Apply + Revert) на сцене 2×250k
/// треугольников против DoD §5.6 (≤ 16 мс).
/// </summary>
[Collection("benchmarks")]
public sealed class MultiMeshGlueBenchmarkTests
{
    private const double DodBudgetMs = 16;

    private const int WarmupIterations = 5;
    private const int MeasuredIterations = 30;

    private readonly ITestOutputHelper _output;

    public MultiMeshGlueBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void MultiMeshCommit_TwoMeshes500k_MedianWithinDodBudget()
    {
        HalfEdgeMesh a = GridMesh(354); // по ~250k треугольников на меш
        HalfEdgeMesh b = GridMesh(354);
        IReadOnlyList<MeshVertex> seeds = a.GetRing(a.Faces[0]);
        var scope = new GlueScopeGroups([(a, a.Vertices), (b, b.Vertices)]);

        for (int i = 0; i < WarmupIterations; i++)
        {
            IReadOnlyList<VertexMove> warm = MeshEditOps.PlanMove(seeds, scope, new Vector3d(0, 0, 100));
            MeshEditOps.Apply(warm);
            MeshEditOps.Revert(warm);
        }

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            IReadOnlyList<VertexMove> moves = MeshEditOps.PlanMove(seeds, scope, new Vector3d(0, 0, 100));
            MeshEditOps.Apply(moves);
            MeshEditOps.Revert(moves);
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        _output.WriteLine(
            $"[BENCH] многомешевый коммит склейки (2×250k, группы по мешам): мин={samples.Min():F3} мс, " +
            $"медиана={Median(samples):F3} мс, p95={Percentile(samples, 0.95):F3} мс, макс={samples.Max():F3} мс, " +
            $"итераций={samples.Length}");
        Assert.True(
            Median(samples) <= DodBudgetMs,
            $"Медиана многомешевого коммита {Median(samples):F2} мс превышает бюджет DoD {DodBudgetMs} мс.");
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
