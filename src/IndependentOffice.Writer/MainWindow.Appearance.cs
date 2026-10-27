using System;
using System.Windows;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private bool appearanceReady;
    private bool applyingAppearance;
    internal bool IsDarkTheme { get; private set; }

    private void InitializeAppearance()
    {
        ApplyAppearance(AppearancePreference.ReadDark(AppearancePreference.DefaultPath));
        appearanceReady = true;
    }
    internal void ApplyAppearance(bool dark)
    {
        applyingAppearance = true;
        try
        {
            var dictionary = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/IndependentOffice.Writer;component/Themes/{(dark ? "Dark" : "Light")}.xaml")
            };
            Resources.MergedDictionaries[0] = dictionary;
            IsDarkTheme = dark;
            ThemeSlider.Value = dark ? 1 : 0;
            ThemeSlider.ToolTip = $"{(dark ? "黑暗" : "光亮")}模式 · 点击或拖动切换";
        }
        finally { applyingAppearance = false; }
    }
    private void ThemeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!appearanceReady || applyingAppearance) return;
        ApplyAppearance(e.NewValue >= 0.5);
        if (!AppearancePreference.Save(AppearancePreference.DefaultPath, IsDarkTheme))
            ThemeSlider.ToolTip = "已切换外观；偏好未能保存，本次仍可正常使用";
    }
}
