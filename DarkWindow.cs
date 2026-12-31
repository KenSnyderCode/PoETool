using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PoETool;

/// The look the windows share: dark, with the game's title font.
class DarkWindow : Form
{
    protected static readonly Color Back = Color.FromArgb(18, 16, 14), Raised = Color.FromArgb(36, 32, 27), Line = Color.FromArgb(92, 76, 50),
        Gold = Color.FromArgb(226, 196, 134), Soft = Color.FromArgb(196, 188, 174), Dim = Color.FromArgb(146, 138, 124), Warning = Color.FromArgb(255, 150, 90);

    private readonly PrivateFontCollection fonts = new();

    protected DarkWindow(string fontPath)
    {
        fonts.AddFontFile(fontPath);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "PoETool";
        Icon = Installation.Icon;
        BackColor = Back;
        ForeColor = Soft;
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
    }

    /// For pictures of the window: shown off the screen, without taking the keyboard from anyone.
    [System.ComponentModel.DefaultValue(false)]
    public bool Hidden { get; init; }
    protected override bool ShowWithoutActivation => Hidden;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!Hidden) return;
        ShowInTaskbar = false;
        Location = new Point(-5000, 0);
    }

    /// Dark title bar, on Windows versions that have it.
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        _ = DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
    }

    protected FontFamily TitleFont => fonts.Families[0];

    protected System.Windows.Forms.Label AddTitle(string text, int x, int y, int w) => AddText(text, x, y, w, 38, Gold, new Font(fonts.Families[0], 22));

    protected void AddLine(int x, int y, int w) => Controls.Add(new Panel { Bounds = new Rectangle(x, y, w, 1), BackColor = Line });

    protected System.Windows.Forms.Label AddText(string text, int x, int y, int w, int h, Color color, Font? font = null)
    {
        var label = new System.Windows.Forms.Label { Text = text, Bounds = new Rectangle(x, y, w, h), ForeColor = color, UseCompatibleTextRendering = font is not null, UseMnemonic = false };
        if (font is not null) label.Font = font;
        Controls.Add(label);
        return label;
    }

    protected Button AddButton(string text, int x, int y, int w, int h)
    {
        var button = new Button { Text = text, Bounds = new Rectangle(x, y, w, h), FlatStyle = FlatStyle.Flat, BackColor = Raised, ForeColor = Soft };
        button.FlatAppearance.BorderColor = Line;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(50, 44, 36);
        Controls.Add(button);
        return button;
    }

    protected CheckBox AddCheck(string text, int x, int y, int w, bool on)
    {
        var box = new CheckBox { Text = text, Bounds = new Rectangle(x, y, w, 28), Checked = on, ForeColor = Soft };
        Controls.Add(box);
        return box;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) fonts.Dispose();
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int what, ref int value, int size);
}
