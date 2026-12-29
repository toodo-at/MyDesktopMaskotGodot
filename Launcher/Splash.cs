using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace MascotLauncher;

/// <summary>デスクトップ上に進捗の吹き出しだけを合成する。数値は処理段階の目安。</summary>
internal sealed class Splash : Form
{
    private const int W = 422, H = 158;
    private static readonly RectangleF CancelArea = new(350, 34, 36, 36);
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 32 };
    private readonly Stopwatch clock = new();
    private float shown;
    private float opacity = 1;
    private int target;
    private bool hover;
    private string status = "準備しています";
    internal bool Running = true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000; // WS_EX_LAYERED
            return cp;
        }
    }

    internal Splash()
    {
        FormBorderStyle = FormBorderStyle.None;
        Text = "読み込み中";
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        MouseMove += (_, e) =>
        {
            hover = IsCancel(e.Location);
            Cursor = hover ? Cursors.Hand : Cursors.Default;
        };
        MouseLeave += (_, _) => hover = false;
        MouseClick += (_, e) => { if (e.Button == MouseButtons.Left && IsCancel(e.Location)) Close(); };
        ResizeView(DeviceDpi);
        DpiChanged += (_, e) => ResizeView(e.DeviceDpiNew);
        animation.Tick += (_, _) => Render();
        VisibleChanged += (_, _) =>
        {
            animation.Enabled = Visible;
            if (Visible) { clock.Restart(); Render(); }
        };
    }

    private bool IsCancel(Point p) => CancelArea.Contains(p.X * (float)W / Width, p.Y * (float)H / Height);
    private void ResizeView(int dpi) => ClientSize = new(W * dpi / 96, H * dpi / 96);

    protected override void Dispose(bool disposing)
    {
        if (disposing) animation.Dispose();
        base.Dispose(disposing);
    }

    internal void Step(string text, int stage)
    {
        target = Math.Clamp(stage, 0, 100);
        status = text;
        AccessibleName = $"{text} {target}%　Esc で起動を取り消す";
    }

    internal void SavePreview(string file)
    {
        Step("キャラクターを読み込んでいます", 74);
        shown = target;
        using var image = DrawFrame(1.3f);
        image.Save(file, ImageFormat.Png);
    }

    internal async Task FadeOutAsync(CancellationToken token)
    {
        for (int i = 1; i <= 8; i++)
        {
            await Task.Delay(16, token);
            opacity = 1 - i / 8f;
            Render();
        }
    }

    private void Render()
    {
        if (!IsHandleCreated || !Visible) return;
        shown = target == 100 ? 100 : shown + (target - shown) * .23f;
        float time = (float)clock.Elapsed.TotalSeconds;
        using var frame = DrawFrame(time);
        LayeredWindow.Present(Handle, Location, frame, (byte)(255 * opacity * Math.Min(1, time / .18f)));
    }

    private static GraphicsPath Rounded(float x, float y, float width, float height, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + width - d, y, d, d, 270, 90);
        path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
        path.AddArc(x, y + height - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private Bitmap DrawFrame(float time)
    {
        var frame = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(frame);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(Width / (float)W, Height / (float)H);
        g.Clear(Color.Transparent);

        // 背景は描かず、会話 UI と同じ白・紺・青・ミントで構成する。
        for (int i = 12; i > 0; i--)
        {
            using var shade = new SolidBrush(Color.FromArgb(5, 28, 48, 75));
            using var shadow = Rounded(18 - i, 24 - i, 386 + 2 * i, 96 + 2 * i, 25 + i);
            g.FillPath(shade, shadow);
        }
        using var surface = new LinearGradientBrush(new Point(0, 20), new Point(0, 116),
            Color.FromArgb(252, 255, 255, 255), Color.FromArgb(248, 243, 249, 255));
        using var outline = new Pen(Color.FromArgb(220, 205, 222, 246), 1);
        using var panel = Rounded(18, 19, 386, 96, 25);
        g.FillPath(surface, panel);
        g.DrawPath(outline, panel);

        // 末尾の小さな泡と、入力待ちの三点を位相をずらして動かす。
        void Dot(float x, float y, float radius, Color color)
        {
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, x - radius, y - radius, 2 * radius, 2 * radius);
        }
        for (int i = 0; i < 2; i++)
        {
            float x = 349 + 18 * i, y = 124 + 12 * i + 2 * MathF.Sin(time * 3 - i);
            float r = 8 - 3 * i;
            Dot(x, y + 1, r + 1, Color.FromArgb(96, 81, 123, 185));
            Dot(x, y, r, Color.FromArgb(250, 237, 245, 255));
        }
        Color blue = Color.FromArgb(49, 94, 193);
        Color mint = Color.FromArgb(17, 124, 120);
        Color[] colors = [blue, Color.FromArgb(80, 156, 218), mint];
        for (int i = 0; i < 3; i++)
        {
            float lift = MathF.Pow(MathF.Max(0, MathF.Sin(time * 5.4f - i * .95f)), 2);
            Dot(45 + i * 12, 55 - 6 * lift, 4 + lift, colors[i]);
        }
        using var textFont = new Font("Yu Gothic UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
        using var percentFont = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(Color.FromArgb(28, 48, 75));
        using var accent = new SolidBrush(blue);
        using var format = new StringFormat
        {
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };
        g.DrawString(status, textFont, ink, new RectangleF(83, 33, 270, 38), format);
        format.Alignment = StringAlignment.Far;
        g.DrawString($"{Math.Round(shown)}%", percentFont, accent, new RectangleF(331, 70, 51, 26), format);
        Dot(368, 52, 14, hover ? blue : Color.FromArgb(228, 238, 254));
        using var cross = new Pen(hover ? Color.White : blue, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(cross, 364, 48, 372, 56);
        g.DrawLine(cross, 364, 56, 372, 48);
        using var baseLine = Rounded(42, 80, 286, 6, 3);
        using var track = new SolidBrush(Color.FromArgb(217, 230, 248));
        g.FillPath(track, baseLine);
        if (shown > 0)
        {
            float length = Math.Max(6, 286 * shown / 100);
            using var line = Rounded(42, 80, length, 6, 3);
            using var gradient = new LinearGradientBrush(new PointF(42, 80), new PointF(42 + length, 80),
                blue, Color.FromArgb(46, 186, 178));
            g.FillPath(gradient, line);
        }
        return frame;
    }
}
