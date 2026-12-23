using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SearchWin.Models;

namespace SearchWin;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action<AppSettings> _onSettingsChanged;
    private readonly Action<bool>? _onForceDarkToggled;
    private bool _isInitializing = true;
    private bool _isClosingAnimated;

    public SettingsWindow(
        Window owner,
        Rect targetBoundsInDips,
        AppSettings settings,
        string? activeHost,
        bool isCurrentHostForcedDark,
        Action<AppSettings> onSettingsChanged,
        Action<bool>? onForceDarkToggled)
    {
        InitializeComponent();

        Owner = owner;
        UpdateBounds(targetBoundsInDips);

        _settings = settings;
        _onSettingsChanged = onSettingsChanged;
        _onForceDarkToggled = onForceDarkToggled;

        bool isRight = string.Equals(settings.SidebarPosition, "Right", StringComparison.OrdinalIgnoreCase);
        RadioSidebarRight.IsChecked = isRight;
        RadioSidebarLeft.IsChecked = !isRight;

        bool isEdge = string.Equals(settings.WebViewStyle, "EdgeToEdge", StringComparison.OrdinalIgnoreCase);
        RadioWebEdge.IsChecked = isEdge;
        RadioWebCard.IsChecked = !isEdge;

        CheckEdgeToEdgeMaximized.IsChecked = settings.EdgeToEdgeWhenMaximized;
        CheckDisableAnimations.IsChecked = settings.DisableAnimations;
        SelectByTag(ComboProfile, settings.ProfileName);
        LoadTimes();
        SelectByTag(ComboStartupBehavior, settings.StartupBehavior);
        SelectByTag(ComboTabIcons, settings.TabIconMode);
        SelectByTag(ComboTabDensity, settings.TabDensity);
        SelectByTag(ComboSearchEngine, settings.SearchEngine);
        SelectByTag(ComboLinkOpen, settings.OpenLinksInBackground ? "Background" : "Foreground");

        if (string.IsNullOrWhiteSpace(activeHost))
        {
            CheckForceDarkCurrentHost.IsEnabled = false;
            ForceDarkTitleText.Text = "Forzar modo oscuro";
            ForceDarkSubtitleText.Text = "Abre un sitio web para activar el modo oscuro forzado (Ctrl+Shift+D)";
        }
        else
        {
            CheckForceDarkCurrentHost.IsChecked = isCurrentHostForcedDark;
            ForceDarkTitleText.Text = $"Forzar modo oscuro en {activeHost}";
            ForceDarkSubtitleText.Text = "Oscurece sitios claros sin invertir fotos ni videos (Ctrl+Shift+D)";
        }

        _isInitializing = false;
    }

    public void UpdateBounds(Rect boundsInDips)
    {
        Left = boundsInDips.Left;
        Top = boundsInDips.Top;
        Width = Math.Max(740, boundsInDips.Width);
        Height = Math.Max(520, boundsInDips.Height);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_settings.DisableAnimations)
        {
            BackdropGrid.Opacity = 1;
            SettingsCard.Opacity = 1;
            CardScaleTransform.ScaleX = 1.0;
            CardScaleTransform.ScaleY = 1.0;
            CardTranslateTransform.Y = 0;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(210));

        BackdropGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        SettingsCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        CardScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1.0, duration) { EasingFunction = ease });
        CardScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1.0, duration) { EasingFunction = ease });
        CardTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, duration) { EasingFunction = ease });
    }

    private void CloseWithAnimation()
    {
        if (_isClosingAnimated) return;
        _isClosingAnimated = true;

        if (_settings.DisableAnimations)
        {
            Close();
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var duration = new Duration(TimeSpan.FromMilliseconds(150));

        var fadeBackdrop = new DoubleAnimation(BackdropGrid.Opacity, 0, duration) { EasingFunction = ease };
        fadeBackdrop.Completed += (_, _) => Close();

        BackdropGrid.BeginAnimation(OpacityProperty, fadeBackdrop);
        SettingsCard.BeginAnimation(OpacityProperty, new DoubleAnimation(SettingsCard.Opacity, 0, duration) { EasingFunction = ease });
        CardScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.95, duration) { EasingFunction = ease });
        CardScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.95, duration) { EasingFunction = ease });
        CardTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 10, duration) { EasingFunction = ease });
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private static string GetSelectedTag(ComboBox combo, string fallback)
        => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

    private void SidebarPosition_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.SidebarPosition = RadioSidebarRight.IsChecked == true ? "Right" : "Left";
        _onSettingsChanged(_settings);
    }

    private void WebStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.WebViewStyle = RadioWebEdge.IsChecked == true ? "EdgeToEdge" : "RoundedCard";
        _onSettingsChanged(_settings);
    }

    private void Profile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.PerformanceProfile = GetSelectedTag(ComboProfile, "Equilibrado");
        LoadTimes();
        _onSettingsChanged(_settings);
    }

    private void LoadTimes()
    {
        var preset = _settings.Preset;
        MinimizeTime.Text = preset.MinimizeSeconds.ToString();
        SuspendTime.Text = preset.SuspendSeconds.ToString();
        ReleaseTime.Text = preset.ReleaseMinutes.ToString();
        SyncTime.Text = preset.SyncMinutes.ToString();
        TimesFeedback.Text = "Guarda los tiempos antes de cambiar de perfil.";
    }

    private void SaveTimes_Click(object sender, RoutedEventArgs e)
    {
        static int Read(TextBox field) => int.TryParse(field.Text, out int number) ? number : 0;
        var preset = new PerformancePreset(Read(MinimizeTime), Read(SuspendTime), Read(ReleaseTime), Read(SyncTime));
        if (!preset.Valid)
        {
            TimesFeedback.Text = "Usa 1–3600 s, 5–86400 s, 1–1440 min y 1–60 min. La liberación debe ser posterior a la suspensión.";
            return;
        }
        _settings.Preset = preset;
        _onSettingsChanged(_settings);
        TimesFeedback.Text = "Tiempos guardados para " + _settings.ProfileName + ".";
    }

    private void ResetTimes_Click(object sender, RoutedEventArgs e)
    {
        _settings.Preset = PerformancePreset.Default(_settings.ProfileName);
        LoadTimes();
        _onSettingsChanged(_settings);
        TimesFeedback.Text = "Valores predeterminados restaurados.";
    }

    private void SettingControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;

        _settings.EdgeToEdgeWhenMaximized = CheckEdgeToEdgeMaximized.IsChecked == true;
        _settings.DisableAnimations = CheckDisableAnimations.IsChecked == true;
        _settings.StartupBehavior = GetSelectedTag(ComboStartupBehavior, "ContinueSession");
        _settings.TabIconMode = GetSelectedTag(ComboTabIcons, "Letters");
        _settings.TabDensity = GetSelectedTag(ComboTabDensity, "Compact");
        _settings.SearchEngine = GetSelectedTag(ComboSearchEngine, "DuckDuckGo");
        _settings.OpenLinksInBackground = GetSelectedTag(ComboLinkOpen, "Foreground") == "Background";

        _onSettingsChanged(_settings);
    }

    private void ForceDarkCurrentHost_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _onForceDarkToggled?.Invoke(CheckForceDarkCurrentHost.IsChecked == true);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseWithAnimation();
        }
    }

    private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseWithAnimation();

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseWithAnimation();
}
