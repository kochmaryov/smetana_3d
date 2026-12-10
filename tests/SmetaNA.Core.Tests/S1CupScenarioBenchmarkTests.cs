using System.Diagnostics;
using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Tools.Drawing;
using SmetaNA.Core.Undo;
using Xunit;
using Xunit.Abstractions;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Бенчмарк сценария S1 «Первое знакомство» (DoD §5.2): последовательность
/// инструментов «стакан» — разметка контура бортика на брусе, вдавливание полости,
/// подгонка дна и разметка окружностью. Контур рисуется инструментом на цельном
/// брусе (разрез грани, PR3), полость выдавливается с вертикальными стенками (PR4).
/// Замер времени каждого шага и суммарно; бюджет — страховка от регрессий
/// (машина не эталонная, см. docs/dod-measurements.md).
/// </summary>
[Collection("benchmarks")]
public sealed class S1CupScenarioBenchmarkTests
{
    private const double CupSizeMm = 60;
    private const double CupHeightMm = 80;
    private const double CupWallMm = 5;
    private const double CavityDepthMm = 75;
    private const double BottomAdjustMm = 2;
    private const double MarkRadiusMm = 20;

    /// <summary>Суммарный бюджет сценария, мс.</summary>
    private const double ScenarioBudgetMs = 2000;

    /// <summary>Объём стакана: 60³ − 50·50·75 (эталон GoldenMeshes).</summary>
    private const double CupVolumeMm3 = 60 * 60 * 80 - 50 * 50 * 75;

    private readonly ITestOutputHelper _output;

    public S1CupScenarioBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void S1_CupToolSequence_RunsWithinBudget()
    {
        HalfEdgeMesh mesh = ToolsTestSupport.Box(CupSizeMm, CupSizeMm, CupHeightMm);
        (Scene scene, MeshNode node) = ToolsTestSupport.SceneWith(mesh);
        (ToolContext context, UndoStack undo) = ToolsTestSupport.ContextFor(scene);
        // камера сверху-спереди: углы бортика дальше толеранса привязок, луч в
        // центр дна не перекрыт бортом
        context.Viewport = ToolsTestSupport.ViewportFrom(
            new Vector3d(30, -40, 260), new Vector3d(30, 30, 40));

        var total = Stopwatch.StartNew();

        // Шаг 0 — разметка бортика: прямоугольник стенки 5 мм на верхней грани
        // (рисование по грани разрезает её на ободок и внутреннюю грань, PR3).
        var rimClock = Stopwatch.StartNew();
        var rimTool = new RectangleTool();
        rimTool.Activate(context);
        Vector2d rimStart = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(5, 5, CupHeightMm));
        Vector2d rimEnd = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(55, 55, CupHeightMm));
        Assert.True(rimTool.OnPointer(PointerInput.Press(rimStart, PointerButton.Left)));
        Assert.True(rimTool.OnPointer(PointerInput.Move(rimEnd)));
        Assert.True(rimTool.OnPointer(PointerInput.Press(rimEnd, PointerButton.Left)));
        rimTool.Deactivate();
        rimClock.Stop();

        Assert.True(mesh.IsWatertight, "После разметки бортика меш должен остаться замкнутым.");

        // Шаг 1 — полость: вдавливание внутренней грани на 75 мм (дно 5 мм).
        var cavityClock = Stopwatch.StartNew();
        var cavityTool = new PushPullTool();
        cavityTool.Activate(context);
        Vector2d cavityPress = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, CupHeightMm));
        Assert.True(cavityTool.OnPointer(PointerInput.Press(cavityPress, PointerButton.Left)));
        Vector2d cavityDrag = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 5));
        Assert.True(cavityTool.OnPointer(PointerInput.Move(cavityDrag)));
        Assert.True(cavityTool.TryApplyValue(CavityDepthMm));
        cavityTool.Deactivate();
        cavityClock.Stop();

        Assert.True(mesh.IsWatertight, "После вдавливания полости меш должен остаться замкнутым.");
        Assert.Equal(CupVolumeMm3, ToolsTestSupport.SignedVolume(mesh), 6);
        Assert.Equal(CupHeightMm - CavityDepthMm, BottomZ(mesh), 6);
        // Полость — с вертикальными стенками: четыре стеночные грани с горизонтальными нормалями.
        List<MeshFace> walls = mesh.Faces.Where(face =>
        {
            IReadOnlyList<MeshVertex> ring = mesh.GetRing(face);
            return ring.Count == 4
                && ring.Any(v => Math.Abs(v.Position.Z - CupHeightMm) <= 1e-9)
                && ring.Any(v => Math.Abs(v.Position.Z - (CupHeightMm - CavityDepthMm)) <= 1e-9);
        }).ToList();
        Assert.Equal(4, walls.Count);
        Assert.All(walls, wall =>
            Assert.True(Math.Abs(MeshNormals.ComputeFaceNormal(wall).Z) <= 1e-9, "Стенка полости должна быть вертикальной."));
        Assert.True(undo.CanUndo);

        // Шаг 2 — подгонка дна: +2 мм (дно 7 мм).
        var bottomClock = Stopwatch.StartNew();
        var bottomTool = new PushPullTool();
        bottomTool.Activate(context);
        Vector2d bottomPress = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 5));
        Assert.True(bottomTool.OnPointer(PointerInput.Press(bottomPress, PointerButton.Left)));
        Vector2d bottomDrag = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 7));
        Assert.True(bottomTool.OnPointer(PointerInput.Move(bottomDrag)));
        Assert.True(bottomTool.TryApplyValue(BottomAdjustMm));
        bottomTool.Deactivate();
        bottomClock.Stop();

        Assert.True(mesh.IsWatertight, "После подгонки дна меш должен остаться замкнутым.");
        Assert.Equal(7, BottomZ(mesh), 6);
        Assert.Equal(60 * 60 * 80 - 50 * 50 * 73, ToolsTestSupport.SignedVolume(mesh), 6);

        // Шаг 3 — разметка дна окружностью R20 мм: рисование по грани разрезает дно (PR3).
        var markClock = Stopwatch.StartNew();
        int facesBefore = mesh.Faces.Count;
        var markTool = new CircleTool();
        markTool.Activate(context);
        Vector2d markPress = ToolsTestSupport.PixelOf(context.Viewport, new Vector3d(30, 30, 7));
        Assert.True(markTool.OnPointer(PointerInput.Press(markPress, PointerButton.Left)));
        Assert.True(markTool.TryApplyValue(MarkRadiusMm));
        markTool.Deactivate();
        markClock.Stop();

        // Разрез: дно заменено внутренней гранью окружности и триангулированным ободком.
        Assert.True(mesh.Faces.Count > facesBefore, "Окружность на грани должна разрезать её.");
        Assert.True(mesh.IsWatertight, "После разметки меш должен остаться замкнутым.");

        // Внутренняя грань окружности — кольцо из 24 вершин на радиусе 20, z = 7.
        MeshFace markFace = mesh.Faces.Single(face =>
        {
            IReadOnlyList<MeshVertex> ring = mesh.GetRing(face);
            if (ring.Count != 24)
            {
                return false;
            }

            foreach (MeshVertex vertex in ring)
            {
                double radius = Math.Sqrt(
                    ((vertex.Position.X - 30) * (vertex.Position.X - 30))
                    + ((vertex.Position.Y - 30) * (vertex.Position.Y - 30)));
                if (Math.Abs(radius - MarkRadiusMm) > 1e-4 || Math.Abs(vertex.Position.Z - 7) > 1e-6)
                {
                    return false;
                }
            }

            return true;
        });
        Assert.NotNull(markFace);

        double totalMs = total.Elapsed.TotalMilliseconds;

        _output.WriteLine(
            $"[S1] шаги: бортик={rimClock.Elapsed.TotalMilliseconds:F3} мс, " +
            $"полость={cavityClock.Elapsed.TotalMilliseconds:F3} мс, " +
            $"дно={bottomClock.Elapsed.TotalMilliseconds:F3} мс, " +
            $"разметка={markClock.Elapsed.TotalMilliseconds:F3} мс; " +
            $"итого={totalMs:F3} мс (бюджет {ScenarioBudgetMs:F0} мс)");
        Assert.True(
            totalMs <= ScenarioBudgetMs,
            $"Сценарий S1 занял {totalMs:F1} мс при бюджете {ScenarioBudgetMs:F0} мс.");

        // История: четыре команды откатываются до исходного бруса.
        undo.Undo();
        undo.Undo();
        undo.Undo();
        undo.Undo();
        Assert.False(undo.CanUndo);
        Assert.Equal((8, 12, 6), ToolsTestSupport.Topology(mesh));
        Assert.Equal(CupSizeMm * CupSizeMm * CupHeightMm, ToolsTestSupport.SignedVolume(mesh), 6);
        Assert.True(mesh.IsWatertight);
    }

    /// <summary>Z дна полости (минимальная Z вершин внутри контура заготовки).</summary>
    private static double BottomZ(HalfEdgeMesh mesh)
    {
        double z = double.MaxValue;
        foreach (MeshVertex vertex in mesh.Vertices)
        {
            if (vertex.Position.X > 0.5 && vertex.Position.X < CupSizeMm - 0.5
                && vertex.Position.Y > 0.5 && vertex.Position.Y < CupSizeMm - 0.5
                && vertex.Position.Z < z)
            {
                z = vertex.Position.Z;
            }
        }

        return z;
    }
}
