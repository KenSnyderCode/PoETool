using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PoETool;

/// Draws labels in the game's font.
class LabelPainter : IDisposable
{
    private readonly PrivateFontCollection fonts = new();

    public LabelPainter(string fontPath) => fonts.AddFontFile(fontPath);

    /// `time` in seconds drives the dots; `opacity` is 0 to 1 for each label.
    public void Paint(Graphics g, IEnumerable<Label> labels, double time = 0, Func<Label, float>? opacity = null)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        foreach (var l in labels)
        {
            float alpha = opacity?.Invoke(l) ?? 1;
            if (l.State == LabelState.Working) { PaintDots(g, l, time, alpha); continue; }
            using var font = new Font(fonts.Families[0], l.FontSize, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb((int)(255 * alpha), l.Color));
            using var shadow = new SolidBrush(Color.FromArgb((int)(110 * alpha), 0, 0, 0));
            for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++)
                    if (Math.Abs(dx) + Math.Abs(dy) is > 0 and < 4)
                        g.DrawString(l.Text, font, shadow, l.Right + dx, l.MiddleY + dy, format);
            g.DrawString(l.Text, font, brush, l.Right, l.MiddleY, format);
        }
    }

    /// Three gold dots with a soft wave of light running through them.
    private static void PaintDots(Graphics g, Label l, double time, float alpha)
    {
        float radius = l.FontSize * 0.1f, gap = l.FontSize * 0.38f;
        for (int i = 0; i < 3; i++)
        {
            float wave = (float)(0.5 + 0.5 * Math.Sin(time * 2 * Math.PI / 0.9 - i * 0.95));
            wave *= wave; // Short bright peaks, longer rest.
            float r = radius * (0.85f + 0.3f * wave);
            float x = l.Right - radius - (2 - i) * gap, y = l.MiddleY + l.FontSize * 0.12f - wave * l.FontSize * 0.12f;
            using var shadow = new SolidBrush(Color.FromArgb((int)(120 * alpha), 0, 0, 0));
            using var glow = new SolidBrush(Color.FromArgb((int)(60 * wave * alpha), 255, 205, 120));
            using var dot = new SolidBrush(Color.FromArgb((int)((80 + 175 * wave) * alpha), 236, 208, 150));
            g.FillEllipse(shadow, x - r - 1.2f, y - r - 1.2f, 2 * r + 2.4f, 2 * r + 2.4f);
            g.FillEllipse(glow, x - r * 2.2f, y - r * 2.2f, r * 4.4f, r * 4.4f);
            g.FillEllipse(dot, x - r, y - r, 2 * r, 2 * r);
        }
    }

    public void Dispose() => fonts.Dispose();
}

/// A see-through window over the game that never takes clicks or focus.
class OverlayWindow : Form
{
    private const double FadeSeconds = 0.14;
    private readonly LabelPainter painter;
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 15 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private List<(Label Label, double Since)> shown = [];
    private Point origin;

    public OverlayWindow(LabelPainter painter)
    {
        this.painter = painter;
        animation.Tick += (_, _) => Draw();
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "PoETool overlay";
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
            return p;
        }
    }

    /// Shows labels whose positions are relative to `origin` on the screen. Call it again with
    /// newer labels as they come in; new numbers fade in, and the dots keep moving meanwhile.
    public void ShowLabels(IReadOnlyList<Label> labels, Point origin)
    {
        if (labels.Count == 0) { HideLabels(); return; }
        double now = clock.Elapsed.TotalSeconds;
        this.origin = origin;
        shown = labels.Select(l =>
        {
            var before = shown.Where(s => s.Label.State == l.State && s.Label.Text == l.Text
                && Math.Abs(s.Label.MiddleY - l.MiddleY) < l.FontSize / 2 && Math.Abs(s.Label.Right - l.Right) < l.FontSize * 8).ToList();
            return (l, before.Count > 0 ? before[0].Since : now);
        }).ToList();
        Draw();
        Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
    }

    private void Draw()
    {
        if (shown.Count == 0) { animation.Stop(); return; }
        double now = clock.Elapsed.TotalSeconds;
        var labels = shown.Select(s => s.Label).ToList();
        float pad = labels.Max(l => l.FontSize) * 1.5f;
        var area = Rectangle.Round(RectangleF.FromLTRB(labels.Min(l => l.Right - l.FontSize * 5), labels.Min(l => l.MiddleY) - pad,
            labels.Max(l => l.Right) + pad, labels.Max(l => l.MiddleY) + pad));
        using var picture = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.TranslateTransform(-area.X, -area.Y);
            foreach (var (label, since) in shown)
                painter.Paint(g, [label], now, _ => (float)Math.Clamp((now - since) / FadeSeconds, 0.05, 1));
        }
        Native.SetLayeredPicture(Handle, picture, new Point(origin.X + area.X, origin.Y + area.Y));
        // Nothing moves once every number is in, so stop drawing.
        animation.Enabled = shown.Any(s => s.Label.State == LabelState.Working || now - s.Since < FadeSeconds);
    }

    public void HideLabels()
    {
        shown = [];
        animation.Stop();
        Native.ShowWindow(Handle, 0);
    }
}
