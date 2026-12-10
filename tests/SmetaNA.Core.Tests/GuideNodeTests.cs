using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.Core.Tools.Drawing;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>Направляющие (R-38): обход инстансов компонентов и показ/скрытие.</summary>
public sealed class GuideNodeTests
{
    [Fact]
    public void GuideQuery_FindsGuideInsideComponentInstance()
    {
        var definition = new ComponentDefinition { Name = "Comp" };
        var content = new GroupNode();
        var guide = new GuideNode { Point = Vector3d.Zero, Direction = Vector3d.UnitX };
        content.AddChild(guide);
        definition.Content = content;

        var scene = new Scene();
        scene.Root.AddChild(new ComponentInstanceNode { Definition = definition });

        Assert.Contains(GuideQuery.All(scene), candidate => ReferenceEquals(candidate, guide));
    }

    [Fact]
    public void ShowGuidesFalse_FiltersGuidesFromInference()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new RouletteTool();
        tool.Activate(context);
        DrawingTestSupport.Click(context, tool, new Vector3d(0, 0, 0));
        DrawingTestSupport.Click(context, tool, new Vector3d(10, 0, 0));

        context.Inference = context.Inference with { ShowGuides = false };
        SnapRequest? request = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(5, 0, 0)), anchor: null, ToolModifiers.None);
        SnapResult result = context.Snap(request!);

        Assert.DoesNotContain(result.Candidates, candidate => candidate.Type == SnapType.Guide);
    }

    [Fact]
    public void TwoGuides_ProduceIntersectionSnap()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        var tool = new RouletteTool();
        tool.Activate(context);
        DrawingTestSupport.Click(context, tool, new Vector3d(-10, 0, 0));
        DrawingTestSupport.Click(context, tool, new Vector3d(10, 0, 0));
        DrawingTestSupport.Click(context, tool, new Vector3d(0, -10, 0));
        DrawingTestSupport.Click(context, tool, new Vector3d(0, 10, 0));

        SnapRequest? request = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(0, 0, 0)), anchor: null, ToolModifiers.None);
        SnapResult result = context.Snap(request!);

        Assert.Contains(result.Candidates, candidate => candidate.Type == SnapType.Intersection);
    }
}
