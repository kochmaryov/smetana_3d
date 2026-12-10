using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Tools.Commands;
using SmetaNA.Core.Undo;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// PR4: выдавливание полости — ExtrudeCavityCommand и дискриминатор PushPullTool.
/// Тесты 4 и 5 из docs/plans/face-splitting.design.md §7: брус 60×60×80, контур
/// стенки 5 мм, push/pull −75 мм → вертикальные стенки, дно Z = 5, объём 100 500 мм³.
/// </summary>
public class CavityExtrusionTests
{
    private const double CupVolumeMm3 = 60 * 60 * 80 - 50 * 50 * 75; // 100 500 мм³

    private static HalfEdgeMesh Box60() => ToolsTestSupport.Box(60, 60, 80);

    private static Vector3d[] RimContour80 =>
    [
        new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 80),
    ];

    /// <summary>Брус с разрезанной верхней гранью (внутренняя грань — контур 5..55).</summary>
    private static (HalfEdgeMesh Mesh, SplitFacePlan Plan) SplitBox()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);
        SplitFacePlan plan = MeshEditOps.PlanSplitFace(mesh, top, RimContour80);
        MeshEditOps.Apply(plan);
        return (mesh, plan);
    }

    [Fact]
    public void IsCoplanarInteriorFace_DistinguishesSplitFaceFromSolidFaces()
    {
        (HalfEdgeMesh mesh, SplitFacePlan plan) = SplitBox();

        // Внутренняя грань разреза: все соседи (ободок) копланарны.
        Assert.True(MeshEditOps.IsCoplanarInteriorFace(plan.InnerFace!));

        // Грань тела (дно бруса): соседи — боковые стенки, не копланарны.
        Assert.False(MeshEditOps.IsCoplanarInteriorFace(ToolsTestSupport.FaceWithNormal(mesh, -Vector3d.UnitZ)));

        // Свободная граница — не внутренняя грань.
        (HalfEdgeMesh drawn, MeshFace face) = ToolsTestSupport.DrawnQuad(10, 10);
        Assert.True(MeshEditOps.IsBoundaryFace(face));
        Assert.False(MeshEditOps.IsCoplanarInteriorFace(face));
    }

    [Fact]
    public void ExtrudeCavity_PushMinus75_CreatesVerticalWallsAndCorrectVolume()
    {
        (HalfEdgeMesh mesh, SplitFacePlan plan) = SplitBox();
        MeshFace inner = plan.InnerFace!;
        inner.MaterialIndex = 4;
        IReadOnlyList<MeshVertex> rimRing = mesh.GetRing(inner);
        var undo = new UndoStack();

        undo.Push(new ExtrudeCavityCommand(mesh, inner, -75));

        // Замкнутость и топология: 12 + 4 вершины крышки; 14 − 1 + 1 крышка + 4 стенки.
        Assert.True(mesh.IsWatertight);
        MeshValidationResult validation = MeshValidator.Validate(mesh);
        Assert.True(validation.IsValid);
        Assert.Empty(validation.Defects);
        Assert.Equal((16, 32, 18), ToolsTestSupport.Topology(mesh));

        // Объём тела — эталон стакана (60³ − 50·50·75).
        Assert.Equal(CupVolumeMm3, ToolsTestSupport.SignedVolume(mesh), 6);

        // Вершины ободка остались на Z = 80.
        Assert.All(rimRing, vertex => Assert.Equal(80, vertex.Position.Z, 9));

        // Стенки: четыре грани, соединяющие Z = 80 и Z = 5, с горизонтальными нормалями.
        List<MeshFace> walls = mesh.Faces.Where(face =>
        {
            IReadOnlyList<MeshVertex> ring = mesh.GetRing(face);
            return ring.Count == 4
                && ring.Any(v => Math.Abs(v.Position.Z - 80) <= 1e-9)
                && ring.Any(v => Math.Abs(v.Position.Z - 5) <= 1e-9);
        }).ToList();
        Assert.Equal(4, walls.Count);
        Assert.All(walls, wall =>
            Assert.True(Math.Abs(MeshNormals.ComputeFaceNormal(wall).Z) <= 1e-9, "Стенка должна быть вертикальной."));

        // Дно: грань на Z = 5 (нормаль — в полость); материал наследуется крышкой и стенками.
        MeshFace bottom = mesh.Faces.Single(face =>
            mesh.GetRing(face).All(v => Math.Abs(v.Position.Z - 5) <= 1e-9));
        Assert.Equal(4, bottom.MaterialIndex);
        Assert.All(walls, wall => Assert.Equal(4, wall.MaterialIndex));

        // Undo/redo: исходная грань возвращается с прежней идентичностью.
        undo.Undo();
        Assert.True(mesh.IsWatertight);
        Assert.Equal((12, 24, 14), ToolsTestSupport.Topology(mesh));
        Assert.Contains(inner, mesh.Faces);

        undo.Redo();
        Assert.True(mesh.IsWatertight);
        Assert.Equal((16, 32, 18), ToolsTestSupport.Topology(mesh));
        Assert.Equal(CupVolumeMm3, ToolsTestSupport.SignedVolume(mesh), 6);
    }

    [Fact]
    public void ExtrudeCavity_PositiveDistance_BuildsProtrusion()
    {
        (HalfEdgeMesh mesh, SplitFacePlan plan) = SplitBox();
        var undo = new UndoStack();

        undo.Push(new ExtrudeCavityCommand(mesh, plan.InnerFace!, 20));

        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
        Assert.Equal(60 * 60 * 80 + 50 * 50 * 20, ToolsTestSupport.SignedVolume(mesh), 6);

        // Дальняя крышка на Z = 100, нормаль вверх.
        MeshFace cap = mesh.Faces.Single(face =>
            mesh.GetRing(face).All(v => Math.Abs(v.Position.Z - 100) <= 1e-9));
        Assert.Equal(1, MeshNormals.ComputeFaceNormal(cap).Z, 9);
    }

    [Fact]
    public void Tool_PushPullOnSplitFace_CreatesCavity()
    {
        (HalfEdgeMesh mesh, SplitFacePlan plan) = SplitBox();
        (Scene scene, MeshNode node) = ToolsTestSupport.SceneWith(mesh);
        (ToolContext context, UndoStack undo) = ToolsTestSupport.ContextFor(scene);
        context.Viewport = ToolsTestSupport.ViewportFrom(
            new Vector3d(30, -30, 250), new Vector3d(30, 30, 0));

        var tool = new PushPullTool();
        tool.Activate(context);
        Vector2d press = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 80));
        Assert.True(tool.OnPointer(PointerInput.Press(press, PointerButton.Left)));
        Vector2d drag = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 5));
        Assert.True(tool.OnPointer(PointerInput.Move(drag)));
        Assert.True(tool.TryApplyValue(75));
        tool.Deactivate();

        Assert.True(mesh.IsWatertight);
        Assert.Equal(CupVolumeMm3, ToolsTestSupport.SignedVolume(mesh), 6);
        Assert.Equal(5, BottomZ(mesh), 6);
        Assert.True(undo.CanUndo);

        undo.Undo();
        Assert.True(mesh.IsWatertight);
        Assert.Equal((12, 24, 14), ToolsTestSupport.Topology(mesh));
    }

    private static double BottomZ(HalfEdgeMesh mesh)
    {
        double z = double.MaxValue;
        foreach (MeshVertex vertex in mesh.Vertices)
        {
            if (vertex.Position.X > 0.5 && vertex.Position.X < 59.5
                && vertex.Position.Y > 0.5 && vertex.Position.Y < 59.5
                && vertex.Position.Z < z)
            {
                z = vertex.Position.Z;
            }
        }

        return z;
    }
}
