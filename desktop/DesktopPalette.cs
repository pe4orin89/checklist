namespace Checklist;

internal sealed record DesktopPalette(Color Surface, Color Text, Color Muted, Color Border, Color Hover, Color Accent)
{
    public static DesktopPalette ForTheme(string? theme) => theme switch
    {
        "light" => new(Color.FromArgb(249, 251, 250), Color.FromArgb(25, 37, 30), Color.FromArgb(71, 87, 78),
            Color.FromArgb(205, 214, 207), Color.FromArgb(213, 228, 219), Color.FromArgb(35, 102, 65)),
        "blue" => new(Color.FromArgb(25, 40, 61), Color.FromArgb(238, 245, 255), Color.FromArgb(183, 200, 223),
            Color.FromArgb(53, 73, 96), Color.FromArgb(38, 63, 92), Color.FromArgb(169, 203, 255)),
        _ => new(Color.FromArgb(33, 34, 36), Color.FromArgb(240, 241, 240), Color.FromArgb(171, 173, 175),
            Color.FromArgb(69, 72, 74), Color.FromArgb(43, 53, 48), Color.FromArgb(167, 221, 190))
    };
}
