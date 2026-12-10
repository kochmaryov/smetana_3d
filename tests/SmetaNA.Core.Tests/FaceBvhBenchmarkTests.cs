using System.Diagnostics;
using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Undo;
using Xunit;
using Xunit.Abstractions;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Бенчмарк пикинга после BVH (волна 6, задача M): SceneFacePicker.TryPick на
/// демо-сцене 500k треугольников против бюджета DoD-стиля ≤ 16 мс. Отдельно
/// печатается полный путь наведения инструмента (пик + привязки) — он не входит
/// в бюджет пика.
/// </summary>
[Collection("benchmarks")]
public sealed class FaceBvhBenchmarkTests
{
    private const double PickBudgetMs = 16;

    private const int WarmupIterations = 5;
    private const int MeasuredIterations = 30;

    private readonly ITestOutputHelper _output;

    public FaceBvhBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void FacePick_DemoScene500k_MedianWithinBudget()
    {
        HalfEdgeMesh mesh = GridMesh(500); // 500 000 треугольников
        (Scene scene, MeshNode node) = ToolsTestSupport.SceneWith(mesh);
        (ToolContext context, UndoStack undo) = ToolsTestSupport.ContextFor(scene);
        context.Viewport = ToolsTestSupport.ViewportFrom(
            new Vector3d(0, -4000, 3000), new Vector3d(0, 0, 0));
        Vector2d pixel = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(0, 0, 0));

        for (int i = 0; i < WarmupIterations; i++)
        {
            SceneFacePicker.TryPick(scene, context.Viewport.PickRay(pixel), out _);
        }

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            bool found = SceneFacePicker.TryPick(scene, context.Viewport.PickRay(pixel), out _);
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        _output.WriteLine(
            $"[BENCH] пик грани (SceneFacePicker, BVH), 500k треугольников: мин={samples.Min():F3} мс, " +
            $"медиана={Median(samples):F3} мс, p95={Percentile(samples, 0.95):F3} мс, макс={samples.Max():F3} мс, " +
            $"итераций={samples.Length}");
        Assert.True(
            Median(samples) <= PickBudgetMs,
            $"Медиана пика {Median(samples):F2} мс превышает бюджет {PickBudgetMs} мс.");
    }

    [Fact]
    public void ToolHover_DemoScene500k_ReportOnly()
    {
        HalfEdgeMesh mesh = GridMesh(500);
        (Scene scene, MeshNode node) = ToolsTestSupport.SceneWith(mesh);
        (ToolContext toolContext, UndoStack undo) = ToolsTestSupport.ContextFor(scene);
        toolContext.Viewport = ToolsTestSupport.ViewportFrom(
            new Vector3d(0, -4000, 3000), new Vector3d(0, 0, 0));
        Vector2d pixel = ToolsTestSupport.PixelOf(toolContext.Viewport, new Vector3d(0, 0, 0));

        var tool = new PushPullTool();
        tool.Activate(toolContext);
        for (int i = 0; i < WarmupIterations; i++)
        {
            tool.OnPointer(PointerInput.Move(pixel));
        }

        var samples = new double[MeasuredIterations];
        for (int i = 0; i < samples.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            tool.OnPointer(PointerInput.Move(pixel));
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        tool.Deactivate();
        _output.WriteLine(
            $"[BENCH] наведение инструмента (пик + привязки), 500k треугольников: мин={samples.Min():F3} мс, " +
            $"медиана={Median(samples):F3} мс, p95={Percentile(samples, 0.95):F3} мс, макс={samples.Max():F3} мс, " +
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
