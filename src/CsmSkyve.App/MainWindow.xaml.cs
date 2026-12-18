using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using CsmSkyve.Core;

namespace CsmSkyve.App;

public sealed class ModRow : INotifyPropertyChanged
{
    private bool _enabled;

    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string SizeMb { get; init; } = string.Empty;
    public ModSource Kind { get; init; }
    public string WorkshopId { get; init; } = string.Empty;
    public string Folder { get; init; } = string.Empty;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            OnPropertyChanged();
        }
    }

    public bool IsDirty { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class FindingRow
{
    public string SeverityLabel { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string ModList { get; init; } = string.Empty;
    public string Recommendation { get; init; } = string.Empty;
}

public sealed class DiagnosticRow
{
    public string SeverityLabel { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public int Count { get; init; }
    public string Evidence { get; init; } = string.Empty;
    public string Recommendation { get; init; } = string.Empty;
}

public partial class MainWindow : Window
{
    private readonly ObservableCollection<ModRow> _allMods = [];
    private readonly ObservableCollection<ModRow> _filteredMods = [];
    private readonly ObservableCollection<FindingRow> _findings = [];
    private readonly ObservableCollection<DiagnosticRow> _diagnostics = [];
    private ModScanResult? _scan;
    private string _gameDir = string.Empty;
    private string _dataDir = string.Empty;

    public MainWindow()
    {
        InitializeComponent();
        ModsGrid.ItemsSource = _filteredMods;
        FindingsList.ItemsSource = _findings;
        DiagnosticsGrid.ItemsSource = _diagnostics;
        // Startup is strictly read-only: scan + catalog + playsets + log analysis.
        Loaded += MainWindow_Loaded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _gameDir = ModScanner.DefaultGameDir();
            _dataDir = PlaysetManager.DefaultDataDir();
            RefreshData();
            RefreshPlaysets();
            AnalyzeLog(showErrors: false);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Startup read failed: {ex.Message}", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RefreshData()
    {
        _scan = ModScanner.Scan(_gameDir);
        GameDirText.Text = _scan.GameDir;
        WorkshopDirText.Text = _scan.WorkshopDirs.Count == 0 ? "(none found)" : string.Join("; ", _scan.WorkshopDirs);

        _allMods.Clear();
        foreach (var m in _scan.Mods)
        {
            var row = new ModRow
            {
                Id = m.Id,
                Title = m.DisplayName,
                Source = m.Source.ToString(),
                Author = m.Author,
                Version = m.Version,
                SizeMb = (m.DiskSizeBytes / 1048576.0).ToString("F1"),
                Kind = m.Source,
                WorkshopId = m.WorkshopId ?? string.Empty,
                Folder = m.Folder,
                Enabled = m.Enabled
            };
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ModRow.Enabled))
                {
                    row.IsDirty = true;
                    UpdateDirtyIndicator();
                }
            };
            _allMods.Add(row);
        }

        int workshop = _scan.Mods.Count(m => m.Source == ModSource.Workshop);
        int local = _scan.Mods.Count(m => m.Source == ModSource.Local);
        SummaryPill.Text = $"{_scan.Mods.Count} mods: {workshop} Workshop, {local} Local";

        _findings.Clear();
        foreach (var f in CompatibilityCatalog.Analyze(_scan.Mods))
        {
            _findings.Add(new FindingRow
            {
                SeverityLabel = f.Severity.ToString().ToUpperInvariant(),
                Title = f.Title,
                ModList = "Affected: " + string.Join(", ", f.Mods),
                Recommendation = "Fix: " + f.Recommendation
            });
        }
        if (_findings.Count == 0)
            _findings.Add(new FindingRow { SeverityLabel = "INFO", Title = "No compatibility findings", ModList = "", Recommendation = "" });

        ApplyFilter();
    }

    private void UpdateDirtyIndicator()
    {
        int dirty = _allMods.Count(m => m.IsDirty);
        DirtyIndicator.Text = dirty == 0 ? string.Empty : $"{dirty} unsaved change(s)";
    }

    private void ApplyFilter()
    {
        string query = SearchBox.Text.Trim();
        string source = (SourceFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All";
        _filteredMods.Clear();
        foreach (var m in _allMods)
        {
            if (source == "Workshop" && m.Kind != ModSource.Workshop) continue;
            if (source == "Local" && m.Kind != ModSource.Local) continue;
            if (source == "Disabled" && m.Enabled) continue;
            if (query.Length > 0 &&
                !(m.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                  m.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                  m.Author.Contains(query, StringComparison.OrdinalIgnoreCase))) continue;
            _filteredMods.Add(m);
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshData();
        RefreshPlaysets();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void SourceFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void SaveChangesButton_Click(object sender, RoutedEventArgs e)
    {
        int dirty = _allMods.Count(m => m.IsDirty);
        if (dirty == 0)
        {
            MessageBox.Show(this, "No pending changes.", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(this,
            $"Write {dirty} change(s) to Mods\\disabled.txt?\nThis edits your live game configuration.",
            "Confirm Save Changes", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            // Start from the persisted disabled set, then apply dirty toggles.
            var keys = new HashSet<string>(_scan?.DisabledEntries ?? [], StringComparer.OrdinalIgnoreCase);
            foreach (var m in _allMods.Where(m => m.IsDirty))
            {
                string key = m.Kind == ModSource.Workshop && !string.IsNullOrEmpty(m.WorkshopId)
                    ? "ws:" + m.WorkshopId
                    : "local:" + m.Folder;
                if (m.Enabled) keys.Remove(key);
                else keys.Add(key);
            }

            string dir = Path.Combine(_gameDir, "Mods");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "disabled.txt");
            if (File.Exists(path))
                File.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak", true);
            File.WriteAllLines(path, keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));

            foreach (var m in _allMods) m.IsDirty = false;
            UpdateDirtyIndicator();
            RefreshData();
            MessageBox.Show(this, $"Saved {dirty} change(s).", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Save failed: {ex.Message}", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        string mode = (LaunchModeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Normal";
        string suffix = mode switch
        {
            "No Code Mods" => " -skyve-no-code-mods",
            "No Mods" => " -skyve-nomods",
            _ => string.Empty
        };
        try
        {
            var psi = new ProcessStartInfo("steam://rungameid/2828020" + suffix)
            {
                UseShellExecute = true
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Launch failed: {ex.Message}", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshPlaysets()
    {
        PlaysetList.Items.Clear();
        foreach (var name in PlaysetManager.List(_dataDir))
            PlaysetList.Items.Add(name);
    }

    private void PlaysetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        string? name = PlaysetList.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) return;
        try
        {
            var current = PlaysetManager.ReadCurrentDisabled(_gameDir);
            var set = PlaysetManager.Load(_dataDir, name);
            if (set is null) return;
            var onlyInSet = set.DisabledEntries.Except(current, StringComparer.OrdinalIgnoreCase).ToList();
            var onlyInCurrent = current.Except(set.DisabledEntries, StringComparer.OrdinalIgnoreCase).ToList();
            PlaysetDiffText.Text =
                $"Playset: {name}\n" +
                $"Disabled in playset: {set.DisabledEntries.Count}\n" +
                $"Disabled currently: {current.Count}\n\n" +
                "Would disable (in playset, not current):\n" +
                string.Join("\n", onlyInSet.Count > 0 ? onlyInSet : ["(none)"]) + "\n\n" +
                "Would re-enable (current, not in playset):\n" +
                string.Join("\n", onlyInCurrent.Count > 0 ? onlyInCurrent : ["(none)"]);
        }
        catch (Exception ex)
        {
            PlaysetStatus.Text = "Diff failed: " + ex.Message;
        }
    }

    private void SavePlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new InputDialog("Save Playset", "Playset name:", this);
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.Value)) return;
        try
        {
            var entries = PlaysetManager.ReadCurrentDisabled(_gameDir);
            PlaysetManager.Save(_dataDir, dialog.Value.Trim(), entries, "Saved from CSM Skyve GUI");
            RefreshPlaysets();
            PlaysetStatus.Text = $"Saved '{dialog.Value.Trim()}' ({entries.Count} disabled entries).";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Save playset failed: {ex.Message}", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ApplyPlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        string? name = PlaysetList.SelectedItem as string;
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(this, "Select a playset first.", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var answer = MessageBox.Show(this,
            $"Apply playset '{name}' to Mods\\disabled.txt? A .bak backup will be created.",
            "Confirm Apply Playset", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            var result = PlaysetManager.Apply(_dataDir, name, _gameDir);
            PlaysetStatus.Text = result.Message;
            if (!result.RolledBack) RefreshData();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Apply failed: {ex.Message}", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AnalyzeLogButton_Click(object sender, RoutedEventArgs e) => AnalyzeLog(showErrors: true);

    private void AnalyzeLog(bool showErrors)
    {
        string path = Path.Combine(_gameDir, "Player.log");
        LogPathText.Text = path;
        try
        {
            var analysis = PlayerLogAnalyzer.AnalyzeFile(path);
            DiagGame.Text = analysis.GameVersion;
            DiagGpu.Text = analysis.Gpu;
            DiagVram.Text = analysis.Vram;
            DiagMods.Text = analysis.ActiveMods.ToString();
            DiagContent.Text = analysis.ActiveContent.ToString();
            DiagHarmony.Text = analysis.HarmonyPatchCount.ToString();
            DiagRender.Text = $"{analysis.RenderedFps} FPS / {analysis.RenderRes}";
            DiagDisplay.Text = $"{analysis.DisplayedFps} FPS / {analysis.DisplayRes}";

            _diagnostics.Clear();
            foreach (var f in analysis.Findings)
                _diagnostics.Add(new DiagnosticRow
                {
                    SeverityLabel = f.Severity.ToString().ToUpperInvariant(),
                    Category = f.Category,
                    Title = f.Title,
                    Count = f.Count,
                    Evidence = f.Evidence,
                    Recommendation = f.Recommendation
                });
            if (_diagnostics.Count == 0)
                _diagnostics.Add(new DiagnosticRow { SeverityLabel = "INFO", Category = "Log", Title = "No diagnostic findings", Count = 0 });
        }
        catch (Exception ex)
        {
            if (showErrors)
                MessageBox.Show(this, $"Log analysis failed: {ex.Message}", "CSM Skyve", MessageBoxButton.OK, MessageBoxImage.Error);
            else
                LogPathText.Text = path + " (unavailable: " + ex.Message + ")";
        }
    }
}

public sealed class InputDialog : Window
{
    private readonly TextBox _box = new() { Width = 280, Margin = new Thickness(0, 6, 0, 12) };

    public string Value => _box.Text.Trim();

    public InputDialog(string title, string prompt, Window owner)
    {
        Title = title;
        Owner = owner;
        Width = 340;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (System.Windows.Media.Brush)Application.Current.Resources["BgBrush"];

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = prompt, Foreground = (System.Windows.Media.Brush)Application.Current.Resources["TextBrush"] });
        panel.Children.Add(_box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", Width = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        ok.Click += (_, _) => { DialogResult = true; Close(); };
        cancel.Click += (_, _) => { DialogResult = false; Close(); };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
        _box.Focus();
    }
}
