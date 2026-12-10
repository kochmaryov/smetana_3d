using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;

namespace SmetaNA.Core.Tools.Drawing;

/// <summary>
/// Инструмент «Транспортир» (R-38): угловая направляющая <see cref="GuideNode"/> с
/// видом <see cref="GuideKind.Angle"/>. Первый клик — вершина, второй клик/Enter —
/// направление, VCB задаёт угол в градусах (от оси +X). Esc отменяет, Delete удаляет.
/// </summary>
public sealed class ProtractorTool : DrawingToolBase
{
    /// <summary>Идентификатор инструмента.</summary>
    public const string ToolId = "tool.protractor";

    /// <summary>Имя узла направляющей по умолчанию.</summary>
    public const string NodeName = "Транспортир";

    private Vector3d? _start;
    private Vector3d? _cursor;

    public override string Id => ToolId;

    public override bool IsInteracting => _start is not null;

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
        if (!IsActive || !double.IsFinite(value) || _start is not { } start)
        {
            return false;
        }

        double radians = value * Math.PI / 180.0;
        var direction = new Vector3d(Math.Cos(radians), Math.Sin(radians), 0);
        Context.Execute(new AddNodeCommand(
            Context.Scene.Root,
            new GuideNode { Name = NodeName, Point = start, Direction = direction, Kind = GuideKind.Angle }));
        ResetStep();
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
            SetVcb(ToolValueKind.Angle, null, true);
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
        if (offset.Length() > MinSegmentLengthMm)
        {
            double angle = Math.Atan2(offset.Y, offset.X) * 180.0 / Math.PI;
            SetVcb(ToolValueKind.Angle, angle, true);
        }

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

        Context.Execute(new AddNodeCommand(
            Context.Scene.Root,
            new GuideNode { Name = NodeName, Point = start, Direction = delta, Kind = GuideKind.Angle }));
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
