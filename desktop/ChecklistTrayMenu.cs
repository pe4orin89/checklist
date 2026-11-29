using System.Drawing.Drawing2D;

namespace Checklist;

internal sealed class ChecklistTrayMenu : ContextMenuStrip
{
    internal const int CornerRadius = 10;

    public ChecklistTrayMenu()
    {
        ShowImageMargin = false;
        ShowCheckMargin = false;
        DropShadowEnabled = false;
        Padding = new Padding(5);
    }

    public void ApplyPalette(DesktopPalette palette)
    {
        BackColor = palette.Surface;
        ForeColor = palette.Text;
        Renderer = new TrayMenuRenderer(palette);
        foreach (var entry in Items.OfType<ToolStripMenuItem>())
        {
            entry.ForeColor = palette.Text;
            entry.TextAlign = ContentAlignment.MiddleLeft;
            entry.Padding = new Padding(14, 6, 14, 6);
        }
    }

    protected override void OnSizeChanged(EventArgs args)
    {
        base.OnSizeChanged(args);
        UpdateOutline();
    }

    protected override void OnOpened(EventArgs args)
    {
        base.OnOpened(args);
        UpdateOutline();
    }

    private void UpdateOutline()
    {
        if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
        using var path = DesktopShapes.RoundedRectangle(ClientRectangle, LogicalToDeviceUnits(CornerRadius));
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }
}

internal sealed class TrayMenuRenderer(DesktopPalette palette) : ToolStripRenderer
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs args)
    {
        using var background = new SolidBrush(palette.Surface);
        args.Graphics.FillRectangle(background, args.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs args)
    {
        var size = args.ToolStrip.ClientSize;
        if (size.Width < 2 || size.Height < 2) return;
        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var outline = DesktopShapes.RoundedRectangle(new RectangleF(.5f, .5f, size.Width - 1, size.Height - 1),
            args.ToolStrip.LogicalToDeviceUnits(ChecklistTrayMenu.CornerRadius));
        using var border = new Pen(palette.Border);
        args.Graphics.DrawPath(border, outline);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs args)
    {
        if (!args.Item.Selected) return;
        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(palette.Hover);
        using var highlight = DesktopShapes.RoundedRectangle(
            new RectangleF(1, 1, Math.Max(1, args.Item.Width - 2), Math.Max(1, args.Item.Height - 2)), 6);
        args.Graphics.FillPath(fill, highlight);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs args)
    {
        if (args.Item is not ToolStripMenuItem)
        {
            base.OnRenderItemText(args);
            return;
        }

        var padding = args.Item.Padding;
        var textBounds = new Rectangle(padding.Left, 0, Math.Max(1, args.Item.Width - padding.Horizontal), args.Item.Height);
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
            | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(args.Graphics, args.Text, args.TextFont, textBounds,
            args.Item.Enabled ? palette.Text : palette.Muted, flags);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs args)
    {
        using var line = new Pen(palette.Border);
        args.Graphics.DrawLine(line, 8, args.Item.Height / 2, args.Item.Width - 8, args.Item.Height / 2);
    }
}

internal static class DesktopShapes
{
    public static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
