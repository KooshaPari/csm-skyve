using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using Windows.Storage;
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
    public string Description { get; init; } = string.Empty;
    public string TypeBadge { get; init; } = string.Empty;
    public ConflictSeverity Severity { get; init; }
    public List<string> DllFiles { get; init; } = [];
    public List<string> CsmpkgFiles { get; init; } = [];
    public string AssetSource { get; init; } = string.Empty;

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

    public string StatusLabel => IsDirty ? (Enabled ? "ENABLE*" : "DISABLE*") : (Enabled ? "ENABLED" : "DISABLED");
    public Brush StatusBrush => IsDirty ? Brushes.Firebrick
        : Severity == ConflictSeverity.Critical ? Brushes.Crimson
        : Severity == ConflictSeverity.Warning ? Brushes.DarkOrange
        : Enabled ? Brushes.MediumSeaGreen : Brushes.SlateGray;

    public void RefreshStatus()
    {
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusBrush));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class FindingRow
{
    public string SeverityLabel { get; init; } = string.Empty;
    public Brush SeverityBrush => SeverityLabel == "CRITICAL" ? Brushes.Crimson
        : SeverityLabel == "WARNING" ? Brushes.DarkOrange : Brushes.MediumSeaGreen;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string ModList { get; init; } = string.Empty;
    public string Recommendation { get; init; } = string.Empty;
    public string Rule { get; init; } = string.Empty;
    public string TargetList { get; init; } = string.Empty;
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
    private readonly ObservableCollection<FindingRow> _alerts = [];
    private readonly ObservableCollection<FindingRow> _findings = [];
    private readonly ObservableCollection<DiagnosticRow> _diagnostics = [];
    private ModScanResult? _scan;
    private LogAnalysis? _analysis;
    private string _gameDir = string.Empty;
    private string _dataDir = string.Empty;
    private string _activeFilter = "All";
    private ModRow? _selected;

    private bool _loaded;

    public MainWindow()
    {
        InitializeComponent();
        ModsGrid.ItemsSource = _filteredMods;
        AlertsList.ItemsSource = _alerts;
        FindingsList.ItemsSource = _findings;
        DiagnosticsGrid.ItemsSource = _diagnostics;
        Root.Loaded += MainWindow_Loaded;
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 900));
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        try
        {
            _gameDir = ModScanner.DefaultGameDir();
            _dataDir = PlaysetManager.DefaultDataDir();
            RefreshData();
            PlaysetManager.EnsureBuiltInPresets(_dataDir, _scan?.Mods ?? []);
            RefreshPlaysets();
            AnalyzeLog(showErrors: false);
            RefreshSaves();
            if (Environment.GetCommandLineArgs().Contains("--verify-ui")) VerifyUi();
            App.Log($"UI loaded: mods={_allMods.Count}, findings={_findings.Count}, diagnostics={_diagnostics.Count}, playsets={PlaysetList.Items.Count}; dashboard ready");
        }
        catch (Exception ex)
        {
            App.Log("STARTUP FAILED " + ex);
            await ShowMessageAsync( $"Startup read failed: {ex.Message}", "CSM Skyve", false);
        }
    }

    // ---------- Navigation ----------
    private void ShowView(string view)
    {
        DashboardView.Visibility = view == "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
        ModsView.Visibility = view == "Mods" ? Visibility.Visible : Visibility.Collapsed;
        CompatibilityView.Visibility = view == "Compatibility" ? Visibility.Visible : Visibility.Collapsed;
        PlaysetsView.Visibility = view == "Playsets" ? Visibility.Visible : Visibility.Collapsed;
        LogsView.Visibility = view == "Logs" ? Visibility.Visible : Visibility.Collapsed;
        ViewTitle.Text = view switch
        {
            "Mods" => "Mods & Packages",
            "Compatibility" => "Compatibility & Conflicts",
            "Playsets" => "Playsets",
            "Logs" => "Log & Saves",
            _ => "Dashboard"
        };
    }

    private void Navigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_loaded && args.SelectedItem is NavigationViewItem item) ShowView(item.Tag?.ToString() ?? "Dashboard");
    }

    private void NavDashboard_Click(object sender, RoutedEventArgs e) => ShowView("Dashboard");
    private void NavMods_Click(object sender, RoutedEventArgs e) => ShowView("Mods");
    private void NavCompatibility_Click(object sender, RoutedEventArgs e) => ShowView("Compatibility");
    private void NavPlaysets_Click(object sender, RoutedEventArgs e) => ShowView("Playsets");
    private void NavLogs_Click(object sender, RoutedEventArgs e) => ShowView("Logs");

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshData();
        RefreshPlaysets();
        AnalyzeLog(showErrors: false);
        RefreshSaves();
    }

    // ---------- Data loading ----------
    private void RefreshData()
    {
        _scan = ModScanner.Scan(_gameDir);
        GameDirText.Text = _scan.GameDir;
        var findings = CompatibilityCatalog.Analyze(_scan.Mods);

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
                Description = m.Description,
                TypeBadge = m.HasCodeDll ? (m.HasAssets ? "Code+Asset" : "Code") : m.HasAssets ? "Asset" : "Style",
                Severity = m.ConflictSeverity,
                DllFiles = m.DllFiles,
                CsmpkgFiles = m.CsmpkgFiles,
                AssetSource = m.AssetSource,
                Enabled = m.Enabled
            };
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ModRow.Enabled))
                {
                    row.IsDirty = row.Enabled != m.Enabled;
                    row.RefreshStatus();
                    UpdateDirtyIndicator();
                }
            };
            _allMods.Add(row);
        }

        int workshop = _scan.Mods.Count(m => m.Source == ModSource.Workshop);
        int local = _scan.Mods.Count(m => m.Source == ModSource.Local);
        int enabled = _scan.Mods.Count(m => m.Enabled);
        SummaryPill.Text = $"{_scan.Mods.Count} mods: {workshop} Workshop, {local} Local";
        KpiTotalMods.Text = _scan.Mods.Count.ToString();
        KpiTotalBreakdown.Text = $"{workshop} Workshop / {local} Local";
        KpiEnabled.Text = $"{enabled} / {_scan.Mods.Count - enabled}";
        KpiEnabledBar.Text = $"{(_scan.Mods.Count == 0 ? 0 : enabled * 100 / _scan.Mods.Count)}% enabled";

        int critical = findings.Count(f => f.Severity == FindingSeverity.Critical);
        int warning = findings.Count(f => f.Severity == FindingSeverity.Warning);
        KpiCritical.Text = critical.ToString();
        KpiWarnings.Text = warning.ToString();

        _alerts.Clear();
        foreach (var f in findings.Where(f => f.Severity != FindingSeverity.Info))
            _alerts.Add(ToFindingRow(f));
        if (_alerts.Count == 0)
            _alerts.Add(new FindingRow { SeverityLabel = "HEALTHY", Category = "All clear", Title = "No compatibility alerts", Detail = "No overlapping or conflicting mod stacks detected." });

        _findings.Clear();
        foreach (var f in findings)
            _findings.Add(ToFindingRow(f));
        if (_findings.Count == 0)
            _findings.Add(new FindingRow { SeverityLabel = "INFO", Category = "No findings", Title = "No compatibility findings", Detail = "All enabled mods appear compatible." });
        CompatSummary.Text = $"{findings.Count} findings, {CompatibilityCatalog.RecommendedDisableSet(_scan.Mods).Count} recommended disables";

        ApplyFilter();
    }

    private static FindingRow ToFindingRow(CompatibilityFinding f) => new()
    {
        SeverityLabel = f.Severity.ToString().ToUpperInvariant(),
        Category = string.IsNullOrWhiteSpace(f.Category) ? f.Rule : f.Category,
        Title = f.Title,
        Detail = f.Detail,
        ModList = "Affected: " + string.Join(", ", f.Mods),
        Recommendation = "Fix: " + f.Recommendation,
        Rule = f.Rule,
        TargetList = f.Remediation?.TargetList ?? string.Empty
    };

    private void UpdateDirtyIndicator()
    {
        int dirty = _allMods.Count(m => m.IsDirty);
        DirtyIndicator.Text = dirty == 0 ? "0 unsaved changes" : $"{dirty} unsaved change(s) pending";
    }

    // ---------- Mods view ----------
    private void ApplyFilter()
    {
        string query = SearchBox.Text.Trim();
        _filteredMods.Clear();
        foreach (var m in _allMods)
        {
            if (_activeFilter == "Enabled" && !m.Enabled) continue;
            if (_activeFilter == "Disabled" && m.Enabled) continue;
            if (_activeFilter == "Workshop" && m.Kind != ModSource.Workshop) continue;
            if (_activeFilter == "Local" && m.Kind != ModSource.Local) continue;
            if (_activeFilter == "Code DLLs" && m.DllFiles.Count == 0) continue;
            if (_activeFilter == "Assets" && m.CsmpkgFiles.Count == 0 && string.IsNullOrWhiteSpace(m.AssetSource)) continue;
            if (_activeFilter == "Conflicts" && m.Severity == ConflictSeverity.None) continue;
            if (query.Length > 0 &&
                !(m.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                  m.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                  m.Author.Contains(query, StringComparison.OrdinalIgnoreCase))) continue;
            _filteredMods.Add(m);
        }
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e) => ApplyFilter();

    private void FilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        _activeFilter = (FilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All";
        ApplyFilter();
    }

    private void FilterChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        _activeFilter = btn.Tag?.ToString() ?? "All";
        ApplyFilter();
    }

    private void ModsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModsGrid.SelectedItem is not ModRow row)
        {
            _selected = null;
            InspectorTitle.Text = "Select a mod";
            InspectorMeta.Text = "";
            InspectorDescription.Text = "";
            InspectorDlls.Text = "(none)";
            InspectorPackages.Text = "(none)";
            InspectorWarnings.Text = "No findings";
            return;
        }
        _selected = row;
        InspectorTitle.Text = row.Title;
        InspectorMeta.Text = $"{row.Author}  |  v{row.Version}  |  {row.Source}  |  {row.TypeBadge}\n" +
                             $"ID: {row.Id}\nFolder: {row.Folder}" +
                             (string.IsNullOrWhiteSpace(row.WorkshopId) ? "" : $"\nWorkshop ID: {row.WorkshopId}") +
                             $"\nDisk: {row.SizeMb} MB";
        InspectorDescription.Text = string.IsNullOrWhiteSpace(row.Description) ? "(no description in mod.json)" : row.Description;
        InspectorDlls.Text = row.DllFiles.Count == 0 ? "(none)" : string.Join("\n", row.DllFiles);
        InspectorPackages.Text = row.CsmpkgFiles.Count == 0
            ? (string.IsNullOrWhiteSpace(row.AssetSource) ? "(none)" : row.AssetSource)
            : string.Join("\n", row.CsmpkgFiles);
        InspectorWarnings.Text = row.Severity switch
        {
            ConflictSeverity.Critical => "CRITICAL: This mod is part of a known conflict stack. See Compatibility view.",
            ConflictSeverity.Warning => "WARNING: Overlaps with other enabled mods. See Compatibility view.",
            _ => "No findings for this mod"
        };
        InspectorWarnings.Foreground = row.Severity == ConflictSeverity.Critical ? Brushes.Crimson
            : row.Severity == ConflictSeverity.Warning ? Brushes.DarkOrange : Brushes.MediumSeaGreen;
    }

    private void ModsGrid_DoubleClick(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        if (ModsGrid.SelectedItem is ModRow row)
            OpenFolder(Path.Combine(_gameDir, row.Kind == ModSource.Workshop ? "workshop" : "Mods", row.Kind == ModSource.Workshop ? "content" : "", row.Kind == ModSource.Workshop ? "2828020" : "", row.Folder));
    }

    private void BulkEnable_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in ModsGrid.SelectedItems.OfType<ModRow>()) if (!row.Enabled) row.Enabled = true;
    }

    private void BulkDisable_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in ModsGrid.SelectedItems.OfType<ModRow>()) if (row.Enabled) row.Enabled = false;
    }

    private void RevertButton_Click(object sender, RoutedEventArgs e)
    {
        int reverted = 0;
        foreach (var row in _allMods)
        {
            if (!row.IsDirty) continue;
            var original = _scan?.Mods.FirstOrDefault(m => m.Id == row.Id);
            if (original is null) continue;
            row.Enabled = original.Enabled;
            row.IsDirty = false;
            row.RefreshStatus();
            reverted++;
        }
        UpdateDirtyIndicator();
        ApplyFilter();
        PlaysetStatus.Text = $"Reverted {reverted} unsaved change(s).";
    }

    private async void DiffButton_Click(object sender, RoutedEventArgs e)
    {
        var dirty = _allMods.Where(m => m.IsDirty).ToList();
        if (dirty.Count == 0)
        {
            await ShowMessageAsync( "No pending changes to diff.", "CSM Skyve", false);
            return;
        }
        string text = string.Join("\n", dirty.Select(m =>
            $"{(m.Enabled ? "REMOVE from disabled.txt" : "ADD to disabled.txt")}: {CompatibilityCatalog.DisabledKey(new ModEntry { Id = m.Id, Folder = m.Folder, WorkshopId = string.IsNullOrWhiteSpace(m.WorkshopId) ? null : m.WorkshopId, Source = m.Kind })}  [{m.Title}]"));
        await ShowMessageAsync( text, "Pending Changes Diff", false);
    }

    private async void SaveChangesButton_Click(object sender, RoutedEventArgs e)
    {
        int dirty = _allMods.Count(m => m.IsDirty);
        if (dirty == 0)
        {
            await ShowMessageAsync( "No pending changes.", "CSM Skyve", false);
            return;
        }
        var answer = await ShowMessageAsync(
            $"Write {dirty} change(s) to Mods\\disabled.txt?\nThis edits your live game configuration. A .bak backup will be created.",
            "Confirm Save Changes", true);
        if (answer != ContentDialogResult.Primary) return;

        try
        {
            var keys = new HashSet<string>(_scan?.DisabledEntries ?? [], StringComparer.OrdinalIgnoreCase);
            foreach (var m in _allMods.Where(m => m.IsDirty))
            {
                string key = CompatibilityCatalog.DisabledKey(new ModEntry
                {
                    Id = m.Id, Folder = m.Folder,
                    WorkshopId = string.IsNullOrWhiteSpace(m.WorkshopId) ? null : m.WorkshopId,
                    Source = m.Kind
                });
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
            await ShowMessageAsync( $"Saved {dirty} change(s).", "CSM Skyve", false);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync( $"Save failed: {ex.Message}", "CSM Skyve", false);
        }
    }

    // ---------- Dashboard / Compatibility staging ----------
    private void AlertGoCompatibility_Click(object sender, RoutedEventArgs e) => ShowView("Compatibility");

    private async void AlertStagePerfClean_Click(object sender, RoutedEventArgs e)
    {
        var created = PlaysetManager.EnsureBuiltInPresets(_dataDir, _scan?.Mods ?? []);
        RefreshPlaysets();
        ActivePlaysetText.Text = PlaysetManager.PerfCleanNoPlotPlus;
        ActivePlaysetMeta.Text = "Staged (not applied) - review diff in Playsets";
        ShowView("Playsets");
        await ShowMessageAsync(
            $"Staged '{PlaysetManager.PerfCleanNoPlotPlus}' (created {created.Count} preset(s)).\nReview the diff, then click Apply Playset to write disabled.txt.",
            "Preset Staged", false);
    }

    private async void StageFix_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        string? rule = btn.Tag?.ToString();
        var finding = _findings.FirstOrDefault(f => f.Rule == rule);
        if (finding is null || string.IsNullOrWhiteSpace(finding.TargetList))
        {
            await ShowMessageAsync( "No remediation targets for this finding.", "CSM Skyve", false);
            return;
        }
        var matched = _allMods.Where(m => finding.TargetList.Contains(m.Title, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var m in matched) if (m.Enabled) m.Enabled = false;
        ShowView("Mods");
        DirtyIndicator.Text = $"{_allMods.Count(m => m.IsDirty)} unsaved change(s) staged for '{finding.Category}'";
    }

    private async void StageAllFixes_Click(object sender, RoutedEventArgs e)
    {
        if (_scan is null) return;
        var targets = CompatibilityCatalog.RecommendedDisableSet(_scan.Mods);
        int staged = 0;
        foreach (var t in targets)
        {
            var row = _allMods.FirstOrDefault(m => CompatibilityCatalog.DisabledKey(new ModEntry
            {
                Id = m.Id, Folder = m.Folder,
                WorkshopId = string.IsNullOrWhiteSpace(m.WorkshopId) ? null : m.WorkshopId,
                Source = m.Kind
            }) == t.DisabledKey);
            if (row is not null && row.Enabled) { row.Enabled = false; staged++; }
        }
        ShowView("Mods");
        DirtyIndicator.Text = $"{_allMods.Count(m => m.IsDirty)} unsaved change(s) staged (recommended disable set)";
        await ShowMessageAsync( $"Staged {staged} mod(s) for disable. Review and click 'Apply to disabled.txt' to commit.",
            "Fixes Staged", false);
    }

    // ---------- Playsets ----------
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
            var diff = PlaysetManager.DiffAgainstCurrent(_dataDir, name, current);
            PlaysetDiffText.Text =
                $"Playset: {diff.Left}\nDisabled in playset: {PlaysetManager.Load(_dataDir, name)?.DisabledEntries.Count}\nDisabled currently: {current.Count}\n\n" +
                "WOULD DISABLE (in playset, not current):\n" +
                string.Join("\n", diff.OnlyInLeft.Count > 0 ? diff.OnlyInLeft : ["(none)"]) + "\n\n" +
                "WOULD RE-ENABLE (current, not in playset):\n" +
                string.Join("\n", diff.OnlyInRight.Count > 0 ? diff.OnlyInRight : ["(none)"]);
        }
        catch (Exception ex)
        {
            PlaysetStatus.Text = "Diff failed: " + ex.Message;
        }
    }

    private async void SavePlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = CreateInputDialog("Save Playset", "Playset name:");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(((TextBox)dialog.Content).Text)) return;
        try
        {
            var entries = PlaysetManager.ReadCurrentDisabled(_gameDir);
            PlaysetManager.Save(_dataDir, ((TextBox)dialog.Content).Text.Trim(), entries, "Saved from CSM Skyve GUI");
            RefreshPlaysets();
            PlaysetStatus.Text = $"Saved '{((TextBox)dialog.Content).Text.Trim()}' ({entries.Count} entries).";
        }
        catch (Exception ex)
        {
            await ShowMessageAsync( $"Save playset failed: {ex.Message}", "CSM Skyve", false);
        }
    }

    private async void ClonePlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        string? name = PlaysetList.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) { await ShowMessageAsync( "Select a playset first.", "CSM Skyve", false); return; }
        var dialog = CreateInputDialog("Clone Playset", "New playset name:");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(((TextBox)dialog.Content).Text)) return;
        try
        {
            PlaysetManager.Clone(_dataDir, name, ((TextBox)dialog.Content).Text.Trim());
            RefreshPlaysets();
            PlaysetStatus.Text = $"Cloned '{name}' to '{((TextBox)dialog.Content).Text.Trim()}'.";
        }
        catch (Exception ex) { await ShowMessageAsync( $"Clone failed: {ex.Message}", "CSM Skyve", false); }
    }

    private async void RenamePlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        string? name = PlaysetList.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) { await ShowMessageAsync( "Select a playset first.", "CSM Skyve", false); return; }
        var dialog = CreateInputDialog("Rename Playset", "New name:");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(((TextBox)dialog.Content).Text)) return;
        try
        {
            PlaysetManager.Rename(_dataDir, name, ((TextBox)dialog.Content).Text.Trim());
            RefreshPlaysets();
            PlaysetStatus.Text = $"Renamed '{name}' to '{((TextBox)dialog.Content).Text.Trim()}'.";
        }
        catch (Exception ex) { await ShowMessageAsync( $"Rename failed: {ex.Message}", "CSM Skyve", false); }
    }

    private async void DeletePlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        string? name = PlaysetList.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) { await ShowMessageAsync( "Select a playset first.", "CSM Skyve", false); return; }
        var answer = await ShowMessageAsync( $"Delete playset '{name}'? This cannot be undone.", "Confirm Delete", true);
        if (answer != ContentDialogResult.Primary) return;
        try
        {
            PlaysetManager.Delete(_dataDir, name);
            RefreshPlaysets();
            PlaysetStatus.Text = $"Deleted '{name}'.";
        }
        catch (Exception ex) { await ShowMessageAsync( $"Delete failed: {ex.Message}", "CSM Skyve", false); }
    }

    private async void ImportPlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new FileOpenPicker();
        dlg.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(dlg, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await dlg.PickSingleFileAsync();
        if (file is null) return;
        try
        {
            var set = PlaysetManager.ImportPlaysetJson(_dataDir, File.ReadAllText(file.Path));
            RefreshPlaysets();
            PlaysetStatus.Text = $"Imported '{set.Name}' ({set.DisabledEntries.Count} entries).";
        }
        catch (Exception ex) { await ShowMessageAsync( $"Import failed: {ex.Message}", "CSM Skyve", false); }
    }

    private async void ExportPlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        string? name = PlaysetList.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) { await ShowMessageAsync( "Select a playset first.", "CSM Skyve", false); return; }
        var dlg = new FileSavePicker { SuggestedFileName = name };
        dlg.FileTypeChoices.Add("Playset JSON", new List<string> { ".json" });
        WinRT.Interop.InitializeWithWindow.Initialize(dlg, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await dlg.PickSaveFileAsync();
        if (file is null) return;
        try
        {
            File.WriteAllText(file.Path, PlaysetManager.ExportPlaysetJson(_dataDir, name));
            PlaysetStatus.Text = $"Exported '{name}' to {file.Path}";
        }
        catch (Exception ex) { await ShowMessageAsync( $"Export failed: {ex.Message}", "CSM Skyve", false); }
    }

    private async void ApplyPlaysetButton_Click(object sender, RoutedEventArgs e)
    {
        string? name = PlaysetList.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) { await ShowMessageAsync( "Select a playset first.", "CSM Skyve", false); return; }
        var answer = await ShowMessageAsync(
            $"Apply playset '{name}' to Mods\\disabled.txt? A .bak backup will be created.",
            "Confirm Apply Playset", true);
        if (answer != ContentDialogResult.Primary) return;
        try
        {
            var result = PlaysetManager.Apply(_dataDir, name, _gameDir);
            PlaysetStatus.Text = result.Message;
            if (!result.RolledBack)
            {
                ActivePlaysetText.Text = name;
                ActivePlaysetMeta.Text = result.BackupPath is null ? "Applied (no prior file)" : $"Backup: {Path.GetFileName(result.BackupPath)}";
                RefreshData();
            }
        }
        catch (Exception ex) { await ShowMessageAsync( $"Apply failed: {ex.Message}", "CSM Skyve", false); }
    }

    // ---------- Logs ----------
    private void LogSourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) AnalyzeLog(showErrors: false);
    }

    private void AnalyzeLogButton_Click(object sender, RoutedEventArgs e) => AnalyzeLog(showErrors: true);

    private async void AnalyzeLog(bool showErrors)
    {
        string file = (LogSourceCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Player.log";
        string path = Path.Combine(_gameDir, file);
        LogPathText.Text = path;
        try
        {
            var analysis = PlayerLogAnalyzer.AnalyzeFile(path);
            _analysis = analysis;
            DiagGame.Text = analysis.GameVersion;
            DiagGpu.Text = analysis.Gpu;
            DiagVram.Text = analysis.Vram;
            DiagEngine.Text = analysis.StartupSeconds > 0 ? $"{analysis.StartupSeconds:F1}s" : "-";
            DiagMods.Text = analysis.ActiveMods.ToString();
            DiagContent.Text = analysis.ActiveContent.ToString();
            DiagHarmony.Text = analysis.HarmonyPatchCount.ToString();
            DiagFrameGen.Text = analysis.DisplayedFps > 0
                ? $"{analysis.RenderedFps}/{analysis.DisplayedFps} FPS" : "-";

            bool healthy = analysis.Findings.All(f => f.Severity != FindingSeverity.Critical);
            KpiLogHealth.Text = healthy ? "Healthy" : "Needs Attention";
            KpiLogHealth.Foreground = healthy ? Brushes.MediumSeaGreen : Brushes.Crimson;
            KpiLogDetail.Text = $"{analysis.Gpu} | {analysis.ActiveMods} mods | {analysis.HarmonyPatchCount} patches";

            _diagnostics.Clear();
            foreach (var f in analysis.Findings)
                _diagnostics.Add(new DiagnosticRow
                {
                    SeverityLabel = f.Severity.ToString().ToUpperInvariant(),
                    Category = f.Category, Title = f.Title, Count = f.Count,
                    Evidence = f.Evidence, Recommendation = f.Recommendation
                });
            if (_diagnostics.Count == 0)
                _diagnostics.Add(new DiagnosticRow { SeverityLabel = "INFO", Category = "Log", Title = "No diagnostic findings", Count = 0 });
        }
        catch (Exception ex)
        {
            if (showErrors)
                await ShowMessageAsync( $"Log analysis failed: {ex.Message}", "CSM Skyve", false);
            else
                LogPathText.Text = path + " (unavailable: " + ex.Message + ")";
        }
    }

    // ---------- Safe Save Cloner ----------
    private void RefreshSaves()
    {
        SaveSourceCombo.Items.Clear();
        string savesDir = Path.Combine(_gameDir, "Saves");
        if (!Directory.Exists(savesDir)) return;
        foreach (var dir in Directory.EnumerateDirectories(savesDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(dir);
            SaveSourceCombo.Items.Add(name);
        }
        if (SaveSourceCombo.Items.Count > 0)
        {
            SaveSourceCombo.SelectedIndex = 0;
            UpdateCloneName();
        }
    }

    private void UpdateCloneName()
    {
        string? src = SaveSourceCombo.SelectedItem as string;
        if (!string.IsNullOrWhiteSpace(src) && string.IsNullOrWhiteSpace(CloneNameBox.Text))
            CloneNameBox.Text = src + "_CivisTest";
    }

    private async void CloneSaveButton_Click(object sender, RoutedEventArgs e)
    {
        string? src = SaveSourceCombo.SelectedItem as string;
        string dst = CloneNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(src)) { await ShowMessageAsync( "Select a source save.", "CSM Skyve", false); return; }
        if (string.IsNullOrWhiteSpace(dst)) { await ShowMessageAsync( "Enter a clone name.", "CSM Skyve", false); return; }
        var answer = await ShowMessageAsync( $"Clone save '{src}' to '{dst}'? The source save will not be modified.", "Confirm Clone", true);
        if (answer != ContentDialogResult.Primary) return;
        try
        {
            var result = SaveCloner.Clone(_gameDir, src, dst, dst);
            CloneStatus.Text = result.SourceUnchanged
                ? $"Cloned {result.Files.Count} file(s); source SHA-256 unchanged."
                : "WARNING: source hash changed!";
            CloneStatus.Foreground = result.SourceUnchanged ? Brushes.MediumSeaGreen : Brushes.Crimson;
        }
        catch (Exception ex)
        {
            CloneStatus.Text = "Clone failed: " + ex.Message;
            CloneStatus.Foreground = Brushes.Crimson;
        }
    }

    // ---------- Quick launch / folders ----------
    private async void LaunchGame(string mode)
    {
        string suffix = mode switch
        {
            "No Code Mods" => " -skyve-no-code-mods",
            "No Mods" => " -skyve-nomods",
            _ => string.Empty
        };
        try
        {
            Process.Start(new ProcessStartInfo("steam://rungameid/2828020" + suffix) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            await ShowMessageAsync( $"Launch failed: {ex.Message}", "CSM Skyve", false);
        }
    }

    private void QuickLaunch_Click(object sender, RoutedEventArgs e)
    {
        string mode = (sender as Button)?.Tag?.ToString() ?? "Normal";
        LaunchGame(mode);
    }

    private static void OpenFolder(string path)
    {
        try
        {
            if (Directory.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { /* best effort */ }
    }

    private void OpenModsFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(Path.Combine(_gameDir, "Mods"));
    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(_gameDir);
    private void OpenModFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var mod = _scan?.Mods.FirstOrDefault(m => m.Id == _selected.Id);
        if (mod is not null)
        {
            string root = mod.Source == ModSource.Workshop && !string.IsNullOrWhiteSpace(mod.WorkshopId)
                ? FindWorkshopFolder(mod.WorkshopId) : Path.Combine(_gameDir, "Mods");
            OpenFolder(mod.Source == ModSource.Local ? Path.Combine(root, mod.Folder) : root);
        }
    }

    private string FindWorkshopFolder(string workshopId)
    {
        foreach (var root in _scan?.WorkshopDirs ?? [])
        {
            string candidate = Path.Combine(root, workshopId);
            if (Directory.Exists(candidate)) return candidate;
        }
        return _gameDir;
    }

    private void OpenWorkshopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || string.IsNullOrWhiteSpace(_selected.WorkshopId)) return;
        try
        {
            Process.Start(new ProcessStartInfo($"https://steamcommunity.com/sharedfiles/filedetails/?id={_selected.WorkshopId}") { UseShellExecute = true });
        }
        catch { /* best effort */ }
    }

    // Opt-in read-only smoke check. Never applies a playset, writes disabled.txt, clones a save, or launches the game.
    private void VerifyUi()
    {
        foreach (var view in new[] { "Dashboard", "Mods", "Compatibility", "Playsets", "Logs" })
        {
            ShowView(view);
            Root.UpdateLayout();
            App.Log($"VERIFY view={view} initialized");
        }
        SearchBox.Text = "__skyve_no_matching_mod__";
        ApplyFilter();
        if (_filteredMods.Count != 0) throw new InvalidOperationException("Search filter failed");
        SearchBox.Text = "";
        ApplyFilter();
        if (_filteredMods.Count != _allMods.Count) throw new InvalidOperationException("Filter reset failed");
        if (_allMods.Count > 0)
        {
            ModsGrid.SelectedItem = _allMods[0];
            if (_selected?.Id != _allMods[0].Id) throw new InvalidOperationException("Inspector selection failed");
            bool enabled = _allMods[0].Enabled;
            _allMods[0].Enabled = !enabled;
            if (!_allMods[0].IsDirty) throw new InvalidOperationException("Staging failed");
            RevertButton_Click(this, new RoutedEventArgs());
            if (_allMods[0].Enabled != enabled || _allMods.Any(m => m.IsDirty)) throw new InvalidOperationException("Revert failed");
        }
        if (PlaysetList.Items.Count > 0) PlaysetList.SelectedIndex = 0;
        _ = CreateInputDialog("Verification", "Name");
        ShowView("Dashboard");
        App.Log($"VERIFY PASS five views, search, inspector, stage/revert, playset diff, dialog XamlRoot; hwnd={WinRT.Interop.WindowNative.GetWindowHandle(this)}; no game configuration writes");
    }

    private Task<ContentDialogResult> ShowMessageAsync(string message, string title, bool confirm)
    {
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = title,
            Content = new ScrollViewer { Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 680 } },
            CloseButtonText = confirm ? "Cancel" : "OK", PrimaryButtonText = confirm ? "Confirm" : "",
            DefaultButton = confirm ? ContentDialogButton.Close : ContentDialogButton.None };
        return dialog.ShowAsync().AsTask();
    }

    private ContentDialog CreateInputDialog(string title, string placeholder) => new()
    {
        XamlRoot = Root.XamlRoot, Title = title, Content = new TextBox { PlaceholderText = placeholder, MinWidth = 280 },
        PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary
    };
}

internal static class Brushes
{
    public static Brush Crimson => new SolidColorBrush(Microsoft.UI.Colors.Crimson);
    public static Brush Firebrick => new SolidColorBrush(Microsoft.UI.Colors.Firebrick);
    public static Brush DarkOrange => new SolidColorBrush(Microsoft.UI.Colors.DarkOrange);
    public static Brush MediumSeaGreen => new SolidColorBrush(Microsoft.UI.Colors.MediumSeaGreen);
    public static Brush SlateGray => new SolidColorBrush(Microsoft.UI.Colors.SlateGray);
}
