using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Loadgauge
{
    /// <summary>Gráfica en vivo de dos series: peticiones/segundo (barras) y latencia p90 (línea).</summary>
    class LiveChart : Panel
    {
        readonly List<double> rps = new List<double>();
        readonly List<double> p90 = new List<double>();
        readonly List<int> markers = new List<int>();   // índices donde empieza un nivel (escalones)
        public int MaxPoints = 240;

        public LiveChart()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
        }

        public void Add(double rpsValue, double p90Ms)
        {
            rps.Add(rpsValue);
            p90.Add(p90Ms);
            while (rps.Count > MaxPoints) { rps.RemoveAt(0); p90.RemoveAt(0); for (int i = 0; i < markers.Count; i++) markers[i]--; }
            Invalidate();
        }

        /// <summary>Marca el inicio de un nivel (escalón) en la posición actual.</summary>
        public void AddMarker() { markers.Add(rps.Count); Invalidate(); }

        public void Clear() { rps.Clear(); p90.Clear(); markers.Clear(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Surface);
            var area = new Rectangle(54, 14, Width - 108, Height - 40);
            if (area.Width < 20 || area.Height < 20) return;

            // Rejilla horizontal suave
            using (var grid = new Pen(Theme.BorderSoft))
                for (int i = 0; i <= 4; i++)
                {
                    int y = area.Top + area.Height * i / 4;
                    g.DrawLine(grid, area.Left, y, area.Right, y);
                }

            double maxRps = 1, maxLat = 1;
            foreach (var v in rps) if (v > maxRps) maxRps = v;
            foreach (var v in p90) if (v > maxLat) maxLat = v;
            maxRps = NiceMax(maxRps);
            maxLat = NiceMax(maxLat);

            using (var bRps = new SolidBrush(Theme.ChartRps))
            using (var bLat = new SolidBrush(Theme.ChartLat))
            using (var bMuted = new SolidBrush(Theme.TextMuted))
            {
                g.DrawString("RPS", Theme.Small, bRps, 8, area.Top - 4);
                g.DrawString("p90", Theme.Small, bLat, Width - 34, area.Top - 4);
                for (int i = 0; i <= 3; i++)   // el tope (i==4) se deja libre para los rótulos RPS/p90
                {
                    int y = area.Bottom - area.Height * i / 4;
                    g.DrawString(((long)(maxRps * i / 4)).ToString(), Theme.Small, bMuted, 8, y - 7);
                    string lat = (maxLat * i / 4).ToString("0") + "ms";
                    var sz = g.MeasureString(lat, Theme.Small);
                    g.DrawString(lat, Theme.Small, bMuted, Width - sz.Width - 6, y - 7);
                }
            }

            int n = rps.Count;
            if (n < 1) return;
            float step = n > 1 ? (float)area.Width / (n - 1) : 0;
            float bw = Math.Max(2f, Math.Min(step * 0.62f, 16f));

            // Líneas divisorias entre niveles (escalones de carga)
            if (markers.Count > 0)
                using (var mp = new Pen(Theme.Border) { DashStyle = DashStyle.Dash })
                    foreach (var mi in markers)
                    {
                        if (mi <= 0 || mi >= n) continue;
                        float x = area.Left + step * mi;
                        g.DrawLine(mp, x, area.Top, x, area.Bottom);
                    }

            // Barras de RPS con degradado vertical
            for (int i = 0; i < n; i++)
            {
                float x = area.Left + step * i;
                float h = (float)(rps[i] / maxRps * area.Height);
                if (h < 1) continue;
                var rb = new RectangleF(x - bw / 2, area.Bottom - h, bw, h);
                using (var grad = new LinearGradientBrush(
                    new RectangleF(rb.X, rb.Y, rb.Width, rb.Height + 1),
                    Color.FromArgb(205, Theme.ChartRps), Color.FromArgb(70, Theme.ChartRps), 90f))
                using (var path = UiKit.Round(Rectangle.Round(rb), 2))
                    g.FillPath(grad, path);
            }

            // Línea de latencia p90 + área bajo la curva
            if (n > 1)
            {
                var pts = new PointF[n];
                for (int i = 0; i < n; i++)
                    pts[i] = new PointF(area.Left + step * i, (float)(area.Bottom - p90[i] / maxLat * area.Height));

                using (var areaPath = new GraphicsPath())
                {
                    areaPath.AddLines(pts);
                    areaPath.AddLine(pts[n - 1].X, pts[n - 1].Y, area.Right, area.Bottom);
                    areaPath.AddLine(area.Right, area.Bottom, area.Left, area.Bottom);
                    areaPath.CloseFigure();
                    using (var fill = new LinearGradientBrush(area,
                        Color.FromArgb(46, Theme.ChartLat), Color.FromArgb(0, Theme.ChartLat), 90f))
                        g.FillPath(fill, areaPath);
                }
                using (var latPen = new Pen(Theme.ChartLat, 2.2f) { LineJoin = LineJoin.Round })
                    g.DrawLines(latPen, pts);
            }
        }

        static double NiceMax(double v)
        {
            if (v <= 1) return 1;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double nn = v / mag;
            double step = nn <= 1 ? 1 : nn <= 2 ? 2 : nn <= 5 ? 5 : 10;
            return step * mag;
        }
    }
}
