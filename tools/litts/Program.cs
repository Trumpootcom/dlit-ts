using Avalonia;
using Avalonia.Styling;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;

using static LitTS.LayoutConfig;

namespace LitTS;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<PlannerApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class PlannerApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        using var stream = typeof(PlannerApp).Assembly.GetManifestResourceStream("LitTS.app_icon.ico")!;
        var icon = new WindowIcon(stream);
        Styles.Add(new Avalonia.Styling.Style(selector => selector.Is<Window>())
        {
            Setters = { new Avalonia.Styling.Setter(Window.IconProperty, icon) }
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                var root = desktop.Args?.FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, "..", "..");
                var snapLeft = desktop.Args?.Contains("--snap-left") == true;
                desktop.MainWindow = new PlannerWindow(new PlannerStore(Path.GetFullPath(root)),
                    snapLeft || desktop.Args?.Contains("--left-half") == true, snapLeft);
            }
            catch (Exception error)
            {
                desktop.MainWindow = new Window { Title = "Cannot open LitTS", Width = 600, Height = 240,
                    Content = new TextBlock { Text = error.Message, Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap } };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed partial class PlannerWindow : Window
{
    private readonly PlannerStore store;
    private readonly ListBox services = new();
    private readonly ListBox order = new();
    private readonly ListBox results = new();
    private readonly ListBox templates = new() { Height = TemplateListHeight, Padding = new Thickness(0) };
    private readonly HashSet<string> selectedBooks = new();
    private readonly ComboBox sort = new();
    private readonly TextBox name = new() { PlaceholderText = "Service name", Width = 220 };
    private readonly TextBox date = new() { PlaceholderText = "yyyy-MM-dd", Width = 135 };
    private readonly TextBox search = new() { PlaceholderText = "Search number, title or first line" };
    private readonly CheckBox midi = new() { Content = "MIDI" };
    private readonly CheckBox image = new() { Content = "Images" };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private sealed record HistoryEntry(Service Draft, int SelectedIndex);
    private readonly Stack<HistoryEntry> undo = new();
    private readonly Stack<HistoryEntry> redo = new();
    private Service draft = null!;
    private Service? baseline;
    private string? editingTemplate;
    private readonly TextBox templateName = new() { IsVisible = false };
    private readonly MenuItem saveCommand = new() { Header = "Save" };
    private readonly MenuItem email = new() { Header = "Send Email" };
    private bool updating;
    private int dragIndex = -1;
    private bool confirming;
    private bool closeApproved;

    private static Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(10, 7) };
        button.Click += (_, _) => action();
        return button;
    }

    private static StackPanel Row(params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }


    private static Border ListHeading(string title) => new()
    {
        Background = Brown, CornerRadius = new CornerRadius(PaneRadius, PaneRadius, 0, 0),
        Height = TitleBarHeight,
        Padding = new Thickness(TitlePaddingX, TitlePaddingY),
        Child = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Text = title, FontSize = TitleFontSize, FontWeight = TitleWeight, Foreground = ServiceCream
        }
    };

    private const double ScrollbarWidth = 16;
    private const double ListSideBorder = 2;

    private static Grid ListArea(ListBox list)
    {
        // Draw the divider independently of the scrollbar theme, even when scrolling is disabled.
        var divider = new Border
        {
            Width = 1, Background = Brown, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, ScrollbarWidth + ListSideBorder, 0),
            IsHitTestVisible = false
        };
        return new Grid { Children = { list, divider } };
    }

    private static Border ListFooter() => new()
    {
        Background = Brown, Height = PaneRadius,
        CornerRadius = new CornerRadius(0, 0, PaneRadius, PaneRadius)
    };

    private static Border Options(params Control[] controls)
    {
        var rows = new StackPanel { Spacing = ControlRowGap };
        foreach (var control in controls) rows.Children.Add(control);
        return new Border
        {
            Background = ListCream, BorderBrush = Brown, BorderThickness = new Thickness(2, 0, 2, 1),
            Padding = new Thickness(6, 4), Child = rows
        };
    }

    private DockPanel Pane(string title, ListBox list, Control? options = null)
    {
        var panel = new DockPanel
        {
            Margin = new Thickness(PaneMargin, list == order ? HeadingGap : PaneMargin,
                PaneMargin, list == services ? 0 : PaneMargin)
        };
        void DockTop(Control control)
        {
            DockPanel.SetDock(control, Dock.Top);
            panel.Children.Add(control);
        }

        var heading = ListHeading(title);
        if (list == services)
        {
            DockTop(new StackPanel { Children = { ListHeading("Service templates"), ListArea(templates), ListFooter() } });
            heading.Margin = new Thickness(0, HeadingGap, 0, 0);
        }
        DockTop(heading);
        if (options != null) DockTop(options);
        var footer = ListFooter();
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        panel.Children.Add(ListArea(list));
        return panel;
    }

    private Control HymnalFilters()
    {
        const int bookHeight = ShowHymnalThumbnails ? 100 : 180;
        var shelf = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = ShowHymnalThumbnails ? 6 : 0,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var folders = store.Songs.Select(song => song.Item.HymnalFolder).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(folder => folder.ToUpperInvariant() switch
            {
                "LITURGY" => 1,
                "TEMPLATE" => 2,
                _ => 0
            })
            .ThenBy(folder => folder, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            selectedBooks.Add(folder);
            var box = new CheckBox
            {
                IsChecked = true, HorizontalAlignment = HorizontalAlignment.Center,
                MinWidth = 0, Padding = new Thickness(0)
            };
            Avalonia.Automation.AutomationProperties.SetName(box, folder);
            box.IsCheckedChanged += (_, _) =>
            {
                if (box.IsChecked == true) selectedBooks.Add(folder);
                else selectedBooks.Remove(folder);
                Filter();
            };
            var path = store.BookImagePath(folder);
            using var stream = File.Exists(path) ? File.OpenRead(path) : null;
            Control bookImage = stream != null
                ? new Image
                {
                    Source = Avalonia.Media.Imaging.Bitmap.DecodeToHeight(stream, bookHeight * 2),
                    Height = bookHeight, Stretch = Stretch.Uniform
                }
                : new TextBlock { Text = folder, Width = 72, TextWrapping = TextWrapping.Wrap };
            bookImage.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(bookImage).Properties.IsLeftButtonPressed)
                    box.IsChecked = box.IsChecked != true;
            };
            var book = new StackPanel { Spacing = 2, Children = { bookImage, box } };
            ToolTip.SetTip(book, folder);
            shelf.Children.Add(book);
        }
        return new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Child = shelf };
    }

    public PlannerWindow(PlannerStore store, bool leftHalf, bool snapLeft)
    {
        Background = WindowBackground;
        this.store = store;
        ConfigureCards();
        Width = 1410;
        Height = 860;
        MinWidth = 1200;
        MinHeight = 600;
        templates.ItemsSource = store.Templates.Keys.ToList();
        templates.SelectedIndex = 0;
        sort.ItemsSource = new[] { "Number", "Least recently used", "Most recently used" };
        sort.SelectedIndex = 0;
        sort.HorizontalAlignment = HorizontalAlignment.Stretch;
        templates.DoubleTapped += async (_, _) => await Create();
        foreach (var list in new[] { services, templates, order, results })
        {
            ScrollViewer.SetVerticalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Visible);
            ScrollViewer.SetAllowAutoHide(list, false);
        }
        var panes = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{LeftColumnWidth},*"),
            RowDefinitions = new RowDefinitions($"{BrowserPercent}*,{100 - BrowserPercent}*")
        };
        var browser = Pane("Services", services);
        saveCommand.Click += (_, _) => Save();
        templateName.TextChanged += (_, _) => UpdateDetails();
        email.Click += async (_, _) => await SendEmail(email);
        var export = Command("Export", Export);
        export.Bind(IsEnabledProperty, email.GetObservable(IsEnabledProperty));
        var divider = new Separator();
        divider.Bind(IsVisibleProperty, email.GetObservable(IsVisibleProperty));
        export.Bind(IsVisibleProperty, email.GetObservable(IsVisibleProperty));
        var actions = MenuButton("Order of worship actions");
        actions.Flyout = new MenuFlyout
        {
            ItemsSource = new Control[]
            {
                saveCommand, Command("Undo", () => History(undo, redo)),
                Command("Redo", () => History(redo, undo)), Command("Revert", Revert),
                divider, email, export
            }
        };

        var details = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6
        };
        name.Width = double.NaN;
        Grid.SetColumn(name, 1);
        Grid.SetColumn(actions, 2);
        details.Children.Add(date);
        details.Children.Add(name);
        details.Children.Add(actions);
        var templateFields = new StackPanel
        {
            Spacing = 4,
            Children = { new TextBlock { Text = "Template name" }, templateName,
                new TextBlock { Text = "Default service name" } }
        };
        templateFields.Bind(IsVisibleProperty, templateName.GetObservable(IsVisibleProperty));
        var editor = Pane("Order of worship", order, Options(templateFields, details));
        order.ContextMenu = new ContextMenu { ItemsSource = new[] { PlaceholderCommand() } };
        var libraryFilters = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8
        };
        var filters = Row(midi, image, sort);
        Grid.SetColumn(filters, 1);
        libraryFilters.Children.Add(search);
        libraryFilters.Children.Add(filters);
        var picker = Pane("Music library", results, Options(HymnalFilters(), libraryFilters));
        Grid.SetRow(editor, 1);
        Grid.SetColumn(picker, 1);
        Grid.SetRowSpan(picker, 2);
        panes.Children.Add(browser);
        panes.Children.Add(editor);
        panes.Children.Add(picker);
        var layout = new DockPanel { Margin = new Thickness(WindowMargin) };
        DockPanel.SetDock(status, Dock.Bottom);
        status.Margin = new Thickness(8);
        layout.Children.Add(status);
        layout.Children.Add(panes);
        if (leftHalf) ConfigureLeftHalf(layout, snapLeft);
        else Content = layout;

        services.DoubleTapped += async (_, _) => await Open();
        results.DoubleTapped += (_, _) => Replace();
        name.TextChanged += (_, _) => UpdateDetails();
        date.TextChanged += (_, _) => UpdateDetails();
        search.TextChanged += (_, _) => Filter();
        sort.SelectionChanged += (_, _) => Filter();
        midi.IsCheckedChanged += (_, _) => Filter();
        image.IsCheckedChanged += (_, _) => Filter();
        order.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Source is Visual visual && visual.FindAncestorOfType<Button>(true) != null)
            {
                dragIndex = -1;
                return;
            }
            dragIndex = e.GetCurrentPoint(order).Properties.IsLeftButtonPressed ? RowAt(e) : -1;
        }, RoutingStrategies.Tunnel, true);
        order.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            var target = RowAt(e);
            if (dragIndex >= 0 && target >= 0 && target != dragIndex)
            {
                order.SelectedIndex = dragIndex;
                Move(target);
            }
            dragIndex = -1;
        }, RoutingStrategies.Tunnel, true);
        Closing += async (_, e) =>
        {
            if (closeApproved || !HasChanges) return;
            e.Cancel = true;
            if (await CanLeave())
            {
                closeApproved = true;
                Close();
            }
        };
        services.ItemsSource = store.Services.ToList();
        if (store.Services.FirstOrDefault() is { } latest) LoadService(latest);
        else if (templates.SelectedItem != null) StartFromTemplate();
        else LoadService(new Service(DateOnly.FromDateTime(DateTime.Today), "New Service", [],
            Guid.NewGuid().ToString(), "New Service", "", ""), true);
    }

    private void ConfigureLeftHalf(Control workspace, bool snapLeft)
    {
        // Keep the three panes usable when half the work area is smaller than the normal minimum.
        var normalWidth = MinWidth;
        var normalHeight = MinHeight;
        MinWidth = 0;
        MinHeight = 0;
        var layout = new LayoutTransformControl { Child = workspace };
        Content = layout;
        SizeChanged += (_, e) =>
        {
            var scale = Math.Min(1, Math.Min(e.NewSize.Width / normalWidth, e.NewSize.Height / normalHeight));
            if (scale > 0) layout.LayoutTransform = new ScaleTransform(scale, scale);
        };
        Opened += async (_, _) =>
        {
            if (snapLeft && OperatingSystem.IsWindows())
            {
                // Let Windows finish activating the new window before checking focus.
                await Avalonia.Threading.Dispatcher.Yield(Avalonia.Threading.DispatcherPriority.Background);
                if (!IsVisible) return;
                var originalPosition = Position;
                var originalSize = ClientSize;
                if (WindowsSnap.TryLeft(this))
                {
                    // Leave native Snap (or a manual resize) alone. Fall back if Windows ignored the shortcut.
                    await Task.Delay(500);
                    if (!IsVisible || Position != originalPosition || ClientSize != originalSize) return;
                }
            }
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen == null) return;
            var area = screen.WorkingArea;
            var frame = FrameSize ?? ClientSize;
            Width = area.Width / 2 / screen.Scaling - (frame.Width - ClientSize.Width);
            Height = area.Height / screen.Scaling - (frame.Height - ClientSize.Height);
            Position = area.Position;
        };
    }

    private int RowAt(PointerEventArgs e)
    {
        var visual = order.InputHitTest(e.GetPosition(order)) as Visual;
        var row = visual?.FindAncestorOfType<ListBoxItem>(true);
        return row == null ? -1 : order.IndexFromContainer(row);
    }

    private bool HasChanges => draft != baseline || !DateComplete;

    private async Task<bool> CanLeave()
    {
        if (!HasChanges) return true;
        if (confirming) return false;
        confirming = true;
        try
        {
            var dialog = new Window
            {
                Title = "Unsaved changes", Width = 440, SizeToContent = SizeToContent.Height,
                CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var cancel = ActionButton("Cancel", () => dialog.Close("cancel"));
            cancel.IsCancel = true;
            dialog.Content = new StackPanel
            {
                Margin = new Thickness(22), Spacing = 18,
                Children =
                {
                    new TextBlock { Text = $"Save changes to {DocumentName}?", TextWrapping = TextWrapping.Wrap },
                    Row(ActionButton("Save", () => dialog.Close("save")),
                        ActionButton("Discard", () => dialog.Close("discard")), cancel)
                }
            };
            var decision = await dialog.ShowDialog<string?>(this);
            if (decision == "discard" || (decision == "save" && Save())) return true;
            services.SelectedItem = editingTemplate == null ? baseline : null;
            return false;
        }
        finally { confirming = false; }
    }

    private async Task Open()
    {
        if (services.SelectedItem is not Service service || (editingTemplate == null && service.Id == draft.Id)) return;
        if (await CanLeave()) LoadService(service);
    }

    private async Task SaveAsTemplate(Service service)
    {
        var source = editingTemplate == null && service.Id == draft.Id ? draft : service;
        if (string.IsNullOrWhiteSpace(source.ServiceName))
        {
            status.Text = "Enter a service name before saving a template.";
            return;
        }
        var dialog = new Window
        {
            Title = "Save As Template", Width = 420, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var title = new TextBox { Text = source.ServiceName };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var cancel = ActionButton("Cancel", () => dialog.Close(false));
        cancel.IsCancel = true;
        var save = ActionButton("Save As Template", () =>
        {
            var key = title.Text?.Trim() ?? "";
            if (key.Length == 0)
            {
                error.Text = "Enter a template name.";
                return;
            }
            try { store.CreateTemplate(key, source); }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                return;
            }
            dialog.Close(true);
        });
        save.IsDefault = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 10,
            Children = { new TextBlock { Text = "Template name" }, title, error, Row(save, cancel) }
        };
        dialog.Opened += (_, _) => { title.Focus(); title.SelectAll(); };
        if (!await dialog.ShowDialog<bool>(this)) return;
        templates.ItemsSource = store.Templates.Keys.ToList();
        templates.SelectedItem = title.Text!.Trim();
        templates.ScrollIntoView(templates.SelectedIndex);
        status.Text = $"Created template {templates.SelectedItem}.";
    }

    private async Task DeleteService(Service service)
    {
        var active = editingTemplate == null && service.Id == draft.Id;
        if (active && HasChanges)
        {
            status.Text = "Save or revert your service changes before deleting.";
            return;
        }
        var dialog = new Window
        {
            Title = "Delete service", Width = 420, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var cancel = ActionButton("Cancel", () => dialog.Close(false));
        cancel.IsCancel = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = $"Delete the service {service}?", TextWrapping = TextWrapping.Wrap },
                Row(ActionButton("Delete", () => dialog.Close(true)), cancel)
            }
        };
        if (!await dialog.ShowDialog<bool>(this)) return;
        var index = services.SelectedIndex;
        try { store.DeleteService(service); }
        catch (Exception ex)
        {
            status.Text = ex.Message;
            return;
        }
        var remaining = store.Services.ToList();
        services.ItemsSource = remaining;
        if (active)
        {
            if (remaining.Count > 0) LoadService(remaining[Math.Clamp(index, 0, remaining.Count - 1)]);
            else if (templates.SelectedItem != null) StartFromTemplate();
            else LoadService(draft with { Items = [], Id = Guid.NewGuid().ToString() }, true);
        }
        else
        {
            services.SelectedItem = editingTemplate == null ? baseline : null;
            Filter();
        }
        status.Text = $"Deleted {service}.";
        try { store.SaveUsage(); }
        catch (Exception ex) { status.Text = $"Service deleted. Usage cache update failed: {ex.Message}"; }
    }

    private async Task EditTemplate(string key)
    {
        if (editingTemplate == key || !await CanLeave()) return;
        var template = store.Templates[key];
        LoadService(new Service(DateOnly.FromDateTime(DateTime.Today), template.ServiceName,
            template.Items, template.Id, key, template.CreatedAt, template.ModifiedAt), templateKey: key);
    }

    private async Task DeleteTemplate(string key)
    {
        if (editingTemplate == key && HasChanges)
        {
            status.Text = "Save or revert your template changes before deleting.";
            return;
        }
        var dialog = new Window
        {
            Title = "Delete template", Width = 400, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var cancel = ActionButton("Cancel", () => dialog.Close(false));
        cancel.IsCancel = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = $"Delete the template �{key}�?", TextWrapping = TextWrapping.Wrap },
                Row(ActionButton("Delete", () => dialog.Close(true)), cancel)
            }
        };
        if (!await dialog.ShowDialog<bool>(this)) return;
        try
        {
            var index = templates.SelectedIndex;
            store.DeleteTemplate(key);
            templates.ItemsSource = store.Templates.Keys.ToList();
            templates.SelectedIndex = Math.Min(index, store.Templates.Count - 1);
            if (editingTemplate == key)
            {
                if (store.Services.FirstOrDefault() is { } latest) LoadService(latest);
                else if (templates.SelectedItem != null) StartFromTemplate();
                else LoadService(draft with { Items = [], Id = Guid.NewGuid().ToString() }, true);
            }
            status.Text = $"Deleted template {key}.";
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
        }
    }

    private async Task Create()
    {
        if (templates.SelectedItem is not string key) return;
        var source = store.Templates[key];
        if (!await CanLeave()) return;
        // Saving a pending template edit can rename the selected template.
        var template = store.Templates.Values.First(t => t.Id == source.Id);
        templates.SelectedItem = template.Name.Trim();
        SaveService(BuildFromTemplate(template), openAfterSave: true);
    }

    private void StartFromTemplate()
    {
        if (templates.SelectedItem is string key)
            LoadService(BuildFromTemplate(store.Templates[key]), true);
    }

    private Service BuildFromTemplate(ServiceTemplate template)
    {
        var day = DateOnly.FromDateTime(DateTime.Today);
        while (day.DayOfWeek != DayOfWeek.Sunday || store.Services.Any(s => s.ServiceDate == day))
            day = day.AddDays(1);
        var now = DateTime.Now.ToString("O");
        return new Service(day, template.Name, [.. template.Items], Guid.NewGuid().ToString(),
            template.Name, now, now);
    }

    private void Revert()
    {
        if (baseline != null) LoadService(baseline, templateKey: editingTemplate);
        else if (store.Services.FirstOrDefault() is { } latest) LoadService(latest);
        else LoadService(draft with { Items = [] }, true);
    }

    private void LoadService(Service service, bool fresh = false, string? templateKey = null)
    {
        editingTemplate = templateKey;
        templateName.IsVisible = templateKey != null;
        date.IsVisible = email.IsVisible = templateKey == null;
        saveCommand.Header = templateKey == null ? "Save" : "Save Template";
        if (templateKey != null) templates.SelectedItem = templateKey;
        baseline = fresh ? null : service;
        undo.Clear();
        redo.Clear();
        services.SelectedItem = editingTemplate == null ? baseline : null;
        Display(service, 0);
        status.Text = fresh ? "New service · choose a date and save." : "Select a position and a song to replace it, or drag a row to reorder.";
    }

    private void Display(Service service, int index)
    {
        updating = true;
        draft = service;
        if (editingTemplate != null) templateName.Text = service.Name;
        name.Text = service.ServiceName;
        date.Text = service.ServiceDate.ToString("yyyy-MM-dd");
        order.ItemsSource = service.Items;
        order.SelectedIndex = Math.Min(index, service.Items.Length - 1);
        if (order.SelectedIndex >= 0) order.ScrollIntoView(order.SelectedIndex);
        updating = false;
        RefreshTitle();
        Filter();
    }

    private string DocumentName => editingTemplate == null ? draft.ToString() : $"Template - {draft.Name}";
    private void RefreshTitle() => Title = $"LitTS   ·   {DocumentName}" + (draft == baseline ? "" : "   *");

    private bool DateComplete => date.Text == draft.ServiceDate.ToString("yyyy-MM-dd");

    private void UpdateDetails()
    {
        if (updating || draft == null) return;
        if (!DateOnly.TryParseExact(date.Text, "yyyy-MM-dd", out var day))
        {
            status.Text = "Enter the service date as yyyy-MM-dd.";
            Title = "LitTS   ·   *";
            return;
        }
        var edited = draft with { Name = editingTemplate == null ? draft.Name : templateName.Text ?? "", ServiceName = name.Text ?? "", ServiceDate = day };
        if (edited == draft)
        {
            RefreshTitle();
            return;
        }
        undo.Push(new HistoryEntry(draft, order.SelectedIndex));
        redo.Clear();
        draft = edited;
        RefreshTitle();
        Filter();
        status.Text = "Unsaved changes";
    }

    private void History(Stack<HistoryEntry> from, Stack<HistoryEntry> to)
    {
        if (!from.TryPop(out var entry)) return;
        to.Push(new HistoryEntry(draft, order.SelectedIndex));
        Display(entry.Draft, entry.SelectedIndex);
        status.Text = draft == baseline ? "Saved version" : "Unsaved changes";
    }

    private void Edit(Action<List<Entry>> change, int index)
    {
        if (!DateComplete)
        {
            status.Text = "Finish entering the date before editing the order.";
            return;
        }
        var items = draft.Items.ToList();
        change(items);
        undo.Push(new HistoryEntry(draft, order.SelectedIndex));
        redo.Clear();
        Display(draft with { Items = items.ToArray() }, index);
        status.Text = "Unsaved changes";
    }

    private void Insert(Entry item)
    {
        var index = order.SelectedIndex < 0 ? draft.Items.Length : order.SelectedIndex + 1;
        Edit(items => items.Insert(index, item), index);
    }

    private void Remove()
    {
        var index = order.SelectedIndex;
        if (index >= 0) Edit(items => items.RemoveAt(index), index);
    }

    private void Move(int target)
    {
        var index = order.SelectedIndex;
        if (index < 0 || target < 0 || target >= draft.Items.Length) return;
        Edit(items =>
        {
            var entry = items[index];
            items.RemoveAt(index);
            items.Insert(target, entry);
        }, target);
    }

    private sealed record Choice(Entry Item, string? Last)
    {
        public override string ToString() => $"{Item}\n{(Item.HasMidi ? "MIDI  " : "")}{(Item.HasImage ? "Image  " : "")}" +
            (Item.Type == "hymn" ? $"Last used: {Last ?? "Never"}" : Item.Type);
    }

    private void Filter()
    {
        var selected = (results.SelectedItem as Choice)?.Item.Key;
        var day = draft.ServiceDate.ToString("yyyy-MM-dd");
        var query = store.Songs.Where(s =>
            s.Item.HymnalFolder is string folder && selectedBooks.Contains(folder) &&
            (midi.IsChecked != true || s.Item.HasMidi) && (image.IsChecked != true || s.Item.HasImage) &&
            s.Search.Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase))
            .Select(s => new Choice(s.Item, store.Usage.GetValueOrDefault(s.Item.Key)?.Keys
                .LastOrDefault(d => string.CompareOrdinal(d, day) <= 0)));
        var sorted = sort.SelectedIndex switch
        {
            1 => query.OrderBy(c => c.Last),
            2 => query.OrderByDescending(c => c.Last),
            _ => query.OrderBy(c => c.Item.Number)
        };
        var choices = sorted.ThenBy(c => c.Item.Number).ToList();
        results.ItemsSource = choices;
        results.SelectedItem = choices.FirstOrDefault(c => c.Item.Key == selected);
    }

    private async Task AddResource(Entry hymn)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"Add resource for {hymn.Number}",
                FileTypeFilter = [new FilePickerFileType($"{hymn.Number} MIDI and images")
                {
                    Patterns = new[] { "mid", "midi", "png", "jpg", "jpeg" }
                        .Select(ext => $"{hymn.Number}*.{ext}").ToArray()
                }]
            });
            if (files.Count == 0) return;
            var source = files[0].TryGetLocalPath() ?? throw new IOException("Choose a local file.");
            store.ImportResource(hymn, source);
            Filter();
            var position = order.SelectedIndex;
            order.ItemsSource = draft.Items.ToArray();
            order.SelectedIndex = position;
            status.Text = $"Added {Path.GetFileName(source)} to {hymn.HymnalFolder}.";
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
        }
    }

    private void Replace()
    {
        var index = order.SelectedIndex;
        if (index >= 0 && results.SelectedItem is Choice choice)
            Edit(items => items[index] = choice.Item, index);
        else status.Text = "Select a service position and a song, or choose Add To Service.";
    }

    private sealed record EmailComposition(string[] Recipients, string Text);

    private Task<EmailComposition?> PromptForMessage(Service service, string[] recipients)
    {
        var dialog = new Window
        {
            Title = "Review service email", Width = 760, Height = 630, MinWidth = 420, MinHeight = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var editor = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"), FontSize = 16,
            Text = ServiceEmail.Body(service)
        };
        ScrollViewer.SetVerticalScrollBarVisibility(editor, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        var cancel = ActionButton("Cancel", () => dialog.Close(null));
        cancel.IsCancel = true;
        var choices = new WrapPanel();
        var boxes = new List<CheckBox>();
        var ok = ActionButton("OK", () => dialog.Close(new EmailComposition(
            recipients.Where((_, index) => boxes[index].IsChecked == true).ToArray(), editor.Text ?? "")));
        foreach (var address in recipients)
        {
            var box = new CheckBox { Content = address, IsChecked = true, Margin = new Thickness(0, 0, 16, 0) };
            box.IsCheckedChanged += (_, _) => ok.IsEnabled = boxes.Any(b => b.IsChecked == true);
            boxes.Add(box);
            choices.Children.Add(box);
        }
        var recipientsList = new DockPanel
        {
            Children =
            {
                new TextBlock { Text = "To:", Margin = new Thickness(0, 6, 10, 0) },
                new ScrollViewer { MaxHeight = 100, Content = choices }
            }
        };
        var buttons = Row(ok, cancel);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(recipientsList, 1);
        Grid.SetRow(editor, 2);
        Grid.SetRow(buttons, 3);
        dialog.Content = new Grid
        {
            Margin = new Thickness(22), RowSpacing = 12, RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children =
            {
                new TextBlock { Text = service.ToString(), FontWeight = TitleWeight, TextWrapping = TextWrapping.Wrap },
                recipientsList, editor, buttons
            }
        };
        dialog.Opened += (_, _) => editor.Focus();
        return dialog.ShowDialog<EmailComposition?>(this);
    }

    private async Task SendEmail(MenuItem email)
    {
        if (!DateComplete || string.IsNullOrWhiteSpace(name.Text))
        {
            status.Text = "Enter a service name and a valid date (yyyy-MM-dd) before composing.";
            return;
        }
        var service = draft;
        var stage = "Reading APP/DATA/email.json";
        email.IsEnabled = false;
        try
        {
            var composition = await PromptForMessage(service, store.ReadRecipients());
            if (composition is null)
            {
                status.Text = "Email canceled.";
                return;
            }
            stage = "Export";
            status.Text = $"Exporting {service} and creating ZIP…";
            var plan = store.PlanExport(service);
            await Task.Run(plan.WriteArchive);
            stage = $"ZIP saved at {plan.ArchivePath}. Gmail setup";
            if (!ServiceEmail.Configured)
            {
                var setup = new Window
                {
                    Title = "Set up Gmail for LitTS", Width = 475, SizeToContent = SizeToContent.Height,
                    CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
                };
                var cancel = ActionButton("Cancel", () => setup.Close(false));
                cancel.IsCancel = true;
                setup.Content = new StackPanel
                {
                    Margin = new Thickness(22), Spacing = 16,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "This copy of LitTS needs a Google Desktop OAuth client. " +
                                "Choose the client JSON once on this PC. Google will open in your browser when you need to sign in.",
                            TextWrapping = TextWrapping.Wrap
                        },
                        Row(ActionButton("Choose client file", () => setup.Close(true)), cancel)
                    }
                };
                if (!await setup.ShowDialog<bool>(this))
                {
                    status.Text = $"Gmail setup canceled. ZIP saved at {plan.ArchivePath}.";
                    return;
                }
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Connect Gmail — select the Desktop OAuth client JSON from Google Cloud",
                    FileTypeFilter = [new FilePickerFileType("Google OAuth client") { Patterns = ["*.json"] }]
                });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not string path)
                {
                    status.Text = $"Gmail setup canceled. ZIP saved at {plan.ArchivePath}.";
                    return;
                }
                ServiceEmail.Configure(path);
            }
            stage = $"ZIP saved at {plan.ArchivePath}. Sending through Gmail";
            var addresses = string.Join(", ", composition.Recipients);
            status.Text = $"Sending {service} to {addresses}… Complete Google sign-in in your browser if prompted.";
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await ServiceEmail.Send(service, plan.ArchivePath, composition.Recipients, composition.Text, timeout.Token);
            status.Text = $"Sent {service} to {addresses} with {Path.GetFileName(plan.ArchivePath)} attached. " + plan.Summary;
            try { File.Delete(plan.ArchivePath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text += $"\nEmail sent, but could not remove {plan.ArchivePath}: {error.Message}";
            }
        }
        catch (Exception error) { status.Text = $"{stage} failed. {error.Message}"; }
        finally { email.IsEnabled = true; }
    }

    private void Export()
    {
        if (!DateComplete)
        {
            status.Text = "Enter a valid service date (yyyy-MM-dd) before exporting.";
            return;
        }
        try
        {
            var plan = store.PlanExport(draft);
            plan.Write();
            status.Text = "Exported " + plan.Summary;
        }
        catch (Exception error) { status.Text = $"Export failed. {error.Message}"; }
    }

    private bool Save()
    {
        if (editingTemplate != null)
        {
            if (string.IsNullOrWhiteSpace(draft.Name) || string.IsNullOrWhiteSpace(draft.ServiceName))
            {
                status.Text = "Enter a template name and a default service name.";
                return false;
            }
            try
            {
                store.SaveTemplate(editingTemplate, draft);
                editingTemplate = draft.Name.Trim();
                baseline = draft;
                templates.ItemsSource = store.Templates.Keys.ToList();
                templates.SelectedItem = editingTemplate;
                RefreshTitle();
                status.Text = $"Saved template {editingTemplate}.";
                return true;
            }
            catch (Exception error)
            {
                status.Text = error.Message;
                return false;
            }
        }
        if (string.IsNullOrWhiteSpace(name.Text) || !DateComplete)
        {
            status.Text = "Enter a service name and a valid date (yyyy-MM-dd).";
            return false;
        }
        return SaveService(draft);
    }

    private bool SaveService(Service service, bool openAfterSave = false)
    {
        try
        {
            var saved = store.Save(service);
            services.ItemsSource = store.Services.ToList();
            if (openAfterSave)
            {
                LoadService(saved);
                services.ScrollIntoView(saved);
            }
            else
            {
                draft = baseline = saved;
                services.SelectedItem = saved;
            }
            RefreshTitle();
            Filter();
            status.Text = $"Saved {draft}";
            try { store.SaveUsage(); }
            catch (Exception error) { status.Text = $"Service saved. Usage cache update failed: {error.Message}"; }
            return true;
        }
        catch (Exception error)
        {
            status.Text = error.Message;
            return false;
        }
    }
}
