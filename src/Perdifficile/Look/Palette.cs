// Licensed under the Apache License 2.0.
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace Perdifficile.Look;

/// <summary>Perdifficile's two looks: Metal Light for Roda's light themes and Dark for the others. Without Roda it follows Windows.</summary>
internal static partial class Palette
{
    // Roda.Common/ThemeNames.cs, read 26 Dec 2026
    private static readonly string[] LightThemes = ["Light", "Ianitor Light", "Metal Light", "Wood Light"];

    public static bool Dark { get; private set; }

    public static void Apply(ResourceDictionary into)
    {
        Dark = IsDark();
        foreach (string file in new[] { Dark ? "Dark" : "MetalLight", "../Roda-Look/Buttons", "Controls" })
            into.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/Perdifficile;component/Look/{file}.xaml", UriKind.Relative) });
    }

    private static bool IsDark()
    {
        if (RodaPlaces.SettingsFile is { } file)
        {
            try
            {
                Match theme = Theme().Match(File.ReadAllText(file));
                return !(theme.Success && LightThemes.Contains(theme.Groups[1].Value, StringComparer.OrdinalIgnoreCase));
            }
            catch (IOException) { }   // Roda is writing it
        }
        using RegistryKey? k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("AppsUseLightTheme") is 0;
    }

    [GeneratedRegex("\"Theme\"\\s*:\\s*\"([^\"]*)\"")]
    private static partial Regex Theme();
}
