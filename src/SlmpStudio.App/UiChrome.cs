using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SlmpStudio.App
{
    internal static class UiPalette
    {
        public static readonly Color AppBack = Color.FromArgb(242, 245, 248);
        public static readonly Color PanelBack = Color.FromArgb(248, 250, 252);
        public static readonly Color Surface = Color.White;
        public static readonly Color Header = Color.FromArgb(31, 36, 43);
        public static readonly Color Header2 = Color.FromArgb(42, 48, 57);
        public static readonly Color Text = Color.FromArgb(17, 24, 39);
        public static readonly Color Muted = Color.FromArgb(100, 116, 139);
        public static readonly Color Border = Color.FromArgb(203, 213, 225);
        public static readonly Color GridLine = Color.FromArgb(226, 232, 240);
        public static readonly Color Accent = Color.FromArgb(37, 99, 235);
        public static readonly Color AccentSoft = Color.FromArgb(219, 234, 254);
        public static readonly Color Good = Color.FromArgb(22, 163, 74);
        public static readonly Color Danger = Color.FromArgb(185, 28, 28);
        public static readonly Color Warning = Color.FromArgb(217, 119, 6);
        public static readonly Color Mitsubishi = Color.FromArgb(218, 41, 28);
    }

    internal sealed class HeaderPanel : Panel
    {
        public HeaderPanel()
        {
            Height = 58;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0) return;

            using (var brush = new LinearGradientBrush(ClientRectangle, UiPalette.Header, UiPalette.Header2, 0F))
                e.Graphics.FillRectangle(brush, ClientRectangle);

            using (var accent = new SolidBrush(UiPalette.Mitsubishi))
                e.Graphics.FillRectangle(accent, 0, 0, 5, Height);

            using (var title = new Font("Segoe UI Semibold", 14F, FontStyle.Bold))
            using (var sub = new Font("Segoe UI", 8.7F))
            using (var white = new SolidBrush(Color.White))
            using (var muted = new SolidBrush(Color.FromArgb(190, 203, 216)))
            {
                e.Graphics.DrawString("Mitsubishi SLMP Studio", title, white, 18, 8);
                e.Graphics.DrawString("PLC monitoring, DIO mapping, scenario automation", sub, muted, 20, 34);
            }

            using (var pen = new Pen(Color.FromArgb(17, 24, 39)))
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }
    }

    internal sealed class ModernTabControl : TabControl
    {
        public ModernTabControl()
        {
            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Fixed;
            ItemSize = new Size(126, 34);
            Padding = new Point(14, 4);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var tab = TabPages[e.Index];
            bool selected = e.Index == SelectedIndex;
            Rectangle r = e.Bounds;
            r.Inflate(-2, -2);

            using (var fill = new SolidBrush(selected ? UiPalette.Surface : UiPalette.AppBack))
            using (var border = new Pen(selected ? UiPalette.Accent : UiPalette.Border))
            {
                e.Graphics.FillRectangle(fill, r);
                e.Graphics.DrawRectangle(border, r);
            }

            if (selected)
            {
                using (var accent = new SolidBrush(UiPalette.Accent))
                    e.Graphics.FillRectangle(accent, r.Left, r.Bottom - 3, r.Width, 3);
            }

            TextRenderer.DrawText(e.Graphics, tab.Text, Font, r,
                selected ? UiPalette.Text : UiPalette.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class StatusLine : Panel
    {
        public StatusLine()
        {
            Height = 26;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var fill = new SolidBrush(Color.FromArgb(236, 240, 245)))
                e.Graphics.FillRectangle(fill, ClientRectangle);
            using (var pen = new Pen(UiPalette.Border))
                e.Graphics.DrawLine(pen, 0, 0, Width, 0);
        }
    }
}
