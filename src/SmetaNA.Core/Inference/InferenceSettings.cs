namespace SmetaNA.Core.Inference;

/// <summary>
/// Настройки привязок (спека §6): допуск курсора, шаг сетки, категории, подписи
/// и показ скрытой геометрии. Значения приходят из настроек приложения и
/// действуют на все инструменты через <see cref="Tools.ToolContext"/>.
/// </summary>
public sealed record InferenceSettings
{
    /// <summary>Шаг сетки по умолчанию — 10 единиц сцены.</summary>
    public const double DefaultGridStep = 10.0;

    /// <summary>Допуск сетки по умолчанию — 12 px (меньше — курсор «проскакивает» узлы).</summary>
    public const double DefaultGridTolerancePx = 12.0;

    /// <summary>Точность угла по умолчанию — 1° (аналог Length Snapping для углов).</summary>
    public const double DefaultAnglePrecisionDeg = 1.0;

    /// <summary>Гистерезис по умолчанию — текущая константа <see cref="SnapDefaults.DwellMs"/>.</summary>
    public const double DefaultHysteresisMs = SnapDefaults.DwellMs;

    /// <summary>Задержка приоритизации (dwell) по умолчанию — <see cref="SnapDefaults.DwellPriorityMs"/>.</summary>
    public const double DefaultDwellPriorityMs = SnapDefaults.DwellPriorityMs;

    /// <summary>Настройки по умолчанию: геометрия и оси, сетка и скрытое выключены.</summary>
    public static readonly InferenceSettings Default = new();

    /// <summary>Радиус толеранса привязки в пикселях экрана.</summary>
    public double TolerancePx { get; init; } = SnapRequest.DefaultTolerancePx;

    /// <summary>Показывать подписи типов привязок у курсора.</summary>
    public bool ShowLabels { get; init; } = true;

    /// <summary>Постоянный режим «Показать скрытую геометрию» (R-10).</summary>
    public bool ShowHiddenGeometry { get; init; }

    /// <summary>Привязка «сквозь» контейнеры (R-10, §6.6): геометрия внутри групп/компонентов.</summary>
    public bool AllowInsideContainers { get; init; } = true;

    /// <summary>Показывать направляющие (рулетка/транспортир); выключение скрывает без удаления.</summary>
    public bool ShowGuides { get; init; } = true;

    /// <summary>Сетка привязки включена (наше расширение, по умолчанию выключена).</summary>
    public bool GridEnabled { get; init; }

    /// <summary>Шаг сетки в единицах сцены.</summary>
    public double GridStep { get; init; } = DefaultGridStep;

    /// <summary>
    /// Привязка длины к точности (аналог `Enable Length Snapping`, R-14.1):
    /// длина от опорной точки округляется до <see cref="LengthPrecision"/>.
    /// </summary>
    public bool LengthSnappingEnabled { get; init; }

    /// <summary>Точность длины в единицах сцены (приближение «точности отображения»).</summary>
    public double LengthPrecision { get; init; } = 0.1;

    /// <summary>Включённые категории привязок.</summary>
    public SnapFilter Categories { get; init; } = SnapFilter.All;

    /// <summary>Привязка углов к точности (аналог `Enable Angle Snapping`, §6.6).</summary>
    public bool AngleSnappingEnabled { get; init; }

    /// <summary>Точность угла в градусах (при <see cref="AngleSnappingEnabled"/>).</summary>
    public double AnglePrecisionDeg { get; init; } = DefaultAnglePrecisionDeg;

    /// <summary>Показывать плоскость сетки привязки (рендер-подсказка, §9).</summary>
    public bool GridPlaneEnabled { get; init; }

    /// <summary>Гистерезис привязки, мс (0–300, §6.6).</summary>
    public double HysteresisMs { get; init; } = DefaultHysteresisMs;

    /// <summary>Задержка приоритизации (dwell), мс (0–600, §6.6).</summary>
    public double DwellPriorityMs { get; init; } = DefaultDwellPriorityMs;

    /// <summary>Привести значения к допустимым: толеранс 2–40 px, шаг &gt; 0, время — в диапазонах.</summary>
    public InferenceSettings Normalize()
    {
        double tolerance = double.IsFinite(TolerancePx) && TolerancePx > 0
            ? Math.Clamp(TolerancePx, 2.0, 40.0)
            : SnapRequest.DefaultTolerancePx;
        double step = double.IsFinite(GridStep) && GridStep > 0 ? GridStep : DefaultGridStep;
        double precision = double.IsFinite(LengthPrecision) && LengthPrecision > 0 ? LengthPrecision : 0.1;
        double anglePrecision = double.IsFinite(AnglePrecisionDeg) && AnglePrecisionDeg > 0
            ? AnglePrecisionDeg
            : DefaultAnglePrecisionDeg;
        double hysteresis = double.IsFinite(HysteresisMs) && HysteresisMs >= 0
            ? Math.Clamp(HysteresisMs, 0.0, 300.0)
            : DefaultHysteresisMs;
        double dwell = double.IsFinite(DwellPriorityMs) && DwellPriorityMs >= 0
            ? Math.Clamp(DwellPriorityMs, 0.0, 600.0)
            : DefaultDwellPriorityMs;

        return this with
        {
            TolerancePx = tolerance,
            GridStep = step,
            LengthPrecision = precision,
            AnglePrecisionDeg = anglePrecision,
            HysteresisMs = hysteresis,
            DwellPriorityMs = dwell,
        };
    }
}
