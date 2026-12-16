using SmetaNA.Core.Geometry;

namespace SmetaNA.Core.Model;

/// <summary>Вид направляющей: линейка (рулетка) или угловая (транспортир).</summary>
public enum GuideKind
{
    /// <summary>Линейка: бесконечная прямая через точку вдоль направления.</summary>
    Line,

    /// <summary>Транспортир: прямая под углом через точку.</summary>
    Angle,
}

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

    /// <summary>Вид направляющей: линейка или транспортир.</summary>
    public GuideKind Kind { get; set; } = GuideKind.Line;

    /// <summary>Точка направляющей в мировых координатах.</summary>
    public Vector3d WorldPoint() => WorldTransform().TransformPoint(Point);

    /// <summary>Направление направляющей в мировых координатах (не нормализовано).</summary>
    public Vector3d WorldDirection() => WorldTransform().TransformVector(Direction);
}

/// <summary>Обход сцены в поисках направляющих (рулетка/транспортир).</summary>
public static class GuideQuery
{
    /// <summary>Все направляющие сцены: рекурсивно по группам и содержимому инстансов компонентов.</summary>
    public static IEnumerable<GuideNode> All(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Enumerate(scene.Root, []);
    }

    private static IEnumerable<GuideNode> Enumerate(SceneNode node, HashSet<Guid> openDefinitions)
    {
        foreach (SceneNode child in node.Children)
        {
            if (child is GuideNode guide)
            {
                yield return guide;
            }

            if (child is ComponentInstanceNode instance && openDefinitions.Add(instance.Definition.Id))
            {
                foreach (GuideNode nested in Enumerate(instance.Definition.Content, openDefinitions))
                {
                    yield return nested;
                }

                openDefinitions.Remove(instance.Definition.Id);
            }

            foreach (GuideNode nested in Enumerate(child, openDefinitions))
            {
                yield return nested;
            }
        }
    }
}
