using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace LightStart;

/// <summary>Thème de newback : mode clair/sombre (auto = Windows), rouge newback.</summary>
internal static class Theme
{
    public static bool IsLight()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    public static bool TaskbarCentered()
    {
        if (Environment.OSVersion.Version.Build < 22000) return false;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return k?.GetValue("TaskbarAl") is not int v || v != 0; // absent = centré (défaut Win 11)
        }
        catch { return true; }
    }

    /// <summary>Le rouge de newback, seule couleur de l'appli.</summary>
    public static Color Accent() => Color.FromRgb(0xE5, 0x2B, 0x3A);

    /// <summary>Clair ou sombre selon le réglage (« Auto » : comme Windows).</summary>
    public static bool StyleIsLight => App.Settings.ThemeMode switch
    {
        "Clair" => true,
        "Sombre" => false,
        _ => IsLight(),
    };

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <param name="glass">Effet verre actif (fond flouté) ou fond uni.</param>
    /// <param name="mode">"Forte" ou "Moyenne" : quantité de transparence du verre.</param>
    public static void Apply(bool light, bool glass, string mode)
    {
        var r = Application.Current.Resources;

        void C(string key, Color c)
        {
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            r[key] = brush;
        }

        void B(string key, string hex) => C(key, (Color)ColorConverter.ConvertFromString(hex));

        bool strong = mode == "Forte";
        var accent = Accent();
        byte bar = (byte)Math.Round(App.Settings.BarOpacity * 2.55);
        C("BarTint", light ? Color.FromArgb(bar, 0xF2, 0xF2, 0xF5) : Color.FromArgb(bar, 0x14, 0x14, 0x18));
        C("SolidBg", light ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x1F, 0x1F, 0x22));
        if (light)
        {
            C("Bg", glass ? Color.FromArgb(strong ? (byte)0x66 : (byte)0x99, 0xF7, 0xF7, 0xFA) : Color.FromRgb(0xF3, 0xF3, 0xF3));
            B("Edge", "#99FFFFFF");
            B("Sheen", "#40FFFFFF");
            B("FooterBg", glass ? "#1AFFFFFF" : "#FFEBEBEB");
            B("Fg", "#FF151515");
            B("SubFg", "#FF555555");
            B("Hover", "#66FFFFFF");
            B("Pressed", "#40FFFFFF");
            B("Selected", "#80FFFFFF");
            B("Card", "#40FFFFFF");
            B("Line", "#1A000000");
            B("SearchBg", "#80FFFFFF");
            B("SearchBorder", "#B3FFFFFF");
            C("MenuBg", Color.FromRgb(0xF9, 0xF9, 0xF9));
            B("Thumb", "#40000000");
        }
        else
        {
            C("Bg", glass ? Color.FromArgb(strong ? (byte)0x55 : (byte)0x8C, 0x12, 0x12, 0x18) : Color.FromRgb(0x1F, 0x1F, 0x22));
            B("Edge", "#2EFFFFFF");
            B("Sheen", "#14FFFFFF");
            B("FooterBg", glass ? "#26000000" : "#FF19191C");
            B("Fg", "#FFFFFFFF");
            B("SubFg", "#FFB4B4BC");
            B("Hover", "#1AFFFFFF");
            B("Pressed", "#0DFFFFFF");
            B("Selected", "#24FFFFFF");
            B("Card", "#10FFFFFF");
            B("Line", "#1AFFFFFF");
            B("SearchBg", "#14FFFFFF");
            B("SearchBorder", "#24FFFFFF");
            C("MenuBg", Color.FromRgb(0x2A, 0x2A, 0x2E));
            B("Thumb", "#55FFFFFF");
        }

        // Verre des cartes : éclairé par le haut, avec un liseré qui accroche la lumière
        void G(string key, string top, string bottom)
        {
            var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90);
            brush.Freeze();
            r[key] = brush;
        }
        G("GlassCardBg", light ? "#8CFFFFFF" : "#21FFFFFF", light ? "#59FFFFFF" : "#0FFFFFFF");
        G("GlassCardEdge", light ? "#E6FFFFFF" : "#47FFFFFF", light ? "#40FFFFFF" : "#0FFFFFFF");
        G("GlassPanelEdge", light ? "#F2FFFFFF" : "#66FFFFFF", light ? "#66FFFFFF" : "#1FFFFFFF");
        G("BarSheen", light ? "#66FFFFFF" : "#1FFFFFFF", "#00FFFFFF");
        B("SliderTrack", light ? "#1F000000" : "#24FFFFFF");
        B("SliderFill", "#FFFFFFFF");

        C("Accent", accent);
        C("AccentText", light ? Mix(accent, Colors.Black, 0.15) : Mix(accent, Colors.White, 0.45));
    }
}
