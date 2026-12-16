using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Undo;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Многомешевая склейка (волна 5, задача M): push/pull на одном меше тянет
/// совпадающие по позиции вершины соседнего меша — семантика полного скана,
/// watertight и undo/redo обоих мешей.
/// </summary>
public class MultiMeshGlueTests
{
    [Fact]
    public void Tool_PushPull_TwoAdjacentBoxes_GluesBoundaryVertices_WatertightUndo()
    {
        HalfEdgeMesh a = ToolsTestSupport.Box(60, 60, 80);
        HalfEdgeMesh b = ToolsTestSupport.Box(60, 60, 80, new Vector3d(60, 0, 0));
        (Scene scene, MeshNode nodeA) = ToolsTestSupport.SceneWith(a, "A");
        scene.Root.AddChild(new MeshNode { Mesh = b, Name = "B" });
        (ToolContext context, UndoStack undo) = ToolsTestSupport.ContextFor(scene);
        context.Viewport = ToolsTestSupport.ViewportFrom(
            new Vector3d(30, -80, 260), new Vector3d(30, 30, 40));

        var tool = new PushPullTool();
        tool.Activate(context);
        Vector2d press = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 80));
        Assert.True(tool.OnPointer(PointerInput.Press(press, PointerButton.Left)));
        Vector2d drag = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 60));
        Assert.True(tool.OnPointer(PointerInput.Move(drag)));
        Assert.True(tool.TryApplyValue(20));
        tool.Deactivate();

        // Верхняя грань A опущена на 20 мм.
        Assert.Equal(60, a.GetRing(ToolsTestSupport.FaceWithNormal(a, Vector3d.UnitZ))[0].Position.Z, 6);

        // Граница мешей: вершины B на плоскости x = 60 склеились с A и опустились вместе.
        Assert.All(b.Vertices.Where(v => Math.Abs(v.Position.X - 60) <= 1e-9), vertex =>
            Assert.Equal(vertex.Position.Z <= 1e-9 ? 0 : 60, vertex.Position.Z, 6));

        Assert.True(a.IsWatertight);
        Assert.True(b.IsWatertight);
        Assert.True(undo.CanUndo);

        undo.Undo();
        Assert.Equal(80, a.GetRing(ToolsTestSupport.FaceWithNormal(a, Vector3d.UnitZ))[0].Position.Z, 6);
        Assert.All(b.Vertices.Where(v => Math.Abs(v.Position.X - 60) <= 1e-9), vertex =>
            Assert.Equal(vertex.Position.Z <= 1e-9 ? 0 : 80, vertex.Position.Z, 6));
        Assert.True(a.IsWatertight);
        Assert.True(b.IsWatertight);

        undo.Redo();
        Assert.Equal(60, a.GetRing(ToolsTestSupport.FaceWithNormal(a, Vector3d.UnitZ))[0].Position.Z, 6);
        Assert.True(a.IsWatertight);
        Assert.True(b.IsWatertight);
    }
}

