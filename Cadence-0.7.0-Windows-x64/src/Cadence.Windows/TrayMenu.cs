using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Cadence.Windows;

internal sealed class TrayMenu : ContextMenuStrip
{
    private static readonly Color Surface = Color.FromArgb(33, 34, 47);
    private static readonly Color Border = Color.FromArgb(77, 84, 105);
    private static readonly Color Divider = Color.FromArgb(53, 55, 71);
    private static readonly Color Hover = Color.FromArgb(54, 66, 86);
    private static readonly Color TextColor = Color.FromArgb(243, 243, 241);
    private static readonly Color IconColor = Color.FromArgb(178, 192, 208);
    private static readonly Color ActiveColor = Color.FromArgb(182, 240, 188);
    private readonly Font _font = new("Segoe UI", 10);

    public TrayMenu()
    {
        Font = _font;
        ShowCheckMargin = SystemInformation.HighContrast;
        ImageScalingSize = new Size(18, 18);
        if (SystemInformation.HighContrast) return;
        BackColor = Surface;
        ForeColor = TextColor;
        Padding = new Padding(5, 5, 5, 5);
        Renderer = new MenuRenderer();
    }

    public ToolStripMenuItem AddAction(string label, string glyph, EventHandler action)
    {
        var item = new ToolStripMenuItem(label, DrawIcon(glyph), action) { Padding = new Padding(2, 4, 22, 4) };
        if (!SystemInformation.HighContrast) item.ForeColor = TextColor;
        Items.Add(item);
        return item;
    }

    private static Bitmap DrawIcon(string glyph)
    {
        var image = new Bitmap(24, 24);
        using var graphics = Graphics.FromImage(image);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe Fluent Icons", 18, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(SystemInformation.HighContrast ? SystemColors.MenuText : IconColor);
        using var align = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(glyph, font, ink, new RectangleF(0, 0, 24, 24), align);
        return image;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (ToolStripItem item in Items) item.Image?.Dispose();
            _font.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class MenuPalette : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color MenuBorder => Border;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color SeparatorDark => Divider;
        public override Color SeparatorLight => Divider;
    }

    private sealed class MenuRenderer() : ToolStripProfessionalRenderer(new MenuPalette())
    {
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            using var fill = new SolidBrush(Hover);
            var row = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height);
            e.Graphics.FillRoundedRectangle(fill, row, new Size(5, 5));
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Item is not ToolStripMenuItem { Checked: true })
            {
                if (e.Image is not null) e.Graphics.DrawImage(e.Image, e.ImageRectangle);
                return;
            }

            var circle = e.ImageRectangle;
            circle.Inflate(-2, -2);
            using var fill = new SolidBrush(ActiveColor);
            using var check = new Pen(Surface, Math.Max(1.3f, circle.Width / 10f))
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            };
            var smoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillEllipse(fill, circle);
            e.Graphics.DrawLines(check, new PointF[]
            {
                new(circle.X + circle.Width * 0.27f, circle.Y + circle.Height * 0.52f),
                new(circle.X + circle.Width * 0.43f, circle.Y + circle.Height * 0.69f),
                new(circle.X + circle.Width * 0.74f, circle.Y + circle.Height * 0.35f)
            });
            e.Graphics.SmoothingMode = smoothing;
        }

        // The image renderer draws the selected view's check in the icon column.
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
    }
}
