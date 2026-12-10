using SmetaNA.Core.Inference;
using SmetaNA.Core.Model;
using SmetaNA.EditorUI.Localization;
using SmetaNA.EditorUI.Settings;
using SmetaNA.EditorUI.ViewModels;
using Xunit;

namespace SmetaNA.EditorUI.Tests;

/// <summary>
/// W4: настройки привязок вкладки (скрытая геометрия, сетка, подписи) и их
/// сохранение в каталог настроек приложения.
/// </summary>
public sealed class InferenceSettingsUiTests
{
    private static ProjectTabViewModel CreateViewModel(Scene? scene = null) =>
        new(new LocalizationService(), scene ?? new Scene(), 1);

    [Fact]
    public void Defaults_MatchSpec()
    {
        ProjectTabViewModel viewModel = CreateViewModel();

        Assert.False(viewModel.ShowHiddenGeometry);
        Assert.False(viewModel.GridSnapping);
        Assert.True(viewModel.ShowSnapLabels);
        Assert.False(viewModel.IsHiddenGeometryPreview);
    }

    [Fact]
    public void Toggles_PushSettingsIntoContext_AndNotify()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        int changes = 0;
        viewModel.InferenceSettingsChanged += () => changes++;

        viewModel.ShowHiddenGeometry = true;
        viewModel.GridSnapping = true;
        viewModel.ShowSnapLabels = false;

        Assert.Equal(3, changes);
        Assert.True(viewModel.Tools.Context.Inference.ShowHiddenGeometry);
        Assert.True(viewModel.Tools.Context.Inference.GridEnabled);
        Assert.False(viewModel.Tools.Context.Inference.ShowLabels);
        Assert.True(viewModel.Tools.Context.IncludeHiddenGeometry);
    }

    [Fact]
    public void ApplyInferenceSettings_SetsFieldsAndContext()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        var settings = new InferenceSettings
        {
            ShowHiddenGeometry = true,
            GridEnabled = true,
            GridStep = 25,
            ShowLabels = false,
            TolerancePx = 14,
        };

        viewModel.ApplyInferenceSettings(settings);

        Assert.True(viewModel.ShowHiddenGeometry);
        Assert.True(viewModel.GridSnapping);
        Assert.False(viewModel.ShowSnapLabels);
        Assert.Equal(25, viewModel.InferenceSettings.GridStep);
        Assert.Equal(14, viewModel.Tools.Context.Inference.TolerancePx);
        Assert.True(viewModel.Tools.Context.Inference.GridEnabled);
    }

    [Fact]
    public void Store_RoundTripsSettings()
    {
        string directory = Path.Combine(Path.GetTempPath(), "smetana-inference-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, InferenceSettingsStore.FileName);
        try
        {
            var store = new InferenceSettingsStore(path);
            var settings = new InferenceSettings
            {
                GridEnabled = true,
                GridStep = 5,
                LengthSnappingEnabled = true,
                LengthPrecision = 0.05,
                ShowHiddenGeometry = true,
                ShowLabels = false,
                TolerancePx = 11,
                Categories = SnapFilter.Endpoints | SnapFilter.Midpoints,
            };

            store.Save(settings);
            InferenceSettings loaded = store.Load();

            Assert.Equal(settings, loaded);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Store_MissingOrBrokenFile_ReturnsDefaults()
    {
        string directory = Path.Combine(Path.GetTempPath(), "smetana-inference-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, InferenceSettingsStore.FileName);
        try
        {
            var store = new InferenceSettingsStore(path);
            Assert.Equal(InferenceSettings.Default, store.Load());

            Directory.CreateDirectory(directory);
            File.WriteAllText(path, "{ это не json");
            Assert.Equal(InferenceSettings.Default, store.Load());

            File.WriteAllText(path, "{\"version\": 99, \"tolerancePx\": 5}");
            Assert.Equal(InferenceSettings.Default, store.Load());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Store_RoundTripsNewFields()
    {
        string directory = Path.Combine(Path.GetTempPath(), "smetana-inference-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, InferenceSettingsStore.FileName);
        try
        {
            var store = new InferenceSettingsStore(path);
            var settings = new InferenceSettings
            {
                AngleSnappingEnabled = true,
                AnglePrecisionDeg = 5,
                GridPlaneEnabled = true,
                HysteresisMs = 200,
                DwellPriorityMs = 400,
            };

            store.Save(settings);
            InferenceSettings loaded = store.Load();

            Assert.Equal(settings, loaded);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Store_LoadsOldV1File_WithDefaultsForNewFields()
    {
        string directory = Path.Combine(Path.GetTempPath(), "smetana-inference-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, InferenceSettingsStore.FileName);
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, "{\"version\":1,\"tolerancePx\":10,\"gridStep\":5}");

            var store = new InferenceSettingsStore(path);
            InferenceSettings loaded = store.Load();

            Assert.Equal(10, loaded.TolerancePx);
            Assert.Equal(5, loaded.GridStep);
            Assert.False(loaded.AngleSnappingEnabled);
            Assert.False(loaded.GridPlaneEnabled);
            Assert.Equal(InferenceSettings.DefaultAnglePrecisionDeg, loaded.AnglePrecisionDeg);
            Assert.Equal(InferenceSettings.DefaultHysteresisMs, loaded.HysteresisMs);
            Assert.Equal(InferenceSettings.DefaultDwellPriorityMs, loaded.DwellPriorityMs);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void NewSettings_ToggleIntoContext()
    {
        ProjectTabViewModel viewModel = CreateViewModel();

        viewModel.AngleSnapping = true;
        viewModel.GridPlaneEnabled = true;
        viewModel.HysteresisMs = 200;
        viewModel.DwellPriorityMs = 400;

        Assert.True(viewModel.Tools.Context.Inference.AngleSnappingEnabled);
        Assert.True(viewModel.Tools.Context.Inference.GridPlaneEnabled);
        Assert.Equal(200, viewModel.Tools.Context.Inference.HysteresisMs);
        Assert.Equal(400, viewModel.Tools.Context.Inference.DwellPriorityMs);
    }

    [Fact]
    public void ApplyInferenceSettings_RestoresNewFields()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        var settings = new InferenceSettings
        {
            AngleSnappingEnabled = true,
            AnglePrecisionDeg = 3,
            GridPlaneEnabled = true,
            HysteresisMs = 250,
            DwellPriorityMs = 500,
        };

        viewModel.ApplyInferenceSettings(settings);

        Assert.True(viewModel.AngleSnapping);
        Assert.Equal(3, viewModel.AnglePrecisionDeg);
        Assert.True(viewModel.GridPlaneEnabled);
        Assert.Equal(250, viewModel.HysteresisMs);
        Assert.Equal(500, viewModel.DwellPriorityMs);
    }

    [Fact]
    public void Normalize_ClampsTimeFieldsToSpecRanges()
    {
        var settings = new InferenceSettings { HysteresisMs = 999, DwellPriorityMs = -5 };
        InferenceSettings normalized = settings.Normalize();

        Assert.Equal(300, normalized.HysteresisMs);
        Assert.Equal(InferenceSettings.DefaultDwellPriorityMs, normalized.DwellPriorityMs);
    }

    [Fact]
    public void LengthSnapping_TogglesIntoSettings()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        Assert.False(viewModel.LengthSnapping);

        viewModel.LengthSnapping = true;

        Assert.True(viewModel.InferenceSettings.LengthSnappingEnabled);
        Assert.True(viewModel.Tools.Context.Inference.LengthSnappingEnabled);
    }

    [Fact]
    public void GridStep_CyclesThroughPresets_AndLabelShowsValue()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        Assert.Equal(InferenceSettings.DefaultGridStep, viewModel.GridStep);
        Assert.Contains("10", viewModel.GridStepMenuLabel);

        viewModel.CycleGridStepCommand.Execute(null);
        Assert.Equal(100, viewModel.GridStep);
        Assert.Equal(100, viewModel.Tools.Context.Inference.GridStep);

        viewModel.CycleGridStepCommand.Execute(null);
        Assert.Equal(0.1, viewModel.GridStep);

        viewModel.SetGridStep(1);
        Assert.Equal(1, viewModel.InferenceSettings.GridStep);
        Assert.Equal([0.1, 1, 10, 100], ProjectTabViewModel.GridStepPresets);
    }

    [Fact]
    public void Tolerance_CyclesThroughPresets_AndPushesIntoContext()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        Assert.Equal(SnapRequest.DefaultTolerancePx, viewModel.Tolerance);

        viewModel.CycleToleranceCommand.Execute(null);
        Assert.Equal(12, viewModel.Tolerance);
        Assert.Equal(12, viewModel.Tools.Context.Inference.TolerancePx);

        viewModel.CycleToleranceCommand.Execute(null);
        Assert.Equal(6, viewModel.Tolerance);
        Assert.Contains("6", viewModel.ToleranceMenuLabel);
    }

    [Fact]
    public void Categories_CycleThroughPresets_AndPushFilters()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        Assert.Equal(SnapFilter.All, viewModel.Tools.Context.Inference.Categories);

        viewModel.CycleCategoriesCommand.Execute(null);
        Assert.Equal(
            SnapFilter.Points | SnapFilter.Axes,
            viewModel.Tools.Context.Inference.Categories);

        viewModel.CycleCategoriesCommand.Execute(null);
        Assert.Equal(
            SnapFilter.All & ~(SnapFilter.Axes | SnapFilter.InstanceAxes),
            viewModel.Tools.Context.Inference.Categories);
        Assert.Contains("ос", viewModel.CategoriesMenuLabel);

        viewModel.CycleCategoriesCommand.Execute(null);
        Assert.False(viewModel.Tools.Context.Inference.Categories.HasFlag(SnapFilter.Axes));
        Assert.True(viewModel.Tools.Context.Inference.Categories.HasFlag(SnapFilter.Endpoints));

        viewModel.CycleCategoriesCommand.Execute(null);
        Assert.Equal(SnapFilter.All, viewModel.Tools.Context.Inference.Categories);
    }

    [Fact]
    public void ApplyInferenceSettings_RestoresToleranceAndCategoriesPreset()
    {
        ProjectTabViewModel viewModel = CreateViewModel();
        var settings = new InferenceSettings
        {
            TolerancePx = 12,
            Categories = SnapFilter.All & ~(SnapFilter.Axes | SnapFilter.InstanceAxes),
        };

        viewModel.ApplyInferenceSettings(settings);

        Assert.Equal(12, viewModel.Tolerance);
        Assert.Equal(settings.Categories, viewModel.Tools.Context.Inference.Categories);
        // Подпись показывает пресет, совпадающий с набором.
        Assert.Contains("ос", viewModel.CategoriesMenuLabel);
    }

    [Fact]
    public void MainWindow_AppliesStoredSettingsToNewProject()
    {
        string directory = Path.Combine(Path.GetTempPath(), "smetana-inference-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, InferenceSettingsStore.FileName);
        try
        {
            var store = new InferenceSettingsStore(path);
            store.Save(new InferenceSettings { GridEnabled = true, GridStep = 50, ShowHiddenGeometry = true });

            var viewModel = new MainWindowViewModel(
                new LocalizationService(),
                new SmetaNA.EditorUI.Themes.ThemeService(),
                new SmetaNA.EditorUI.Sessions.EditorSession(),
                store);
            viewModel.NewProjectCommand.Execute(null);

            ProjectTabViewModel project = Assert.IsType<ProjectTabViewModel>(viewModel.SelectedProject);
            Assert.True(project.GridSnapping);
            Assert.True(project.ShowHiddenGeometry);
            Assert.Equal(50, project.Tools.Context.Inference.GridStep);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void LocaleKeys_ForW4Toggles_AreTranslated()
    {
        var localization = new LocalizationService();

        foreach (string key in new[]
        {
            LocalizationKeys.ViewShowHiddenGeometry,
            LocalizationKeys.ViewGridSnapping,
            LocalizationKeys.ViewSnapLabels,
            LocalizationKeys.SnapHiddenGeometryOn,
        })
        {
            Assert.False(string.IsNullOrWhiteSpace(localization.Get(key, EditorCulture.Russian)));
            Assert.False(string.IsNullOrWhiteSpace(localization.Get(key, EditorCulture.English)));
        }
    }
}
