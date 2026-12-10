using SmetaNA.Core.Geometry;
using SmetaNA.Rendering;
using Xunit;

namespace SmetaNA.Rendering.Tests;

/// <summary>Оверлей «плоскость snap-сетки» (волна 2, шаг 4): геометрия с фиксированным шагом.</summary>
public sealed class GridFactoryTests
{
    [Fact]
    public void CreateGridLinesAtStep_ProducesLinesOnGroundPlane()
    {
        var bounds = new BoundingBox3d(new Vector3d(0, 0, 0), new Vector3d(40, 40, 10));

        float[] lines = GridFactory.CreateGridLinesAtStep(bounds, 10);

        Assert.NotEmpty(lines);
        Assert.Equal(0, lines.Length % 6);
        for (int i = 0; i < lines.Length; i += 3)
        {
            Assert.Equal(0, lines[i + 2], 9); // плоскость Z=0
        }
    }

    [Fact]
    public void CreateGridLinesAtStep_InvalidStep_ReturnsEmpty()
    {
        var empty = new BoundingBox3d();

        Assert.Empty(GridFactory.CreateGridLinesAtStep(empty, 0));
        Assert.Empty(GridFactory.CreateGridLinesAtStep(empty, -5));
        Assert.Empty(GridFactory.CreateGridLinesAtStep(empty, double.NaN));
    }
}
