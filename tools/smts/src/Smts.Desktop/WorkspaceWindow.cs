using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Melanchall.DryWetMidi.Core;
using Smts.Core;

namespace Smts.Desktop;

internal sealed class WorkspaceWindow : Window
{
    private readonly TextBox sourcePath = new() { IsReadOnly = true, PlaceholderText = "Choose a MIDI file" };
    private readonly TextBox outputPath = new() { IsReadOnly = true, PlaceholderText = "Choose destination" };
    private readonly TextBox inputLog = Log();
    private readonly TextBox outputLog = Log();
    private readonly TextBox script = new() { AcceptsReturn = true, FontFamily = FontFamily.Parse("Consolas,monospace"), MinHeight = 200, TextWrapping = TextWrapping.Wrap };
    private readonly NumericUpDown tempo = Number(90, 4, 600, 1);
    private readonly NumericUpDown transpose = Number(0, -127, 127, 1);
    private readonly TextBox verseStart = new() { Text = "START" };
    private readonly TextBox verseEnd = new() { Text = "END" };
    private readonly NumericUpDown verses = Number(4, 1, 100, 1);
    private readonly CheckBox includeIntro = new() { Content = "Include intro" };
    private readonly TextBox introStart = new() { Text = "-4" };
    private readonly TextBox introEnd = new() { Text = "END" };
    private readonly CheckBox customScript = new() { Content = "Edit script manually" };
    private readonly TextBlock projectName = new() { Text = "New arrangement", FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly NumericUpDown capo = Number(0, 0, 11, 1);
    private readonly CheckBox baritone = new() { Content = "Baritone guitar", IsChecked = true };
    private readonly ComboBox devices = new() { PlaceholderText = "MIDI output device", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock status = new() { Text = "Choose a source MIDI to begin.", TextWrapping = TextWrapping.Wrap };
    private MidiFile? source;
    private CancellationTokenSource? playing;
    private string? projectPath;
    private bool loadingProject;

    public WorkspaceWindow()
    {
        Title = "SweetMidiToolSuite — Desktop Liturgist";
        Width = 1400; Height = 780; MinWidth = 960; MinHeight = 540;
        var input = Pane("Source MIDI", PathRow(sourcePath, Button("Browse…", Browse)),
            Actions(Button("Report", SourceReport), Button("Header", SourceHeader), Button("List", SourceList), Button("Play", () => Play(false)), Button("Sheet Music", () => ShowScore(false))), inputLog);
        var output = Pane("Arranged MIDI", PathRow(outputPath, Button("Save As…", ChooseOutput)),
            Actions(Button("Header", () => ReportOutput("header")), Button("List", () => ReportOutput("list")), Button("Debug", () => ReportOutput("debug")), Button("Sheet Music", () => ShowScore(true))), outputLog);
        var editor = new StackPanel { Spacing = 10, Children =
        {
            projectName,
            Row(Button("Open project…", OpenProject), Button("Save project", SaveProject)),
            Field("Tempo (BPM)", tempo), Field("Transpose (semitones)", transpose),
            Heading("Verse"),
            RangeFields(verseStart, verseEnd), Field("Verses", verses),
            Heading("Intro"), includeIntro, RangeFields(introStart, introEnd),
            new TextBlock { Text = "Positions are beats from the start. Use START, END or a negative offset from the end (e.g. -1).", TextWrapping = TextWrapping.Wrap, FontSize = 12 },
            Field("Capo", capo), baritone,
            customScript,
            Row(Button("Generate script", Generate), Button("Load…", LoadScript), Button("Save…", SaveScript)),
            new TextBlock { Text = "DSL script" }, script,
            Field("Playback device", devices), Button("Refresh devices", RefreshDevices),
            Row(Button("Play", () => Play(true)), Button("Stop", () => playing?.Cancel()), Button("Export", Export))
        }};
        var columns = new Grid { ColumnDefinitions = new("*,340,*"), ColumnSpacing = 18, Children = { input, new ScrollViewer { Content = editor }, output } };
        Grid.SetColumn(columns.Children[1], 1); Grid.SetColumn(output, 2);
        var root = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Children = { Heading("SweetMidiToolSuite"), columns, status } };
        Grid.SetRow(columns, 1); Grid.SetRow(status, 2); Content = root;
        foreach (var number in new[] { tempo, transpose, verses }) number.ValueChanged += (_, _) => UpdateGeneratedScript();
        foreach (var position in new[] { verseStart, verseEnd, introStart, introEnd }) position.TextChanged += (_, _) => UpdateGeneratedScript();
        includeIntro.IsCheckedChanged += (_, _) => UpdateGeneratedScript();
        customScript.IsCheckedChanged += (_, _) => UpdateGeneratedScript();
        Generate();
        Opened += (_, _) => RefreshDevices();
        Closing += (_, _) => playing?.Cancel();
    }

    private static TextBox Log() => new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = FontFamily.Parse("Consolas,monospace"), TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Stretch };
    private static NumericUpDown Number(decimal value, decimal min, decimal max, decimal increment) => new() { Value = value, Minimum = min, Maximum = max, Increment = increment };
    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 19, FontWeight = FontWeight.SemiBold };
    private static Button Button(string text, Action action)
    {
        var button = new Button { Content = text }; button.Click += (_, _) => action(); return button;
    }
    private static Button Button(string text, Func<Task> action)
    {
        var button = new Button { Content = text }; button.Click += async (_, _) => await action(); return button;
    }
    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var control in controls) row.Children.Add(control);
        return row;
    }
    private static WrapPanel Actions(params Control[] controls)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var control in controls)
        {
            control.Margin = new Thickness(0, 0, 6, 4);
            panel.Children.Add(control);
        }
        return panel;
    }
    private static Control Field(string text, Control control) => new StackPanel { Spacing = 3, Children = { new TextBlock { Text = text }, control } };
    private static Grid RangeFields(TextBox start, TextBox end)
    {
        var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8 };
        var first = Field("Start beat", start);
        var last = Field("End beat", end);
        grid.Children.Add(first); grid.Children.Add(last); Grid.SetColumn(last, 1);
        return grid;
    }
    private static Grid PathRow(Control path, Control button)
    {
        var grid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { path, button } }; Grid.SetColumn(button, 1); return grid;
    }
    private static Grid Pane(string heading, Control path, Control actions, Control log)
    {
        var grid = new Grid { RowDefinitions = new("Auto,Auto,Auto,*"), RowSpacing = 10, Children = { Heading(heading), path, actions, log } };
        Grid.SetRow(path, 1); Grid.SetRow(actions, 2); Grid.SetRow(log, 3); return grid;
    }

    private static readonly FilePickerFileType MidiType = new("MIDI files") { Patterns = ["*.mid", "*.midi"] };
    private static string? FindAppFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            // Installed builds live under APP; source builds live under tools beside APP.
            if (directory.Name.Equals("APP", StringComparison.OrdinalIgnoreCase)) return directory.FullName;
            string app = Path.Combine(directory.FullName, "APP");
            if (Directory.Exists(Path.Combine(app, "LIBRARY"))) return app;
        }
        return null;
    }

    private async Task<IStorageFolder?> HymnalFolder()
    {
        var app = FindAppFolder();
        return app == null ? null : await StorageProvider.TryGetFolderFromPathAsync(Path.Combine(app, "LIBRARY"));
    }
    private async Task Browse()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Open MIDI", FileTypeFilter = [MidiType], AllowMultiple = false, SuggestedStartLocation = await HymnalFolder() });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not string path) return;
            var loaded = MidiFiles.Read(path);
            var analysis = MidiReports.Analyze(loaded);
            loadingProject = true;
            source = loaded; sourcePath.Text = path; outputPath.Text = null; projectPath = null;
            projectName.Text = "New arrangement";
            SetSettings(new() { Tempo = analysis.Tempo, Transpose = analysis.Transpose });
            customScript.IsChecked = false;
            loadingProject = false;
            Generate(); SourceReport(); outputLog.Text = ""; status.Text = "MIDI loaded.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { loadingProject = false; }
    }
    private async Task ChooseOutput()
    {
        try
        {
            var folder = sourcePath.Text is { Length: > 0 } pathName ? await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(pathName)!) : await HymnalFolder();
            var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Save arranged MIDI", DefaultExtension = "mid", FileTypeChoices = [MidiType], SuggestedFileName = Path.GetFileNameWithoutExtension(sourcePath.Text) + "-arranged.mid", SuggestedStartLocation = folder });
            if (file?.TryGetLocalPath() is string path)
            {
                if (!string.Equals(path, outputPath.Text, StringComparison.OrdinalIgnoreCase)) projectPath = null;
                outputPath.Text = path;
                projectName.Text = Path.GetFileNameWithoutExtension(path);
            }
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private async Task LoadScript()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Load arrangement script", FileTypeFilter = [new("Text files") { Patterns = ["*.txt", "*.smts"] }] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is string path)
            {
                string text = await File.ReadAllTextAsync(path);
                customScript.IsChecked = true;
                script.Text = text;
            }
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private async Task SaveScript()
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Save arrangement script", DefaultExtension = "txt", FileTypeChoices = [new("Text files") { Patterns = ["*.txt"] }] });
            if (file?.TryGetLocalPath() is string path) await File.WriteAllTextAsync(path, script.Text ?? "");
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private static readonly FilePickerFileType ProjectType = new("SMTS song project") { Patterns = ["*.json"] };

    private static string? ProjectDirectory()
    {
        var app = FindAppFolder();
        if (app == null) return null;
        string directory = Path.Combine(app, "DATA", "SONGS");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private async Task OpenProject()
    {
        try
        {
            string? directory = ProjectDirectory();
            var folder = directory == null ? null : await StorageProvider.TryGetFolderFromPathAsync(directory);
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Open song project", FileTypeFilter = [ProjectType], SuggestedStartLocation = folder });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not string path) return;
            var project = SongProjectStorage.Load(path);
            var loaded = MidiFiles.Read(project.SourceMidi);
            Arrangement.Render(loaded, project.Script);
            loadingProject = true;
            source = loaded; sourcePath.Text = project.SourceMidi; outputPath.Text = project.OutputMidi;
            projectPath = path; projectName.Text = project.Name;
            SetSettings(project.Settings); capo.Value = project.Capo; baritone.IsChecked = project.Baritone;
            customScript.IsChecked = project.CustomScript != null;
            script.Text = project.Script;
            loadingProject = false;
            UpdateGeneratedScript(); SourceReport(); outputLog.Text = "";
            status.Text = $"Opened {project.Name}.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { loadingProject = false; }
    }

    private SongProject CurrentProject()
    {
        Source();
        if (string.IsNullOrWhiteSpace(outputPath.Text)) throw new InvalidOperationException("Choose an output MIDI filename first.");
        if (Path.GetFullPath(outputPath.Text).Equals(Path.GetFullPath(sourcePath.Text!), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a different filename from the source MIDI.");
        return new()
        {
            Name = Path.GetFileNameWithoutExtension(outputPath.Text), SourceMidi = sourcePath.Text!, OutputMidi = outputPath.Text,
            Settings = Settings(), CustomScript = customScript.IsChecked == true ? CurrentScript() : null,
            Capo = (int)(capo.Value ?? 0), Baritone = baritone.IsChecked == true
        };
    }

    private async Task SaveProject()
    {
        try
        {
            Source();
            if (string.IsNullOrWhiteSpace(outputPath.Text)) await ChooseOutput();
            if (string.IsNullOrWhiteSpace(outputPath.Text)) return;
            Render();
            await StoreProject();
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private async Task<bool> StoreProject()
    {
        var project = CurrentProject();
        string? path = projectPath;
        if (path == null)
        {
            string? directory = ProjectDirectory();
            if (directory != null) path = Path.Combine(directory, project.Name + ".json");
            else
            {
                var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Save song project", DefaultExtension = "json", FileTypeChoices = [ProjectType], SuggestedFileName = project.Name + ".json" });
                path = file?.TryGetLocalPath();
                if (path == null) return false;
                if (!Path.GetFileNameWithoutExtension(path).Equals(project.Name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The project filename must be {project.Name}.json.");
            }
        }
        bool overwrite = File.Exists(path);
        if (overwrite && projectPath == null && !await ConfirmReplace($"Replace the song project '{Path.GetFileName(path)}'?")) return false;
        SongProjectStorage.Save(path, project, overwrite);
        projectPath = path;
        projectName.Text = project.Name;
        status.Text = $"Saved project {path}";
        return true;
    }

    private async Task<bool> ConfirmReplace(string message)
    {
        var dialog = new Window { Title = "Replace existing file?", Width = 440, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var buttons = Row(Button("Replace", () => dialog.Close(true)), Button("Cancel", () => dialog.Close(false)));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, buttons } };
        return await dialog.ShowDialog<bool>(this);
    }
    private SongArrangementSettings Settings() => new()
    {
        Tempo = (double)(tempo.Value ?? 90), Transpose = (int)(transpose.Value ?? 0),
        VerseStart = verseStart.Text ?? "", VerseEnd = verseEnd.Text ?? "", Verses = (int)(verses.Value ?? 4),
        IncludeIntro = includeIntro.IsChecked == true, IntroStart = introStart.Text ?? "", IntroEnd = introEnd.Text ?? ""
    };
    private void SetSettings(SongArrangementSettings settings)
    {
        tempo.Value = (decimal)settings.Tempo; transpose.Value = settings.Transpose;
        verseStart.Text = settings.VerseStart; verseEnd.Text = settings.VerseEnd; verses.Value = settings.Verses;
        includeIntro.IsChecked = settings.IncludeIntro; introStart.Text = settings.IntroStart; introEnd.Text = settings.IntroEnd;
    }
    private void Generate()
    {
        customScript.IsChecked = false;
        UpdateGeneratedScript();
    }
    private void UpdateGeneratedScript()
    {
        if (loadingProject) return;
        bool generated = customScript.IsChecked != true;
        script.IsReadOnly = generated;
        tempo.IsEnabled = transpose.IsEnabled = verses.IsEnabled = verseStart.IsEnabled = verseEnd.IsEnabled = includeIntro.IsEnabled = generated;
        introStart.IsEnabled = introEnd.IsEnabled = generated && includeIntro.IsChecked == true;
        if (customScript.IsChecked == true) return;
        try { script.Text = Settings().GenerateScript(); }
        catch (FormatException ex) { script.Text = ""; status.Text = ex.Message; }
    }
    private MidiFile Source() => source ?? throw new InvalidOperationException("Choose a source MIDI file first.");
    private string CurrentScript() => customScript.IsChecked == true ? script.Text ?? "" : Settings().GenerateScript();
    private ArrangementResult Render() => Arrangement.Render(Source(), CurrentScript());
    private void SourceHeader() => Report(() => MidiReports.Header(Source(), sourcePath.Text ?? "Source"), inputLog);
    private void SourceList() => Report(() => MidiReports.List(Source(), (int)(capo.Value ?? 0), baritone.IsChecked == true), inputLog);
    private void SourceReport() => Report(() => MidiReports.Header(Source(), sourcePath.Text ?? "Source") + "\n" + MidiReports.List(Source(), (int)(capo.Value ?? 0), baritone.IsChecked == true), inputLog);
    private void ReportOutput(string mode) => Report(() =>
    {
        var result = Render();
        return mode switch { "header" => MidiReports.Header(result.File, "Arranged MIDI"), "list" => MidiReports.List(result.File, (int)(capo.Value ?? 0), baritone.IsChecked == true), _ => string.Join(Environment.NewLine, result.Trace) };
    }, outputLog);
    private void Report(Func<string> render, TextBox target)
    {
        try { target.Text = render(); status.Text = "Report ready."; }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private async Task ShowScore(bool arranged)
    {
        try
        {
            var file = arranged ? Render().File : Source();
            string title = Path.GetFileNameWithoutExtension(arranged ? outputPath.Text ?? sourcePath.Text : sourcePath.Text) ?? "Hymn";
            if (arranged && string.IsNullOrWhiteSpace(outputPath.Text)) title += " (arranged)";
            await new SheetMusicWindow(file, title).ShowDialog(this);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private void RefreshDevices()
    {
        try { devices.ItemsSource = MidiPlayback.Devices(); devices.SelectedIndex = 0; }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private async Task Play(bool arranged)
    {
        if (playing != null) { status.Text = "Stop the current playback first."; return; }
        try
        {
            var file = arranged ? Render().File : Source();
            string device = devices.SelectedItem as string ?? throw new InvalidOperationException("Select a MIDI output device.");
            using var cancellation = new CancellationTokenSource(); playing = cancellation;
            status.Text = "Playing…";
            await MidiPlayback.PlayAsync(file, device, cancellation.Token);
            status.Text = "Playback complete.";
        }
        catch (OperationCanceledException) { status.Text = "Playback stopped."; }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { playing = null; }
    }
    private async Task Export()
    {
        try
        {
            var result = Render();
            if (string.IsNullOrWhiteSpace(outputPath.Text)) await ChooseOutput();
            if (string.IsNullOrWhiteSpace(outputPath.Text)) return;
            if (Path.GetFullPath(outputPath.Text).Equals(Path.GetFullPath(sourcePath.Text!), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose a different filename from the source MIDI.");
            bool overwrite = File.Exists(outputPath.Text);
            if (overwrite && !await ConfirmReplace($"Replace the arranged MIDI '{Path.GetFileName(outputPath.Text)}'?")) return;
            if (!await StoreProject()) return;
            MidiFiles.Export(result.File, outputPath.Text, sourcePath.Text!, overwrite);
            outputLog.Text = string.Join(Environment.NewLine, result.Trace); status.Text = $"Saved arrangement and project for {projectName.Text}.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
}
