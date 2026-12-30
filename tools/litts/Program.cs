using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;

namespace LitTS;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<PlannerApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class PlannerApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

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
    private readonly ComboBox templates = new();
    private readonly HashSet<string> selectedBooks = new();
    private readonly ComboBox sort = new();
    private readonly TextBox name = new() { PlaceholderText = "Service name", Width = 220 };
    private readonly TextBox date = new() { PlaceholderText = "yyyy-MM-dd", Width = 135 };
    private readonly TextBox search = new() { PlaceholderText = "Search number, title or first line" };
    private readonly CheckBox midi = new() { Content = "MIDI" };
    private readonly CheckBox image = new() { Content = "Images" };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Stack<Service> undo = new();
    private readonly Stack<Service> redo = new();
    private Service draft = null!;
    private Service? baseline;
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

    private static DockPanel Pane(string title, ListBox list, params Control[] tools)
    {
        var panel = new DockPanel { Margin = new Thickness(8) };
        var header = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeight.SemiBold });
        foreach (var control in tools) header.Children.Add(control);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(list);
        return panel;
    }

    private ScrollViewer HymnalFilters()
    {
        const int columns = 3;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        foreach (var folder in store.Songs.Select(song => song.Item.HymnalFolder).OfType<string>().Distinct())
        {
            selectedBooks.Add(folder);
            var box = new CheckBox
            {
                Content = new TextBlock { Text = folder, TextWrapping = TextWrapping.Wrap },
                IsChecked = true,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            box.IsCheckedChanged += (_, _) =>
            {
                if (box.IsChecked == true) selectedBooks.Add(folder);
                else selectedBooks.Remove(folder);
                Filter();
            };
            var index = grid.Children.Count;
            if (index % columns == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(box, index / columns);
            Grid.SetColumn(box, index % columns);
            grid.Children.Add(box);
        }
        return new ScrollViewer
        {
            Content = grid,
            MaxHeight = 108,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
    }

    public PlannerWindow(PlannerStore store, bool leftHalf, bool snapLeft)
    {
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
        foreach (var box in new[] { templates, sort })
            box.HorizontalAlignment = HorizontalAlignment.Stretch;

        ScrollViewer.SetVerticalScrollBarVisibility(services, Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden);
        var panes = new Grid { ColumnDefinitions = new ColumnDefinitions("354,*,1.1*") };
        var browser = Pane("Services", services, templates,
            Row(ActionButton("New from template", async () => await Create()), ActionButton("Open", async () => await Open())));
        var details = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        name.Width = double.NaN;
        var email = new Button { Content = "Send email", Padding = new Thickness(10, 7) };
        email.Click += async (_, _) => await SendEmail(email);
        Grid.SetColumn(date, 1);
        Grid.SetColumn(email, 2);
        details.Children.Add(name);
        details.Children.Add(date);
        details.Children.Add(email);
        var exportButton = ActionButton("Export", Export);
        exportButton.Bind(IsEnabledProperty, email.GetObservable(IsEnabledProperty));
        var editor = Pane("Order of worship", order, details,
            Row(ActionButton("Save", () => Save()), ActionButton("Undo", () => History(undo, redo)),
                ActionButton("Redo", () => History(redo, undo)), ActionButton("Revert", Revert),
                exportButton),
            Row(ActionButton("+ Placeholder", () => Insert(new Entry("placeholder", Label: "PLACEHOLDER"))),
                ActionButton("Up", () => Move(order.SelectedIndex - 1)),
                ActionButton("Down", () => Move(order.SelectedIndex + 1)),
                ActionButton("Remove", Remove)));
        var picker = Pane("Music library", results, search, HymnalFilters(), Row(midi, image, sort),
            Row(ActionButton("Replace selected", Replace), ActionButton("Insert after", AddSong)));
        Grid.SetColumn(editor, 1);
        Grid.SetColumn(picker, 2);
        panes.Children.Add(browser);
        panes.Children.Add(editor);
        panes.Children.Add(picker);
        var layout = new DockPanel { Margin = new Thickness(12) };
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
        else StartFromTemplate();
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
                    new TextBlock { Text = $"Save changes to {draft}?", TextWrapping = TextWrapping.Wrap },
                    Row(ActionButton("Save", () => dialog.Close("save")),
                        ActionButton("Discard", () => dialog.Close("discard")), cancel)
                }
            };
            var decision = await dialog.ShowDialog<string?>(this);
            if (decision == "discard" || (decision == "save" && Save())) return true;
            services.SelectedItem = baseline;
            return false;
        }
        finally { confirming = false; }
    }

    private async Task Open()
    {
        if (services.SelectedItem is not Service service || service.Id == draft.Id) return;
        if (await CanLeave()) LoadService(service);
    }

    private async Task Create()
    {
        if (templates.SelectedItem is string && await CanLeave()) StartFromTemplate();
    }

    private void StartFromTemplate()
    {
        if (templates.SelectedItem is not string key) return;
        var template = store.Templates[key];
        var day = DateOnly.FromDateTime(DateTime.Today);
        while (day.DayOfWeek != DayOfWeek.Sunday || store.Services.Any(s => s.ServiceDate == day))
            day = day.AddDays(1);
        var now = DateTime.Now.ToString("O");
        LoadService(new Service(day, template.ServiceName, [.. template.Items], Guid.NewGuid().ToString(),
            template.ServiceName, now, now), true);
    }

    private void Revert()
    {
        if (baseline != null) LoadService(baseline);
        else if (store.Services.FirstOrDefault() is { } latest) LoadService(latest);
        else LoadService(draft with { Items = [] }, true);
    }

    private void LoadService(Service service, bool fresh = false)
    {
        baseline = fresh ? null : service;
        undo.Clear();
        redo.Clear();
        services.SelectedItem = baseline;
        Display(service, 0);
        status.Text = fresh ? "New service · choose a date and save." : "Select a position and a song to replace it, or drag a row to reorder.";
    }

    private void Display(Service service, int index)
    {
        updating = true;
        draft = service;
        name.Text = service.ServiceName;
        date.Text = service.ServiceDate.ToString("yyyy-MM-dd");
        order.ItemsSource = service.Items;
        order.SelectedIndex = Math.Min(index, service.Items.Length - 1);
        if (order.SelectedIndex >= 0) order.ScrollIntoView(order.SelectedIndex);
        updating = false;
        RefreshTitle();
        Filter();
    }

    private void RefreshTitle() => Title = $"LitTS   ·   {draft}" + (draft == baseline ? "" : "   *");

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
        var edited = draft with { ServiceName = name.Text ?? "", ServiceDate = day };
        if (edited == draft)
        {
            RefreshTitle();
            return;
        }
        undo.Push(draft);
        redo.Clear();
        draft = edited;
        RefreshTitle();
        Filter();
        status.Text = "Unsaved changes";
    }

    private void History(Stack<Service> from, Stack<Service> to)
    {
        if (!from.TryPop(out var service)) return;
        to.Push(draft);
        Display(service, order.SelectedIndex);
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
        undo.Push(draft);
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

    private void AddSong()
    {
        if (results.SelectedItem is Choice choice) Insert(choice.Item);
        else status.Text = "Select a song first.";
    }

    private void Replace()
    {
        var index = order.SelectedIndex;
        if (index >= 0 && results.SelectedItem is Choice choice)
            Edit(items => items[index] = choice.Item, index);
        else status.Text = "Select a service position and a song, or use Insert after.";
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
                new TextBlock { Text = service.ToString(), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                recipientsList, editor, buttons
            }
        };
        dialog.Opened += (_, _) => editor.Focus();
        return dialog.ShowDialog<EmailComposition?>(this);
    }

    private async Task SendEmail(Button email)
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
        if (string.IsNullOrWhiteSpace(name.Text) || !DateComplete)
        {
            status.Text = "Enter a service name and a valid date (yyyy-MM-dd).";
            return false;
        }
        try
        {
            draft = store.Save(draft);
            baseline = draft;
            services.ItemsSource = store.Services.ToList();
            services.SelectedItem = store.Services.First(s => s.Id == draft.Id);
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
