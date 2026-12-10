using SmetaNA.Core.Geometry;
using SmetaNA.Core.Tools.Commands;
using SmetaNA.Core.Undo;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Краевые случаи разрезания граней (волна 3, задача M): почти-копланарные соседи
/// (допуск 1e-6), вложенные контуры, контур, совпадающий с кольцом грани, и серия
/// разрезов подряд — без порчи меша.
/// </summary>
public class FaceSplitEdgeCaseTests
{
    private static HalfEdgeMesh Box60() => ToolsTestSupport.Box(60, 60, 80);

    private static Vector3d[] RimContour80 =>
    [
        new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 80),
    ];

    private static (HalfEdgeMesh Mesh, SplitFacePlan Plan) SplitBox()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);
        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, RimContour80);
        MeshEditOps.Apply(plan);
        return (mesh, plan);
    }

    [Fact]
    public void IsCoplanarInteriorFace_AlmostCoplanarNeighbors_WithinToleranceBoundary()
    {
        (HalfEdgeMesh mesh, SplitFacePlan plan) = SplitBox();
        MeshFace inner = plan.InnerFace!;
        Assert.True(MeshEditOps.IsCoplanarInteriorFace(inner));

        // Наклоним одну грань ободка, подняв её внешний угол (угол коробки) на 5e-7 —
        // отклонение в пределах допуска 1e-6: сосед всё ещё «копланарен».
        MeshVertex corner = mesh.Vertices.Single(v =>
            Math.Abs(v.Position.X) <= 1e-9 && Math.Abs(v.Position.Y) <= 1e-9 && Math.Abs(v.Position.Z - 80) <= 1e-9);
        corner.Position = new Vector3d(0, 0, 80 + 5e-7);
        Assert.True(MeshEditOps.IsCoplanarInteriorFace(inner), "Отклонение 5e-7 укладывается в допуск 1e-6.");

        // 5e-5 — за допуском: дискриминатор возвращает false.
        corner.Position = new Vector3d(0, 0, 80 + 5e-5);
        Assert.False(MeshEditOps.IsCoplanarInteriorFace(inner), "Отклонение 5e-5 превышает допуск 1e-6.");
    }

    [Fact]
    public void NestedContour_InsideInnerFace_SplitsAgain_WatertightAndUndo()
    {
        (HalfEdgeMesh mesh, SplitFacePlan outer) = SplitBox();
        MeshFace inner = outer.InnerFace!;

        // Вложенный контур 15..45 внутри внутренней грани — разрез разрезает её снова.
        Vector3d[] nested = [new(15, 15, 80), new(45, 15, 80), new(45, 45, 80), new(15, 45, 80)];
        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, inner, nested);
        MeshEditOps.Apply(plan);

        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
        Assert.DoesNotContain(inner, mesh.Faces);

        MeshEditOps.Revert(plan);
        Assert.Contains(inner, mesh.Faces);
        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);

        MeshEditOps.Revert(outer);
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.True(mesh.IsWatertight);
    }

    [Fact]
    public void ContourMatchingInnerRing_FallsBackToOverlay_WithoutDamage()
    {
        (HalfEdgeMesh mesh, _) = SplitBox();
        var undo = new UndoStack();

        // Контур совпадает с кольцом внутренней грани: сегменты идут вдоль рёбер —
        // разрез невозможен, команда сохраняет прежнее поведение (проволока поверх).
        var command = new AddDrawingShapeCommand(mesh, DrawingShapeSpec.Closed(RimContour80), "Прямоугольник");
        undo.Push(command);

        AddDrawingShapeCommand.BuiltContour built = Assert.Single(command.Built);
        Assert.Null(built.SplitPlan);
        Assert.NotNull(built.Face);

        undo.Undo();
        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
    }

    [Fact]
    public void SeriesOfSplits_NestedAndOnRimTriangle_StayWatertight_UndoAll()
    {
        (HalfEdgeMesh mesh, SplitFacePlan first) = SplitBox();

        // Второй разрез — вложенный внутрь внутренней грани.
        Vector3d[] nested = [new(20, 20, 80), new(40, 20, 80), new(40, 40, 80), new(20, 40, 80)];
        SplitFacePlan second = MeshEditOps.PlanSplitFace(mesh, first.InnerFace!, nested);
        MeshEditOps.Apply(second);
        Assert.True(mesh.IsWatertight);

        // Третий разрез — маленький треугольник строго внутри грани ободка.
        MeshFace rim = mesh.Faces.First(face =>
            !ReferenceEquals(face, second.InnerFace) && !second.RimFaces.Contains(face)
            && mesh.GetRing(face).Count == 3);
        IReadOnlyList<MeshVertex> ring = mesh.GetRing(rim);
        Vector3d centroid = (ring[0].Position + ring[1].Position + ring[2].Position) * (1.0 / 3.0);
        Vector3d[] small =
        [
            centroid + (ring[0].Position - centroid) * 0.2,
            centroid + (ring[1].Position - centroid) * 0.2,
            centroid + (ring[2].Position - centroid) * 0.2,
        ];
        SplitFacePlan third = MeshEditOps.PlanSplitFace(mesh, rim, small);
        MeshEditOps.Apply(third);

        Assert.True(mesh.IsWatertight);
        MeshValidationResult validation = MeshValidator.Validate(mesh);
        Assert.True(validation.IsValid);
        Assert.Empty(validation.Defects);

        // Undo в обратном порядке возвращает исходный брус.
        MeshEditOps.Revert(third);
        MeshEditOps.Revert(second);
        MeshEditOps.Revert(first);
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.True(mesh.IsWatertight);
        Assert.Equal(60 * 60 * 80, ToolsTestSupport.SignedVolume(mesh), 6);
    }
}
