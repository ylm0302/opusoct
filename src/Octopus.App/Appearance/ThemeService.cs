using Avalonia;
using Avalonia.Media;
using Octopus.Core.Settings;
using Octopus.Storage;
using TKCode.Arc;

namespace Octopus.App.Appearance;

/// <summary>Keeps Arc's theme, layout style (density) and settings.json in step: applies saved choices at start-up and saves every change.</summary>
public sealed class ThemeService(ISettingsStore settings) : IDisposable
{
    private static UiDensityMetrics s_appliedMetrics = UiDensityMetrics.Compact;

    private EventHandler<ArcThemeChangedEventArgs>? _tracker;

    /// <summary>The layout style currently applied to the application (<see cref="UiDensityMetrics.Compact"/> by default).</summary>
    public static UiDensityMetrics CurrentMetrics => s_appliedMetrics;

    /// <summary>The current layout style key (<c>compact</c> or <c>comfortable</c>).</summary>
    public string Density => UiDensityMetrics.Normalize(settings.Current.Appearance.Density);

    /// <summary>The interface's base font size in px (12-18); 0 keeps the layout style's own.</summary>
    public double InterfaceFontSize => UiDensityMetrics.NormalizeInterfaceFont(settings.Current.Appearance.InterfaceFontSize);

    /// <summary>The base font size of code in chats and diff views in px (10-16).</summary>
    public double CodeFontSize => UiDensityMetrics.NormalizeCodeFont(settings.Current.Appearance.CodeFontSize);

    /// <summary>macOS-native text smoothing (subpixel antialiasing); true by default.</summary>
    public bool FontSmoothing => settings.Current.Appearance.FontSmoothing;

    /// <summary>Metrics for the current layout style and interface font size.</summary>
    public UiDensityMetrics Metrics => UiDensityMetrics.For(settings.Current.Appearance.Density, InterfaceFontSize);

    /// <summary>Raised on the UI thread after the layout style changes.</summary>
    public event EventHandler<UiDensityMetrics>? DensityChanged;

    /// <summary>The theme of the first frame (passed to <c>WithTheme</c>).</summary>
    public void ApplyStartupTheme(ArcThemeBuilder theme)
    {
        var appearance = settings.Current.Appearance;
        var metrics = UiDensityMetrics.For(appearance.Density, appearance.InterfaceFontSize);
        s_appliedMetrics = metrics;
        ConfigureWorkspace(theme, metrics);
        theme.Appearance(Parse(appearance.Theme));
        if (appearance.Accent is not null && Color.TryParse(appearance.Accent, out var seed))
        {
            theme.Accent(seed);
        }
        else
        {
            theme.Accent(ArcAccentPreset.Neutral);
        }
    }

    /// <summary>
    /// Compact corners, density-appropriate Arc tokens, and a dock layout that starts at the window's top edge: no padding
    /// around it, a thin gap between groups, and tab strips as tall as the top row (design 03 section 1.1).
    /// </summary>
    public static void ConfigureWorkspace(ArcThemeBuilder theme, UiDensityMetrics? metrics = null) =>
        (metrics ?? UiDensityMetrics.Compact).ApplyToArc(theme);

    /// <summary>Writes the current layout style's dynamic resources into <see cref="Application.Current"/>.</summary>
    public void ApplyDensityResources()
    {
        var metrics = Metrics;
        s_appliedMetrics = metrics;
        if (Application.Current is { } app)
        {
            metrics.WriteResources(app.Resources);
        }
    }

    /// <summary>Switches the interface layout style (<c>compact</c> or <c>comfortable</c>), applies it live and persists it.</summary>
    public void SetDensity(string? density)
    {
        var normalized = UiDensityMetrics.Normalize(density);
        var metrics = UiDensityMetrics.For(normalized, InterfaceFontSize);
        var savedChanged = !string.Equals(settings.Current.Appearance.Density, normalized, StringComparison.Ordinal);
        if (savedChanged)
        {
            settings.Update(s => s.Appearance.Density = normalized);
        }
        var appliedChanged = s_appliedMetrics.Key != metrics.Key;
        s_appliedMetrics = metrics;
        if (Application.Current is { } app)
        {
            metrics.WriteResources(app.Resources);
        }
        if (appliedChanged || savedChanged)
        {
            ArcTheme.Apply(t => ConfigureWorkspace(t, metrics));
            DensityChanged?.Invoke(this, metrics);
        }
    }

    /// <summary>Sets the interface's base font size in px, applies it live and persists it. Same path as the layout style.</summary>
    public void SetInterfaceFontSize(double? size)
    {
        var normalized = UiDensityMetrics.NormalizeInterfaceFont(size);
        var metrics = UiDensityMetrics.For(settings.Current.Appearance.Density, normalized);
        var savedChanged = Math.Abs(settings.Current.Appearance.InterfaceFontSize - normalized) > 0.01;
        if (savedChanged)
        {
            settings.Update(s => s.Appearance.InterfaceFontSize = normalized);
        }
        var appliedChanged = s_appliedMetrics.Key != metrics.Key;
        s_appliedMetrics = metrics;
        if (Application.Current is { } app)
        {
            metrics.WriteResources(app.Resources);
        }
        if (appliedChanged || savedChanged)
        {
            ArcTheme.Apply(t => ConfigureWorkspace(t, metrics));
            DensityChanged?.Invoke(this, metrics);
        }
    }

    /// <summary>Sets the code font size in px: one resource, no theme rebuild.</summary>
    public void SetCodeFontSize(double? size)
    {
        var normalized = UiDensityMetrics.NormalizeCodeFont(size);
        if (Math.Abs(settings.Current.Appearance.CodeFontSize - normalized) > 0.01)
        {
            settings.Update(s => s.Appearance.CodeFontSize = normalized);
        }
        if (Application.Current is { } app)
        {
            app.Resources["OctopusCodeFontSize"] = normalized;
        }
    }

    /// <summary>macOS-native text smoothing on or off: subpixel antialiasing against plain grayscale.</summary>
    public void SetFontSmoothing(bool enabled)
    {
        if (settings.Current.Appearance.FontSmoothing == enabled)
        {
            return;
        }
        settings.Update(s => s.Appearance.FontSmoothing = enabled);
        ApplyTextRendering();
    }

    private void ApplyTextRendering()
    {
        var mode = FontSmoothing
            ? Avalonia.Media.TextRenderingMode.SubpixelAntialias
            : Avalonia.Media.TextRenderingMode.Antialias;
        if (Application.Current is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var window in desktop.Windows)
            {
                Avalonia.Media.TextOptions.SetTextRenderingMode(window, mode);
            }
        }
    }

    /// <summary>Saves the appearance and accent whenever the theme changes, and ensures density resources match settings. Safe to call twice.</summary>
    public void Track()
    {
        var metrics = Metrics;
        var needsArcSync = s_appliedMetrics.Key != metrics.Key;
        s_appliedMetrics = metrics;
        if (Application.Current is { } app)
        {
            metrics.WriteResources(app.Resources);
        }
        if (needsArcSync)
        {
            ArcTheme.Apply(t => ConfigureWorkspace(t, metrics));
        }
        ApplyTextRendering();

        if (_tracker is not null)
        {
            return;
        }
        _tracker = (_, e) =>
        {
            var theme = Format(e.NewState.Appearance);
            var accent = e.NewState.Accent?.ToString();
            var current = settings.Current.Appearance;
            if (current.Theme == theme && current.Accent == accent)
            {
                return;
            }
            settings.Update(s =>
            {
                s.Appearance.Theme = theme;
                s.Appearance.Accent = accent;
            });
        };
        ArcTheme.Manager.StateChanged += _tracker;
    }

    /// <summary>Stops saving (the container that owns this service is gone).</summary>
    public void Dispose()
    {
        if (_tracker is not null)
        {
            ArcTheme.Manager.StateChanged -= _tracker;
            _tracker = null;
        }
    }

    public static ArcAppearance Parse(string? theme) => theme switch
    {
        "light" => ArcAppearance.Light,
        "dark" => ArcAppearance.Dark,
        _ => ArcAppearance.System
    };

    public static string Format(ArcAppearance appearance) => appearance switch
    {
        ArcAppearance.Light => "light",
        ArcAppearance.Dark => "dark",
        _ => "system"
    };
}
