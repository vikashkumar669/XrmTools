using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Controls
{
    /// <summary>
    /// The tool's modern look: a light canvas with white cards, an indigo-to-violet header band, one colour per
    /// category, and rounded "pills" for risk and status. Colour never carries meaning alone: every pill has text.
    /// </summary>
    internal static class Theme
    {
        public static readonly Color Canvas = Color.FromArgb(0xF4, 0xF5, 0xFA);
        public static readonly Color Card = Color.White;
        public static readonly Color CardBorder = Color.FromArgb(0xE4, 0xE6, 0xF0);
        public static readonly Color Accent = Color.FromArgb(0x4F, 0x46, 0xE5);      // indigo
        public static readonly Color AccentDark = Color.FromArgb(0x37, 0x30, 0xA3);
        public static readonly Color AccentSoft = Color.FromArgb(0xEE, 0xF0, 0xFF);
        public static readonly Color GradientStart = Color.FromArgb(0x43, 0x38, 0xCA);
        public static readonly Color GradientEnd = Color.FromArgb(0x9D, 0x2E, 0xC5);  // violet
        public static readonly Color HeaderMuted = Color.FromArgb(0xE0, 0xDD, 0xFF);
        public static readonly Color Selection = Color.FromArgb(0xEC, 0xEB, 0xFE);
        public static readonly Color Hover = Color.FromArgb(0xF7, 0xF7, 0xFE);

        private static readonly Dictionary<string, Color> Categories = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            [ActionCategories.Records] = Color.FromArgb(0x25, 0x63, 0xEB),       // blue
            [ActionCategories.Security] = Color.FromArgb(0xDC, 0x26, 0x26),      // red
            [ActionCategories.Relationships] = Color.FromArgb(0x0D, 0x94, 0x88), // teal
            [ActionCategories.Calculations] = Color.FromArgb(0xD9, 0x77, 0x06),  // amber
            [ActionCategories.Queues] = Color.FromArgb(0x7C, 0x3A, 0xED),        // violet
            [ActionCategories.Marketing] = Color.FromArgb(0xDB, 0x27, 0x77),     // pink
            [ActionCategories.Processes] = Color.FromArgb(0x16, 0xA3, 0x4A),     // green
            [ActionCategories.Email] = Color.FromArgb(0xEA, 0x58, 0x0C),         // orange
            [ActionCategories.Utilities] = Color.FromArgb(0x08, 0x91, 0xB2)      // cyan
        };

        public static Color CategoryColor(string category) =>
            category != null && Categories.TryGetValue(category, out var c) ? c : Accent;

        /// <summary>Mixes the colour with white: 0 = unchanged, 1 = white.</summary>
        public static Color Tint(Color c, float amount) =>
            Color.FromArgb(c.R + (int)((255 - c.R) * amount), c.G + (int)((255 - c.G) * amount), c.B + (int)((255 - c.B) * amount));

        public static Color Darken(Color c, float amount) =>
            Color.FromArgb((int)(c.R * (1 - amount)), (int)(c.G * (1 - amount)), (int)(c.B * (1 - amount)));

        public static void RiskColors(RiskLevel risk, out Color back, out Color fore)
        {
            switch (risk)
            {
                case RiskLevel.High: back = Color.FromArgb(0xFE, 0xE2, 0xE2); fore = Color.FromArgb(0xB9, 0x1C, 0x1C); break;
                case RiskLevel.Medium: back = Color.FromArgb(0xFE, 0xF3, 0xC7); fore = Color.FromArgb(0x92, 0x40, 0x0E); break;
                default: back = Color.FromArgb(0xDC, 0xFC, 0xE7); fore = Color.FromArgb(0x16, 0x65, 0x34); break;
            }
        }

        public static void StatusColors(string status, out Color back, out Color fore)
        {
            switch (status)
            {
                case "Supported": back = Color.FromArgb(0xDC, 0xFC, 0xE7); fore = Color.FromArgb(0x16, 0x65, 0x34); break;
                case "Supported with limitations": back = Color.FromArgb(0xE0, 0xF2, 0xFE); fore = Color.FromArgb(0x07, 0x59, 0x85); break;
                case "Planned":
                case "Needs verification": back = Color.FromArgb(0xFE, 0xF3, 0xC7); fore = Color.FromArgb(0x92, 0x40, 0x0E); break;
                default: back = Color.FromArgb(0xF1, 0xF2, 0xF6); fore = Color.FromArgb(0x6B, 0x72, 0x80); break;
            }
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRounded(Graphics g, Color color, RectangleF r, float radius)
        {
            using (var path = Rounded(r, radius))
            using (var brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        public static void DrawRounded(Graphics g, Color color, RectangleF r, float radius)
        {
            using (var path = Rounded(r, radius))
            using (var pen = new Pen(color))
                g.DrawPath(pen, path);
        }

        /// <summary>Draws a pill at the left of <paramref name="cell"/>, vertically centred. Returns its width.</summary>
        public static int Pill(Graphics g, Rectangle cell, string text, Font font, Color back, Color fore)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var h = size.Height + 6;
            var r = new Rectangle(cell.X, cell.Y + (cell.Height - h) / 2, Math.Min(size.Width + 18, cell.Width), h);
            FillRounded(g, back, r, h / 2f);
            TextRenderer.DrawText(g, text, font, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            return r.Width;
        }

        /// <summary>A rounded square in the category colour with the category's initial (an icon that needs no image files).</summary>
        public static void Badge(Graphics g, Rectangle r, string category, Font font)
        {
            var color = CategoryColor(category);
            using (var brush = new LinearGradientBrush(r, Tint(color, 0.05f), Darken(color, 0.15f), LinearGradientMode.ForwardDiagonal))
            using (var path = Rounded(r, r.Height / 3.5f))
                g.FillPath(brush, path);
            var letter = string.IsNullOrEmpty(category) ? "•" : category.Substring(0, 1).ToUpperInvariant();
            TextRenderer.DrawText(g, letter, font, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>The coloured band at the top of the tool: title, subtitle and an environment pill.</summary>
    internal sealed class HeaderBand : Control
    {
        private static readonly Font TitleFont = new Font("Segoe UI Semibold", 15F);
        private static readonly Font SubtitleFont = new Font("Segoe UI", 9F);
        private static readonly Font PillFont = new Font("Segoe UI Semibold", 9F);

        public HeaderBand()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Dock = DockStyle.Top;
            Height = 64;
        }

        public string Title { get; set; } = "Dataverse Action Studio";
        public string Subtitle { get; set; } = "Find an action · pick a record · review · run safely";
        public string EnvironmentText { get; set; }
        public string EnvironmentUrl { get; set; }
        /// <summary>0 not connected, 1 connected, 2 production.</summary>
        public int EnvironmentState { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Smooth(g);
            using (var brush = new LinearGradientBrush(ClientRectangle, Theme.GradientStart, Theme.GradientEnd, LinearGradientMode.Horizontal))
                g.FillRectangle(brush, ClientRectangle);
            // soft decorative circles
            using (var b = new SolidBrush(Color.FromArgb(22, Color.White)))
            {
                g.FillEllipse(b, Width - 260, -60, 180, 180);
                g.FillEllipse(b, Width - 120, 10, 140, 140);
            }

            TextRenderer.DrawText(g, Title, TitleFont, new Point(18, 8), Color.White, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Subtitle, SubtitleFont, new Point(20, 38), Theme.HeaderMuted, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

            var text = EnvironmentText ?? "Not connected";
            var dot = EnvironmentState == 2 ? Color.FromArgb(0xFF, 0x6B, 0x6B) : EnvironmentState == 1 ? Color.FromArgb(0x4A, 0xDE, 0x80) : Color.FromArgb(0xCB, 0xD5, 0xE1);
            var size = TextRenderer.MeasureText(g, text, PillFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var pill = new Rectangle(Width - size.Width - 54, 12, size.Width + 36, size.Height + 10);
            Theme.FillRounded(g, EnvironmentState == 2 ? Color.FromArgb(0xB9, 0x1C, 0x1C) : Color.FromArgb(48, Color.White), pill, pill.Height / 2f);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, pill.X + 12, pill.Y + pill.Height / 2 - 4, 8, 8);
            TextRenderer.DrawText(g, text, PillFont, new Point(pill.X + 26, pill.Y + 5), Color.White, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (!string.IsNullOrEmpty(EnvironmentUrl))
            {
                var urlSize = TextRenderer.MeasureText(g, EnvironmentUrl, SubtitleFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, EnvironmentUrl, SubtitleFont, new Point(Width - urlSize.Width - 20, pill.Bottom + 4), Theme.HeaderMuted, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>A rounded filter chip in a category colour, with the number of actions it holds.</summary>
    internal sealed class Chip : RadioButton
    {
        private static readonly Font ChipFont = new Font("Segoe UI Semibold", 9F);
        private bool _hover;

        public Chip(string text, Color color, int count)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Text = text;
            Color = color;
            Count = count;
            Appearance = Appearance.Button;
            AutoSize = false;
            Cursor = Cursors.Hand;
            Font = ChipFont;
            var w = TextRenderer.MeasureText(text, ChipFont).Width + TextRenderer.MeasureText(count.ToString(), ChipFont).Width + 30;
            Size = new Size(w, 30);
            Margin = new Padding(0, 0, 8, 6);
        }

        public Color Color { get; }
        public int Count { get; }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Canvas);
            Theme.Smooth(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            var back = Checked ? Color : _hover ? Theme.Tint(Color, 0.78f) : Theme.Tint(Color, 0.88f);
            var fore = Checked ? Color.White : Theme.Darken(Color, 0.2f);
            Theme.FillRounded(g, back, r, r.Height / 2);
            if (Focused && ShowFocusCues) Theme.DrawRounded(g, Theme.Darken(Color, 0.3f), r, r.Height / 2);
            var textSize = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Text, Font, new Point(12, (Height - textSize.Height) / 2), fore, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var count = Count.ToString();
            var countSize = TextRenderer.MeasureText(g, count, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var countRect = new Rectangle(12 + textSize.Width + 6, (Height - countSize.Height - 2) / 2, countSize.Width + 8, countSize.Height + 2);
            Theme.FillRounded(g, Checked ? Color.FromArgb(60, Color.White) : Color.FromArgb(40, Color), countRect, countRect.Height / 2f);
            TextRenderer.DrawText(g, count, Font, countRect, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>A rounded button: filled indigo gradient for the primary action, outlined for the others.</summary>
    internal sealed class ModernButton : Button
    {
        private bool _hover, _down;

        public ModernButton(bool primary, Color? color = null)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Primary = primary;
            Color = color ?? Theme.Accent;
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
        }

        public bool Primary { get; }
        public Color Color { get; set; }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var s = TextRenderer.MeasureText(Text, Font);
            return new Size(s.Width + 32, Math.Max(32, s.Height + 14));
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Card);
            Theme.Smooth(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fore;
            if (!Enabled)
            {
                Theme.FillRounded(g, Color.FromArgb(0xE5, 0xE7, 0xEB), r, 8);
                fore = Color.FromArgb(0x9C, 0xA3, 0xAF);
            }
            else if (Primary)
            {
                var start = _down ? Theme.Darken(Color, 0.2f) : _hover ? Theme.Darken(Color, 0.08f) : Color;
                var end = Color == Theme.Accent ? Theme.GradientEnd : Theme.Darken(Color, 0.2f);
                using (var brush = new LinearGradientBrush(Rectangle.Round(r), start, _hover ? Theme.Darken(end, 0.08f) : end, LinearGradientMode.Horizontal))
                using (var path = Theme.Rounded(r, 8))
                    g.FillPath(brush, path);
                fore = Color.White;
            }
            else
            {
                Theme.FillRounded(g, _down ? Theme.Tint(Color, 0.8f) : _hover ? Theme.Tint(Color, 0.9f) : Color.White, r, 8);
                Theme.DrawRounded(g, _hover ? Color : Theme.CardBorder, r, 8);
                fore = _hover ? Theme.Darken(Color, 0.1f) : Color.FromArgb(0x37, 0x41, 0x51);
            }
            if (Focused && ShowFocusCues) Theme.DrawRounded(g, Theme.Darken(Color, 0.3f), new RectangleF(2.5f, 2.5f, Width - 5.5f, Height - 5.5f), 6);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>A white card with a rounded border, optionally with a coloured accent stripe on top.</summary>
    internal class CardPanel : Panel
    {
        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
            Padding = new Padding(16, 14, 16, 14);
        }

        public Color? AccentColor { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Canvas);
            Theme.Smooth(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRounded(g, Theme.Card, r, 10);
            if (AccentColor.HasValue)
            {
                var state = g.Save();
                using (var clip = Theme.Rounded(r, 10)) g.SetClip(clip);
                using (var brush = new LinearGradientBrush(new Rectangle(0, 0, Width, 5), AccentColor.Value, Theme.Tint(AccentColor.Value, 0.35f), LinearGradientMode.Horizontal))
                    g.FillRectangle(brush, 0, 0, Width, 5);
                g.Restore(state);
            }
            Theme.DrawRounded(g, Theme.CardBorder, r, 10);
            base.OnPaint(e); // raises Paint for extra decoration (e.g. the search icon)
        }
    }

    /// <summary>A small summary tile: a big coloured number and a caption.</summary>
    internal sealed class StatTile : Control
    {
        private static readonly Font NumberFont = new Font("Segoe UI Semibold", 16F);
        private static readonly Font CaptionFont = new Font("Segoe UI", 8.25F);

        public StatTile(string caption, Color color)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Caption = caption;
            Color = color;
            Size = new Size(150, 58);
            Margin = new Padding(0, 0, 10, 0);
        }

        public string Caption { get; }
        public Color Color { get; }
        public string Value { get => Text; set { Text = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Canvas);
            Theme.Smooth(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRounded(g, Theme.Card, r, 10);
            Theme.DrawRounded(g, Theme.CardBorder, r, 10);
            Theme.FillRounded(g, Color, new RectangleF(10, 12, 4, Height - 24), 2);
            TextRenderer.DrawText(g, Text ?? "", NumberFont, new Point(22, 5), Color, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Caption, CaptionFont, new Point(24, 36), Color.FromArgb(0x6B, 0x72, 0x80), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>The wizard's progress: numbered circles joined by a line, done steps ticked.</summary>
    internal sealed class Stepper : Control
    {
        private static readonly Font StepFont = new Font("Segoe UI Semibold", 9F);
        private static readonly Font LabelFont = new Font("Segoe UI", 9F);

        public Stepper()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Dock = DockStyle.Top;
            Height = 46;
            BackColor = Theme.Card;
        }

        public IReadOnlyList<string> Titles { get; set; } = new string[0];
        /// <summary>1-based current step.</summary>
        public int Current { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            Theme.Smooth(g);
            var n = Titles.Count;
            if (n == 0) return;
            var left = 24;
            var slot = (Width - left * 2) / n;
            const int d = 24;
            var y = (Height - d) / 2;
            for (var i = 0; i < n; i++)
            {
                var x = left + i * slot;
                var step = i + 1;
                var done = step < Current;
                var current = step == Current;
                if (i < n - 1)
                {
                    var lineStart = x + d + TextRenderer.MeasureText(Titles[i], current ? StepFont : LabelFont).Width + 18;
                    using (var pen = new Pen(done ? Theme.Accent : Theme.CardBorder, 2))
                        g.DrawLine(pen, lineStart, Height / 2, x + slot - 10, Height / 2);
                }
                var circle = new Rectangle(x, y, d, d);
                if (current || done)
                    using (var brush = new LinearGradientBrush(circle, Theme.GradientStart, Theme.GradientEnd, LinearGradientMode.ForwardDiagonal))
                        g.FillEllipse(brush, circle);
                else
                {
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, circle);
                    using (var p = new Pen(Theme.CardBorder, 2)) g.DrawEllipse(p, circle);
                }
                TextRenderer.DrawText(g, done ? "✓" : step.ToString(), StepFont, circle, current || done ? Color.White : Color.FromArgb(0x9C, 0xA3, 0xAF),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                var labelSize = TextRenderer.MeasureText(g, Titles[i], current ? StepFont : LabelFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, Titles[i], current ? StepFont : LabelFont, new Point(x + d + 8, (Height - labelSize.Height) / 2),
                    current ? Theme.AccentDark : done ? Theme.Accent : Color.FromArgb(0x9C, 0xA3, 0xAF), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            using (var p = new Pen(Theme.CardBorder)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    /// <summary>A white toolbar with indigo hover highlights.</summary>
    internal sealed class ModernToolStripRenderer : ToolStripProfessionalRenderer
    {
        public ModernToolStripRenderer() : base(new ModernColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var b = e.Item as ToolStripButton;
            if (b == null || (!b.Selected && !b.Pressed && !b.Checked)) return;
            Theme.Smooth(e.Graphics);
            var r = new RectangleF(1, 2, e.Item.Width - 2, e.Item.Height - 4);
            Theme.FillRounded(e.Graphics, b.Checked && !b.Selected ? Color.FromArgb(0xFE, 0xE2, 0xE2) : Theme.AccentSoft, r, 6);
        }

        private sealed class ModernColors : ProfessionalColorTable
        {
            public override Color ToolStripGradientBegin => Color.White;
            public override Color ToolStripGradientMiddle => Color.White;
            public override Color ToolStripGradientEnd => Color.White;
            public override Color SeparatorDark => Theme.CardBorder;
            public override Color SeparatorLight => Color.White;
        }
    }
}
