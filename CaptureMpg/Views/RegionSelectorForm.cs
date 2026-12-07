using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CaptureMpg.Views;

public sealed class RegionSelectorForm : Form
{
    private readonly Bitmap _frozenScreen;
    private readonly Rectangle _virtualBounds;
    private bool _isDragging;
    private Point _dragStart;
    private Point _dragCurrent;

    public Rectangle? SelectedPhysicalBounds { get; private set; }

    public RegionSelectorForm(Bitmap frozenScreen, Rectangle virtualBounds)
    {
        _frozenScreen = frozenScreen;
        _virtualBounds = virtualBounds;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        Bounds = virtualBounds;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Ensure exact physical-pixel placement across multi-monitor setups
        SetWindowPos(
            Handle,
            new IntPtr(-1), // HWND_TOPMOST
            _virtualBounds.X,
            _virtualBounds.Y,
            _virtualBounds.Width,
            _virtualBounds.Height,
            0x0040); // SWP_SHOWWINDOW
        Activate();
        Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            SelectedPhysicalBounds = null;
            DialogResult = DialogResult.Cancel;
            Close();
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            SelectedPhysicalBounds = null;
            DialogResult = DialogResult.Cancel;
            Close();
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            _isDragging = true;
            _dragStart = e.Location;
            _dragCurrent = e.Location;
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_isDragging)
        {
            _dragCurrent = e.Location;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_isDragging && e.Button == MouseButtons.Left)
        {
            _isDragging = false;
            _dragCurrent = e.Location;

            var rect = GetSelectionRect();
            if (rect.Width >= 8 && rect.Height >= 8)
            {
                SelectedPhysicalBounds = rect;
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                Invalidate();
            }
        }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;

        // Draw frozen desktop 1:1
        g.DrawImageUnscaled(_frozenScreen, 0, 0);

        // Dim overlay
        using var dimBrush = new SolidBrush(Color.FromArgb(125, 10, 15, 28));
        var sel = GetSelectionRect();

        if (_isDragging && sel.Width > 0 && sel.Height > 0)
        {
            // Draw dim outside selection using Region exclusion
            using var region = new Region(new Rectangle(0, 0, Width, Height));
            region.Exclude(sel);
            g.FillRegion(dimBrush, region);

            // Crisp selection outline
            using var borderPen = new Pen(Color.FromArgb(255, 56, 189, 248), 2f);
            g.DrawRectangle(borderPen, sel.X, sel.Y, sel.Width, sel.Height);

            // Dimension badge
            string label = $"{sel.Width} × {sel.Height} px";
            using var font = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
            var textSize = g.MeasureString(label, font);
            int badgeW = (int)Math.Ceiling(textSize.Width) + 14;
            int badgeH = (int)Math.Ceiling(textSize.Height) + 8;
            int badgeX = Math.Clamp(sel.X, 6, Math.Max(6, Width - badgeW - 6));
            int badgeY = sel.Y >= badgeH + 10 ? sel.Y - badgeH - 6 : Math.Min(Height - badgeH - 6, sel.Bottom + 6);

            using var badgeBrush = new SolidBrush(Color.FromArgb(225, 15, 23, 42));
            using var textBrush = new SolidBrush(Color.White);
            g.FillRectangle(badgeBrush, badgeX, badgeY, badgeW, badgeH);
            g.DrawRectangle(borderPen, badgeX, badgeY, badgeW, badgeH);
            g.DrawString(label, font, textBrush, badgeX + 7, badgeY + 4);
        }
        else
        {
            g.FillRectangle(dimBrush, 0, 0, Width, Height);

            // Helpful hint on primary screen center
            var primary = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, Width, Height);
            int hintCenterX = primary.X - _virtualBounds.X + primary.Width / 2;
            int hintTopY = primary.Y - _virtualBounds.Y + 42;

            string hint = "Arrastra para seleccionar un área  ·  ESC o clic derecho para cancelar";
            using var font = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
            var sz = g.MeasureString(hint, font);
            var pill = new RectangleF(hintCenterX - sz.Width / 2f - 18, hintTopY, sz.Width + 36, sz.Height + 16);
            using var pillBrush = new SolidBrush(Color.FromArgb(220, 15, 23, 42));
            using var pillBorder = new Pen(Color.FromArgb(140, 148, 163, 184), 1f);
            using var textBrush = new SolidBrush(Color.White);
            g.FillRectangle(pillBrush, pill);
            g.DrawRectangle(pillBorder, pill.X, pill.Y, pill.Width, pill.Height);
            g.DrawString(hint, font, textBrush, pill.X + 18, pill.Y + 8);
        }
    }

    private Rectangle GetSelectionRect()
    {
        int x1 = Math.Clamp(Math.Min(_dragStart.X, _dragCurrent.X), 0, Width);
        int y1 = Math.Clamp(Math.Min(_dragStart.Y, _dragCurrent.Y), 0, Height);
        int x2 = Math.Clamp(Math.Max(_dragStart.X, _dragCurrent.X), 0, Width);
        int y2 = Math.Clamp(Math.Max(_dragStart.Y, _dragCurrent.Y), 0, Height);
        return new Rectangle(x1, y1, x2 - x1, y2 - y1);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}
