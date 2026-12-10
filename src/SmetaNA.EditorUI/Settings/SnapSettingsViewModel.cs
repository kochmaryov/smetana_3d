using System.Globalization;
using SmetaNA.Core.Inference;
using SmetaNA.EditorUI.Commands;
using SmetaNA.EditorUI.Localization;
using SmetaNA.EditorUI.ViewModels;

namespace SmetaNA.EditorUI.Settings;

/// <summary>
/// Диалог «Привязки» (спека §6.6, инвентаризация snap-settings): правка настроек
/// привязок в рабочей копии и возврат результата через <see cref="BuildSettings"/>.
/// Хранит только те параметры, что уже есть в <see cref="InferenceSettings"/>
/// (волна 1, шаги 1–2); «сквозь контейнеры» добавится на шаге 5.
/// </summary>
public sealed class SnapSettingsViewModel : ViewModelBase
{
    private readonly ILocalizationService _localization;

    private double _tolerancePx;
    private bool _lengthSnapping;
    private double _lengthPrecision;
    private bool _angleSnapping;
    private double _anglePrecisionDeg;
    private bool _gridEnabled;
    private int _gridStepIndex;
    private bool _gridPlaneEnabled;
    private bool _showLabels;
    private double _hysteresisMs;
    private double _dwellPriorityMs;
    private bool _showHiddenGeometry;
    private bool _allowInsideContainers;
    private int _categoryIndex;

    public SnapSettingsViewModel(ILocalizationService localization, InferenceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(settings);
        _localization = localization;

        InferenceSettings normalized = settings.Normalize();
        _tolerancePx = normalized.TolerancePx;
        _lengthSnapping = normalized.LengthSnappingEnabled;
        _lengthPrecision = normalized.LengthPrecision;
        _angleSnapping = normalized.AngleSnappingEnabled;
        _anglePrecisionDeg = normalized.AnglePrecisionDeg;
        _gridEnabled = normalized.GridEnabled;
        _gridStepIndex = ResolveGridStepIndex(normalized.GridStep);
        _gridPlaneEnabled = normalized.GridPlaneEnabled;
        _showLabels = normalized.ShowLabels;
        _hysteresisMs = normalized.HysteresisMs;
        _dwellPriorityMs = normalized.DwellPriorityMs;
        _showHiddenGeometry = normalized.ShowHiddenGeometry;
        _allowInsideContainers = normalized.AllowInsideContainers;
        _categoryIndex = ResolveCategoryIndex(normalized.Categories);

        ApplyCommand = new RelayCommand(_ => CloseRequested?.Invoke(true));
        CancelCommand = new RelayCommand(_ => CloseRequested?.Invoke(false));
        ResetCommand = new RelayCommand(_ => Reset());

        _localization.CultureChanged += InvalidateAll;
    }

    /// <summary>Закрытие диалога: <c>true</c> — применить настройки.</summary>
    public event Action<bool>? CloseRequested;

    // --- Строки диалога (RU/EN, смена языка без перезапуска) ---

    public string Title => Get(LocalizationKeys.SnapSettingsDialogTitle);
    public string Subtitle => Get(LocalizationKeys.SnapSettingsDialogSubtitle);
    public string ResetText => Get(LocalizationKeys.SnapSettingsReset);
    public string ApplyText => Get(LocalizationKeys.SnapSettingsApply);
    public string CancelText => Get(LocalizationKeys.SnapSettingsCancel);

    public string SectionPrecision => Get(LocalizationKeys.SnapSettingsSectionPrecision);
    public string SectionGrid => Get(LocalizationKeys.SnapSettingsSectionGrid);
    public string SectionCategories => Get(LocalizationKeys.SnapSettingsSectionCategories);
    public string SectionHints => Get(LocalizationKeys.SnapSettingsSectionHints);
    public string SectionContainers => Get(LocalizationKeys.SnapSettingsSectionContainers);

    public string ToleranceLabel => Get(LocalizationKeys.SnapSettingsTolerance);
    public string LengthSnappingLabel => Get(LocalizationKeys.SnapSettingsLengthSnapping);
    public string LengthPrecisionLabel => Get(LocalizationKeys.SnapSettingsLengthPrecision);
    public string AngleSnappingLabel => Get(LocalizationKeys.SnapSettingsAngleSnapping);
    public string AnglePrecisionLabel => Get(LocalizationKeys.SnapSettingsAnglePrecision);
    public string GridSnappingLabel => Get(LocalizationKeys.SnapSettingsGridSnapping);
    public string GridStepLabel => Get(LocalizationKeys.SnapSettingsGridStep);
    public string GridPlaneLabel => Get(LocalizationKeys.SnapSettingsGridPlane);
    public string CategoriesLabel => Get(LocalizationKeys.SnapSettingsCategories);
    public string ShowLabelsLabel => Get(LocalizationKeys.SnapSettingsShowLabels);
    public string HysteresisLabel => Get(LocalizationKeys.SnapSettingsHysteresis);
    public string DwellLabel => Get(LocalizationKeys.SnapSettingsDwell);
    public string ShowHiddenGeometryLabel => Get(LocalizationKeys.SnapSettingsShowHiddenGeometry);
    public string ThroughContainersLabel => Get(LocalizationKeys.SnapSettingsThroughContainers);

    // --- Рабочая копия настроек ---

    public double TolerancePx
    {
        get => _tolerancePx;
        set
        {
            if (SetField(ref _tolerancePx, value))
            {
                OnPropertyChanged(nameof(ToleranceValue));
            }
        }
    }

    public bool LengthSnappingEnabled
    {
        get => _lengthSnapping;
        set => SetField(ref _lengthSnapping, value);
    }

    public double LengthPrecision
    {
        get => _lengthPrecision;
        set
        {
            if (SetField(ref _lengthPrecision, value))
            {
                OnPropertyChanged(nameof(LengthPrecisionValue));
            }
        }
    }

    public bool AngleSnappingEnabled
    {
        get => _angleSnapping;
        set => SetField(ref _angleSnapping, value);
    }

    public double AnglePrecisionDeg
    {
        get => _anglePrecisionDeg;
        set
        {
            if (SetField(ref _anglePrecisionDeg, value))
            {
                OnPropertyChanged(nameof(AnglePrecisionValue));
            }
        }
    }

    public bool GridEnabled
    {
        get => _gridEnabled;
        set => SetField(ref _gridEnabled, value);
    }

    public int GridStepIndex
    {
        get => _gridStepIndex;
        set => SetField(ref _gridStepIndex, value);
    }

    public bool GridPlaneEnabled
    {
        get => _gridPlaneEnabled;
        set => SetField(ref _gridPlaneEnabled, value);
    }

    public bool ShowLabels
    {
        get => _showLabels;
        set => SetField(ref _showLabels, value);
    }

    public double HysteresisMs
    {
        get => _hysteresisMs;
        set
        {
            if (SetField(ref _hysteresisMs, value))
            {
                OnPropertyChanged(nameof(HysteresisValue));
            }
        }
    }

    public double DwellPriorityMs
    {
        get => _dwellPriorityMs;
        set
        {
            if (SetField(ref _dwellPriorityMs, value))
            {
                OnPropertyChanged(nameof(DwellValue));
            }
        }
    }

    public bool ShowHiddenGeometry
    {
        get => _showHiddenGeometry;
        set => SetField(ref _showHiddenGeometry, value);
    }

    public bool AllowInsideContainers
    {
        get => _allowInsideContainers;
        set => SetField(ref _allowInsideContainers, value);
    }

    public int CategoryIndex
    {
        get => _categoryIndex;
        set => SetField(ref _categoryIndex, value);
    }

    // --- Пресеты и подписи значений (для комбобоксов и слайдеров) ---

    public IReadOnlyList<string> GridStepLabels =>
        [.. ProjectTabViewModel.GridStepPresets.Select(step => Fmt(step, "0.###"))];

    public IReadOnlyList<string> CategoryLabels =>
        [.. ProjectTabViewModel.CategoryPresets.Select(preset => _localization.Get(preset.NameKey))];

    public string ToleranceValue => Fmt(_tolerancePx, "0");
    public string LengthPrecisionValue => Fmt(_lengthPrecision, "0.##");
    public string AnglePrecisionValue => Fmt(_anglePrecisionDeg, "0.##");
    public string HysteresisValue => Fmt(_hysteresisMs, "0");
    public string DwellValue => Fmt(_dwellPriorityMs, "0");

    // --- Команды ---

    public RelayCommand ApplyCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ResetCommand { get; }

    /// <summary>Собрать настройки из рабочей копии (клампы — <see cref="InferenceSettings.Normalize"/>).</summary>
    public InferenceSettings BuildSettings() => new InferenceSettings
    {
        TolerancePx = _tolerancePx,
        LengthSnappingEnabled = _lengthSnapping,
        LengthPrecision = _lengthPrecision,
        AngleSnappingEnabled = _angleSnapping,
        AnglePrecisionDeg = _anglePrecisionDeg,
        GridEnabled = _gridEnabled,
        GridStep = ProjectTabViewModel.GridStepPresets[ClampIndex(_gridStepIndex, ProjectTabViewModel.GridStepPresets.Count)],
        GridPlaneEnabled = _gridPlaneEnabled,
        ShowLabels = _showLabels,
        HysteresisMs = _hysteresisMs,
        DwellPriorityMs = _dwellPriorityMs,
        ShowHiddenGeometry = _showHiddenGeometry,
        AllowInsideContainers = _allowInsideContainers,
        Categories = ProjectTabViewModel.CategoryPresets[ClampIndex(_categoryIndex, ProjectTabViewModel.CategoryPresets.Count)].Filter,
    }.Normalize();

    /// <summary>Сбросить рабочую копию к значениям по умолчанию (в хранилище — по «Применить»).</summary>
    public void Reset()
    {
        InferenceSettings defaults = InferenceSettings.Default;
        TolerancePx = defaults.TolerancePx;
        LengthSnappingEnabled = defaults.LengthSnappingEnabled;
        LengthPrecision = defaults.LengthPrecision;
        AngleSnappingEnabled = defaults.AngleSnappingEnabled;
        AnglePrecisionDeg = defaults.AnglePrecisionDeg;
        GridEnabled = defaults.GridEnabled;
        GridStepIndex = ResolveGridStepIndex(defaults.GridStep);
        GridPlaneEnabled = defaults.GridPlaneEnabled;
        ShowLabels = defaults.ShowLabels;
        HysteresisMs = defaults.HysteresisMs;
        DwellPriorityMs = defaults.DwellPriorityMs;
        ShowHiddenGeometry = defaults.ShowHiddenGeometry;
        AllowInsideContainers = defaults.AllowInsideContainers;
        CategoryIndex = ResolveCategoryIndex(defaults.Categories);
    }

    private string Get(string key) => _localization.Get(key);

    private static string Fmt(double value, string format) =>
        value.ToString(format, CultureInfo.CurrentCulture);

    private static int ClampIndex(int index, int count) => Math.Clamp(index, 0, Math.Max(0, count - 1));

    private static int ResolveGridStepIndex(double step)
    {
        IReadOnlyList<double> presets = ProjectTabViewModel.GridStepPresets;
        for (int i = 0; i < presets.Count; i++)
        {
            if (Math.Abs(presets[i] - step) < 1e-9)
            {
                return i;
            }
        }

        return 2; // 10 единиц сцены по умолчанию
    }

    private static int ResolveCategoryIndex(SnapFilter filter)
    {
        IReadOnlyList<(SnapFilter Filter, string NameKey)> presets = ProjectTabViewModel.CategoryPresets;
        for (int i = 0; i < presets.Count; i++)
        {
            if (presets[i].Filter == filter)
            {
                return i;
            }
        }

        return 0; // «Все»
    }
}
