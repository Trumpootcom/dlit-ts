using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Styling;

namespace LitTS;

internal sealed partial class PlannerWindow
{
    private static readonly IBrush SelectionBorder = Brush.Parse("#c45656");
    private static readonly IBrush HoverBorder = Brush.Parse("#6b5422");
    private static readonly IBrush Ink = Brush.Parse("#1E1E1E");
    private static readonly IBrush WindowBackground = Brush.Parse("#A6997C");
    private static readonly IBrush Brown = Brush.Parse("#705E38");
    private static readonly IBrush Paper = Brush.Parse("#73BBA577");
    private static readonly IBrush ServiceBrown = Brush.Parse("#7E632A");
    private static readonly IBrush ListCream = Brush.Parse("#f8f4ebec");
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
            var card = ServiceCard(service.ServiceDate.ToString("MM-dd-yy", System.Globalization.CultureInfo.InvariantCulture),
                service.ServiceName);
            AddRowMenuButton(row: (DockPanel)card.Child!, menuOwner: card, select: () => services.SelectedItem = service);
            var edit = new MenuItem { Header = "Edit Service" };
            edit.Click += async (_, _) =>
            {
                services.SelectedItem = service;
                await Open();
            };
            var saveAs = new MenuItem { Header = "Save As Template" };
            saveAs.Click += async (_, _) => await SaveAsTemplate(service);
            var delete = new MenuItem { Header = "Delete" };
            delete.Click += async (_, _) => await DeleteService(service);
            card.ContextMenu = new ContextMenu
            {
                ItemsSource = new Control[] { edit, new Separator(), saveAs, new Separator(), delete }
            };
            return card;
        });
        templates.ItemTemplate = new FuncDataTemplate<string>((key, _) =>
        {
            if (key is null) return null;
            var card = ServiceCard("TEMPLATE", key);
            AddRowMenuButton((DockPanel)card.Child!, card, () => templates.SelectedItem = key);
            var create = new MenuItem { Header = "New Service from Template" };
            create.Click += async (_, _) =>
            {
                templates.SelectedItem = key;
                await Create();
            };
            var edit = new MenuItem { Header = "Edit Template" };
            edit.Click += async (_, _) => await EditTemplate(key);
            var delete = new MenuItem { Header = "Delete" };
            delete.Click += async (_, _) => await DeleteTemplate(key);
            card.ContextMenu = new ContextMenu { ItemsSource = new Control[] { create, edit, new Separator(), delete } };
            return card;
        });

        Border ServiceCard(string badge, string title)
        {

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
                    Text = badge,
                    FontSize = 13, FontWeight = FontWeight.Bold
                }
            });
            row.Children.Add(new TextBlock
            {
                Text = title, FontSize = 14, FontWeight = FontWeight.Bold,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            return new Border
            {
                Classes = { "service-card" }, Child = row, MinHeight = 40, CornerRadius = new CornerRadius(6),
                BorderBrush = ServiceBrown, BorderThickness = new Thickness(1), ClipToBounds = true
            };
        }
        order.ItemTemplate = new FuncDataTemplate<Entry>((item, _) =>
            item is null ? null : MusicCard(item, null));
        results.ItemTemplate = new FuncDataTemplate<Choice>((choice, _) =>
            choice is null ? null : MusicCard(choice.Item, choice));
        foreach (var list in new[] { services, templates, order, results })
        {
            list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(2)),
                    new Setter(ListBoxItem.MinHeightProperty, 0d),
                    new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
                }
            });
            list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
            {
                Setters = { new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 4, 0)) }
            });
            list.Background = ListCream;
            list.BorderBrush = Brown;
            list.BorderThickness = new Thickness(ListSideBorder, 0);
            list.CornerRadius = new CornerRadius(0);
            list.ClipToBounds = true;
            list.Styles.Add(new Style(x => x.OfType<Avalonia.Controls.Primitives.ScrollBar>().Class(":vertical"))
            {
                Setters =
                {
                    new Setter(Layoutable.WidthProperty, ScrollbarWidth),
                    new Setter(Layoutable.MarginProperty, new Thickness(0)),
                    new Setter(TemplatedControl.BackgroundProperty, ListCream),
                    new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0))
                }
            });
            list.Styles.Add(new Style(x => x.OfType<ScrollBar>().Class(":vertical").Template()
                .OfType<Thumb>())
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, ServiceBrown) }
            });
            if (list == services || list == templates)
            {
                ConfigureServiceColors(list);
                continue;
            }
            // Let the rounded card draw all feedback instead of the Fluent row presenter.
            list.ItemContainerTheme = new ControlTheme(typeof(ListBoxItem))
            {
                Setters =
                {
                    new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ListBoxItem>((item, scope) =>
                        new ContentPresenter
                        {
                            Padding = new Thickness(2),
                            Background = Brushes.Transparent,
                            HorizontalContentAlignment = HorizontalAlignment.Stretch,
                            [!ContentPresenter.ContentProperty] = new Avalonia.Data.TemplateBinding(ContentControl.ContentProperty),
                            [!ContentPresenter.ContentTemplateProperty] = new Avalonia.Data.TemplateBinding(ContentControl.ContentTemplateProperty)
                        })),
                    new Setter(Control.FocusAdornerProperty, null)
                }
            };
            list.Styles.Add(new Style(x => x.OfType<Border>().Class("music-card"))
            {
                Setters = { new Setter(Border.BorderBrushProperty, Brushes.Transparent) }
            });
            list.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.GetCurrentPoint(list).Properties.IsRightButtonPressed &&
                    (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true) is { } target)
                    list.SelectedItem = target.DataContext;
            }, RoutingStrategies.Tunnel);
            list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":pointerover")
                .Descendant().OfType<Border>().Class("music-card"))
            {
                Setters = { new Setter(Border.BorderBrushProperty, HoverBorder) }
            });
            list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected")
                .Descendant().OfType<Border>().Class("music-card"))
            {
                Setters = { new Setter(Border.BorderBrushProperty, SelectionBorder) }
            });
        }
    }

    private static MenuItem Command(string label, Action action)
        {
            var command = new MenuItem { Header = label };
            command.Click += (_, _) => action();
            return command;
        }

    private static Button MenuButton(string label)
    {
        var button = new Button
        {
            Content = new PathIcon
            {
                Width = 4, Height = 18,
                Data = StreamGeometry.Parse(
                    "M2,0 A2,2 0 1 1 2,4 A2,2 0 1 1 2,0 Z " +
                    "M2,7 A2,2 0 1 1 2,11 A2,2 0 1 1 2,7 Z " +
                    "M2,14 A2,2 0 1 1 2,18 A2,2 0 1 1 2,14 Z")
            },
            Background = Brushes.Transparent,
            Width = 32, Height = 30, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Classes.Add("row-menu");
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private static void AddRowMenuButton(DockPanel row, Border menuOwner, Action select)
    {
        var button = MenuButton("Row menu");
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Insert(0, button);
        menuOwner.ContextRequested += (_, _) => select();
        button.Click += (_, _) =>
        {
            select();
            menuOwner.ContextMenu?.Open(menuOwner);
        };
    }

    private static void ConfigureServiceColors(ListBox list)
    {
        // The inverted card itself is the selection indicator.
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected"))
        {
            Setters = { new Setter(Control.FocusAdornerProperty, null) }
        });
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected")
            .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent),
                new Setter(ContentPresenter.BorderBrushProperty, Brushes.Transparent)
            }
        });
        ServiceColors(list, x => x.OfType<ListBoxItem>(), ServiceCream, ServiceBrown);
        ServiceColors(list, x => x.OfType<ListBoxItem>().Class(":selected"), ServiceBrown, ServiceCream);
    }

    private static void ServiceColors(ListBox list, Func<Selector?, Selector> state, IBrush fill, IBrush text)
    {
        list.Styles.Add(new Style(x => state(x).Descendant().OfType<Button>().Class("row-menu"))
        {
            Setters = { new Setter(Button.ForegroundProperty, text) }
        });
        list.Styles.Add(new Style(x => state(x).Descendant().OfType<Border>().Class("service-card"))
        {
            Setters = { new Setter(Border.BackgroundProperty, fill), new Setter(TextBlock.ForegroundProperty, text) }
        });
        list.Styles.Add(new Style(x => state(x).Descendant().OfType<Border>().Class("service-date"))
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

    private MenuItem PlaceholderCommand()
    {
        var command = new MenuItem { Header = "Add Placeholder" };
        command.Click += (_, _) => Edit(items => items.Add(new Entry("placeholder", Label: "PLACEHOLDER")),
            draft.Items.Length);
        return command;
    }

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

        if (!library && item.Number != null)
            item = store.Songs.FirstOrDefault(song => song.Item.Key == item.Key)?.Item ?? item;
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
        card.Classes.Add("music-card");
        card.BorderThickness = new Thickness(3);
        card.ClearValue(Border.BorderBrushProperty);
        if (choice != null)
        {
            AddRowMenuButton(row, card, () => results.SelectedItem = choice);
            var replace = new MenuItem { Header = "Replace Selected Hymn" };
            replace.Click += (_, _) =>
            {
                results.SelectedItem = choice;
                Replace();
            };
            var insert = new MenuItem { Header = "Insert After" };
            insert.Click += (_, _) => Insert(item);
            var append = new MenuItem { Header = "Add To Service" };
            append.Click += (_, _) => Edit(items => items.Add(item), draft.Items.Length);
            var resource = new MenuItem { Header = "Add MIDI, PNG resource" };
            resource.Click += async (_, _) => await AddResource(item);
            card.ContextMenu = new ContextMenu { ItemsSource = new[] { replace, insert, append, resource } };
        }
        else
        {
            var start = Command("Move to Start", () => Move(0));
            var up = Command("Move Up", () => Move(order.SelectedIndex - 1));
            var down = Command("Move Down", () => Move(order.SelectedIndex + 1));
            var end = Command("Move to End", () => Move(draft.Items.Length - 1));
            card.ContextMenu = new ContextMenu
            {
                ItemsSource = new Control[]
                {
                    start, up, down, end,
                    new Separator(),
                    PlaceholderCommand(),
                    new Separator(),
                    Command("Delete", Remove)
                }
            };
            AddRowMenuButton(row, card, () =>
            {
                if (card.FindAncestorOfType<ListBoxItem>() is { } container)
                    container.IsSelected = true;
                start.IsEnabled = up.IsEnabled = order.SelectedIndex > 0;
                end.IsEnabled = down.IsEnabled = order.SelectedIndex < draft.Items.Length - 1;
            });
        }
        ToolTip.SetTip(card, choice?.ToString() ?? item.ToString());
        return card;
    }
}
