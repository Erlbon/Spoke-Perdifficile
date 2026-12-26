// Licensed under the Apache License 2.0.
using System.Windows;

namespace Perdifficile;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Look.Palette.Apply(Resources);
        // A window for each file, as when they are opened one by one.
        foreach (string? file in e.Args.Length > 0 ? e.Args : [null]) new MainWindow(file).Show();
    }
}
