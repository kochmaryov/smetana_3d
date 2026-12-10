using SmetaNA.Core.Geometry;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Разрезание грани внутренним контуром (волна 1, задача M): PlanSplitFace/Apply/Revert —
/// тесты 1, 3, 6 из docs/plans/face-splitting.design.md §7. PR1: контур строго внутри
/// грани; PR2: посадка контура на рёбра/вершины (тест 2).
/// </summary>
public class FaceSplittingTests
{
    /// <summary>Брус 60×60×80 мм (верхняя грань на Z = 80).</summary>
    private static HalfEdgeMesh Box60() => ToolsTestSupport.Box(60, 60, 80);

    private static MeshFace TopFace(HalfEdgeMesh mesh) => ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);

    /// <summary>Контур бортика 5 мм на верхней грани: прямоугольник 5..55.</summary>
    private static Vector3d[] RimContour80 =>
    [
        new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 80),
    ];

    /// <summary>Снимок меша: топология и позиции вершин в порядке списка.</summary>
    private static (int Vertices, int Edges, int Faces, List<Vector3d> Positions) Snapshot(HalfEdgeMesh mesh)
        => (mesh.Vertices.Count, mesh.HalfEdges.Count / 2, mesh.Faces.Count, [.. mesh.Vertices.Select(v => v.Position)]);

    private static void AssertUnchanged(
        HalfEdgeMesh mesh,
        (int Vertices, int Edges, int Faces, List<Vector3d> Positions) before)
    {
        Assert.Equal(before.Vertices, mesh.Vertices.Count);
        Assert.Equal(before.Edges, mesh.HalfEdges.Count / 2);
        Assert.Equal(before.Faces, mesh.Faces.Count);
        for (int i = 0; i < before.Positions.Count; i++)
        {
            GeometryAssert.VectorEqual(before.Positions[i], mesh.Vertices[i].Position);
        }
    }

    // --- Тест 1: разрез квадрата внутренним контуром ---

    [Fact]
    public void PlanSplitFace_SquareInnerContour_CreatesInnerAndRimFaces_Watertight()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = TopFace(mesh);
        (int v, int e, int f) before = ToolsTestSupport.Topology(mesh);
        double volumeBefore = ToolsTestSupport.SignedVolume(mesh);

        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, RimContour80);

        Assert.False(plan.IsApplied);
        MeshEditOps.Apply(plan);

        Assert.True(plan.IsApplied);
        Assert.True(mesh.IsWatertight);
        MeshValidationResult validation = MeshValidator.Validate(mesh);
        Assert.True(validation.IsValid);
        Assert.Empty(validation.Defects);

        // 8 + 4 вершины контура; 6 − 1 исходная + 1 внутренняя + 8 треугольников ободка;
        // эйлерова характеристика замкнутого меша — 2.
        Assert.Equal(before.v + 4, mesh.Vertices.Count);
        Assert.Equal(before.f + 8, mesh.Faces.Count);
        Assert.Equal(mesh.Vertices.Count + mesh.Faces.Count - 2, mesh.HalfEdges.Count / 2);

        // Нормали внутренней грани и ободка — наружу (вверх), как у исходной.
        GeometryAssert.VectorEqual(Vector3d.UnitZ, MeshNormals.ComputeFaceNormal(plan.InnerFace!));
        foreach (MeshFace rim in plan.RimFaces)
        {
            GeometryAssert.VectorEqual(Vector3d.UnitZ, MeshNormals.ComputeFaceNormal(rim));
        }

        // Разрез топологический — объём тела не меняется.
        Assert.Equal(volumeBefore, ToolsTestSupport.SignedVolume(mesh), 9);
        // Исходная грань заменена: её нет в меше, её место заняли новые грани.
        Assert.DoesNotContain(top, mesh.Faces);
        Assert.True(plan.InnerFace is not null && plan.RimFaces.Count == 8);
    }

    // --- Undo-тождество: Apply → Revert → Apply ---

    [Fact]
    public void ApplyRevertApply_RestoresAndReproduces_Exactly()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = TopFace(mesh);
        var before = Snapshot(mesh);

        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, RimContour80);
        MeshEditOps.Apply(plan);
        var after = Snapshot(mesh);

        Assert.Throws<InvalidOperationException>(() => MeshEditOps.Apply(plan));

        MeshEditOps.Revert(plan);

        Assert.Equal(before.Vertices, mesh.Vertices.Count);
        Assert.Equal(before.Edges, mesh.HalfEdges.Count / 2);
        Assert.Equal(before.Faces, mesh.Faces.Count);
        Assert.True(mesh.IsWatertight);
        // Идентичность исходной грани сохранена (важно для выбора и предпросмотра).
        Assert.Contains(top, mesh.Faces);
        for (int i = 0; i < before.Positions.Count; i++)
        {
            GeometryAssert.VectorEqual(before.Positions[i], mesh.Vertices[i].Position);
        }

        Assert.Throws<InvalidOperationException>(() => MeshEditOps.Revert(plan));

        MeshEditOps.Apply(plan);

        Assert.Equal(after.Vertices, mesh.Vertices.Count);
        Assert.Equal(after.Edges, mesh.HalfEdges.Count / 2);
        Assert.Equal(after.Faces, mesh.Faces.Count);
        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
    }

    // --- Тест 3: наследование материала ---

    [Fact]
    public void Split_InheritsMaterial_FromTargetFace()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = TopFace(mesh);
        top.MaterialIndex = 3;

        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, RimContour80);
        MeshEditOps.Apply(plan);

        Assert.Equal(3, plan.InnerFace!.MaterialIndex);
        Assert.All(plan.RimFaces, rim => Assert.Equal(3, rim.MaterialIndex));
        foreach (MeshFace face in mesh.Faces)
        {
            if (!ReferenceEquals(face, plan.InnerFace) && !plan.RimFaces.Contains(face))
            {
                Assert.Equal(-1, face.MaterialIndex);
            }
        }
    }

    // --- Тест 6: негативные случаи — ошибка без порчи меша ---

    public static IEnumerable<object[]> InvalidContours()
    {
        yield return new object[] { new Vector3d[] { new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 79) } }; // непланарен
        yield return new object[] { new Vector3d[] { new(5, 5, 80), new(65, 5, 80), new(65, 55, 80), new(5, 55, 80) } }; // вне грани
        yield return new object[] { new Vector3d[] { new(5, 5, 80), new(55, 55, 80), new(5, 55, 80), new(55, 5, 80) } }; // самопересекающийся
        yield return new object[] { new Vector3d[] { new(30, 0, 80), new(50, 20, 80), new(10, 20, 80) } }; // касание границы (PR1 без расщепления рёбер)
        yield return new object[] { new Vector3d[] { new(30, 30, 80), new(40, 30, 80), new(35, 30, 80) } }; // нулевая площадь
        yield return new object[] { new Vector3d[] { new(5, 5, 80), new(55, 5, 80), new(55, 5, 80), new(5, 55, 80) } }; // повторяющиеся точки
    }

    [Theory]
    [MemberData(nameof(InvalidContours))]
    public void PlanSplitFace_InvalidContour_ThrowsAndLeavesMeshUntouched(Vector3d[] contour)
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = TopFace(mesh);
        var before = Snapshot(mesh);

        Assert.Throws<InvalidOperationException>(() => MeshEditOps.PlanSplitFace(mesh, top, contour));

        AssertUnchanged(mesh, before);
        Assert.True(mesh.IsWatertight);
    }

    /// <summary>Контур пересекает границу невыпуклой грани (оба конца внутри) — ошибка.</summary>
    [Fact]
    public void PlanSplitFace_ContourCrossingBoundary_OnNonConvexFace_ThrowsAndLeavesMeshUntouched()
    {
        HalfEdgeMesh mesh = ToolsTestSupport.Prism(ToolsTestSupport.StepFootprint, 10);
        MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);
        var before = Snapshot(mesh);

        // Отрезок (4,7)→(7,4) выходит из L-грани через вырез в точке (5,6).
        Vector3d[] contour = [new(4, 7, 10), new(7, 4, 10), new(4, 4, 10)];

        Assert.Throws<InvalidOperationException>(() => MeshEditOps.PlanSplitFace(mesh, top, contour));

        AssertUnchanged(mesh, before);
        Assert.True(mesh.IsWatertight);
    }
}
