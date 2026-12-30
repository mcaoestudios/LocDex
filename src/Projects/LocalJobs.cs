using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LocDex;

internal static class LocalJobs
{
    internal static string Folder => AppPaths.Child(AppPaths.Home, "LocalJobs");
    internal record Job(string Model, string Project, string Prompt, string Status, string Reply);
    internal static string StatusLabel(string status)=>status switch{
        "needs_review" or "Needs review"=>"Awaiting review",
        "verified_needs_review"=>"Audited check passed · awaiting review",
        "queued"=>"Queued",
        "running"=>"Running",
        "interrupted"=>"Interrupted",
        "failed"=>"Failed",
        "unknown"=>"State unknown · inspect job details",
        _=>status
    };

}

public partial class Shell
{
    void ShowLocalJobs()
    {
        var list = new ListBox { MinWidth = 220 };
        var transcript = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var content = new DockPanel();
        DockPanel.SetDock(list, Dock.Left);
        content.Children.Add(list);
        content.Children.Add(transcript);
        var window = new Window { Owner = this, Title = "Local job conversations",
            Width = 860, Height = 540, Content = content };

        void ReadSelected()
        {
            if (list.SelectedItem is not string path) return;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var job = JsonSerializer.Deserialize<LocalJobs.Job>(stream,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (job != null)
                    transcript.Text = $"{LocalJobs.StatusLabel(job.Status)} · {job.Model}\n{job.Project}\n\n{job.Prompt}\n\n{job.Reply}";
            }
            catch (IOException) { }
            catch (JsonException) { }
        }

        void Refresh()
        {
            if (!Directory.Exists(LocalJobs.Folder)) return;
            var paths = Directory.EnumerateFiles(LocalJobs.Folder, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
            if (!paths.SequenceEqual(list.Items.Cast<string>()))
            {
                var selection = list.SelectedItem;
                list.ItemsSource = paths;
                list.SelectedItem = selection;
                if (list.SelectedIndex < 0 && paths.Length > 0) list.SelectedIndex = 0;
            }
            ReadSelected();
        }

        list.SelectionChanged += (_, _) => ReadSelected();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Refresh();
        window.Closed += (_, _) => timer.Stop();
        Refresh();
        timer.Start();
        window.Show();
    }
}
