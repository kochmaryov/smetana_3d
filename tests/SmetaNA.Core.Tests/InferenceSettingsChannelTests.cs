using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Волна 3: канал настроек в движок — dwell/гистерезис из <see cref="SnapRequest"/>,
/// «сквозь контейнеры» и заполнение полей в <see cref="ToolContext.BuildSnapRequest"/>.
/// </summary>
public sealed class InferenceSettingsChannelTests
{
    [Fact]
    public void BuildSnapRequest_CarriesWave3Settings()
    {
        Scene scene = new();
        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        context.Inference = context.Inference with
        {
            AngleSnappingEnabled = true,
            AnglePrecisionDeg = 5,
            HysteresisMs = 200,
            DwellPriorityMs = 400,
            AllowInsideContainers = false,
        };

        SnapRequest? request = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(5, 5, 0)),
            anchor: null,
            ToolModifiers.None);

        Assert.NotNull(request);
        Assert.True(request!.AngleSnappingEnabled);
        Assert.Equal(5, request.AnglePrecisionDeg);
        Assert.Equal(200, request.HysteresisMs);
        Assert.Equal(400, request.DwellPriorityMs);
        Assert.False(request.AllowInsideContainers);
    }

    [Fact]
    public void HysteresisMs_FromSettings_ShortensHoldWindow()
    {
        var request = InferenceTestSupport.Request(
            InferenceTestSupport.TopDown(),
            InferenceTestSupport.SingleEdge(),
            new Vector3d(15, 11.5, 0));
        var previous = new SnapCandidate(
            SnapType.OnFace,
            new Vector3d(15, 11.4, 0),
            0.9,
            SnapDefaults.OnFacePriority,
            SnapMarkerKind.Dot)
        {
            ScreenDistancePx = 0.4,
        };

        // Дефолт 150 мс: 50 мс — «свежий», удерживается (прежнее поведение).
        SnapResult held = InferenceEngine.Solve(request with { PreviousBest = previous, PreviousBestAgeMs = 50 });
        Assert.Equal(SnapType.OnFace, held.Best!.Type);

        // HysteresisMs = 10: 50 мс — уже «протухший», перехват.
        SnapResult stale = InferenceEngine.Solve(
            request with { PreviousBest = previous, PreviousBestAgeMs = 50, HysteresisMs = 10 });
        Assert.Equal(SnapType.OnEdge, stale.Best!.Type);
    }

    [Fact]
    public void AllowInsideContainers_False_ExcludesContainerGeometry()
    {
        var inContainer = new SnapSegment(new Vector3d(10, 10, 0), new Vector3d(30, 10, 0))
        {
            Entity = new SnapEntityRef(Guid.NewGuid(), SnapEntityKind.Edge, 0, "Group", IsInContainer: true),
        };
        var scene = new InferenceScene([inContainer], []);
        var request = InferenceTestSupport.Request(
            InferenceTestSupport.TopDown(), scene, new Vector3d(15, 10.5, 0));
        request = request with { AllowInsideContainers = false };

        SnapResult result = InferenceEngine.Solve(request);

        Assert.DoesNotContain(result.Candidates, c => c.Entity.IsInContainer);
    }

    [Fact]
    public void AllowInsideContainers_Default_IncludesContainerGeometry()
    {
        var inContainer = new SnapSegment(new Vector3d(10, 10, 0), new Vector3d(30, 10, 0))
        {
            Entity = new SnapEntityRef(Guid.NewGuid(), SnapEntityKind.Edge, 0, "Group", IsInContainer: true),
        };
        var scene = new InferenceScene([inContainer], []);
        var request = InferenceTestSupport.Request(
            InferenceTestSupport.TopDown(), scene, new Vector3d(15, 10.5, 0));

        SnapResult result = InferenceEngine.Solve(request);

        Assert.Contains(result.Candidates, c => c.Type == SnapType.OnEdge && c.Entity.IsInContainer);
    }

    [Fact]
    public void Snapshot_MarksContainerGeometry()
    {
        var scene = new Scene();
        scene.Root.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        var group = new GroupNode
        {
            Name = "Group",
            LocalTransform = Transform3d.CreateTranslation(new Vector3d(100, 0, 0)),
        };
        group.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(group);

        InferenceScene snapshot = InferenceSceneBuilder.FromScene(scene);

        Assert.Contains(snapshot.Segments, s => s.Entity.IsInContainer);
        Assert.Contains(snapshot.Segments, s => !s.Entity.IsInContainer);
    }

    [Fact]
    public void FromScene_WithActiveNode_KeepsActiveGroupAsRoot()
    {
        var scene = new Scene();
        scene.Root.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        var activeGroup = new GroupNode { Name = "Active" };
        activeGroup.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(activeGroup);
        var otherGroup = new GroupNode
        {
            Name = "Other",
            LocalTransform = Transform3d.CreateTranslation(new Vector3d(100, 0, 0)),
        };
        otherGroup.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(otherGroup);

        InferenceScene snapshot = InferenceSceneBuilder.FromScene(scene, activeNode: activeGroup);

        // Корневой меш (12) + активная группа (12) — не в контейнере; другая группа (12) — в контейнере.
        Assert.Equal(24, snapshot.Segments.Count(s => !s.Entity.IsInContainer));
        Assert.Equal(12, snapshot.Segments.Count(s => s.Entity.IsInContainer));
    }

    [Fact]
    public void AllowInsideContainersFalse_WithActiveGroup_KeepsActiveGroupSnaps()
    {
        var scene = new Scene();
        var activeGroup = new GroupNode { Name = "Active" };
        activeGroup.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(activeGroup);
        var otherGroup = new GroupNode
        {
            Name = "Other",
            LocalTransform = Transform3d.CreateTranslation(new Vector3d(100, 0, 0)),
        };
        otherGroup.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(otherGroup);

        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        context.ActiveContextNode = activeGroup;
        context.Inference = context.Inference with { AllowInsideContainers = false };

        SnapRequest activeRequest = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(0, 0, 0)), anchor: null, ToolModifiers.None)!;
        SnapResult activeResult = context.Snap(activeRequest);
        Assert.Contains(activeResult.Candidates, c => c.Type == SnapType.Endpoint);

        SnapRequest otherRequest = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(100, 0, 0)), anchor: null, ToolModifiers.None)!;
        SnapResult otherResult = context.Snap(otherRequest);
        Assert.DoesNotContain(otherResult.Candidates, c => c.Type == SnapType.Endpoint);
        Assert.DoesNotContain(otherResult.Candidates, c => c.Entity.IsInContainer);
    }

    [Fact]
    public void AllowInsideContainersFalse_RootContext_ExcludesGroupGeometry()
    {
        var scene = new Scene();
        var group = new GroupNode { Name = "Group" };
        group.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(group);

        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        context.Inference = context.Inference with { AllowInsideContainers = false };

        SnapRequest request = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(0, 0, 0)), anchor: null, ToolModifiers.None)!;
        SnapResult result = context.Snap(request);

        Assert.DoesNotContain(result.Candidates, c => c.Type == SnapType.Endpoint);
        Assert.DoesNotContain(result.Candidates, c => c.Entity.IsInContainer);
    }

    [Fact]
    public void AllowInsideContainersTrue_BothGroupsSnap()
    {
        var scene = new Scene();
        var activeGroup = new GroupNode { Name = "Active" };
        activeGroup.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(activeGroup);
        var otherGroup = new GroupNode
        {
            Name = "Other",
            LocalTransform = Transform3d.CreateTranslation(new Vector3d(100, 0, 0)),
        };
        otherGroup.AddChild(new MeshNode { Mesh = TestMeshes.CubeQuads() });
        scene.Root.AddChild(otherGroup);

        (ToolContext context, _) = DrawingTestSupport.Setup(scene);
        context.ActiveContextNode = activeGroup;

        SnapRequest otherRequest = context.BuildSnapRequest(
            DrawingTestSupport.Px(context, new Vector3d(100, 0, 0)), anchor: null, ToolModifiers.None)!;
        SnapResult otherResult = context.Snap(otherRequest);

        Assert.Contains(otherResult.Candidates, c => c.Type == SnapType.Endpoint && c.Entity.IsInContainer);
    }
}
