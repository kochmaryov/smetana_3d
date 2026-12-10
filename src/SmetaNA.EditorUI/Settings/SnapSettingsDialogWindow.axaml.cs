using Avalonia.Controls;
using SmetaNA.Core.Inference;

namespace SmetaNA.EditorUI.Settings;

/// <summary>
/// Модальный диалог «Привязки» (§6.6). Логика — <see cref="SnapSettingsViewModel"/>;
/// в code-behind — только связка окна с view-моделью и закрытие по команде.
/// </summary>
public partial class SnapSettingsDialogWindow : Window
{
    public SnapSettingsDialogWindow()
        : this(new SnapSettingsViewModel(
            EditorServices.Localization,
            InferenceSettings.Default))
    {
    }

    public SnapSettingsDialogWindow(SnapSettingsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += ok => Close(ok);
    }

    internal SnapSettingsViewModel ViewModel { get; }
}
