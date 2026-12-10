using System.Windows;
using System.Windows.Media;
using Em.Controls.Grid;

namespace Em.Ui.Wpf.Controls;

/// <summary>How tightly a grid draws its rows, headers, bands and total footer.</summary>
public enum GridDensity
{
    /// <summary>The default sizes: 36 DIP rows, a 44 DIP column header, 26 DIP bands, a 40 DIP footer and 14 DIP cell text.</summary>
    Standard,
    /// <summary>Dense sizes for planning screens: 26 DIP rows, a 28 DIP column header, 24 DIP bands, a 30 DIP footer and 12 DIP cell text.</summary>
    Compact
}

/// <summary>Which lines a grid draws between its data cells.</summary>
[Flags]
public enum GridLines
{
    /// <summary>No lines between rows or columns.</summary>
    None = 0,
    /// <summary>A line under every data row. This is the default.</summary>
    Horizontal = 1,
    /// <summary>A line after every column, through the column header and the data rows.</summary>
    Vertical = 2,
    /// <summary>Lines under every data row and after every column.</summary>
    Both = Horizontal | Vertical
}

/// <summary>
/// Customizes how one band is drawn: its header caption, and the background of the column headers and total footer
/// cells of the columns under it. Cell backgrounds stay with <see cref="GridCellPresentation"/>.
/// </summary>
public sealed class GridBandPresentation
{
    /// <summary>Gets or sets the band caption this presentation applies to, as set in <see cref="GridColumn.Band"/>.</summary>
    public string Band { get; set; } = "";
    /// <summary>Gets or sets the background of the band header, its column headers and their total footer cells, or null to keep the default.</summary>
    public Brush? Background { get; set; }
    /// <summary>Gets or sets the colour of the band caption, or null to keep the default.</summary>
    public Brush? Foreground { get; set; }
    /// <summary>Gets or sets the weight of the band caption. The default is normal.</summary>
    public FontWeight FontWeight { get; set; } = FontWeights.Normal;
    /// <summary>Gets or sets how the band caption is aligned. The default is centered.</summary>
    public TextAlignment Alignment { get; set; } = TextAlignment.Center;
    /// <summary>Gets or sets a function that returns the text colour of a column's total footer cell, or null to keep the default.</summary>
    public Func<GridColumn, Brush?>? FooterForeground { get; set; }
}
