using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace MascotLauncher;

/// <summary>描画が完了するまでの進捗と取消を提供する。進捗値は処理段階を表す。</summary>
internal sealed class Splash : Form
{
    const int W = 580, H = 320;
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 32 };
    private readonly Button cancel;
    private float seconds, shown;
    private int target;
    private string status = "準備しています";
    internal bool Running = true;
    private static Color Hex(int rgb) => Color.FromArgb(rgb | unchecked((int)0xFF000000));

    internal Splash()
    {
        FormBorderStyle = FormBorderStyle.None;
        Text = "デスクトップマスコット";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Hex(0x101932);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        TopMost = true;
        KeyPreview = true;
        cancel = new Button
        {
            Text = "×",
            AccessibleName = "起動を取り消す",
            ForeColor = Hex(0xB9C9E8),
            BackColor = Hex(0x1F2B4A),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 13f),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        cancel.FlatAppearance.BorderSize = 0;
        cancel.FlatAppearance.MouseOverBackColor = Hex(0x485477);
        cancel.Click += (_, _) => Close();
        Controls.Add(cancel);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        ResizeView(DeviceDpi);
        DpiChanged += (_, e) => ResizeView(e.DeviceDpiNew);
        animation.Tick += (_, _) =>
        {
            seconds += .032f;
            shown += (target - shown) * .21f;
            Invalidate();
        };
        VisibleChanged += (_, _) => animation.Enabled = Visible;
    }

    private void ResizeView(int dpi)
    {
        float scale = dpi / 96f;
        ClientSize = new Size((int)(W * scale), (int)(H * scale));
        cancel.SetBounds((int)(531 * scale), (int)(14 * scale), (int)(32 * scale), (int)(32 * scale));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) animation.Dispose();
        base.Dispose(disposing);
    }

    internal void Step(string text, int stage)
    {
        target = stage;
        status = text;
        Invalidate();
    }

    internal void SavePreview(string file)
    {
        Step("キャラクターを読み込んでいます", 74);
        shown = target;
        using var image = new Bitmap(Width, Height);
        DrawToBitmap(image, ClientRectangle);
        image.Save(file, ImageFormat.Png);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform(ClientSize.Width / (float)W, ClientSize.Height / (float)H);
        using var sky = new LinearGradientBrush(new Rectangle(0, 0, W, H), Hex(0x101930), Hex(0x353773), 315f);
        g.FillRectangle(sky, 0, 0, W, H);
        var stars = new Random(42);
        for (int i = 0; i < 115; i++)
        {
            float x = stars.Next(0, W), y = stars.Next(0, 226);
            float size = i % 7 == 0 ? 2 : 1;
            int alpha = (int)(104 + Math.Sin(i + seconds * 2) * 84);
            using var point = new SolidBrush(Color.FromArgb(alpha, 204, 223, 255));
            g.FillEllipse(point, x, y, size, size);
        }

        void Label(string text, string family, float size, int color, float x, float y, bool bold = false)
        {
            using var font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            using var fill = new SolidBrush(Hex(color));
            g.DrawString(text, font, fill, x, y, StringFormat.GenericTypographic);
        }
        void Star(float x, float y, float r, int color)
        {
            using var fill = new SolidBrush(Hex(color));
            using var path = new GraphicsPath();
            path.AddBezier(x, y - r, x + .18f * r, y - .2f * r, x + .18f * r, y - .2f * r, x + r, y);
            path.AddBezier(x + r, y, x + .18f * r, y + .2f * r, x + .18f * r, y + .2f * r, x, y + r);
            path.AddBezier(x, y + r, x - .18f * r, y + .2f * r, x - .18f * r, y + .2f * r, x - r, y);
            path.AddBezier(x - r, y, x - .18f * r, y - .2f * r, x - .18f * r, y - .2f * r, x, y - r);
            g.FillPath(fill, path);
        }

        // 軌道と結晶を独立に描くため、モデルが未配置でも表示できる。
        var state = g.Save();
        g.TranslateTransform(423, 139);
        using var haloShape = new GraphicsPath();
        haloShape.AddEllipse(-136, -136, 272, 272);
        using var halo = new PathGradientBrush(haloShape)
        {
            CenterColor = Color.FromArgb(154, 102, 133, 255),
            SurroundColors = [Color.FromArgb(0, 102, 133, 255)]
        };
        g.FillPath(halo, haloShape);
        using var orbit = new Pen(Color.FromArgb(140, 159, 201, 254), 1.15f);
        using var faint = new Pen(Color.FromArgb(58, 180, 209, 255), .8f);
        g.RotateTransform(-24);
        g.DrawEllipse(orbit, -134, -40, 268, 80);
        g.DrawEllipse(faint, -118, -57, 236, 114);
        g.DrawEllipse(faint, -84, -84, 168, 168);
        double angle = seconds * .82 + 3.55;
        float px = (float)Math.Cos(angle) * 134, py = (float)Math.Sin(angle) * 40;
        using var tracer = new Pen(Hex(0x93EFFF), 2);
        g.DrawArc(tracer, -134, -40, 268, 80, (float)(angle * 180 / Math.PI) - 16, 16);
        Star(px, py, 10, 0xFFDF77);
        g.RotateTransform(24);
        g.TranslateTransform(0, MathF.Sin(seconds * 2) * 3);
        PointF[] points = [new(0, -79), new(13, -16), new(59, 0), new(13, 14), new(0, 78), new(-14, 14), new(-59, 0), new(-14, -16)];
        int[] colors = [0xA5FAFF, 0x64CDD9, 0x91A4FF, 0x8A7BE9, 0xCAB6FF, 0xF6F2FF, 0xBAE7FF, 0xFFFFFF];
        for (int j = 0; j < points.Length; j++)
        {
            using var facet = new SolidBrush(Hex(colors[j]));
            g.FillPolygon(facet, [new PointF(0, 0), points[j], points[(j + 1) % points.Length]]);
        }
        Star(55, -54, 15, 0xFCE692);
        Star(-60, 59, 9, 0x88EBF6);
        Star(74, 29, 6, 0xF6FDFF);
        g.Restore(state);
        Star(45, 51, 9, 0x8CE8F5);
        Label("D E S K T O P     C O M P A N I O N", "Segoe UI", 10, 0xA6F0F7, 62, 44, true);
        Label("My Desktop", "Segoe UI", 37, 0xFFFFFF, 35, 82, true);
        Label("Maskot", "Segoe UI", 51, 0xC7C4FF, 34, 120, true);
        Label("あなたのデスクトップに、小さな相棒を。", "Yu Gothic UI", 14, 0xCFDCF5, 38, 200);
        using var footer = new SolidBrush(Color.FromArgb(180, 11, 21, 43));
        g.FillRectangle(footer, 0, 241, W, H - 241);
        Label(status, "Yu Gothic UI", 15, 0xE3EBFE, 38, 258);
        Label($"{Math.Round(shown),3}%", "Segoe UI", 14, 0x90EDF2, 502, 259, true);
        using var track = new SolidBrush(Hex(0x34435E));
        g.FillRectangle(track, 38, 293, 504, 4);
        using var gradient = new LinearGradientBrush(new Point(38, 293), new Point(542, 293), Hex(0xA298FF), Hex(0x7EEEF5));
        g.FillRectangle(gradient, 38, 293, 504 * shown / 100f, 4);
    }
}
