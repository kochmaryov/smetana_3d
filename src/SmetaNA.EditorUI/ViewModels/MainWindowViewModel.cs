using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using SmetaNA.Core.Geometry;
using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.Core.Tools;
using SmetaNA.EditorUI.Commands;
using SmetaNA.EditorUI.Localization;
using SmetaNA.EditorUI.Sessions;
using SmetaNA.EditorUI.Themes;
using SmetaNA.EditorUI.ToolLayout;
using SmetaNA.EditorUI.ToolPalette;
using SmetaNA.EditorUI.Tools;
using SmetaNA.EditorUI.Tools.Drawing;
using SmetaNA.EditorUI.Tools.Editing;
using SmetaNA.EditorUI.Annotations;
using SmetaNA.EditorUI.Tutorial;
using SmetaNA.EditorUI.Vcb;
using SmetaNA.Formats.ProjectFile;
using SmetaNA.Rendering;

namespace SmetaNA.EditorUI.ViewModels;

/// <summary>
/// View-модель главного окна: лента инструментов-заглушек, панели,
/// undo/redo поверх <see cref="SmetaNA.Core.Undo.UndoStack"/>, горячие клавиши,
/// тема и локализация (спека §3.2).
/// </summary>
public sealed class MainWindowViewModel : ViewModelBase
{
    private static readonly ToolDefinition[] PrimaryToolDefinitions =
    [
        new(ShortcutCatalog.ToolSelect, LocalizationKeys.ToolSelect, null, LocalizationKeys.ToolHintSelect),
        new(ShortcutCatalog.ToolLine, LocalizationKeys.ToolLine, VcbInputKind.Length, LocalizationKeys.ToolHintLine),
        new(ShortcutCatalog.ToolRectangle, LocalizationKeys.ToolRectangle, VcbInputKind.Length, LocalizationKeys.ToolHintRectangle),
        new(ShortcutCatalog.ToolPushPull, LocalizationKeys.ToolPushPull, VcbInputKind.Length, LocalizationKeys.ToolHintPushPull),
        new(ShortcutCatalog.ToolMove, LocalizationKeys.ToolMove, VcbInputKind.Coordinate, LocalizationKeys.ToolHintMove),
        new(ShortcutCatalog.ToolEraser, LocalizationKeys.ToolEraser, null, LocalizationKeys.ToolHintEraser),
    ];

    private static readonly ToolDefinition[] AdvancedToolDefinitions =
    [
        new(ShortcutCatalog.ToolCircle, LocalizationKeys.ToolCircle, VcbInputKind.Radius, LocalizationKeys.ToolHintCircle),
        new(ShortcutCatalog.ToolPolygon, LocalizationKeys.ToolPolygon, VcbInputKind.Radius, LocalizationKeys.ToolHintPolygon),
        new(ShortcutCatalog.ToolArc, LocalizationKeys.ToolArc, VcbInputKind.Angle, LocalizationKeys.ToolHintArc),
        FromDrawingRibbon(
            RegisterDrawingTools.ToolArc3PointId,
            LocalizationKeys.ToolArc3Point,
            LocalizationKeys.ToolHintArc3Point),
        new(ShortcutCatalog.ToolFreehand, LocalizationKeys.ToolFreehand, null, LocalizationKeys.ToolHintFreehand),
        FromDrawingRibbon(SmetaNA.Core.Tools.Drawing.SnapTool.ToolId, LocalizationKeys.ToolSnap, LocalizationKeys.ToolHintSnap),
        new(ShortcutCatalog.ToolOffset, LocalizationKeys.ToolOffset, VcbInputKind.Length, LocalizationKeys.ToolHintOffset),
        new(ShortcutCatalog.ToolRotate, LocalizationKeys.ToolRotate, VcbInputKind.Angle, LocalizationKeys.ToolHintRotate),
        new(ShortcutCatalog.ToolScale, LocalizationKeys.ToolScale, VcbInputKind.Length, LocalizationKeys.ToolHintScale),
        new(ShortcutCatalog.ToolSoften, LocalizationKeys.ToolSoften, VcbInputKind.Angle, LocalizationKeys.ToolHintSoften),
        new(ShortcutCatalog.ToolPaintBucket, LocalizationKeys.ToolPaintBucket, null, LocalizationKeys.ToolHintPaintBucket),
        .. SmetaNA.EditorUI.Tools.M6.RegisterM6Tools.RibbonDefinitions,
        FromDimensionDescriptor(
            RegisterDimensionTools.DimensionCommandId,
            LocalizationKeys.ToolDimension,
            VcbInputKind.Length,
            LocalizationKeys.ToolHintDimension),
        FromDimensionDescriptor(
            RegisterDimensionTools.ScaleToDimensionCommandId,
            LocalizationKeys.ToolScaleToDimension,
            VcbInputKind.Length,
            LocalizationKeys.ToolHintScaleToDimension),
        FromDrawingRibbon(
            SmetaNA.Core.Tools.Drawing.RouletteTool.ToolId,
            LocalizationKeys.ToolRoulette,
            LocalizationKeys.ToolHintRoulette),
        FromDrawingRibbon(
            SmetaNA.Core.Tools.Drawing.ProtractorTool.ToolId,
            LocalizationKeys.ToolProtractor,
            LocalizationKeys.ToolHintProtractor),
    ];

    /// <summary>Определения кнопок основной строки ленты (для тестов и смоука).</summary>
    public static IReadOnlyList<ToolDefinition> PrimaryRibbonDefinitions => PrimaryToolDefinitions;

    /// <summary>Определения кнопок расширенной строки ленты (для тестов и смоука).</summary>
    public static IReadOnlyList<ToolDefinition> AdvancedRibbonDefinitions => AdvancedToolDefinitions;

    /// <summary>
    /// Кнопка из регистраций модуля рисования (<see cref="RegisterDrawingTools.RibbonDefinitions"/>):
    /// id и вид VCB берутся из модуля, имя и подсказка — из общего каталога локализации.
    /// </summary>
    private static ToolDefinition FromDrawingRibbon(string commandId, string nameKey, string hintKey)
    {
        ToolDefinition definition = RegisterDrawingTools.RibbonDefinitions
            .First(candidate => candidate.CommandId == commandId);
        return new ToolDefinition(definition.CommandId, nameKey, definition.VcbKind, hintKey);
    }

    /// <summary>
    /// Кнопка из регистраций модуля размеров (<see cref="RegisterDimensionTools"/>):
    /// id берётся из модуля, имя и подсказка — из общего каталога локализации.
    /// </summary>
    private static ToolDefinition FromDimensionDescriptor(
        string commandId,
        string nameKey,
        VcbInputKind vcbKind,
        string hintKey)
    {
        DimensionToolDescriptor descriptor = RegisterDimensionTools.CreateDescriptors()
            .First(candidate => candidate.Id == commandId);
        return new ToolDefinition(descriptor.Id, nameKey, vcbKind, hintKey);
    }

    private readonly ILocalizationService _localization;
    private readonly ThemeService _theme;
    private readonly EditorSession _session;
    private readonly ToolLayoutService _toolLayout;
    private readonly SmetaNA.EditorUI.Settings.InferenceSettingsStore _inferenceSettingsStore;
    private readonly SmetaNA.EditorUI.Settings.SnapSettingsService _snapSettings;
    private InferenceSettings _inferenceSettings;

    private ToolStubViewModel? _activeTool;
    private string _statusText;
    private bool _isAdvancedVisible;
    private ProjectTabViewModel? _selectedProject;
    private ShortcutRowViewModel? _selectedShortcutRow;
    private string _gestureInput = string.Empty;
    private LanguageOption? _selectedLanguage;

    public MainWindowViewModel(
        ILocalizationService localization,
        ThemeService theme,
        EditorSession session,
        SmetaNA.EditorUI.Settings.InferenceSettingsStore? inferenceSettingsStore = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(session);
        _localization = localization;
        _theme = theme;
        _session = session;
        _inferenceSettingsStore = inferenceSettingsStore ?? new SmetaNA.EditorUI.Settings.InferenceSettingsStore();
        _inferenceSettings = _inferenceSettingsStore.Load();
        _snapSettings = new SmetaNA.EditorUI.Settings.SnapSettingsService(_localization);
        SeedStartScene(session);

        Strings = new LocalizedStrings(localization);
        _statusText = Strings.StatusReady;

        _toolLayout = new ToolLayoutService(_localization, _session.Shortcuts);
        _toolLayout.LayoutChanged += OnPaletteLayoutChanged;
        ToolPalette = CreateToolPalette();
        FloatingGroups = new FloatingGroups.FloatingGroupsViewModel(
            new FloatingGroups.JsonFloatingGroupsStore(),
            ToolPalette.Groups);

        Tutorial = new TutorialViewModel(localization, GlassTutorialLesson.Create());
        Tutorial.StateChanged += OnTutorialStateChanged;

        RightRail = new RightRailViewModel(
        [
            new RightRailSectionViewModel("tutorial", Icons.UiIconId.Book, Strings.TutorialTitle),
            new RightRailSectionViewModel("properties", Icons.UiIconId.Info, Strings.PropertiesTitle),
            new RightRailSectionViewModel("history", Icons.UiIconId.History, Strings.HistoryTitle),
            new RightRailSectionViewModel("shortcuts", Icons.UiIconId.Keyboard, Strings.ShortcutsTitle),
            new RightRailSectionViewModel(
                "printVolume",
                Icons.UiIconId.Printer,
                PrintVolume.PrintVolumeStrings.Get(
                    PrintVolume.PrintVolumeStrings.Title,
                    localization.Culture)),
        ]);

        Languages =
        [
            new LanguageOption(localization, EditorCulture.Russian),
            new LanguageOption(localization, EditorCulture.English),
        ];
        _selectedLanguage = Languages[0];

        Projects = [];
        Projects.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasProjects));

        foreach (string path in RecentFilesStore.Load())
        {
            RecentFiles.Add(new RecentFileViewModel(path, OpenProjectFile));
        }

        ShortcutRows = new ObservableCollection<ShortcutRowViewModel>(
            session.Shortcuts.CommandIds.Select(id => new ShortcutRowViewModel(localization, session.Shortcuts, id)));
        _selectedShortcutRow = ShortcutRows[0];
        _gestureInput = _selectedShortcutRow.Gesture;

        UndoCommand = new RelayCommand(_ => _session.History.Undo(), _ => _session.History.CanUndo);
        RedoCommand = new RelayCommand(_ => _session.History.Redo(), _ => _session.History.CanRedo);
        NewProjectCommand = new RelayCommand(_ => AddProject());
        OpenFileCommand = new RelayCommand(() => OpenFileRequested?.Invoke(this, EventArgs.Empty));
        ToggleRecentCommand = new RelayCommand(
            _ => IsRecentListOpen = !IsRecentListOpen,
            _ => HasRecentFiles);
        CreateProjectWithUnitCommand = new RelayCommand(CreateProjectWithUnit);
        ThemeToggleCommand = new RelayCommand(ToggleTheme);
        ToggleLanguageCommand = new RelayCommand(_ => ToggleLanguage());
        OpenLicenseCommand = new RelayCommand(_ => LicenseRequested?.Invoke(this, EventArgs.Empty));
        OpenToolLayoutCommand = new RelayCommand(_ => ToolLayoutSettingsRequested?.Invoke(this, EventArgs.Empty));
        OpenSnapSettingsCommand = new RelayCommand(_ => SnapSettingsRequested?.Invoke(this, EventArgs.Empty));
        ApplyGestureCommand = new RelayCommand(ApplyGesture);
        ResetGestureCommand = new RelayCommand(ResetGesture);
        ResetAllGesturesCommand = new RelayCommand(ResetAllGestures);

        _session.HistoryChanged += OnHistoryChanged;
        _localization.CultureChanged += OnCultureChanged;
        _theme.Changed += OnThemeChanged;
        _localization.CultureChanged += () => OnPropertyChanged(nameof(ToolLayoutMenuLabel));

        // Смоук и демо-режим требуют вьюпорт сразу; обычный запуск
        // показывает стартовый экран до первого проекта. Первая вкладка
        // забирает стартовый документ сессии (в смоуке он уже засеян сценой).
        if (App.Smoke is not null || EditorOptions.DemoTerrain)
        {
            AddProject(_session.Document);
        }
    }

    public LocalizedStrings Strings { get; }

    /// <summary>Контроллер инструментов сессии (маршрутизация ввода вьюпорта).</summary>
    public ToolController Tools => _session.Tools;

    /// <summary>Интерактивный урок S1 (режим «Новичок»).</summary>
    public TutorialViewModel Tutorial { get; }

    /// <summary>Палитра инструментов: группы, вылеты, адаптив (контрол слева в окне).</summary>
    public ToolPaletteViewModel ToolPalette { get; private set; }

    /// <summary>Перемещаемые группы инструментов: плавающие окна и краевые лотки (T3).</summary>
    public FloatingGroups.FloatingGroupsViewModel FloatingGroups { get; }

    /// <summary>Адаптив правой колонки: колонка 320 px ↔ иконочный рейл ≤ 960 px.</summary>
    public RightRailViewModel RightRail { get; }

    /// <summary>Сервис раскладки палитры: хранение и диалог настройки.</summary>
    public ToolLayoutService ToolLayout => _toolLayout;

    /// <summary>Сервис диалога «Привязки» (волна 1, шаг 2).</summary>
    public SmetaNA.EditorUI.Settings.SnapSettingsService SnapSettings => _snapSettings;

    /// <summary>Действующие настройки привязок приложения (для диалога «Привязки»).</summary>
    public InferenceSettings CurrentInferenceSettings => _inferenceSettings;

    /// <summary>Заголовок пункта меню «Настройка панели инструментов…».</summary>
    public string ToolLayoutMenuLabel => _localization.Get(ToolPaletteStrings.DialogTitle);

    /// <summary>Заголовок пункта меню «Привязки…».</summary>
    public string SnapSettingsMenuLabel => _localization.Get(LocalizationKeys.SnapSettingsMenuLabel);
    public ObservableCollection<LanguageOption> Languages { get; }
    public ObservableCollection<ProjectTabViewModel> Projects { get; }
    public ObservableCollection<ShortcutRowViewModel> ShortcutRows { get; }
    public ObservableCollection<HistoryEntryViewModel> HistoryEntries { get; } = [];

    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }

    /// <summary>Переключение языка интерфейса RU/EN (точка входа — кнопка быстрого доступа).</summary>
    public RelayCommand ToggleLanguageCommand { get; }
    public RelayCommand NewProjectCommand { get; }
    public RelayCommand ThemeToggleCommand { get; }
    public RelayCommand OpenLicenseCommand { get; }
    public RelayCommand ApplyGestureCommand { get; }
    public RelayCommand ResetGestureCommand { get; }
    public RelayCommand ResetAllGesturesCommand { get; }

    /// <summary>Запрос открытия экрана лицензии (обрабатывается окном).</summary>
    public event EventHandler? LicenseRequested;

    /// <summary>Запрос открытия диалога «Настройка панели инструментов» (обрабатывает окно).</summary>
    public event EventHandler? ToolLayoutSettingsRequested;

    /// <summary>Запрос открытия диалога «Привязки» (обрабатывает окно).</summary>
    public event EventHandler? SnapSettingsRequested;

    /// <summary>Запрос выбора файла проекта (обрабатывает окно через StorageProvider).</summary>
    public event EventHandler? OpenFileRequested;

    /// <summary>Палитра команд (Ctrl+K): поиск по каталогу жестов, запуск через RunCommand.</summary>
    public CommandPalette.CommandPaletteViewModel CreateCommandPalette() =>
        new(_localization, _session.Shortcuts, RunCommand);

    /// <summary>Команда меню «Настройка панели инструментов…».</summary>
    public RelayCommand OpenToolLayoutCommand { get; }

    /// <summary>Команда меню «Привязки…».</summary>
    public RelayCommand OpenSnapSettingsCommand { get; }

    /// <summary>Команда «Открыть файл…» стартового экрана (событие → файловый диалог окна).</summary>
    public RelayCommand OpenFileCommand { get; }

    /// <summary>Команда раскрытия списка недавних файлов на стартовом экране.</summary>
    public RelayCommand ToggleRecentCommand { get; }

    /// <summary>Создать проект с единицами измерения из шаблона (параметр — имя <see cref="LengthUnit"/>).</summary>
    public RelayCommand CreateProjectWithUnitCommand { get; }

    /// <summary>Есть ли открытые проекты (иначе показывается стартовый экран).</summary>
    public bool HasProjects => Projects.Count > 0;

    /// <summary>Недавние файлы проекта для стартового экрана.</summary>
    public ObservableCollection<RecentFileViewModel> RecentFiles { get; } = [];

    /// <summary>Список недавних файлов раскрыт.</summary>
    public bool IsRecentListOpen
    {
        get => _isRecentListOpen;
        private set
        {
            if (SetField(ref _isRecentListOpen, value))
            {
                ToggleRecentCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private bool _isRecentListOpen;

    /// <summary>Недавние файлы есть (кнопка «Недавние» доступна).</summary>
    public bool HasRecentFiles => RecentFiles.Count > 0;

    /// <summary>Активный инструмент (заглушка) или <c>null</c> — нет.</summary>
    public ToolStubViewModel? ActiveTool
    {
        get => _activeTool;
        private set
        {
            if (!SetField(ref _activeTool, value))
            {
                return;
            }

            ToolPalette.ActiveCommandId = value?.CommandId;
            OnPropertyChanged(nameof(ActiveToolName));
            OnPropertyChanged(nameof(ActiveToolGesture));
            OnPropertyChanged(nameof(ActiveToolInputName));
            OnPropertyChanged(nameof(HasVcb));
            OnPropertyChanged(nameof(VcbKind));
            OnPropertyChanged(nameof(VcbPrompt));
        }
    }

    public string ActiveToolName => ActiveTool?.Name ?? Strings.ToolNone;

    /// <summary>Горячая клавиша активного инструмента.</summary>
    public string ActiveToolGesture => ActiveTool?.Gesture ?? string.Empty;

    /// <summary>Вид числового ввода активного инструмента для панели свойств.</summary>
    public string ActiveToolInputName =>
        ActiveTool?.VcbKind is { } kind
            ? _localization.Get(LocalizationKeys.ForVcbPrompt(kind))
            : Strings.ToolNone;

    public bool IsAdvancedVisible
    {
        get => _isAdvancedVisible;
        set => SetField(ref _isAdvancedVisible, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public ProjectTabViewModel? SelectedProject
    {
        get => _selectedProject;
        set
        {
            if (SetField(ref _selectedProject, value))
            {
                ActivateProject(value);
            }
        }
    }

    public LanguageOption? SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (SetField(ref _selectedLanguage, value) && value is not null)
            {
                _localization.SetCulture(value.Culture);
            }
        }
    }

    public ShortcutRowViewModel? SelectedShortcutRow
    {
        get => _selectedShortcutRow;
        set
        {
            if (SetField(ref _selectedShortcutRow, value) && value is not null)
            {
                GestureInput = value.Gesture;
            }
        }
    }

    public string GestureInput
    {
        get => _gestureInput;
        set => SetField(ref _gestureInput, value);
    }

    /// <summary>Подпись кнопки темы: тема, в которую произойдёт переключение.</summary>
    public string ThemeToggleLabel =>
        _theme.Mode == ThemeMode.Dark ? Strings.ThemeLight : Strings.ThemeDark;

    public string UndoHint =>
        _session.History.NextUndoDescription is { } description
            ? string.Format(Strings.EditUndoNamed, description)
            : Strings.EditUndo;

    public string RedoHint =>
        _session.History.NextRedoDescription is { } description
            ? string.Format(Strings.EditRedoNamed, description)
            : Strings.EditRedo;

    public bool IsHistoryEmpty => HistoryEntries.Count == 0;

    /// <summary>Есть ли у активного инструмента числовой ввод (VCB).</summary>
    public bool HasVcb => ActiveTool?.VcbKind is not null;

    public VcbInputKind VcbKind => ActiveTool?.VcbKind ?? VcbInputKind.Length;

    public string VcbPrompt =>
        HasVcb
            ? _localization.Get(LocalizationKeys.ForVcbPrompt(VcbKind))
            : Strings.VcbPromptReady;

    public LengthUnit SceneUnit => _session.Scene.Unit;

    public string SceneUnitName => _localization.Get(LocalizationKeys.ForUnit(_session.Scene.Unit));

    public string SceneNodeCount =>
        Math.Max(0, _session.Scene.EnumerateNodes().Count() - 1).ToString(CultureInfo.CurrentCulture);

    /// <summary>История команд из панели горячих клавиш (для отладки/смоука).</summary>
    public int HistoryCount => _session.History.Entries.Count;

    /// <summary>Идентификатор команды, назначенной на комбинацию клавиш.</summary>
    public string? FindCommand(Shortcut gesture) =>
        _session.Shortcuts.CommandIds.FirstOrDefault(id => _session.Shortcuts.Find(id) == gesture);

    /// <summary>Инструмент-заглушка по идентификатору команды.</summary>
    public void ActivateToolById(string commandId)
    {
        ToolStubViewModel? tool = AllTools
            .FirstOrDefault(candidate => candidate.CommandId == commandId);
        if (tool is null)
        {
            StatusText = Strings.ShortcutsErrorUnknown;
            return;
        }

        ActivatePaletteItem(tool);
    }

    /// <summary>Выполнить команду по её идентификатору (используется горячими клавишами).</summary>
    public void RunCommand(string commandId)
    {
        switch (commandId)
        {
            case ShortcutCatalog.ProjectNew:
                AddProject();
                break;
            case ShortcutCatalog.ProjectOpen:
                OpenFileRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ShortcutCatalog.EditUndo:
                _session.History.Undo();
                break;
            case ShortcutCatalog.EditRedo:
                _session.History.Redo();
                break;
            case ShortcutCatalog.ViewToggleTheme:
                ToggleTheme();
                break;
            case ShortcutCatalog.ViewToggleLanguage:
                ToggleLanguage();
                break;
            default:
                ActivateToolById(commandId);
                break;
        }
    }

    public void ToggleTheme()
    {
        _theme.Toggle();
    }

    public void ToggleLanguage() =>
        _localization.SetCulture(
            _localization.Culture == EditorCulture.Russian
                ? EditorCulture.English
                : EditorCulture.Russian);

    /// <summary>Разобрать текст из VCB и применить его (путь, общий с контролом).</summary>
    public bool CommitVcbText(string text)
    {
        if (!HasVcb)
        {
            return false;
        }

        if (VcbKind == VcbInputKind.Coordinate)
        {
            VcbCoordinateResult coordinate = VcbValueParser.ParseCoordinate(text, SceneUnit);
            if (coordinate.IsSuccess)
            {
                OnVcbCommitted(coordinate);
                return true;
            }

            VcbParseResult lengthFallback = VcbValueParser.ParseScalar(text, VcbInputKind.Length, SceneUnit);
            if (lengthFallback.IsSuccess)
            {
                OnVcbCommitted(lengthFallback);
                return true;
            }

            StatusText = _localization.Get(LocalizationKeys.ForVcbError(coordinate.Error));
            return false;
        }

        VcbParseResult scalar = VcbValueParser.ParseScalar(text, VcbKind, SceneUnit);
        if (scalar.IsSuccess)
        {
            OnVcbCommitted(scalar);
            return true;
        }

        VcbCoordinateResult coordinateFallback = VcbValueParser.ParseCoordinate(text, SceneUnit);
        if (coordinateFallback.IsSuccess)
        {
            OnVcbCommitted(coordinateFallback);
            return true;
        }

        StatusText = _localization.Get(LocalizationKeys.ForVcbError(scalar.Error));
        return false;
    }

    /// <summary>Принять разобранное скалярное значение из VCB.</summary>
    public void OnVcbCommitted(VcbParseResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.IsSuccess)
        {
            return;
        }

        string display = FormatScalar(result);
        if (_session.Tools.IsActive)
        {
            // значение потребляет активный инструмент (Push/Pull и др.);
            // не потребленное значение фиксируем командой в истории
            bool consumed = result.ValueInMillimeters is { } millimeters
                && _session.Tools.CommitValue(millimeters);

            StatusText = string.Format(Strings.VcbCommitted, display);
            if (!consumed)
            {
                PushStubCommand(display);
            }

            return;
        }

        StatusText = string.Format(Strings.VcbCommitted, display);
        PushStubCommand(display);
    }

    /// <summary>Принять разобранные координаты из VCB.</summary>
    public void OnVcbCommitted(VcbCoordinateResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.IsSuccess)
        {
            return;
        }

        string display = string.Format(
            CultureInfo.CurrentCulture,
            result.IsRelative ? "<{0}; {1}; {2}>" : "{0}; {1}; {2}",
            VcbValueParser.FormatValue(result.X),
            VcbValueParser.FormatValue(result.Y),
            VcbValueParser.FormatValue(result.Z));

        if (_session.Tools.IsActive)
        {
            if (_session.Tools.CommitPoint(new Vector3d(result.X, result.Y, result.Z), result.IsRelative))
            {
                StatusText = string.Format(Strings.VcbCommitted, display);
            }
            else
            {
                StatusText = _localization.Get(LocalizationKeys.VcbErrorNotApplicable);
            }

            return;
        }

        StatusText = string.Format(Strings.VcbCommitted, display);
        PushStubCommand(display);
    }

    private string FormatScalar(VcbParseResult result)
    {
        if (result.ValueInMillimeters is { } millimeters)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                "{0} {1}",
                VcbValueParser.FormatValue(millimeters),
                Strings.UnitMillimeter);
        }

        return VcbValueParser.FormatValue(result.Value) + "°";
    }

    private void PushStubCommand(string display) =>
        _session.History.Execute(
            new StubEditCommand(string.Format(Strings.HistoryStubCommand, display)));

    private void AddProject(EditorDocument? document = null)
    {
        var project = new ProjectTabViewModel(
            _localization,
            document ?? _session.CreateDocument(),
            Projects.Count + 1);
        project.ActivateToolById = ActivateToolById;
        project.ApplyInferenceSettings(_inferenceSettings);
        project.InferenceSettingsChanged += () => SaveInferenceSettings(project.InferenceSettings);

        Projects.Add(project);
        SelectedProject = project;
    }

    /// <summary>Сохранить настройки привязок в каталог настроек приложения.</summary>
    private void SaveInferenceSettings(InferenceSettings settings)
    {
        _inferenceSettings = settings;
        _inferenceSettingsStore.Save(settings);
    }

    /// <summary>Применить настройки привязок из диалога «Привязки» ко всем вкладкам и сохранить.</summary>
    public void ApplySnapSettings(InferenceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _inferenceSettings = settings.Normalize();
        _inferenceSettingsStore.Save(_inferenceSettings);
        foreach (ProjectTabViewModel project in Projects)
        {
            project.ApplyInferenceSettings(_inferenceSettings);
        }
    }

    /// <summary>
    /// Сделать документ выбранной вкладки активным: ввод вьюпорта, VCB, единицы
    /// и история переключаются на него, инструмент прошлой вкладки выключается.
    /// </summary>
    private void ActivateProject(ProjectTabViewModel? project)
    {
        if (project is not null)
        {
            _session.Activate(project.Document);
        }

        ActiveTool = null;
        OnPropertyChanged(nameof(SceneUnit));
        OnPropertyChanged(nameof(SceneUnitName));
        OnHistoryChanged();
    }

    /// <summary>Закрыть вкладку проекта (Ctrl+W или «×» на вкладке).</summary>
    public void CloseProject(ProjectTabViewModel project)
    {
        int index = Projects.IndexOf(project);
        if (index < 0)
        {
            return;
        }

        Projects.Remove(project);
        if (SelectedProject == project)
        {
            SelectedProject = Projects.Count == 0
                ? null
                : Projects[Math.Min(index, Projects.Count - 1)];
        }
    }

    /// <summary>Следующая вкладка (Ctrl+Tab): циклический переход по открытым проектам.</summary>
    public void SelectNextProject()
    {
        if (Projects.Count < 2)
        {
            return;
        }

        int index = SelectedProject is null ? -1 : Projects.IndexOf(SelectedProject);
        SelectedProject = Projects[(index + 1) % Projects.Count];
    }

    /// <summary>Создать проект с заданными единицами измерения (шаблоны стартового экрана).</summary>
    private void CreateProjectWithUnit(object? parameter)
    {
        LengthUnit unit = LengthUnit.Millimeter;
        if (parameter is string name && Enum.TryParse(name, out LengthUnit parsed))
        {
            unit = parsed;
        }

        AddProject(_session.CreateDocument(unit));
    }

    /// <summary>
    /// Открыть файл проекта (.sna): содержимое загружается в новый документ и
    /// новую вкладку, файл попадает в список недавних. Ошибка — в строке статуса.
    /// </summary>
    public void OpenProjectFile(string path)
    {
        try
        {
            ProjectLoadResult loaded = ProjectFileStore.Load(path);
            EditorDocument document = _session.CreateDocument();
            _session.LoadDocument(document, loaded.Document);
            RecentFilesStore.Add(path);
            RefreshRecentFiles();
            AddProject(document);

            StatusText = string.Format(
                _localization.Get(LocalizationKeys.ProjectOpened),
                System.IO.Path.GetFileName(path));
        }
        catch (Exception ex) when (
            ex is ProjectFileException
            or System.IO.IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            StatusText = string.Format(
                _localization.Get(LocalizationKeys.ProjectOpenError),
                ex.Message);
        }
    }

    /// <summary>Перечитать список недавних файлов из хранилища.</summary>
    private void RefreshRecentFiles()
    {
        RecentFiles.Clear();
        foreach (string path in RecentFilesStore.Load())
        {
            RecentFiles.Add(new RecentFileViewModel(path, OpenProjectFile));
        }

        OnPropertyChanged(nameof(HasRecentFiles));
        ToggleRecentCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Демо-сцена ~500 000 треугольников для замеров производительности (задача 1.6):
    /// настоящая иерархия сцены, поэтому работает пиккинг и пообъектное выделение.
    /// </summary>
    /// <summary>
    /// Стартовая сцена: при обычном запуске пустая — никакие модели не
    /// открываются (заглушка эталонной сцены убрана). Демо-рельеф
    /// ~500 000 треугольников для замеров (задача 1.6, DoD §5.6) сеется только
    /// флагом <c>--demo-terrain</c>; в смоук-режиме (<c>--smoke</c>) сцена
    /// засевается эталонной геометрией — проверка рендер-конвейера требует
    /// треугольников.
    /// </summary>
    private static void SeedStartScene(EditorSession session)
    {
        if (EditorOptions.DemoTerrain)
        {
            Stopwatch clock = Stopwatch.StartNew();
            IReadOnlyList<MeshNode> chunks = DemoSceneFactory.AddTerrainToScene(session.Scene);
            int triangles = chunks.Sum(chunk => chunk.Mesh.Faces.Count * 2); // квады → 2 треугольника
            Console.WriteLine(
                $"[DEMO] terrain: {chunks.Count} chunks, {triangles} triangles, {clock.ElapsedMilliseconds} ms");
            return;
        }

        if (App.Smoke is null)
        {
            return;
        }

        IReadOnlyList<MeshNode> nodes = ReferenceSceneFactory.AddToScene(session.Scene);
        long vertices = nodes.Sum(node => node.Mesh.Vertices.Count);
        Console.WriteLine($"[SCENE] reference: {nodes.Count} nodes, {vertices} vertices");
    }

    private void ApplyGesture()
    {
        if (_selectedShortcutRow is null)
        {
            return;
        }

        if (!Shortcut.TryParse(GestureInput, out Shortcut gesture))
        {
            StatusText = Strings.ShortcutsErrorInvalid;
            return;
        }

        ShortcutMapResult result = _session.Shortcuts.TrySet(_selectedShortcutRow.CommandId, gesture);
        if (!result.IsSuccess)
        {
            StatusText = result.Error == ShortcutMapError.Conflict
                ? string.Format(Strings.ShortcutsErrorConflict, NameOfCommand(result.ConflictCommandId))
                : Strings.ShortcutsErrorUnknown;
            return;
        }

        RefreshShortcutRows();
        StatusText = string.Format(Strings.ShortcutsApplied, _selectedShortcutRow.Name, gesture.ToString());
    }

    private void ResetGesture()
    {
        if (_selectedShortcutRow is null)
        {
            return;
        }

        _session.Shortcuts.Reset(_selectedShortcutRow.CommandId);
        RefreshShortcutRows();
        GestureInput = _selectedShortcutRow.Gesture;
        StatusText = string.Format(Strings.ShortcutsApplied, _selectedShortcutRow.Name, _selectedShortcutRow.Gesture);
    }

    private void ResetAllGestures()
    {
        _session.Shortcuts.ResetAll();
        RefreshShortcutRows();
        if (_selectedShortcutRow is not null)
        {
            GestureInput = _selectedShortcutRow.Gesture;
        }

        StatusText = Strings.ShortcutsResetAll;
    }

    private string NameOfCommand(string? commandId) =>
        ShortcutRows.FirstOrDefault(row => row.CommandId == commandId)?.Name ?? string.Empty;

    private void RefreshShortcutRows()
    {
        foreach (ShortcutRowViewModel row in ShortcutRows)
        {
            row.Refresh();
        }
    }

    /// <summary>Палитра по текущей раскладке (пересобирается при её изменении).</summary>
    private ToolPaletteViewModel CreateToolPalette() =>
        new(
            _localization,
            _session.Shortcuts,
            ActivatePaletteItem,
            showHints: null,
            groups: _toolLayout.ResolvePaletteGroups());

    /// <summary>Раскладка применена в диалоге настройки — пересобрать палитру.</summary>
    private void OnPaletteLayoutChanged()
    {
        string? active = ActiveTool?.CommandId;
        ToolPalette = CreateToolPalette();
        ToolPalette.ActiveCommandId = active;
        ToolPalette.HighlightedCommandId = Tutorial.HighlightedCommandId;
        FloatingGroups.Rebind(ToolPalette.Groups);
        OnPropertyChanged(nameof(ToolPalette));
    }

    /// <summary>Активация кнопки палитры: служебные команды — свои, инструменты — как с ленты.</summary>
    private void ActivatePaletteItem(ToolStubViewModel tool)
    {
        switch (tool.CommandId)
        {
            case ToolPaletteCommandIds.PrintVolume:
                StatusText = tool.Name;
                break;
            case ToolPaletteCommandIds.Tutorial:
                Tutorial.StartCommand.Execute(null);
                break;
            default:
                ActivateTool(tool);
                break;
        }
    }

    /// <summary>Все кнопки инструментов палитры (включая под-инструменты вылетов).</summary>
    public IEnumerable<ToolStubViewModel> AllTools =>
        ToolPalette.AllButtons.Select(button => button.Tool);

    private void RefreshToolTips()
    {
        ToolPalette.RefreshToolTips();
    }

    private void OnTutorialStateChanged()
    {
        ToolPalette.HighlightedCommandId = Tutorial.HighlightedCommandId;

        if (Tutorial.IsActive)
        {
            StatusText = Tutorial.CurrentStepText;
        }
    }

    private void ActivateTool(ToolStubViewModel tool)
    {
        if (tool.CommandId == ShortcutCatalog.ToolPushPull)
        {
            _session.Tools.Activate(new PushPullTool());
        }
        else if (!TryActivateModuleTool(tool.CommandId))
        {
            _session.Tools.Deactivate();
        }

        ActiveTool = tool;
        StatusText = string.Format(Strings.ToolStubStatus, tool.Name);
    }

    private bool TryActivateModuleTool(string commandId)
    {
        if (RegisterDrawingTools.TryActivate(_session.Tools, commandId))
        {
            return true;
        }

        if (RegisterEditingTools.Create(commandId) is { } editingTool)
        {
            _session.Tools.Activate(editingTool);
            return true;
        }

        foreach (DimensionToolDescriptor descriptor in RegisterDimensionTools.CreateDescriptors())
        {
            if (descriptor.Id == commandId)
            {
                _session.Tools.Activate(descriptor.Create());
                return true;
            }
        }

        if (SmetaNA.EditorUI.Tools.M6.RegisterM6Tools.TryActivate(_session.Tools, commandId))
        {
            return true;
        }

        return false;
    }

    private void OnHistoryChanged()
    {
        HistoryEntries.Clear();
        IReadOnlyList<UndoHistoryEntry> entries = _session.History.Entries;
        int applied = _session.History.EntriesAppliedCount;
        for (int i = 0; i < entries.Count; i++)
        {
            HistoryEntries.Add(new HistoryEntryViewModel(entries[i].Description, Strings.HistoryCurrent, i == applied - 1));
        }

        OnPropertyChanged(nameof(IsHistoryEmpty));
        OnPropertyChanged(nameof(UndoHint));
        OnPropertyChanged(nameof(RedoHint));
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
    }

    private void OnCultureChanged()
    {
        OnHistoryChanged();
        RefreshToolTips();
        OnPropertyChanged(nameof(ActiveToolName));
        OnPropertyChanged(nameof(ActiveToolGesture));
        OnPropertyChanged(nameof(ActiveToolInputName));
        OnPropertyChanged(nameof(VcbPrompt));
        OnPropertyChanged(nameof(SceneUnitName));
        OnPropertyChanged(nameof(ThemeToggleLabel));
        OnPropertyChanged(nameof(UndoHint));
        OnPropertyChanged(nameof(RedoHint));
        StatusText = string.Format(
            Strings.LanguageSwitched,
            _localization.Get(
                _localization.Culture == EditorCulture.Russian
                    ? LocalizationKeys.LanguageRussian
                    : LocalizationKeys.LanguageEnglish));
    }

    private void OnThemeChanged()
    {
        OnPropertyChanged(nameof(ThemeToggleLabel));
        StatusText = string.Format(
            Strings.ThemeSwitched,
            _theme.Mode == ThemeMode.Dark ? Strings.ThemeDark : Strings.ThemeLight);
    }
}
