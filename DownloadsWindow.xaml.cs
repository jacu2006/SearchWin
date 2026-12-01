using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using SearchWin.Models;

namespace SearchWin;

public partial class DownloadsWindow : Window
{
    public DownloadsWindow(Window owner, Rect targetBoundsInDips, ObservableCollection<DownloadItem> downloads)
    {
        InitializeComponent();

        Owner = owner;
        Left = targetBoundsInDips.Left;
        Top = targetBoundsInDips.Top;
        Width = targetBoundsInDips.Width;
        Height = targetBoundsInDips.Height;

        DownloadsList.ItemsSource = downloads;
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DownloadItem item) return;

        try
        {
            if (!string.IsNullOrWhiteSpace(item.FullPath) && File.Exists(item.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FullPath}\"")
                {
                    UseShellExecute = true
                });
            }
            else
            {
                string downloadsDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Downloads");
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{downloadsDir}\"")
                {
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Ignora errores de shell
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Close();

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
