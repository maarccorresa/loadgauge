using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Loadgauge
{
    /// <summary>Utilidades y controles visuales del tema (tarjetas, botones planos, listas).</summary>
    static class UiKit
    {
        /// <summary>Rectángulo con esquinas redondeadas.</summary>
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0 || r.Width < d || r.Height < d) { p.AddRectangle(r); p.CloseFigure(); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void StyleInput(Control c)
        {
            c.BackColor = Theme.Surface;
            c.ForeColor = Theme.Text;
            c.Font = Theme.Base;
            var tb = c as TextBox;      if (tb != null) tb.BorderStyle = BorderStyle.FixedSingle;
            var nu = c as NumericUpDown; if (nu != null) nu.BorderStyle = BorderStyle.FixedSingle;
            var cb = c as ComboBox;      if (cb != null) cb.FlatStyle = FlatStyle.Flat;
        }

        /// <summary>Convierte un ListView en una tabla plana dibujada a mano (sin rejilla 3D).</summary>
        public static void StyleListView(ListView lv, bool muteFirstCol)
        {
            lv.OwnerDraw = true;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = Theme.Surface;
            lv.ForeColor = Theme.Text;
            lv.Font = Theme.Base;
            lv.FullRowSelect = true;
            lv.GridLines = false;
            lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;

            lv.DrawColumnHeader += delegate (object s, DrawListViewColumnHeaderEventArgs e)
            {
                using (var b = new SolidBrush(Theme.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
                var r = e.Bounds; r.Inflate(-10, 0);
                TextRenderer.DrawText(e.Graphics, e.Header.Text.ToUpperInvariant(), Theme.StatLabel, r, Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                using (var pen = new Pen(Theme.Border))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            };
            lv.DrawItem += delegate (object s, DrawListViewItemEventArgs e)
            {
                using (var b = new SolidBrush(Theme.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var pen = new Pen(Theme.BorderSoft))
                    e.Graphics.DrawLine(pen, e.Bounds.Left + 8, e.Bounds.Bottom - 1, e.Bounds.Right - 8, e.Bounds.Bottom - 1);
            };
            lv.DrawSubItem += delegate (object s, DrawListViewSubItemEventArgs e)
            {
                var r = e.Bounds; r.Inflate(-10, 0);
                bool first = e.ColumnIndex == 0;
                Color col = e.Item.ForeColor;
                if (first && muteFirstCol && col == Theme.Text) col = Theme.TextMuted;
                var font = first ? Theme.Base : Theme.Semi;
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, font, r, col,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
        }
    }

    /// <summary>Tarjeta con fondo blanco, borde fino y esquinas redondeadas; título opcional.</summary>
    class Card : Panel
    {
        string title;
        public int Radius = 10;

        public Card() : this(null) { }
        public Card(string title)
        {
            this.title = title;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Base;
            Padding = string.IsNullOrEmpty(title) ? new Padding(16) : new Padding(16, 40, 16, 16);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = UiKit.Round(r, Radius))
            using (var fill = new SolidBrush(Theme.Surface))
            using (var pen = new Pen(Theme.Border))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            if (!string.IsNullOrEmpty(title))
                TextRenderer.DrawText(g, title, Theme.Semi, new Point(Padding.Left - 1, 13), Theme.Text);
        }
    }

    /// <summary>Tarjeta de indicador: etiqueta pequeña arriba y un número grande debajo.</summary>
    class StatCard : Card
    {
        readonly Label lblLabel = new Label();
        readonly Label lblValue = new Label();

        public StatCard(string label)
        {
            Radius = 10;
            Padding = new Padding(16, 12, 16, 10);
            // Etiqueta arriba (dock Top) y valor rellenando el resto: sin coordenadas fijas que se solapen.
            lblValue.Dock = DockStyle.Fill;
            lblValue.Text = "—";
            lblValue.Font = Theme.StatNum;
            lblValue.ForeColor = Theme.Text;
            lblValue.BackColor = Color.Transparent;
            lblValue.TextAlign = ContentAlignment.MiddleLeft;
            lblValue.AutoEllipsis = true;
            lblLabel.Dock = DockStyle.Top;
            lblLabel.Height = 18;
            lblLabel.Text = label.ToUpperInvariant();
            lblLabel.Font = Theme.StatLabel;
            lblLabel.ForeColor = Theme.TextMuted;
            lblLabel.BackColor = Color.Transparent;
            lblLabel.TextAlign = ContentAlignment.TopLeft;
            Controls.Add(lblValue);
            Controls.Add(lblLabel);
        }

        public void Set(string value) { Set(value, Theme.Text); }
        public void Set(string value, Color color)
        {
            if (lblValue.Text != value) lblValue.Text = value;
            if (lblValue.ForeColor != color) lblValue.ForeColor = color;
        }
    }

    /// <summary>Botón plano con esquinas redondeadas y efecto hover.</summary>
    class FlatButton : Button
    {
        public Color Fill = Theme.Accent;
        public Color Hover = Theme.AccentDark;
        public bool Secondary = false;
        bool over;

        public FlatButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            FlatAppearance.MouseOverBackColor = Color.Transparent;
            FlatAppearance.MouseDownBackColor = Color.Transparent;
            ForeColor = Color.White;
            Font = Theme.Semi;
            Cursor = Cursors.Hand;
            AutoSize = false;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            MouseEnter += delegate { over = true; Invalidate(); };
            MouseLeave += delegate { over = false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = UiKit.Round(r, 8))
            {
                if (Secondary)
                {
                    using (var b = new SolidBrush(!Enabled ? Theme.SurfaceAlt : over ? Theme.SurfaceAlt : Theme.Surface))
                    using (var pen = new Pen(Theme.Border))
                    { g.FillPath(b, path); g.DrawPath(pen, path); }
                    TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Theme.Text : Theme.TextMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                else
                {
                    Color bg = !Enabled ? Color.FromArgb(197, 201, 208) : over ? Hover : Fill;
                    using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                    TextRenderer.DrawText(g, Text, Font, ClientRectangle, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }
}
