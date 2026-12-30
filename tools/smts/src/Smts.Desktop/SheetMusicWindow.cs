using AlphaTab;
using AlphaTab.Importer;
using AlphaTab.Platform.Skia.AlphaSkiaBridge;
using AlphaTab.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Melanchall.DryWetMidi.Core;
using Smts.Core;

namespace Smts.Desktop;

internal sealed class SheetMusicWindow : Window
{
    private readonly MidiFile midi;
    private readonly string scoreTitle;
    private readonly Canvas pages = new() { Background = Brushes.White };
    private readonly ComboBox quantization = new() { ItemsSource = new[] { "Eighth notes", "Sixteenth notes", "Thirty-second notes" }, SelectedIndex = 1 };
    private readonly ComboBox zoom = new() { ItemsSource = new[] { "75%", "100%", "125%", "150%" }, SelectedIndex = 1 };
    private readonly TextBlock status = new() { Text = "Preparing sheet music…", TextWrapping = TextWrapping.Wrap };
    private readonly Button refresh = new() { Content = "Render" };
    private readonly List<Bitmap> bitmaps = [];
    private bool closed;

    private sealed record ScoreChunk(double X, double Y, double Width, double Height, byte[] Png);
    private sealed record ScorePage(double Width, double Height, IReadOnlyList<ScoreChunk> Chunks);
    private static readonly object RendererLock = new();
    private static bool fontsRegistered;

    public SheetMusicWindow(MidiFile midi, string title)
    {
        this.midi = midi;
        scoreTitle = title;
        Title = $"Sheet music — {title}";
        Width = 1080; Height = 820; MinWidth = 640; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
        {
            new TextBlock { Text = "Notation resolution", VerticalAlignment = VerticalAlignment.Center }, quantization,
            new TextBlock { Text = "Zoom", VerticalAlignment = VerticalAlignment.Center }, zoom, refresh
        }};
        var scroll = new ScrollViewer { Content = pages, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var root = new Grid { Margin = new Thickness(12), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8, Children = { tools, scroll, status } };
        Grid.SetRow(scroll, 1); Grid.SetRow(status, 2); Content = root;
        refresh.Click += async (_, _) => await Render();
        Opened += async (_, _) => await Render();
        Closed += (_, _) => { closed = true; ClearImages(); };
    }

    private void ClearImages()
    {
        pages.Children.Clear();
        foreach (var bitmap in bitmaps) bitmap.Dispose();
        bitmaps.Clear();
    }

    private async Task Render()
    {
        refresh.IsEnabled = false;
        status.Text = "Preparing sheet music…";
        int resolution = new[] { 8, 16, 32 }[Math.Max(0, quantization.SelectedIndex)];
        double scale = new[] { .75, 1.0, 1.25, 1.5 }[Math.Max(0, zoom.SelectedIndex)];
        try
        {
            var result = await Task.Run(() => RenderScore(MusicXmlScore.Create(midi, scoreTitle, resolution), scale));
            if (closed) return;
            ClearImages();
            pages.Width = result.Width; pages.Height = result.Height;
            foreach (var chunk in result.Chunks)
            {
                using var stream = new MemoryStream(chunk.Png);
                var bitmap = new Bitmap(stream);
                bitmaps.Add(bitmap);
                var image = new Image { Source = bitmap, Width = chunk.Width, Height = chunk.Height, Stretch = Stretch.Fill };
                Canvas.SetLeft(image, chunk.X); Canvas.SetTop(image, chunk.Y); pages.Children.Add(image);
            }
            status.Text = "Quantized MIDI transcription • Treble and bass staves";
        }
        catch (Exception ex)
        {
            if (!closed) status.Text = $"Unable to render sheet music: {ex.Message}";
        }
        finally { if (!closed) refresh.IsEnabled = true; }
    }

    private static ScorePage RenderScore(byte[] musicXml, double scale)
    {
        lock (RendererLock)
        {
            if (!fontsRegistered)
            {
                var fonts = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Fonts);
                foreach (string file in new[] { "times.ttf", "timesbd.ttf", "timesi.ttf", "arial.ttf", "arialbd.ttf" })
                {
                    string path = Path.Combine(fonts, file);
                    if (File.Exists(path)) AlphaTab.Environment.RegisterAlphaSkiaCustomFont(File.ReadAllBytes(path));
                }
                fontsRegistered = true;
            }
            var settings = new Settings();
            settings.Core.Engine = "skia";
            settings.Core.EnableLazyLoading = false;
            settings.Core.UseWorkers = false;
            settings.Display.Scale = scale;
            var score = ScoreLoader.LoadScoreFromBytes(musicXml, settings);
            foreach (var track in score.Tracks)
                foreach (var staff in track.Staves)
                {
                    staff.ShowTablature = false;
                    staff.ShowStandardNotation = true;
                    staff.ShowSlash = false;
                    staff.ShowNumbered = false;
                }
            var chunks = new List<ScoreChunk>();
            double width = 0, height = 0;
            var renderer = new ScoreRenderer(settings) { Width = 960 * scale };
            renderer.PartialRenderFinished.On(result =>
            {
                if (result.RenderResult is not AlphaSkiaImage image) return;
                using (image)
                {
                    byte[] png = image.Image.ToPng() ?? throw new InvalidOperationException("The notation renderer returned an empty image.");
                    chunks.Add(new(result.X, result.Y, result.Width, result.Height, png));
                }
            });
            renderer.RenderFinished.On(result => { width = result.TotalWidth; height = result.TotalHeight; });
            try { renderer.RenderScore(score, score.Tracks.Select(track => track.Index).ToArray(), null); }
            finally { renderer.Destroy(); }
            if (chunks.Count == 0) throw new InvalidOperationException("The notation renderer returned no score pages.");
            return new(Math.Max(width, chunks.Max(c => c.X + c.Width)), Math.Max(height, chunks.Max(c => c.Y + c.Height)), chunks);
        }
    }
}
