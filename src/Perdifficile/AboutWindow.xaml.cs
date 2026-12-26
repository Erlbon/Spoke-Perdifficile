// Licensed under the Apache License 2.0.
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;

namespace Perdifficile;

internal sealed partial class AboutWindow : Window
{
    public static void ShowFor(Window owner) => new AboutWindow { Owner = owner }.ShowDialog();

    private AboutWindow()
    {
        InitializeComponent();
        WindowIcon.Follow(this);
        bool dark = Perdifficile.Look.Palette.Dark;
        Icon48.Source = WindowIcon.Picture(!dark, 48);
        Mark.Fill = dark ? Brushes.White : Brushes.Black;
        Version.Text = $"Version {Feedback.Version}, built {Feedback.BuildDate}";
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void OnFeedback(object sender, RoutedEventArgs e) => Open(Feedback.Link());

    private void OnErlbon(object sender, RoutedEventArgs e) => Open(Feedback.Erlbon);

    private void OnLink(object sender, RequestNavigateEventArgs e) => Open(e.Uri.AbsoluteUri);

    private void Open(string page)
    {
        try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true }); }
        catch (Win32Exception x) { Note.Text = "Windows could not open the page. " + x.Message; }
    }
}
