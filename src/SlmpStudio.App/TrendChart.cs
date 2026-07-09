using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SlmpStudio.App
{
    /// <summary>
    /// 輕量即時趨勢圖(自繪，僅用 System.Drawing)。
    /// 以 AddSample(series, value) 餵入資料，X 軸為時間、顯示最近 WindowSeconds 秒；
    /// Y 軸自動縮放。多序列自動配色，左上角圖例顯示名稱與最新值。
    /// </summary>
    public class TrendChart : Control
    {
        private sealed class Series
        {
            public string Name;
            public Color Color;
            public readonly LinkedList<KeyValuePair<double, double>> Points =
                new LinkedList<KeyValuePair<double, double>>();
        }

        private readonly Dictionary<string, Series> _series =
            new Dictionary<string, Series>(StringComparer.Ordinal);
        private readonly object _lock = new object();
        private readonly DateTime _epoch = DateTime.Now;
        private int _colorIdx;

        private static readonly Color[] Palette =
        {
            Color.FromArgb(0x1f,0x77,0xb4), Color.FromArgb(0xff,0x7f,0x0e),
            Color.FromArgb(0x2c,0xa0,0x2c), Color.FromArgb(0xd6,0x27,0x28),
            Color.FromArgb(0x94,0x67,0xbd), Color.FromArgb(0x8c,0x56,0x4b),
            Color.FromArgb(0xe3,0x77,0xc2), Color.FromArgb(0x17,0xbe,0xcf),
        };

        public double WindowSeconds { get; set; }

        public TrendChart()
        {
            WindowSeconds = 60;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        private double Now { get { return (DateTime.Now - _epoch).TotalSeconds; } }

        public void AddSample(string name, double value)
        {
            lock (_lock)
            {
                Series s;
                if (!_series.TryGetValue(name, out s))
                {
                    s = new Series { Name = name, Color = Palette[_colorIdx++ % Palette.Length] };
                    _series[name] = s;
                }
                double t = Now;
                s.Points.AddLast(new KeyValuePair<double, double>(t, value));
                double cutoff = t - WindowSeconds - 2;
                while (s.Points.Count > 0 && s.Points.First.Value.Key < cutoff)
                    s.Points.RemoveFirst();
            }
        }

        public void ClearAll()
        {
            lock (_lock) { _series.Clear(); _colorIdx = 0; }
            Invalidate();
        }

        /// <summary>移除不在名單內的序列(標籤被刪除時同步)。</summary>
        public void KeepOnly(IEnumerable<string> names)
        {
            var keep = new HashSet<string>(names, StringComparer.Ordinal);
            lock (_lock)
            {
                var remove = _series.Keys.Where(k => !keep.Contains(k)).ToList();
                foreach (var k in remove) _series.Remove(k);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            var plot = new Rectangle(46, 10, Width - 56, Height - 34);
            if (plot.Width < 20 || plot.Height < 20) return;

            using (var axisPen = new Pen(Color.FromArgb(210, 210, 210)))
            using (var borderPen = new Pen(Color.FromArgb(160, 160, 160)))
            using (var brush = new SolidBrush(Color.FromArgb(120, 120, 120)))
            using (var font = new Font("Segoe UI", 8F))
            {
                g.DrawRectangle(borderPen, plot);

                Series[] snapshot;
                lock (_lock) { snapshot = _series.Values.ToArray(); }

                double tNow = Now;
                double tMin = tNow - WindowSeconds;

                // Y 範圍
                double vMin = double.MaxValue, vMax = double.MinValue;
                foreach (var s in snapshot)
                    foreach (var p in s.Points)
                        if (p.Key >= tMin) { if (p.Value < vMin) vMin = p.Value; if (p.Value > vMax) vMax = p.Value; }

                if (vMin == double.MaxValue) { vMin = 0; vMax = 1; }
                if (Math.Abs(vMax - vMin) < 1e-9) { vMax = vMin + 1; vMin -= 1; }
                double pad = (vMax - vMin) * 0.08;
                vMin -= pad; vMax += pad;

                // Y 格線與標籤
                int yGrid = 5;
                for (int i = 0; i <= yGrid; i++)
                {
                    float y = plot.Bottom - (float)i / yGrid * plot.Height;
                    g.DrawLine(axisPen, plot.Left, y, plot.Right, y);
                    double val = vMin + (vMax - vMin) * i / yGrid;
                    g.DrawString(val.ToString("0.###"), font, brush, 2, y - 7);
                }
                // X 格線與標籤(秒)
                int xGrid = 6;
                for (int i = 0; i <= xGrid; i++)
                {
                    float x = plot.Left + (float)i / xGrid * plot.Width;
                    g.DrawLine(axisPen, x, plot.Top, x, plot.Bottom);
                    double secAgo = WindowSeconds * (1 - (double)i / xGrid);
                    string lbl = secAgo < 0.5 ? "現在" : ("-" + secAgo.ToString("0") + "s");
                    g.DrawString(lbl, font, brush, x - 12, plot.Bottom + 2);
                }

                // 序列曲線
                foreach (var s in snapshot)
                {
                    var pts = new List<PointF>();
                    foreach (var p in s.Points)
                    {
                        if (p.Key < tMin) continue;
                        float x = plot.Left + (float)((p.Key - tMin) / WindowSeconds) * plot.Width;
                        float y = plot.Bottom - (float)((p.Value - vMin) / (vMax - vMin)) * plot.Height;
                        pts.Add(new PointF(x, y));
                    }
                    if (pts.Count >= 2)
                        using (var pen = new Pen(s.Color, 1.6f)) g.DrawLines(pen, pts.ToArray());
                    else if (pts.Count == 1)
                        using (var b = new SolidBrush(s.Color)) g.FillEllipse(b, pts[0].X - 2, pts[0].Y - 2, 4, 4);
                }

                // 圖例
                float ly = plot.Top + 4;
                foreach (var s in snapshot)
                {
                    string last = s.Points.Count > 0 ? s.Points.Last.Value.Value.ToString("0.###") : "-";
                    using (var b = new SolidBrush(s.Color)) g.FillRectangle(b, plot.Left + 6, ly + 2, 10, 10);
                    using (var tb = new SolidBrush(Color.FromArgb(60, 60, 60)))
                        g.DrawString(s.Name + " = " + last, font, tb, plot.Left + 20, ly);
                    ly += 15;
                }
            }
        }
    }
}
