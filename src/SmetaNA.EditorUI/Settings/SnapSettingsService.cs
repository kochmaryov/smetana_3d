using Avalonia.Controls;
using SmetaNA.Core.Inference;
using SmetaNA.EditorUI.Localization;

namespace SmetaNA.EditorUI.Settings;

/// <summary>
/// Точка входа диалога «Привязки» (волна 1, шаг 2): открывает модальное окно и
/// отдаёт применённые настройки в callback — по образцу
/// <c>ToolLayout.ToolLayoutService.OpenDialogAsync</c>. Сохранение и применение
/// к вкладкам остаются на стороне <c>MainWindowViewModel</c>.
/// </summary>
public sealed class SnapSettingsService
{
    private readonly ILocalizationService _localization;

    public SnapSettingsService(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
    }

    /// <summary>
    /// Открыть модальный диалог «Привязки». <c>true</c> — пользователь применил
    /// настройки; <paramref name="apply"/> вызван с результатом.
    /// </summary>
    public async Task<bool> OpenDialogAsync(
        Window owner,
        InferenceSettings settings,
        Action<InferenceSettings> apply)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(apply);

        SnapSettingsViewModel viewModel = new(_localization, settings);
        SnapSettingsDialogWindow window = new(viewModel);
        bool applied = await window.ShowDialog<bool>(owner);
        if (applied)
        {
            apply(viewModel.BuildSettings());
        }

        return applied;
    }
}
