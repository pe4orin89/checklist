using System.Drawing.Drawing2D;

namespace Checklist;

internal sealed class ReminderPopup : Form
{
    private readonly DesktopPalette palette;
    private readonly System.Windows.Forms.Timer timeout;
    private readonly Font headerFont = new("Segoe UI", 9, FontStyle.Bold);
    private readonly Font titleFont = new("Segoe UI", 11, FontStyle.Bold);
    private readonly Font detailFont = new("Segoe UI", 9);

    public ReminderPopup(DesktopPalette palette, DesktopLanguage language, string title, string subtitle, Action open, Action<string> snooze)
    {
        this.palette = palette;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(356, 142);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = palette.Surface;
        ForeColor = palette.Text;
        Cursor = Cursors.Hand;
        Text = title;
        AccessibleName = language.Reminder;

        Controls.Add(CreateLine(language.Reminder, palette.Accent, headerFont, 10, 22));
        Controls.Add(CreateLine(title, palette.Text, titleFont, 34, 31));
        Controls.Add(CreateLine(subtitle, palette.Muted, detailFont, 69, 24));
        foreach (Control line in Controls) line.Click += (_, _) => open();
        Click += (_, _) => open();

        var close = new Button
        {
            Text = "×",
            AccessibleName = language.CloseReminder,
            FlatStyle = FlatStyle.Flat,
            ForeColor = palette.Muted,
            BackColor = palette.Surface,
            Bounds = new Rectangle(318, 8, 29, 27),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            TabStop = false
        };
        close.FlatAppearance.BorderSize = 0;
        close.FlatAppearance.MouseOverBackColor = palette.Hover;
        close.Click += (_, _) => Close();
        Controls.Add(close);
        close.BringToFront();

        AddSnoozeButton(language.SnoozeHour, new Rectangle(94, 100, 103, 29), "hour", snooze);
        AddSnoozeButton(language.SnoozeTomorrow, new Rectangle(203, 100, 137, 29), "tomorrow", snooze);

        timeout = new System.Windows.Forms.Timer { Interval = 7500 };
        timeout.Tick += (_, _) => Close();
    }

    private void AddSnoozeButton(string text, Rectangle bounds, string delay, Action<string> snooze)
    {
        var button = new Button
        {
            Text = text,
            Font = detailFont,
            FlatStyle = FlatStyle.Flat,
            ForeColor = palette.Text,
            BackColor = palette.Surface,
            Bounds = bounds,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            TabStop = false
        };
        button.FlatAppearance.BorderColor = palette.Border;
        button.FlatAppearance.MouseOverBackColor = palette.Hover;
        button.Click += (_, _) => { Close(); snooze(delay); };
        Controls.Add(button);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var style = base.CreateParams;
            const int noActivate = 0x08000000;
            const int toolWindow = 0x00000080;
            style.ExStyle |= noActivate | toolWindow;
            return style;
        }
    }

    private Label CreateLine(string text, Color color, Font font, int y, int height) => new()
    {
        Text = text,
        Font = font,
        ForeColor = color,
        AutoEllipsis = true,
        Bounds = new Rectangle(16, y, y == 10 ? 290 : 323, height),
        Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        Cursor = Cursors.Hand,
        TextAlign = ContentAlignment.MiddleLeft
    };

    public void ShowNearTray()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
        var inset = LogicalToDeviceUnits(12);
        Location = new Point(area.Right - Width - inset, area.Bottom - Height - inset);
        Show();
        Location = new Point(area.Right - Width - inset, area.Bottom - Height - inset);
        timeout.Start();
    }

    protected override void OnSizeChanged(EventArgs args)
    {
        base.OnSizeChanged(args);
        if (ClientSize.Width <= 12 || ClientSize.Height <= 12) return;
        using var path = DesktopShapes.RoundedRectangle(ClientRectangle, LogicalToDeviceUnits(10));
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var border = new Pen(palette.Border, 2);
        using var path = DesktopShapes.RoundedRectangle(ClientRectangle, LogicalToDeviceUnits(10));
        args.Graphics.DrawPath(border, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timeout.Dispose();
            headerFont.Dispose();
            titleFont.Dispose();
            detailFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
