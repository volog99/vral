using System.Drawing.Drawing2D;

namespace Ryzhuk.Assistant.Tray;

/// <summary>Status icons drawn in code (a colored disc), so the project ships no binary assets.</summary>
internal static class TrayIcons
{
    public static Icon For(TrayHealth health) => health switch
    {
        TrayHealth.Ok => Cache.Value[0],
        TrayHealth.Paused => Cache.Value[1],
        TrayHealth.Stopped => Cache.Value[2],
        TrayHealth.TokenUnavailable => Cache.Value[3],
        _ => Cache.Value[4],
    };

    private static readonly Lazy<Icon[]> Cache = new(() =>
    [
        Draw(Color.FromArgb(46, 160, 67)),
        Draw(Color.FromArgb(227, 160, 8)),
        Draw(Color.FromArgb(207, 34, 46)),
        Draw(Color.FromArgb(130, 80, 223)),
        Draw(Color.FromArgb(110, 118, 129)),
    ]);

    private static Icon Draw(Color fill)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(Color.White, 2);
            graphics.FillEllipse(brush, 3, 3, 26, 26);
            graphics.DrawEllipse(pen, 3, 3, 26, 26);
        }

        // The handle is owned by the process for its whole life (five cached icons), so it is deliberately not destroyed.
        return Icon.FromHandle(bitmap.GetHicon());
    }
}
