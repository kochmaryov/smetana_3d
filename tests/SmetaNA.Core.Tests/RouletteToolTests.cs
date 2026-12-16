using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Tools.Drawing;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>Инструмент «Рулетка» (R-38): создание/отмена/удаление направляющих и их привязка «на линии».</summary>
public sealed class RouletteToolTests
{
    [Fact]
    public void TwoClicks_CreateGuideNode()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new RouletteTool();
        tool.Activate(context);

        DrawingTestSupport.Click(context, tool, new Vector3d(0, 0, 0));
        Assert.True(tool.IsInteracting);

        DrawingTestSupport.Click(context, tool, new Vector3d(10, 0, 0));

        Assert.False(tool.IsInteracting);
        GuideNode guide = Assert.Single(GuideQuery.All(scene));
        InferenceAssert.PointEqual(new Vector3d(0, 0, 0), guide.WorldPoint());
        InferenceAssert.DirectionEqual(new Vector3d(1, 0, 0), guide.WorldDirection());
    }

    [Fact]
    public void Esc_CancelsWithoutGuide()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new RouletteTool();
        tool.Activate(context);

        DrawingTestSupport.Click(context, tool, new Vector3d(0, 0, 0));
        DrawingTestSupport.Key(context, tool, ToolKey.Escape);

        Assert.False(tool.IsInteracting);
        Assert.Empty(GuideQuery.All(scene));
    }

    [Fact]
    public void Vcb_CreatesGuideOfGivenLength()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new RouletteTool();
        tool.Activate(context);

        DrawingTestSupport.Click(context, tool, new Vector3d(0, 0, 0));
        Assert.True(tool.TryApplyValue(50));

        Assert.False(tool.IsInteracting);
        GuideNode guide = Assert.Single(GuideQuery.All(scene));
        InferenceAssert.PointEqual(new Vector3d(0, 0, 0), guide.WorldPoint());
        InferenceAssert.DirectionEqual(new Vector3d(1, 0, 0), guide.WorldDirection());
    }

    [Fact]
    public void Guide_ParticipatesInInference_AsOnLineSnap()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new RouletteTool();
        tool.Activate(context);
        DrawingTestSupport.Click(context, tool, new Vector3d(0, 0, 0));
        DrawingTestSupport.Click(context, tool, new Vector3d(10, 0, 0));

        SnapRequest? request = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(5, 0, 0)), anchor: null, ToolModifiers.None);
        SnapResult result = context.Snap(request!);

        Assert.Contains(result.Candidates, candidate => candidate.Type == SnapType.Guide);
    }
}
