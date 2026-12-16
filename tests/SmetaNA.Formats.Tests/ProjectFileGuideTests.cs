using SmetaNA.Core.Geometry;
using SmetaNA.Core.Model;
using SmetaNA.Formats.ProjectFile;
using Xunit;

namespace SmetaNA.Formats.Tests;

/// <summary>Направляющие (R-38) переживают сохранение проекта: точка, направление и вид.</summary>
public sealed class ProjectFileGuideTests
{
    private static ProjectDocument DocumentWithGuides(out GuideNode line, out GuideNode angle)
    {
        var scene = new Scene();
        line = new GuideNode
        {
            Name = "Направляющая",
            Point = new Vector3d(1, 2, 3),
            Direction = new Vector3d(4, 0, 0),
            Kind = GuideKind.Line,
        };
        angle = new GuideNode
        {
            Name = "Транспортир",
            Point = new Vector3d(0, 5, 0),
            Direction = new Vector3d(0, 6, 0),
            Kind = GuideKind.Angle,
        };
        scene.Root.AddChild(line);
        scene.Root.AddChild(angle);
        return new ProjectDocument { Scene = scene };
    }

    [Fact]
    public void SaveLoad_Guides_PreservePointDirectionAndKind()
    {
        using var temp = new TempDirectory();
        ProjectDocument expected = DocumentWithGuides(out GuideNode line, out GuideNode angle);
        string path = temp.FilePath("guides" + ProjectFileFormat.Extension);

        ProjectFileStore.Save(path, expected);
        ProjectDocument actual = ProjectFileStore.Load(path).Document;

        var loadedLine = Assert.IsType<GuideNode>(actual.Scene.Root.Children[0]);
        var loadedAngle = Assert.IsType<GuideNode>(actual.Scene.Root.Children[1]);

        Assert.Equal(line.Point, loadedLine.Point);
        Assert.Equal(line.Direction, loadedLine.Direction);
        Assert.Equal(GuideKind.Line, loadedLine.Kind);

        Assert.Equal(angle.Point, loadedAngle.Point);
        Assert.Equal(angle.Direction, loadedAngle.Direction);
        Assert.Equal(GuideKind.Angle, loadedAngle.Kind);
    }

    [Fact]
    public void SaveLoad_Guide_KeepsNodeId()
    {
        using var temp = new TempDirectory();
        ProjectDocument expected = DocumentWithGuides(out GuideNode line, out _);
        string path = temp.FilePath("guide-id" + ProjectFileFormat.Extension);

        ProjectFileStore.Save(path, expected);
        ProjectDocument actual = ProjectFileStore.Load(path).Document;

        Assert.Equal(line.Id, actual.Scene.Root.Children[0].Id);
    }
}
