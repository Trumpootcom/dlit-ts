using Avalonia.Media;

namespace LitTS;

// Dimensions are in display-scaled pixels. Rebuild LitTS after editing.
internal static class LayoutConfig
{
    public const bool ShowHymnalThumbnails = true; // Set to false to display spines.

    public const int LeftColumnWidth = 520;
    public const int BrowserPercent = 45; // Order of Worship gets the remainder.
    public const double WindowMargin = 4;
    public const double PaneMargin = 4; // Adjacent panes each contribute this margin.
    public const double HeadingGap = 8; // Above Services and Order of Worship headings.
    public const double ControlRowGap = 8;
    public const double TemplateListHeight = 112;

    public const double TitleFontSize = 16;
    public const FontWeight TitleWeight = FontWeight.SemiBold;
    public const double TitlePaddingX = 8;
    public const double TitlePaddingY = 4;
    public const double TitleBarHeight = double.NaN; // Automatic, or set a fixed height such as 34.
    public const double PaneRadius = 8; // Also sets the footer height.
}
