using SmetaNA.Core.Geometry;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Fuzz разрезания граней (волна 3, задача M): детерминированный seed, 100 случайных
/// прямоугольных контуров внутри верхней грани бруса. После каждого Apply меш
/// watertight и валиден, Revert возвращает исходный брус, повторный Apply даёт ту же
/// топологию; исключения, кроме ожидаемых валидационных, недопустимы.
/// </summary>
public class FaceSplitFuzzTests
{
    private const int Iterations = 100;
    private const int Seed = 20261124;

    [Fact]
    public void Fuzz_RandomRectContours_SplitRevertApply_StaysValid()
    {
        var random = new Random(Seed);
        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            HalfEdgeMesh mesh = ToolsTestSupport.Box(60, 60, 80);
            MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);

            // Случайный прямоугольник строго внутри грани (отступы 2..25 мм).
            double x0 = 2 + (random.NextDouble() * 21);
            double y0 = 2 + (random.NextDouble() * 21);
            double x1 = Math.Min(58, x0 + 5 + (random.NextDouble() * 20));
            double y1 = Math.Min(58, y0 + 5 + (random.NextDouble() * 20));
            if (x1 - x0 < 2 || y1 - y0 < 2)
            {
                continue;
            }

            Vector3d[] contour =
            [
                new(x0, y0, 80), new(x1, y0, 80), new(x1, y1, 80), new(x0, y1, 80),
            ];

            // Исключений здесь не ожидается вовсе: контур заведомо строго внутри грани.
            SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, contour);

            MeshEditOps.Apply(plan);

            Assert.True(mesh.IsWatertight, $"Итерация {iteration}: меш не watertight после Apply.");
            MeshValidationResult validation = MeshValidator.Validate(mesh);
            Assert.True(validation.IsValid, $"Итерация {iteration}: меш невалиден после Apply.");
            Assert.Empty(validation.Defects);
            Assert.Equal(60 * 60 * 80, ToolsTestSupport.SignedVolume(mesh), 6);
            (int v, int e, int f) after = ToolsTestSupport.Topology(mesh);

            MeshEditOps.Revert(plan);

            Assert.True(mesh.IsWatertight, $"Итерация {iteration}: меш не watertight после Revert.");
            Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
            Assert.Contains(top, mesh.Faces);
            Assert.Equal(60 * 60 * 80, ToolsTestSupport.SignedVolume(mesh), 6);

            MeshEditOps.Apply(plan);

            Assert.Equal(after, ToolsTestSupport.Topology(mesh));
            Assert.True(mesh.IsWatertight, $"Итерация {iteration}: меш не watertight после повторного Apply.");
            Assert.True(MeshValidator.Validate(mesh).IsValid);
        }
    }
}
