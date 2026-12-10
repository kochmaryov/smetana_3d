using SmetaNA.Core.Geometry;

namespace SmetaNA.Core.Model;

/// <summary>
/// Направляющая (рулетка/транспортир, R-38): бесконечная прямая через точку вдоль
/// направления. Хранится в локальных координатах узла, поэтому переезжает вместе
/// с контейнером; для привязок берётся мировая прямая (см. <see cref="WorldPoint"/>
/// и <see cref="WorldDirection"/>).
/// </summary>
public sealed class GuideNode : SceneNode
{
    /// <summary>Точка на направляющей (локальные координаты узла).</summary>
    public Vector3d Point { get; set; }

    /// <summary>Направление направляющей (локальные координаты узла), не обязательно единичное.</summary>
    public Vector3d Direction { get; set; } = Vector3d.UnitX;

    /// <summary>Точка направляющей в мировых координатах.</summary>
    public Vector3d WorldPoint() => WorldTransform().TransformPoint(Point);

    /// <summary>Направление направляющей в мировых координатах (не нормализовано).</summary>
    public Vector3d WorldDirection() => WorldTransform().TransformVector(Direction);
}

/// <summary>Обход сцены в поисках направляющих (рулетка/транспортир).</summary>
public static class GuideQuery
{
    /// <summary>Все направляющие сцены (рекурсивно по группам, без раскрытия инстансов компонентов).</summary>
    public static IEnumerable<GuideNode> All(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Enumerate(scene.Root);
    }

    private static IEnumerable<GuideNode> Enumerate(SceneNode node)
    {
        foreach (SceneNode child in node.Children)
        {
            if (child is GuideNode guide)
            {
                yield return guide;
            }

            foreach (GuideNode nested in Enumerate(child))
            {
                yield return nested;
            }
        }
    }
}
