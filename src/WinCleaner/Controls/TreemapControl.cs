using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Com.WinCleaner.Models;

namespace Com.WinCleaner.Controls;

public sealed class TreemapControl : FrameworkElement
{
    public static readonly DependencyProperty ItemsProperty =
        DependencyProperty.Register(
            nameof(Items),
            typeof(IEnumerable<DiskTreeNode>),
            typeof(TreemapControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnItemsChanged));

    public static readonly DependencyProperty NodeSelectedCommandProperty =
        DependencyProperty.Register(
            nameof(NodeSelectedCommand),
            typeof(ICommand),
            typeof(TreemapControl));

    public static readonly DependencyProperty OpenInExplorerCommandProperty =
        DependencyProperty.Register(
            nameof(OpenInExplorerCommand),
            typeof(ICommand),
            typeof(TreemapControl));

    public static readonly DependencyProperty AddToWhitelistCommandProperty =
        DependencyProperty.Register(
            nameof(AddToWhitelistCommand),
            typeof(ICommand),
            typeof(TreemapControl));

    private const int MaxVisibleTiles = 24;
    private const double Gap = 2.0;

    private static readonly Color[] Palette =
    [
        Color.FromRgb(46, 125, 214),
        Color.FromRgb(30, 142, 90),
        Color.FromRgb(109, 74, 255),
        Color.FromRgb(194, 125, 14),
        Color.FromRgb(201, 59, 59),
        Color.FromRgb(14, 148, 178),
        Color.FromRgb(95, 108, 128),
        Color.FromRgb(142, 68, 173)
    ];

    private static readonly SolidColorBrush[] DirectoryBrushes = CreateBrushes(220);
    private static readonly SolidColorBrush[] FileBrushes = CreateBrushes(175);
    private static readonly SolidColorBrush AggregateBrush = CreateFrozenBrush(Color.FromArgb(190, 105, 114, 128));
    private static readonly SolidColorBrush SubtitleBrush = CreateFrozenBrush(Color.FromArgb(230, 255, 255, 255));
    private static readonly Typeface TitleTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface SubtitleTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private readonly List<TileHit> _tiles = [];
    private Size _lastLayoutSize;
    private TileHit? _hoveredTile;
    private TileHit? _contextTargetTile;
    private readonly ContextMenu _tileContextMenu;

    public TreemapControl()
    {
        ClipToBounds = true;
        ToolTip = new ToolTip();
        ToolTipService.SetInitialShowDelay(this, 200);

        _tileContextMenu = new ContextMenu();
        var openItem = new MenuItem { Header = "在檔案總管開啟位置" };
        openItem.Click += (_, _) =>
        {
            if (_contextTargetTile is { Node: var node } && OpenInExplorerCommand?.CanExecute(node) == true)
            {
                OpenInExplorerCommand.Execute(node);
            }
        };
        _tileContextMenu.Items.Add(openItem);

        var whitelistItem = new MenuItem { Header = "加入白名單" };
        whitelistItem.Click += (_, _) =>
        {
            if (_contextTargetTile is { Node: var node } && AddToWhitelistCommand?.CanExecute(node) == true)
            {
                AddToWhitelistCommand.Execute(node);
            }
        };
        _tileContextMenu.Items.Add(whitelistItem);
    }

    public IEnumerable<DiskTreeNode>? Items
    {
        get => (IEnumerable<DiskTreeNode>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public ICommand? NodeSelectedCommand
    {
        get => (ICommand?)GetValue(NodeSelectedCommandProperty);
        set => SetValue(NodeSelectedCommandProperty, value);
    }

    public ICommand? OpenInExplorerCommand
    {
        get => (ICommand?)GetValue(OpenInExplorerCommandProperty);
        set => SetValue(OpenInExplorerCommandProperty, value);
    }

    public ICommand? AddToWhitelistCommand
    {
        get => (ICommand?)GetValue(AddToWhitelistCommandProperty);
        set => SetValue(AddToWhitelistCommandProperty, value);
    }

    private static SolidColorBrush[] CreateBrushes(byte alpha)
    {
        var brushes = new SolidColorBrush[Palette.Length];
        for (var i = 0; i < Palette.Length; i++)
        {
            var c = Palette[i];
            brushes[i] = CreateFrozenBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        return brushes;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static void OnItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TreemapControl control)
        {
            control._lastLayoutSize = Size.Empty;
            control.InvalidateVisual();
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (Math.Abs(sizeInfo.NewSize.Width - _lastLayoutSize.Width) >= 2 ||
            Math.Abs(sizeInfo.NewSize.Height - _lastLayoutSize.Height) >= 2)
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        _tiles.Clear();
        _lastLayoutSize = RenderSize;

        if (ActualWidth < 20 || ActualHeight < 20 || Items is null)
        {
            return;
        }

        var ordered = Items
            .Where(n => n.SizeBytes > 0)
            .OrderByDescending(n => n.SizeBytes)
            .ToList();

        if (ordered.Count == 0)
        {
            return;
        }

        var totalBytes = ordered.Sum(n => (double)n.SizeBytes);
        List<DiskTreeNode> displayNodes;
        if (ordered.Count > MaxVisibleTiles)
        {
            displayNodes = ordered.Take(MaxVisibleTiles).ToList();
            var rest = ordered.Skip(MaxVisibleTiles).ToList();
            var restBytes = rest.Sum(n => n.SizeBytes);
            var restFiles = rest.Sum(n => n.FileCount);
            if (restBytes > 0)
            {
                displayNodes.Add(new DiskTreeNode
                {
                    Name = $"其他（{rest.Count} 項）",
                    FullPath = string.Empty,
                    IsDirectory = false,
                    SizeBytes = restBytes,
                    FileCount = restFiles,
                    PercentageOfParent = totalBytes > 0
                        ? Math.Round(restBytes / totalBytes * 100.0, 1)
                        : 0
                });
            }
        }
        else
        {
            displayNodes = ordered;
        }

        var remaining = new Rect(0, 0, ActualWidth, ActualHeight);
        var totalArea = remaining.Width * remaining.Height;
        if (totalBytes <= 0 || totalArea <= 0)
        {
            return;
        }

        var scale = totalArea / totalBytes;
        var scaled = new double[displayNodes.Count];
        for (var i = 0; i < displayNodes.Count; i++)
        {
            scaled[i] = displayNodes[i].SizeBytes * scale;
        }

        Squarify(displayNodes, scaled, 0, remaining, 0);

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var tile in _tiles)
        {
            drawingContext.DrawRoundedRectangle(tile.Brush, null, tile.Bounds, 4, 4);

            if (tile.Bounds.Width < 64 || tile.Bounds.Height < 34)
            {
                continue;
            }

            var textWidth = Math.Max(1, tile.Bounds.Width - 12);
            var titleText = new FormattedText(
                tile.Node.Name,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                TitleTypeface,
                12,
                Brushes.White,
                dpi)
            {
                MaxTextWidth = textWidth,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };

            var showSubtitle = tile.Bounds.Height >= 48;
            var totalTextHeight = showSubtitle ? titleText.Height + 16 : titleText.Height;
            var y = tile.Bounds.Y + (tile.Bounds.Height - totalTextHeight) / 2;
            var x = tile.Bounds.X + 6;

            drawingContext.DrawText(titleText, new Point(x, y));

            if (showSubtitle)
            {
                var subtitleText = new FormattedText(
                    $"{tile.Node.FormattedSize} ({tile.Node.PercentageText})",
                    CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    SubtitleTypeface,
                    11,
                    SubtitleBrush,
                    dpi)
                {
                    MaxTextWidth = textWidth,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };

                drawingContext.DrawText(subtitleText, new Point(x, y + titleText.Height + 2));
            }
        }
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        return new PointHitTestResult(this, hitTestParameters.HitPoint);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitTestTile(e.GetPosition(this));
        if (ReferenceEquals(hit, _hoveredTile))
        {
            return;
        }

        _hoveredTile = hit;
        Cursor = hit is { Node.IsDirectory: true } ? Cursors.Hand : Cursors.Arrow;

        if (ToolTip is ToolTip tip)
        {
            if (hit is null)
            {
                tip.IsOpen = false;
                tip.Content = null;
            }
            else
            {
                tip.Content = hit.Tooltip;
            }
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoveredTile = null;
        if (ToolTip is ToolTip tip)
        {
            tip.IsOpen = false;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var hit = HitTestTile(e.GetPosition(this));
        if (hit is { Node.IsDirectory: true } && NodeSelectedCommand?.CanExecute(hit.Node) == true)
        {
            NodeSelectedCommand.Execute(hit.Node);
        }
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var hit = HitTestTile(e.GetPosition(this));
        if (hit is null || hit.IsAggregate)
        {
            return;
        }

        _contextTargetTile = hit;
        _tileContextMenu.PlacementTarget = this;
        _tileContextMenu.IsOpen = true;
        e.Handled = true;
    }

    private TileHit? HitTestTile(Point point)
    {
        for (var i = 0; i < _tiles.Count; i++)
        {
            if (_tiles[i].Bounds.Contains(point))
            {
                return _tiles[i];
            }
        }

        return null;
    }

    private void Squarify(
        List<DiskTreeNode> nodes,
        double[] areas,
        int startIndex,
        Rect bounds,
        int colorOffset)
    {
        if (startIndex >= nodes.Count || bounds.Width < 2 || bounds.Height < 2)
        {
            return;
        }

        var row = new List<int>();
        var shortSide = Math.Min(bounds.Width, bounds.Height);
        var currentWorst = double.MaxValue;
        var index = startIndex;

        while (index < nodes.Count)
        {
            row.Add(index);
            var candidateWorst = WorstAspectRatio(row, areas, shortSide);
            if (candidateWorst <= currentWorst)
            {
                currentWorst = candidateWorst;
                index++;
            }
            else
            {
                row.RemoveAt(row.Count - 1);
                break;
            }
        }

        var nextBounds = LayoutRow(nodes, areas, row, bounds, colorOffset);
        Squarify(nodes, areas, index, nextBounds, colorOffset + row.Count);
    }

    private static double WorstAspectRatio(List<int> row, double[] areas, double shortSide)
    {
        if (row.Count == 0 || shortSide <= 0)
        {
            return double.MaxValue;
        }

        double sum = 0;
        var minArea = double.MaxValue;
        var maxArea = 0.0;
        foreach (var i in row)
        {
            var a = areas[i];
            sum += a;
            if (a < minArea) minArea = a;
            if (a > maxArea) maxArea = a;
        }

        if (sum <= 0 || minArea <= 0)
        {
            return double.MaxValue;
        }

        var s2 = shortSide * shortSide;
        var sum2 = sum * sum;
        return Math.Max((s2 * maxArea) / sum2, sum2 / (s2 * minArea));
    }

    private Rect LayoutRow(
        List<DiskTreeNode> nodes,
        double[] areas,
        List<int> row,
        Rect bounds,
        int colorOffset)
    {
        double rowSum = 0;
        foreach (var idx in row)
        {
            rowSum += areas[idx];
        }

        if (rowSum <= 0)
        {
            return bounds;
        }

        var isHorizontal = bounds.Width >= bounds.Height;
        if (isHorizontal)
        {
            var colWidth = Math.Clamp(rowSum / bounds.Height, 1, bounds.Width);
            var y = bounds.Y;
            for (var i = 0; i < row.Count; i++)
            {
                var idx = row[i];
                var h = Math.Max(1, areas[idx] / colWidth);
                if (i == row.Count - 1)
                {
                    h = Math.Max(1, bounds.Bottom - y);
                }

                AddTile(nodes[idx], new Rect(bounds.X, y, colWidth, h), colorOffset + i);
                y += h;
            }

            return new Rect(bounds.X + colWidth, bounds.Y, Math.Max(0, bounds.Width - colWidth), bounds.Height);
        }
        else
        {
            var rowHeight = Math.Clamp(rowSum / bounds.Width, 1, bounds.Height);
            var x = bounds.X;
            for (var i = 0; i < row.Count; i++)
            {
                var idx = row[i];
                var w = Math.Max(1, areas[idx] / rowHeight);
                if (i == row.Count - 1)
                {
                    w = Math.Max(1, bounds.Right - x);
                }

                AddTile(nodes[idx], new Rect(x, bounds.Y, w, rowHeight), colorOffset + i);
                x += w;
            }

            return new Rect(bounds.X, bounds.Y + rowHeight, bounds.Width, Math.Max(0, bounds.Height - rowHeight));
        }
    }

    private void AddTile(DiskTreeNode node, Rect rawBounds, int colorIndex)
    {
        var width = Math.Max(1, rawBounds.Width - Gap);
        var height = Math.Max(1, rawBounds.Height - Gap);
        var rect = new Rect(rawBounds.X + Gap / 2, rawBounds.Y + Gap / 2, width, height);
        var isAggregate = string.IsNullOrEmpty(node.FullPath);

        var paletteIndex = Math.Abs(colorIndex) % Palette.Length;
        var brush = isAggregate
            ? AggregateBrush
            : node.IsDirectory ? DirectoryBrushes[paletteIndex] : FileBrushes[paletteIndex];

        var tooltip = isAggregate
            ? $"{node.Name}\n合計：{node.FormattedSize}（{node.PercentageText}）\n項目數：{node.FileCount}"
            : $"{node.FullPath}\n大小：{node.FormattedSize}（{node.PercentageText}）\n項目數：{node.FileCount}";

        _tiles.Add(new TileHit(node, rect, brush, tooltip, isAggregate));
    }

    private sealed record TileHit(
        DiskTreeNode Node,
        Rect Bounds,
        SolidColorBrush Brush,
        string Tooltip,
        bool IsAggregate);
}
