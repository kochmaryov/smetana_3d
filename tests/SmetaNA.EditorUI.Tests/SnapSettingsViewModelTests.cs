using SmetaNA.Core.Inference;
using SmetaNA.EditorUI.Localization;
using SmetaNA.EditorUI.Settings;
using Xunit;

namespace SmetaNA.EditorUI.Tests;

/// <summary>Диалог «Привязки» (волна 1, шаг 2): рабочая копия, сброс и сборка настроек.</summary>
public sealed class SnapSettingsViewModelTests
{
    [Fact]
    public void BuildSettings_RoundTripsInput()
    {
        var settings = new InferenceSettings
        {
            TolerancePx = 12,
            LengthSnappingEnabled = true,
            LengthPrecision = 0.5,
            AngleSnappingEnabled = true,
            AnglePrecisionDeg = 5,
            GridEnabled = true,
            GridStep = 10,
            GridPlaneEnabled = true,
            ShowLabels = false,
            HysteresisMs = 200,
            DwellPriorityMs = 400,
            ShowHiddenGeometry = true,
            Categories = SnapFilter.All & ~(SnapFilter.Axes | SnapFilter.InstanceAxes),
        };
        var viewModel = new SnapSettingsViewModel(new LocalizationService(), settings);

        InferenceSettings built = viewModel.BuildSettings();

        Assert.Equal(settings, built);
    }

    [Fact]
    public void Reset_RestoresDefaults()
    {
        var settings = new InferenceSettings { AngleSnappingEnabled = true, HysteresisMs = 250 };
        var viewModel = new SnapSettingsViewModel(new LocalizationService(), settings);

        viewModel.Reset();

        Assert.Equal(InferenceSettings.Default, viewModel.BuildSettings());
    }

    [Fact]
    public void EditingAField_IsReflectedInBuildSettings()
    {
        var viewModel = new SnapSettingsViewModel(new LocalizationService(), InferenceSettings.Default);

        viewModel.AngleSnappingEnabled = true;
        viewModel.HysteresisMs = 123;

        Assert.True(viewModel.BuildSettings().AngleSnappingEnabled);
        Assert.Equal(123, viewModel.BuildSettings().HysteresisMs);
    }
}
