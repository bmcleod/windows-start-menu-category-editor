using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using StartMenuCategoryEditor.Models;
using StartMenuCategoryEditor.Services;

namespace StartMenuCategoryEditor;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly StartMenuRegistryService _registryService = new();
    private readonly AppActionService _actionService = new();
    private readonly ObservableCollection<StartMenuAppItem> _allApps = new();
    private readonly ObservableCollection<CategoryDefinition> _sidebarCategories = new();
    private ICollectionView? _appsView;

    private Point _dragStartPoint;
    private bool _isLoading = true;
    private bool _needsStartMenuRestart;
    private bool _justRestarted;
    private string _sortProperty = nameof(StartMenuAppItem.DisplayName);
    private ListSortDirection _sortDirection = ListSortDirection.Ascending;

    public IReadOnlyList<CategoryDefinition> AssignableCategories => StartMenuCategories.BuiltIn;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        _sidebarCategories.Add(StartMenuCategories.All);
        foreach (var cat in StartMenuCategories.BuiltIn)
        {
            _sidebarCategories.Add(cat);
        }

        CategoryListBox.ItemsSource = _sidebarCategories;
        BulkCategoryCombo.ItemsSource = AssignableCategories;
        BulkCategoryCombo.SelectedIndex = 0;

        _appsView = CollectionViewSource.GetDefaultView(_allApps);
        _appsView.Filter = FilterAppItem;
        ApplySort();
        AppsListBox.ItemsSource = _appsView;

        LoadFromRegistry();
        _isLoading = true;
        CategoryListBox.SelectedIndex = 0;
        _isLoading = false;
        _appsView?.Refresh();
        RefreshCountsAndButtons();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        EnableDarkTitleBar();
    }

    private void EnableDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int useDark = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
            }
        }
        catch
        {
            // Ignore on older Windows builds
        }
    }

    private void LoadFromRegistry()
    {
        _isLoading = true;
        try
        {
            _allApps.Clear();
            var loaded = _registryService.LoadApps();
            foreach (var item in loaded)
            {
                item.PropertyChanged += AppItem_PropertyChanged;
                _allApps.Add(item);
            }

            RefreshCountsAndButtons();
            _appsView?.Refresh();
            StatusText.Text = $"Loaded {_allApps.Count} apps from Registry & shell:AppsFolder.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to read Start Menu categories:\n{ex.Message}",
                "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "Error loading registry data.";
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void ApplySort()
    {
        if (_appsView == null) return;

        using (_appsView.DeferRefresh())
        {
            _appsView.SortDescriptions.Clear();
            _appsView.SortDescriptions.Add(new SortDescription(_sortProperty, _sortDirection));
            if (_sortProperty != nameof(StartMenuAppItem.DisplayName))
            {
                _appsView.SortDescriptions.Add(new SortDescription(nameof(StartMenuAppItem.DisplayName), ListSortDirection.Ascending));
            }
        }

        UpdateSortHeaderLabels();
    }

    private void UpdateSortHeaderLabels()
    {
        string arrow = _sortDirection == ListSortDirection.Ascending ? " ▲" : " ▼";

        SortNameHeader.Content = "APPLICATION" + (_sortProperty == nameof(StartMenuAppItem.DisplayName) ? arrow : "");
        SortTypeHeader.Content = "TYPE" + (_sortProperty == nameof(StartMenuAppItem.AppTypeLabel) ? arrow : "");
        SortCategoryHeader.Content = "START MENU CATEGORY" + (_sortProperty == nameof(StartMenuAppItem.CategoryName) ? arrow : "");
        SortIdHeader.Content = "RAW ID" + (_sortProperty == nameof(StartMenuAppItem.CategoryId) ? arrow : "");
    }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string prop) return;

        if (_sortProperty == prop)
        {
            _sortDirection = _sortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;
        }
        else
        {
            _sortProperty = prop;
            _sortDirection = ListSortDirection.Ascending;
        }

        ApplySort();
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void AppItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isLoading) return;
        if (e.PropertyName is nameof(StartMenuAppItem.CategoryId) or nameof(StartMenuAppItem.IsModified))
        {
            _justRestarted = false;
            RefreshCountsAndButtons();
        }
    }

    private bool FilterAppItem(object obj)
    {
        if (obj is not StartMenuAppItem item) return false;

        if (InstalledOnlyCheck.IsChecked == true && !item.IsInstalled)
            return false;

        if (ModifiedOnlyCheck.IsChecked == true && !item.IsModified)
            return false;

        if (CategoryListBox.SelectedItem is CategoryDefinition selectedCat && !selectedCat.IsAllFilter)
        {
            if (!selectedCat.MatchesId(item.CategoryId))
                return false;
        }

        string query = SearchBox.Text.Trim();
        if (!string.IsNullOrEmpty(query))
        {
            bool matchName = item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase);
            bool matchId = item.AppId.Contains(query, StringComparison.OrdinalIgnoreCase);
            bool matchCat = item.CategoryName.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (!matchName && !matchId && !matchCat)
                return false;
        }

        return true;
    }

    private void RefreshCountsAndButtons()
    {
        if (InstalledOnlyCheck == null || SaveButton == null || RevertButton == null || CountSummaryText == null)
            return;

        bool installedOnly = InstalledOnlyCheck.IsChecked == true;
        var scoped = installedOnly ? _allApps.Where(a => a.IsInstalled).ToList() : _allApps.ToList();

        StartMenuCategories.All.ItemCount = scoped.Count;
        foreach (var cat in StartMenuCategories.BuiltIn)
        {
            cat.ItemCount = scoped.Count(a => cat.MatchesId(a.CategoryId));
        }

        int modifiedCount = _allApps.Count(a => a.IsModified);
        SaveButton.IsEnabled = modifiedCount > 0;
        RevertButton.IsEnabled = modifiedCount > 0;
        SaveButton.Content = modifiedCount > 0 ? $"Save Changes ({modifiedCount})" : "Save Changes";

        int visibleCount = _appsView?.Cast<object>().Count() ?? 0;
        CountSummaryText.Text = $"Showing {visibleCount} of {scoped.Count} apps • {modifiedCount} unsaved";

        UpdateWorkflowIndicators(modifiedCount);
    }

    private void UpdateWorkflowIndicators(int modifiedCount)
    {
        if (Step1Badge == null || Step2Badge == null || Step3Badge == null || RestartStartMenuButton == null)
            return;

        // Default inactive styling
        var inactiveBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#222228"));
        var inactiveBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34343D"));
        var mutedBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#82828E"));
        var secondaryBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B4B4BC"));

        var activeBlueBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#213049"));
        var activeBlueBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3B82F6"));
        var activeBlueNum = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#93C5FD"));

        var doneGreenBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#132A23"));
        var doneGreenBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#10B981"));
        var doneGreenText = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6EE7B7"));

        var primaryText = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F4F4F5"));

        // Reset all steps
        SetStepStyle(Step1Badge, Step1Number, Step1Text, inactiveBg, inactiveBorder, mutedBrush, secondaryBrush, "1", "Reassign Apps");
        SetStepStyle(Step2Badge, Step2Number, Step2Text, inactiveBg, inactiveBorder, mutedBrush, secondaryBrush, "2", "Save Changes");
        SetStepStyle(Step3Badge, Step3Number, Step3Text, inactiveBg, inactiveBorder, mutedBrush, secondaryBrush, "3", "Restart Start Menu");

        if (modifiedCount > 0)
        {
            // Step 1 done, Step 2 active!
            SetStepStyle(Step1Badge, Step1Number, Step1Text, doneGreenBg, doneGreenBorder, doneGreenText, doneGreenText, "✓", "Apps Reassigned");
            SetStepStyle(Step2Badge, Step2Number, Step2Text, activeBlueBg, activeBlueBorder, activeBlueNum, primaryText, "2", $"Save Changes ({modifiedCount})");

            RestartStartMenuButton.Style = (Style)Application.Current.Resources["SecondaryButton"];
            RestartStartMenuButton.Content = "Restart Start Menu";
            WorkflowHintText.Foreground = activeBlueNum;
            WorkflowHintText.Text = $"Next: Click 'Save Changes ({modifiedCount})' to write your edits to the Windows Registry.";
        }
        else if (_needsStartMenuRestart)
        {
            // Step 1 & 2 done, Step 3 active with pulsing emerald glow!
            SetStepStyle(Step1Badge, Step1Number, Step1Text, doneGreenBg, doneGreenBorder, doneGreenText, doneGreenText, "✓", "Apps Reassigned");
            SetStepStyle(Step2Badge, Step2Number, Step2Text, doneGreenBg, doneGreenBorder, doneGreenText, doneGreenText, "✓", "Saved to Registry");
            SetStepStyle(Step3Badge, Step3Number, Step3Text, doneGreenBg, doneGreenBorder, doneGreenText, primaryText, "3", "Restart Start Menu");

            RestartStartMenuButton.Style = (Style)Application.Current.Resources["ActionPulseButton"];
            RestartStartMenuButton.Content = "Restart Start Menu ●";
            WorkflowHintText.Foreground = doneGreenText;
            WorkflowHintText.Text = "Saved! Click 'Restart Start Menu' so Windows applies your updated categories.";
        }
        else if (_justRestarted)
        {
            // All 3 steps complete!
            SetStepStyle(Step1Badge, Step1Number, Step1Text, doneGreenBg, doneGreenBorder, doneGreenText, doneGreenText, "✓", "Apps Reassigned");
            SetStepStyle(Step2Badge, Step2Number, Step2Text, doneGreenBg, doneGreenBorder, doneGreenText, doneGreenText, "✓", "Saved to Registry");
            SetStepStyle(Step3Badge, Step3Number, Step3Text, doneGreenBg, doneGreenBorder, doneGreenText, doneGreenText, "✓", "Start Menu Restarted");

            RestartStartMenuButton.Style = (Style)Application.Current.Resources["SecondaryButton"];
            RestartStartMenuButton.Content = "Restart Start Menu";
            WorkflowHintText.Foreground = doneGreenText;
            WorkflowHintText.Text = "All done! Press the Windows key to see your updated Start Menu categories.";
        }
        else
        {
            // Idle / Step 1 active
            SetStepStyle(Step1Badge, Step1Number, Step1Text, activeBlueBg, activeBlueBorder, activeBlueNum, primaryText, "1", "Reassign Apps");
            RestartStartMenuButton.Style = (Style)Application.Current.Resources["SecondaryButton"];
            RestartStartMenuButton.Content = "Restart Start Menu";
            WorkflowHintText.Foreground = secondaryBrush;
            WorkflowHintText.Text = "Use the dropdowns or drag apps onto a category on the left.";
        }
    }

    private static void SetStepStyle(
        Border badge, TextBlock num, TextBlock text,
        Brush bg, Brush border, Brush numFg, Brush textFg,
        string numLabel, string textLabel)
    {
        badge.Background = bg;
        badge.BorderBrush = border;
        num.Foreground = numFg;
        num.Text = numLabel;
        text.Foreground = textFg;
        text.Text = textLabel;
    }

    private void FilterControls_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _appsView?.Refresh();
        RefreshCountsAndButtons();
    }

    private void CategoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        _appsView?.Refresh();
        RefreshCountsAndButtons();
    }

    private void RowCategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        RefreshCountsAndButtons();
    }

    private void AppsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = AppsListBox.SelectedItems.Cast<StartMenuAppItem>().ToList();
        int count = selected.Count;

        BulkSelectionLabel.Text = count == 1 ? "1 selected" : $"{count} selected";
        BulkMoveButton.IsEnabled = count > 0;
        SetRawIdButton.IsEnabled = count > 0;

        bool single = count == 1;
        LaunchButton.IsEnabled = single;
        OpenFolderButton.IsEnabled = single;
        WebSearchButton.IsEnabled = single;
        CopyAppPathButton.IsEnabled = single;
        CopyPathButton.IsEnabled = single;
        UninstallButton.IsEnabled = single;

        if (single)
        {
            RawIdTextBox.Text = selected[0].CategoryId.ToString();
        }
        else if (count == 0)
        {
            RawIdTextBox.Text = "";
        }
    }

    private void BulkMoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (BulkCategoryCombo.SelectedItem is not CategoryDefinition targetCat) return;
        var selected = AppsListBox.SelectedItems.Cast<StartMenuAppItem>().ToList();
        if (selected.Count == 0) return;

        foreach (var app in selected)
        {
            app.CategoryId = targetCat.PrimaryId;
        }

        _appsView?.Refresh();
        RefreshCountsAndButtons();
        StatusText.Text = $"Moved {selected.Count} app(s) to {targetCat.Name} (ID {targetCat.PrimaryId}). Click Save Changes to apply.";
    }

    private void SetRawIdButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(RawIdTextBox.Text.Trim(), out int rawId) || rawId < 0)
        {
            MessageBox.Show("Please enter a valid non-negative integer for the Category DWORD ID.",
                "Invalid ID", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var selected = AppsListBox.SelectedItems.Cast<StartMenuAppItem>().ToList();
        if (selected.Count == 0) return;

        foreach (var app in selected)
        {
            app.CategoryId = rawId;
        }

        _appsView?.Refresh();
        RefreshCountsAndButtons();
        StatusText.Text = $"Set Category ID to {rawId} for {selected.Count} app(s). Click Save Changes to apply.";
    }

    private void CopyPathButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListBox.SelectedItem is not StartMenuAppItem item) return;
        Clipboard.SetText(item.FullRegistryPath);
        StatusText.Text = $"Copied registry path: {item.FullRegistryPath}";
    }

    private void AppsListBox_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Select the row under the cursor on right-click so the context menu acts on it
        var itemContainer = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (itemContainer != null && !itemContainer.IsSelected)
        {
            AppsListBox.SelectedItems.Clear();
            itemContainer.IsSelected = true;
            itemContainer.Focus();
        }
    }

    private void AppContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var item = AppsListBox.SelectedItem as StartMenuAppItem;
        bool hasSingle = item != null && AppsListBox.SelectedItems.Count == 1;

        CtxLaunch.IsEnabled = hasSingle;
        CtxOpenFolder.IsEnabled = hasSingle;
        CtxWebSearch.IsEnabled = hasSingle;
        CtxCopyAppPath.IsEnabled = hasSingle;
        CtxCopyRegPath.IsEnabled = hasSingle;
        CtxUninstall.IsEnabled = hasSingle;

        if (hasSingle && item != null)
        {
            CtxWebSearch.Header = $"🌐   Search Web for \"{item.DisplayName}\"";
        }
        else
        {
            CtxWebSearch.Header = "🌐   Search Web...";
        }
    }

    private void LaunchApp_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListBox.SelectedItem is not StartMenuAppItem item) return;
        try
        {
            _actionService.LaunchApp(item);
            StatusText.Text = $"Launched '{item.DisplayName}'.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not launch '{item.DisplayName}':\n{ex.Message}",
                "Launch Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListBox.SelectedItem is not StartMenuAppItem item) return;
        try
        {
            if (_actionService.OpenContainingFolder(item))
            {
                StatusText.Text = $"Opened folder for '{item.DisplayName}'.";
            }
            else
            {
                MessageBox.Show($"Could not locate an install folder on disk for '{item.DisplayName}'.\n\nApp ID: {item.AppId}",
                    "Folder Not Found", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to open folder:\n{ex.Message}",
                "Open Folder Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void WebSearch_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListBox.SelectedItem is not StartMenuAppItem item) return;
        try
        {
            _actionService.SearchWeb(item);
            StatusText.Text = $"Opened web search for '{item.DisplayName}'.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to open web search:\n{ex.Message}",
                "Web Search Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyAppPath_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListBox.SelectedItem is not StartMenuAppItem item) return;
        string path = _actionService.GetBestCopyablePath(item);
        Clipboard.SetText(path);
        StatusText.Text = $"Copied path: {path}";
    }

    private void UninstallApp_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListBox.SelectedItem is not StartMenuAppItem item) return;
        try
        {
            string result = _actionService.UninstallApp(item);
            StatusText.Text = result;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to uninstall '{item.DisplayName}':\n{ex.Message}",
                "Uninstall Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            int saved = _registryService.SaveChanges(_allApps);
            if (saved > 0)
            {
                _needsStartMenuRestart = true;
                _justRestarted = false;
            }
            _appsView?.Refresh();
            RefreshCountsAndButtons();
            StatusText.Text = $"Saved {saved} change(s) to the Windows Registry. Click 'Restart Start Menu' to apply.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to save changes to the registry:\n{ex.Message}",
                "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RevertButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var app in _allApps.Where(a => a.IsModified))
        {
            app.RevertChanges();
        }
        _appsView?.Refresh();
        RefreshCountsAndButtons();
        StatusText.Text = "Reverted all unsaved changes.";
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        if (_allApps.Any(a => a.IsModified))
        {
            var res = MessageBox.Show("You have unsaved changes. Reload from the registry and discard them?",
                "Confirm Reload", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (res != MessageBoxResult.Yes) return;
        }

        LoadFromRegistry();
    }

    private void BackupButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export Start Menu Categories Backup",
            Filter = "JSON Backup (*.json)|*.json",
            FileName = $"StartMenuCategories_{DateTime.Now:yyyyMMdd_HHmm}.json"
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                _registryService.ExportBackup(dlg.FileName, _allApps);
                StatusText.Text = $"Backup exported to {dlg.FileName}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to export backup:\n{ex.Message}",
                    "Backup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Restore Start Menu Categories Backup",
            Filter = "JSON Backup (*.json)|*.json"
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                int updated = _registryService.ApplyBackup(dlg.FileName, _allApps);
                _appsView?.Refresh();
                RefreshCountsAndButtons();
                StatusText.Text = updated > 0
                    ? $"Loaded {updated} change(s) from backup. Click Save Changes to write to the Registry."
                    : "Backup matched current categories (no changes needed).";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to restore backup:\n{ex.Message}",
                    "Restore Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void RestartStartMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (_allApps.Any(a => a.IsModified))
        {
            var res = MessageBox.Show("You have unsaved changes. Save them before restarting Start Menu?",
                "Unsaved Changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (res == MessageBoxResult.Cancel) return;
            if (res == MessageBoxResult.Yes)
            {
                SaveButton_Click(sender, e);
            }
        }

        bool restarted = _registryService.RestartStartMenuHost();
        _needsStartMenuRestart = false;
        _justRestarted = true;
        RefreshCountsAndButtons();
        StatusText.Text = restarted
            ? "Restarted StartMenuExperienceHost. Press the Windows key to see your updated categories."
            : "StartMenuExperienceHost was not running. Press the Windows key to launch Start with updated categories.";
    }

    // --- DRAG AND DROP FROM APP LIST TO SIDEBAR CATEGORIES ---

    private void AppsListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
    }

    private void AppsListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;

        // Don't start a drag if the user is interacting with the inline ComboBox
        if (FindAncestor<ComboBox>(e.OriginalSource as DependencyObject) != null)
            return;

        Point currentPos = e.GetPosition(null);
        Vector diff = _dragStartPoint - currentPos;

        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            var selected = AppsListBox.SelectedItems.Cast<StartMenuAppItem>().ToList();
            if (selected.Count == 0) return;

            var data = new DataObject("StartMenuAppItems", selected);
            DragDrop.DoDragDrop(AppsListBox, data, DragDropEffects.Move);
        }
    }

    private void CategoryItem_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is ListBoxItem item && item.DataContext is CategoryDefinition cat &&
            !cat.IsAllFilter && e.Data.GetDataPresent("StartMenuAppItems"))
        {
            cat.IsDragOver = true;
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void CategoryItem_DragOver(object sender, DragEventArgs e)
    {
        if (sender is ListBoxItem item && item.DataContext is CategoryDefinition cat &&
            !cat.IsAllFilter && e.Data.GetDataPresent("StartMenuAppItems"))
        {
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void CategoryItem_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is ListBoxItem item && item.DataContext is CategoryDefinition cat)
        {
            cat.IsDragOver = false;
        }
    }

    private void CategoryItem_Drop(object sender, DragEventArgs e)
    {
        if (sender is not ListBoxItem item || item.DataContext is not CategoryDefinition cat)
            return;

        cat.IsDragOver = false;
        if (cat.IsAllFilter || !e.Data.GetDataPresent("StartMenuAppItems"))
            return;

        if (e.Data.GetData("StartMenuAppItems") is List<StartMenuAppItem> droppedApps && droppedApps.Count > 0)
        {
            foreach (var app in droppedApps)
            {
                app.CategoryId = cat.PrimaryId;
            }

            _appsView?.Refresh();
            RefreshCountsAndButtons();
            StatusText.Text = $"Dropped {droppedApps.Count} app(s) into {cat.Name} (ID {cat.PrimaryId}). Click Save Changes to apply.";
        }

        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        int pending = _allApps.Count(a => a.IsModified);
        if (pending > 0)
        {
            var res = MessageBox.Show(
                $"You have {pending} unsaved category change(s). Exit without saving?",
                "Unsaved Changes", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (res != MessageBoxResult.Yes)
            {
                e.Cancel = true;
            }
        }
    }
}
