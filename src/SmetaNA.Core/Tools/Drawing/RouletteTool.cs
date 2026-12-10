using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;

namespace SmetaNA.Core.Tools.Drawing;

/// <summary>
/// Инструмент «Рулетка» (R-38): тянет линию от точки к точке и создаёт направляющую
/// <see cref="GuideNode"/> (бесконечную прямую). Первый клик ставит начало, второй
/// клик/Enter фиксирует направляющую (одна команда истории), Esc отменяет, Delete
/// удаляет направляющую под курсором. VCB задаёт длину по направлению курсора.
/// </summary>
public sealed class RouletteTool : DrawingToolBase
{
    /// <summary>Идентификатор инструмента.</summary>
    public const string ToolId = "tool.roulette";

    /// <summary>Имя узла направляющей по умолчанию.</summary>
    public const string NodeName = "Направляющая";

    private Vector3d? _start;
    private Vector3d? _cursor;
    private Vector3d _lastDirection = Vector3d.UnitX;

    public override string Id => ToolId;

    public override bool IsInteracting => _start is not null;

    /// <summary>Начало направляющей (<c>null</c> — шаг не начат).</summary>
    public Vector3d? Start => _start;

    public override bool OnPointer(PointerInput input)
    {
        if (!IsActive)
        {
            return false;
        }

        switch (input.Kind)
        {
            case PointerEventKind.Move:
                if (_start is null)
                {
                    PreviewSnapAt(input.PositionPx, input.Modifiers);
                    return false;
                }

                UpdateCursor(input.PositionPx, input.Modifiers);
                return true;

            case PointerEventKind.Press when input.Button == PointerButton.Left && !IsPan(input):
                return OnLeftPress(input.PositionPx, input.Modifiers);

            default:
                return false;
        }
    }

    public override bool OnKey(KeyInput input)
    {
        if (!IsActive)
        {
            return false;
        }

        switch (input.Key)
        {
            case ToolKey.Escape:
                Cancel();
                return true;

            case ToolKey.Enter:
                if (_start is not null && _cursor is { } cursor)
                {
                    Finish(cursor);
                }
                else
                {
                    Cancel();
                }

                return true;

            case ToolKey.Delete:
                return DeleteHoveredGuide();

            default:
                return false;
        }
    }

    public override bool TryApplyValue(double value)
    {
        if (!IsActive || !double.IsFinite(value) || value <= 0 || _start is not { } start)
        {
            return false;
        }

        Vector3d direction = _cursor is { } cursor && (cursor - start).Length() > MinSegmentLengthMm
            ? (cursor - start).Normalized()
            : _lastDirection;
        Finish(start + (direction * value));
        return true;
    }

    public override void Cancel() => ResetStep();

    private bool OnLeftPress(Vector2d positionPx, ToolModifiers modifiers)
    {
        Vector3d point = ResolvePoint(positionPx, _start, modifiers);
        if (_start is null)
        {
            _start = point;
            _cursor = point;
            SetVcb(ToolValueKind.Length, null, true);
            UpdatePreview();
            return true;
        }

        Finish(point);
        return true;
    }

    private void UpdateCursor(Vector2d positionPx, ToolModifiers modifiers)
    {
        Vector3d point = ResolvePoint(positionPx, _start, modifiers);
        _cursor = point;
        Vector3d offset = point - _start!.Value;
        double length = offset.Length();
        if (length > MinSegmentLengthMm)
        {
            _lastDirection = offset * (1.0 / length);
        }

        SetVcb(ToolValueKind.Length, length, true);
        UpdatePreview();
    }

    private void Finish(Vector3d end)
    {
        Vector3d start = _start!.Value;
        Vector3d delta = end - start;
        if (delta.LengthSquared() <= MinSegmentLengthMm * MinSegmentLengthMm)
        {
            ResetStep();
            return;
        }

        var guide = new GuideNode
        {
            Name = NodeName,
            Point = start,
            Direction = delta,
        };
        Context.Execute(new AddNodeCommand(Context.Scene.Root, guide));
        ResetStep();
    }

    private bool DeleteHoveredGuide()
    {
        if (_start is not null
            || CurrentSnap.Best?.Entity is not { Kind: SnapEntityKind.Guide, NodeId: { } nodeId }
            || GuideQuery.All(Context.Scene).FirstOrDefault(guide => guide.Id == nodeId) is not { } found)
        {
            return false;
        }

        Context.Execute(new RemoveNodeCommand(found));
        SetSnap(SnapResult.Empty);
        return true;
    }

    private void ResetStep()
    {
        _start = null;
        _cursor = null;
        _lastDirection = Vector3d.UnitX;
        SetVcb(ToolValueKind.None, null, false);
        SetPreview(ToolPreview.Empty);
    }

    private void UpdatePreview()
    {
        var lines = new List<ToolPreviewLine>();
        var points = new List<ToolPreviewPoint>();

        if (_start is { } start && _cursor is { } cursor)
        {
            lines.Add(new ToolPreviewLine(start, cursor, ToolPreviewStyle.Guide));
            points.Add(new ToolPreviewPoint(start, ToolPreviewStyle.Default));
            points.Add(new ToolPreviewPoint(cursor, ToolPreviewStyle.Highlight));
        }
        else if (_start is { } anchor)
        {
            points.Add(new ToolPreviewPoint(anchor, ToolPreviewStyle.Default));
        }

        SetPreview(new ToolPreview(lines, points, []));
    }
}
