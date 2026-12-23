using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using SearchWin.Models;

namespace SearchWin.Services;

internal sealed class DownloadService(Dispatcher dispatcher)
{
    internal ObservableCollection<DownloadItem> Items { get; } = new();

    internal void Start(CoreWebView2DownloadStartingEventArgs e, string tabId)
    {
        // Desactiva el popup nativo de descargas de Chromium/Edge
        e.Handled = true;

        string downloadsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        Directory.CreateDirectory(downloadsDir);

        string suggestedName = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(suggestedName))
            suggestedName = $"descarga_{DateTime.Now:yyyyMMdd_HHmmss}";

        string targetPath = EnsureUniqueFilePath(downloadsDir, suggestedName);
        e.ResultFilePath = targetPath;

        var op = e.DownloadOperation;
        var item = new DownloadItem
        {
            TabId = tabId,
            FileName = Path.GetFileName(targetPath),
            FullPath = targetPath,
            TotalBytes = op.TotalBytesToReceive.HasValue ? (long)op.TotalBytesToReceive.Value : 0,
            BytesReceived = op.BytesReceived,
            StatusText = "Descargando..."
        };

        Items.Insert(0, item);

        op.BytesReceivedChanged += (_, _) =>
        {
            _ = dispatcher.BeginInvoke(() =>
            {
                item.BytesReceived = op.BytesReceived;
                if (op.TotalBytesToReceive.HasValue)
                    item.TotalBytes = (long)op.TotalBytesToReceive.Value;
            });
        };

        op.StateChanged += (_, _) =>
        {
            _ = dispatcher.BeginInvoke(() =>
            {
                switch (op.State)
                {
                    case CoreWebView2DownloadState.Completed:
                        item.IsInProgress = false;
                        item.IsCompleted = true;
                        item.StatusText = "Completada";
                        break;
                    case CoreWebView2DownloadState.Interrupted:
                        item.IsInProgress = false;
                        item.StatusText = "Interrumpida";
                        break;
                }
                foreach (var old in Items.Where(d => !d.IsInProgress).Skip(100).ToList())
                    Items.Remove(old);
            });
        };
    }

    internal static string EnsureUniqueFilePath(string directory, string fileName)
    {
        string path = Path.Combine(directory, fileName);
        if (!File.Exists(path)) return path;

        string name = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        int counter = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{name} ({counter++}){ext}");
        }
        return path;
    }
}
