using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using Xunit;

namespace SmetaNA.Core.Tests;

/// <summary>
/// Angle Snapping (§6.6, волна 3): округление направления линейной привязки до
/// кратного <see cref="SnapRequest.AnglePrecisionDeg"/>; точные точечные привязки
/// и осевые направления не трогаются, при выключенной настройке поведение прежнее.
/// </summary>
public sealed class InferenceAngleSnappingTests
{
    [Fact]
    public void AngleSnapping_RoundsNonAxisLinearDirection()
    {
        var viewport = InferenceTestSupport.TopDown();
        var scene = InferenceTestSupport.DiagonalEdge(); // ребро под 45°
        var request = InferenceTestSupport.Request(
            viewport, scene, new Vector3d(20, 20, 0), anchor: new Vector3d(0, 0, 0));
        request = request with { AngleSnappingEnabled = true, AnglePrecisionDeg = 20 };

        SnapResult result = InferenceEngine.Solve(request);
        SnapCandidate parallel = InferenceAssert.Single(result, SnapType.Parallel);

        // 45° → ближайшее кратное 20° = 40°.
        double expectedRad = 40.0 * Math.PI / 180.0;
        InferenceAssert.DirectionEqual(
            new Vector3d(Math.Cos(expectedRad), Math.Sin(expectedRad), 0),
            parallel.Direction!.Value);
    }

    [Fact]
    public void AngleSnapping_SkipsExactPointSnap()
    {
        var viewport = InferenceTestSupport.TopDown();
        var scene = InferenceTestSupport.SingleEdge();
        var request = InferenceTestSupport.Request(viewport, scene, new Vector3d(10, 10, 0));
        request = request with { AngleSnappingEnabled = true, AnglePrecisionDeg = 20 };

        SnapResult result = InferenceEngine.Solve(request);
        SnapCandidate endpoint = InferenceAssert.Single(result, SnapType.Endpoint);

        Assert.Null(endpoint.Direction);
        InferenceAssert.PointEqual(new Vector3d(10, 10, 0), endpoint.Point);
    }

    [Fact]
    public void AngleSnapping_ZeroAngle_NoArtifacts()
    {
        var viewport = InferenceTestSupport.TopDown();
        var scene = InferenceTestSupport.SingleEdge();
        var request = InferenceTestSupport.Request(
            viewport, scene, new Vector3d(20, 0, 0), anchor: new Vector3d(0, 0, 0));
        request = request with { AngleSnappingEnabled = true, AnglePrecisionDeg = 20 };

        SnapResult result = InferenceEngine.Solve(request);
        SnapCandidate axisX = InferenceAssert.Single(result, SnapType.AxisX);

        // Угол 0° (ось X) остаётся ровно по +X, без NaN и нулевого вектора.
        Assert.False(double.IsNaN(axisX.Direction!.Value.X) || double.IsNaN(axisX.Direction.Value.Y));
        InferenceAssert.DirectionEqual(Vector3d.UnitX, axisX.Direction.Value);
    }

    [Fact]
    public void AngleSnapping_PreservesAxisDirections()
    {
        var viewport = InferenceTestSupport.TopDown();
        var scene = InferenceTestSupport.SingleEdge();
        var request = InferenceTestSupport.Request(
            viewport, scene, new Vector3d(0, 20, 0), anchor: new Vector3d(0, 0, 0));
        request = request with { AngleSnappingEnabled = true, AnglePrecisionDeg = 20 };

        SnapResult result = InferenceEngine.Solve(request);
        SnapCandidate axisY = InferenceAssert.Single(result, SnapType.AxisY);

        // Осевое направление (90°) не округляется, даже если 90 не кратно шагу.
        InferenceAssert.DirectionEqual(Vector3d.UnitY, axisY.Direction!.Value);
    }

    [Fact]
    public void AngleSnapping_Disabled_LeavesDirectionUnchanged()
    {
        var viewport = InferenceTestSupport.TopDown();
        var scene = InferenceTestSupport.DiagonalEdge();
        var request = InferenceTestSupport.Request(
            viewport, scene, new Vector3d(20, 20, 0), anchor: new Vector3d(0, 0, 0));

        SnapResult result = InferenceEngine.Solve(request);
        SnapCandidate parallel = InferenceAssert.Single(result, SnapType.Parallel);

        InferenceAssert.DirectionEqual(new Vector3d(1, 1, 0), parallel.Direction!.Value);
    }
}
