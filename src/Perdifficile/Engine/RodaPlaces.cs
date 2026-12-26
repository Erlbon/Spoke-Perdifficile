// Licensed under the Apache License 2.0.
using System.IO;
using Microsoft.Win32;

namespace Perdifficile;

/// <summary>Where Roda keeps what Perdifficile shares with it (Roda's own RodaFolder.cs, read 26 Dec 2026).</summary>
internal static class RodaPlaces
{
    /// <summary>The Roda folder the user chose, or its default.</summary>
    public static string Folder
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Roda");
            return key?.GetValue("Folder") is string chosen && chosen.Length > 0 ? chosen : Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Roda");
        }
    }

    public static string? SettingsFile => new[]
    {
        Path.Combine(Folder, "Home", Environment.UserName, "settings.json"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda", "settings.json"),
    }.FirstOrDefault(File.Exists);
}
