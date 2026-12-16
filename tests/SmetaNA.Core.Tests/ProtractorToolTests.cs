using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Tools.Drawing;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>Инструмент «Транспортир» (R-38): угловая направляющая и VCB угла.</summary>
public sealed class ProtractorToolTests
{
    [Fact]
    public void Vcb_CreatesAngleGuide()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new ProtractorTool();
        tool.Activate(context);

        DrawingTestSupport.Click(context, tool, new Vector3d(0, 0, 0));
        Assert.True(tool.TryApplyValue(90));

        GuideNode guide = Assert.Single(GuideQuery.All(scene));
        Assert.Equal(GuideKind.Angle, guide.Kind);
        InferenceAssert.PointEqual(new Vector3d(0, 0, 0), guide.WorldPoint());
        InferenceAssert.DirectionEqual(new Vector3d(0, 1, 0), guide.WorldDirection());
    }

    [Fact]
    public void TwoClicks_CreateAngleGuide()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new ProtractorTool();
        tool.Activate(context);

        DrawingTestSupport.Click(context, tool, new Vector3d(0, 0, 0));
        DrawingTestSupport.Click(context, tool, new Vector3d(0, 10, 0));

        GuideNode guide = Assert.Single(GuideQuery.All(scene));
        Assert.Equal(GuideKind.Angle, guide.Kind);
        InferenceAssert.DirectionEqual(new Vector3d(0, 1, 0), guide.WorldDirection());
    }
}
