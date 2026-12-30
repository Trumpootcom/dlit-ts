using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace LitTS;

internal sealed partial class PlannerWindow
{
    private static readonly IBrush Ink = Brush.Parse("#1E1E1E");
    private static readonly IBrush Brown = Brush.Parse("#705E38");
    private static readonly IBrush Paper = Brush.Parse("#73BBA577");
    private static readonly IBrush ServiceBrown = Brush.Parse("#7E632A");
    private static readonly IBrush ServiceCream = Brush.Parse("#E1D8C5");

    // The fallback service glyph from template_ts/assets/icons/service.svg.
    private static Geometry ReadServiceIcon()
    {
        using var stream = typeof(PlannerWindow).Assembly.GetManifestResourceStream("LitTS.service.path")!;
        using var reader = new StreamReader(stream);
        return Geometry.Parse(reader.ReadToEnd().Trim());
    }

    private void ConfigureCards()
    {
        var icon = ReadServiceIcon();
        // Avalonia clears a row's content while recycling it during an ItemsSource change.
        services.ItemTemplate = new FuncDataTemplate<Service>((service, _) =>
        {
            if (service is null) return null;
            var row = new DockPanel { Margin = new Thickness(8, 0) };
            row.Children.Add(new PathIcon { Data = icon, Width = 34, Height = 25,
                Margin = new Thickness(0, 0, 5, 0) });
            row.Children.Add(new Border
            {
                Classes = { "service-date" }, CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 2), Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = service.ServiceDate.ToString("MM-dd-yy", System.Globalization.CultureInfo.InvariantCulture),
                    FontSize = 13, FontWeight = FontWeight.Bold
                }
            });
            row.Children.Add(new TextBlock
            {
                Text = service.ServiceName, FontSize = 14, FontWeight = FontWeight.Bold,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            return new Border
            {
                Classes = { "service-card" }, Child = row, MinHeight = 40, CornerRadius = new CornerRadius(6),
                BorderBrush = ServiceBrown, BorderThickness = new Thickness(1), ClipToBounds = true
            };
        });
        order.ItemTemplate = new FuncDataTemplate<Entry>((item, _) =>
            item is null ? null : MusicCard(item, null));
        results.ItemTemplate = new FuncDataTemplate<Choice>((choice, _) =>
            choice is null ? null : MusicCard(choice.Item, choice));
        foreach (var list in new[] { services, order, results })
        {
            list.Background = Brushes.White;
            list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(2)),
                    new Setter(ListBoxItem.MinHeightProperty, 0d),
                    new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
                }
            });
            if (list == services) continue;
            list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, Brush.Parse("#806F94B4")) }
            });
        }
        // The inverted card itself is the selection indicator.
        services.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected"))
        {
            Setters = { new Setter(Control.FocusAdornerProperty, null) }
        });
        services.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected")
            .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent),
                new Setter(ContentPresenter.BorderBrushProperty, Brushes.Transparent)
            }
        });
        ServiceColors(x => x.OfType<ListBoxItem>(), ServiceCream, ServiceBrown);
        ServiceColors(x => x.OfType<ListBoxItem>().Class(":selected"), ServiceBrown, ServiceCream);
    }

    private void ServiceColors(Func<Selector?, Selector> state, IBrush fill, IBrush text)
    {
        services.Styles.Add(new Style(x => state(x).Descendant().OfType<Border>().Class("service-card"))
        {
            Setters = { new Setter(Border.BackgroundProperty, fill), new Setter(TextBlock.ForegroundProperty, text) }
        });
        services.Styles.Add(new Style(x => state(x).Descendant().OfType<Border>().Class("service-date"))
        {
            Setters = { new Setter(Border.BackgroundProperty, text), new Setter(TextBlock.ForegroundProperty, fill) }
        });
    }

    private static Border Card(Control content, IBrush fill, int height, string outline = "#54705E38") =>
        new()
        {
            Child = content, Background = fill, MinHeight = height, CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1), BorderBrush = Brush.Parse(outline), ClipToBounds = true
        };

    private static TextBlock CardText(string text, int size, FontWeight weight, int lines) =>
        new()
        {
            Text = text, FontSize = size, FontWeight = weight, Foreground = Ink,
            VerticalAlignment = VerticalAlignment.Center, MaxLines = lines,
            TextWrapping = lines == 1 ? TextWrapping.NoWrap : TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

    private static PathIcon Resource(bool midiFile, bool available)
    {
        var path = (midiFile, available) switch
        {
            (true, true) => "M6 2H14L20 8V22H4V2Z M13 9V15A2.5 2.5 0 1 0 15 17V11H18V9Z",
            (true, false) => "M4 2H14L20 8V22H4Z M6 4V20H18V9H13V4Z M12 10H16V12H14V16A2.5 2.5 0 1 1 12 14Z",
            (false, true) => "M2 2H22V22H2Z M4 18L9 11L12 15L16 9L21 18Z",
            _ => "M2 2H22V22H2Z M4 4V20H20V4Z M5 18L9 12L12 15L16 10L19 18Z"
        };
        var icon = new PathIcon { Data = StreamGeometry.Parse(path), Foreground = Brown,
            Opacity = available ? 1 : .35, Width = 19, Height = 19, Margin = new Thickness(3, 0) };
        ToolTip.SetTip(icon, (midiFile ? "MIDI" : "Images") + (available ? " available" : " missing"));
        return icon;
    }

    private static IBrush AgeColor(int? weeks) => Brush.Parse(weeks switch
    {
        null or >= 12 => "#4DA446",
        >= 9 => "#82A446",
        >= 7 => "#A49C46",
        >= 5 => "#A47846",
        >= 1 => "#A46346",
        _ => "#A44646"
    });

    private Border MusicCard(Entry item, Choice? choice)
    {
        var library = choice != null;
        var row = new DockPanel();
        if (library)
        {
            int? weeks = choice!.Last is string last
                ? (draft.ServiceDate.DayNumber - DateOnly.ParseExact(last, "yyyy-MM-dd").DayNumber) / 7
                : null;
            var rail = new Border { Width = 12, Background = AgeColor(weeks), Margin = new Thickness(0, 0, 4, 0) };
            ToolTip.SetTip(rail, item.Type == "hymn" ? $"Last used: {choice.Last ?? "Never"}" : item.Type);
            row.Children.Add(rail);
        }
        else
        {
            row.Children.Add(CardText(" ⠿ ", 16, FontWeight.Normal, 1));
        }

        var icons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 0, 4, 0) };
        if (library || item.Type is "hymn" or "template") icons.Children.Add(Resource(true, item.HasMidi));
        if (library || item.Type is "hymn" or "template" or "liturgy") icons.Children.Add(Resource(false, item.HasImage));
        DockPanel.SetDock(icons, Dock.Right);
        row.Children.Add(icons);
        var full = !library && item.Type is "template" or "liturgy" or "placeholder";
        if (!full)
        {
            var number = CardText(item.Number ?? "", 12, FontWeight.ExtraBold, 1);
            number.Width = library ? 48 : 45;
            number.Margin = new Thickness(0, 0, library ? 6 : 5, 0);
            row.Children.Add(number);
        }
        var title = CardText(item.Title ?? item.Label ?? item.Number ?? item.Type, 13,
            full ? FontWeight.Bold : library ? FontWeight.Medium : FontWeight.Normal, full ? 1 : 2);
        title.Margin = new Thickness(0, 4);
        row.Children.Add(title);
        var fill = library ? Paper : Brush.Parse(item.Type switch
        {
            "hymn" => "#B79D71",
            "liturgy" or "template" => "#CDC784",
            "placeholder" => "#C5B38C",
            _ => "#C7D4C7AA"
        });
        var card = Card(row, fill, 38);
        ToolTip.SetTip(card, choice?.ToString() ?? item.ToString());
        return card;
    }
}
