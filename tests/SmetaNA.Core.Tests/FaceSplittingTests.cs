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

    // --- Тест 2: посадка контура на рёбра/вершины (расщепление рёбер) ---

    /// <summary>Контур углом на ребре верхней грани: ребро расщепляется вместе с twin-парой.</summary>
    [Fact]
    public void PlanSplitFace_ContourCornerOnEdge_SplitsEdgeInBothRings_Watertight()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = TopFace(mesh);

        // Треугольник углом (30,0) на нижнем ребре верхней грани, остальные вершины внутри.
        Vector3d[] contour = [new(30, 0, 80), new(50, 20, 80), new(10, 20, 80)];

        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, contour);
        MeshEditOps.Apply(plan);

        Assert.True(mesh.IsWatertight);
        MeshValidationResult validation = MeshValidator.Validate(mesh);
        Assert.True(validation.IsValid);
        Assert.Empty(validation.Defects);

        // 8 + 1 вершина расщепления + 2 внутренние вершины контура;
        // 6 − 1 + 1 внутренняя + 6 треугольников ободка (кольцо из 8 вершин со щелью).
        Assert.Equal(11, mesh.Vertices.Count);
        Assert.Equal(12, mesh.Faces.Count);
        Assert.Equal(11 + 12 - 2, mesh.HalfEdges.Count / 2);

        // Вершина расщепления вставлена в кольцо соседней грани (twin-пара расщеплена).
        MeshVertex split = Assert.Single(mesh.Vertices, v =>
            Math.Abs(v.Position.X - 30) <= 1e-9 && Math.Abs(v.Position.Y) <= 1e-9 && Math.Abs(v.Position.Z - 80) <= 1e-9);
        MeshFace side = mesh.Faces.Single(f => f != plan.InnerFace && !plan.RimFaces.Contains(f)
            && mesh.GetRing(f).Contains(split));
        Assert.Contains(split, mesh.GetRing(side));

        // Внутренняя грань — регион контура, нормаль наружу.
        GeometryAssert.VectorEqual(Vector3d.UnitZ, MeshNormals.ComputeFaceNormal(plan.InnerFace!));

        // Undo-тождество: Revert возвращает исходный брус, Apply воспроизводит.
        MeshEditOps.Revert(plan);
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.Contains(top, mesh.Faces);
        Assert.True(mesh.IsWatertight);
        MeshEditOps.Apply(plan);
        Assert.Equal((11, 21, 12), ToolsTestSupport.Topology(mesh));
        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
    }

    /// <summary>Контур углом точно на существующей вершине грани: вершина переиспользуется, дубликат не создаётся.</summary>
    [Fact]
    public void PlanSplitFace_ContourCornerOnExistingVertex_ReusesVertex()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = TopFace(mesh);
        MeshVertex corner = mesh.Vertices.Single(v =>
            Math.Abs(v.Position.X) <= 1e-9 && Math.Abs(v.Position.Y) <= 1e-9 && Math.Abs(v.Position.Z - 80) <= 1e-9);

        Vector3d[] contour = [new(0, 0, 80), new(30, 20, 80), new(20, 30, 80)];

        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, contour);
        MeshEditOps.Apply(plan);

        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);

        // 8 + 2 новые вершины (угол на существующей вершине переиспользован);
        // 6 − 1 + 1 внутренняя + 5 треугольников ободка (кольцо из 7 вершин со щелью).
        Assert.Equal(10, mesh.Vertices.Count);
        Assert.Equal(11, mesh.Faces.Count);
        Assert.Equal(10 + 11 - 2, mesh.HalfEdges.Count / 2);
        Assert.Contains(corner, mesh.Vertices);
        Assert.Contains(corner, mesh.GetRing(plan.InnerFace!));

        MeshEditOps.Revert(plan);
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.True(mesh.IsWatertight);
    }

    /// <summary>Контур касается границы в двух точках: ободок раскладывается на два региона.</summary>
    [Fact]
    public void PlanSplitFace_ContourTouchingTwoEdges_DecomposesRimIntoTwoRegions()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = TopFace(mesh);

        // Треугольник углами на нижнем (30,0) и левом (0,30) рёбрах верхней грани.
        Vector3d[] contour = [new(30, 0, 80), new(0, 30, 80), new(10, 10, 80)];

        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, contour);
        MeshEditOps.Apply(plan);

        Assert.True(mesh.IsWatertight);
        MeshValidationResult validation = MeshValidator.Validate(mesh);
        Assert.True(validation.IsValid);
        Assert.Empty(validation.Defects);

        // 8 + 2 вершины расщепления + 1 внутренняя; два региона ободка:
        // кольца из 5 и 4 вершин → 3 + 2 треугольника.
        Assert.Equal(11, mesh.Vertices.Count);
        Assert.Equal(11, mesh.Faces.Count);
        Assert.Equal(11 + 11 - 2, mesh.HalfEdges.Count / 2);
        Assert.Equal(5, plan.RimFaces.Count);

        MeshEditOps.Revert(plan);
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.Contains(top, mesh.Faces);
        Assert.True(mesh.IsWatertight);
    }

    // --- Тест 6: негативные случаи — ошибка без порчи меша ---

    public static IEnumerable<object[]> InvalidContours()
    {
        yield return new object[] { new Vector3d[] { new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 79) } }; // непланарен
        yield return new object[] { new Vector3d[] { new(5, 5, 80), new(65, 5, 80), new(65, 55, 80), new(5, 55, 80) } }; // вне грани
        yield return new object[] { new Vector3d[] { new(5, 5, 80), new(55, 55, 80), new(5, 55, 80), new(55, 5, 80) } }; // самопересекающийся
        yield return new object[] { new Vector3d[] { new(30, 0, 80), new(40, -5, 80), new(20, -5, 80) } }; // касание границы без входа внутрь
        yield return new object[] { new Vector3d[] { new(30, 0, 80), new(40, 0, 80), new(40, 10, 80), new(30, 10, 80) } }; // контур идёт вдоль ребра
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
