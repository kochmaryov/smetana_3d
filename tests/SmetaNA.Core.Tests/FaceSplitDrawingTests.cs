using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Tools.Commands;
using SmetaNA.Core.Tools.Drawing;
using SmetaNA.Core.Undo;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// PR3: разрез грани при рисовании — AddDrawingShapeCommand и инструменты рисования
/// разрезают грань копланарным замкнутым контуром; при невозможности разреза
/// сохраняется прежнее поведение (проволока + FillLoop поверх). Решение PR3:
/// fallback фиксируется тестами.
/// </summary>
public class FaceSplitDrawingTests
{
    private static HalfEdgeMesh Box60() => ToolsTestSupport.Box(60, 60, 80);

    private static Vector3d[] RimContour80 =>
    [
        new(5, 5, 80), new(55, 5, 80), new(55, 55, 80), new(5, 55, 80),
    ];

    [Fact]
    public void DrawingCommand_ClosedContourOnFace_SplitsFace_WatertightUndoRedo()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);
        var undo = new UndoStack();

        var command = new AddDrawingShapeCommand(
            mesh, DrawingShapeSpec.Closed(RimContour80), "Прямоугольник 50×50 мм");
        undo.Push(command);

        // Разрез вместо наложения: исходная грань заменена внутренней гранью и ободком.
        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
        Assert.Equal((12, 24, 14), ToolsTestSupport.Topology(mesh));
        AddDrawingShapeCommand.BuiltContour built = Assert.Single(command.Built);
        Assert.NotNull(built.SplitPlan);
        Assert.Null(built.Face);
        Assert.DoesNotContain(top, mesh.Faces);

        // Undo возвращает исходную грань с прежней идентичностью.
        undo.Undo();
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.Contains(top, mesh.Faces);
        Assert.True(mesh.IsWatertight);

        // Redo воспроизводит разрез.
        undo.Redo();
        Assert.Equal((12, 24, 14), ToolsTestSupport.Topology(mesh));
        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
    }

    [Fact]
    public void DrawingCommand_OnEmptyPlane_KeepsWireAndFillLoop()
    {
        var mesh = new HalfEdgeMesh();
        var undo = new UndoStack();

        var command = new AddDrawingShapeCommand(
            mesh, DrawingShapeSpec.Closed(RimContour80), "Прямоугольник 50×50 мм");
        undo.Push(command);

        // Регресс обычного рисования: проволочный контур + грань, без разреза.
        AddDrawingShapeCommand.BuiltContour built = Assert.Single(command.Built);
        Assert.Null(built.SplitPlan);
        Assert.NotNull(built.Face);
        Assert.Equal(4, built.Vertices.Count);
        Assert.Equal(8, mesh.HalfEdges.Count);
        Assert.Single(mesh.Faces);

        undo.Undo();
        Assert.Empty(mesh.Faces);
        Assert.Empty(mesh.Vertices);
        Assert.Empty(mesh.HalfEdges);
    }

    [Fact]
    public void DrawingCommand_InvalidContourOnFace_FallsBackToOverlay()
    {
        HalfEdgeMesh mesh = Box60();
        MeshFace top = ToolsTestSupport.FaceWithNormal(mesh, Vector3d.UnitZ);
        var undo = new UndoStack();

        // Самопересекающийся контур в плоскости верхней грани: разрез невозможен —
        // прежнее поведение (проволока + грань поверх), команда не падает.
        Vector3d[] bowtie = [new(5, 5, 80), new(55, 55, 80), new(5, 55, 80), new(55, 5, 80)];
        var command = new AddDrawingShapeCommand(mesh, DrawingShapeSpec.Closed(bowtie), "Прямоугольник");

        undo.Push(command);

        AddDrawingShapeCommand.BuiltContour built = Assert.Single(command.Built);
        Assert.Null(built.SplitPlan);
        Assert.NotNull(built.Face);
        Assert.Contains(top, mesh.Faces);
        Assert.Equal(7, mesh.Faces.Count);

        undo.Undo();
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
    }

    [Fact]
    public void RectangleTool_OnTopFace_SplitsFace_WatertightUndo()
    {
        HalfEdgeMesh mesh = Box60();
        (Scene scene, MeshNode node) = ToolsTestSupport.SceneWith(mesh);
        (ToolContext context, UndoStack undo) = ToolsTestSupport.ContextFor(scene);
        context.Viewport = ToolsTestSupport.ViewportFrom(
            new Vector3d(30, -40, 260), new Vector3d(30, 30, 40));

        var tool = new RectangleTool();
        tool.Activate(context);

        // Два клика — углы бортика 5 мм на верхней грани (z = 80).
        tool.OnPointer(PointerInput.Press(
            ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(5, 5, 80)), PointerButton.Left));
        tool.OnPointer(PointerInput.Move(ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(55, 55, 80))));
        tool.OnPointer(PointerInput.Press(
            ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(55, 55, 80)), PointerButton.Left));

        Assert.True(mesh.IsWatertight);
        Assert.True(MeshValidator.Validate(mesh).IsValid);
        Assert.Equal((12, 24, 14), ToolsTestSupport.Topology(mesh));

        // Внутренняя грань — регион контура 5..55.
        MeshFace inner = mesh.Faces.Single(f =>
            mesh.GetRing(f).Count == 4
            && mesh.GetRing(f).All(v =>
                Math.Abs(v.Position.X - 5) <= 1e-6 || Math.Abs(v.Position.X - 55) <= 1e-6));
        Assert.Equal(80, mesh.GetRing(inner)[0].Position.Z, 9);

        undo.Undo();
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.True(mesh.IsWatertight);
    }
}
