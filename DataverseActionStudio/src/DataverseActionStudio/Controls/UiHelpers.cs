using System;
using System.Drawing;
using System.Windows.Forms;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Controls
{
    internal static class Palette
    {
        public static readonly Color Brand = Color.FromArgb(0x43, 0x38, 0xCA);
        public static readonly Color BrandLight = Color.FromArgb(0xEE, 0xF0, 0xFF);
        public static readonly Color Muted = Color.FromArgb(0x6B, 0x72, 0x80);
        public static readonly Color Ink = Color.FromArgb(0x1F, 0x29, 0x37);
        public static readonly Color Line = Color.FromArgb(0xE2, 0xE5, 0xEC);

        public static readonly Color Ok = Color.FromArgb(0x2E, 0x7D, 0x32);
        public static readonly Color OkTint = Color.FromArgb(0xE8, 0xF5, 0xE9);
        public static readonly Color WarnBack = Color.FromArgb(0xFF, 0xF4, 0xE0);
        public static readonly Color WarnFore = Color.FromArgb(0x8A, 0x4B, 0x00);
        public static readonly Color ErrorBack = Color.FromArgb(0xFD, 0xEC, 0xEA);
        public static readonly Color ErrorFore = Color.FromArgb(0x9C, 0x00, 0x06);
        public static readonly Color InfoBack = Color.FromArgb(0xE8, 0xF1, 0xFB);
        public static readonly Color InfoFore = Color.FromArgb(0x0D, 0x47, 0xA1);

        public static Color Fore(ValidationSeverity s) =>
            s == ValidationSeverity.Error ? ErrorFore : s == ValidationSeverity.Warning ? WarnFore : s == ValidationSeverity.Info ? InfoFore : Ok;

        public static Color Fore(StepStatus s) =>
            s == StepStatus.Failed ? ErrorFore : s == StepStatus.Warning ? WarnFore : s == StepStatus.Info ? InfoFore : Ok;

        public static Color Fore(RiskLevel r) => r == RiskLevel.High ? ErrorFore : r == RiskLevel.Medium ? WarnFore : Ok;

        public static void Outcome(OutcomeStatus status, out Color back, out Color fore)
        {
            switch (status)
            {
                case OutcomeStatus.Succeeded: back = OkTint; fore = Ok; break;
                case OutcomeStatus.Failed: back = ErrorBack; fore = ErrorFore; break;
                case OutcomeStatus.Cancelled: back = InfoBack; fore = InfoFore; break;
                default: back = WarnBack; fore = WarnFore; break;
            }
        }
    }

    internal static class Fonts
    {
        public static readonly Font Body = new Font("Segoe UI", 9F);
        public static readonly Font Bold = new Font("Segoe UI", 9F, FontStyle.Bold);
        public static readonly Font Title = new Font("Segoe UI Semibold", 13F);
        public static readonly Font Heading = new Font("Segoe UI Semibold", 10.5F);
        public static readonly Font Small = new Font("Segoe UI", 8.25F);
        public static readonly Font Mono = new Font("Consolas", 9F);
    }

    /// <summary>Double-buffered, read-only grid with the tool's header style.</summary>
    internal sealed class FastGrid : DataGridView
    {
        public FastGrid()
        {
            DoubleBuffered = true;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            RowHeadersVisible = false;
            ReadOnly = true;
            BackgroundColor = Theme.Card;
            BorderStyle = BorderStyle.None;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            MultiSelect = false;
            EnableHeadersVisualStyles = false;
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(0xF8, 0xF9, 0xFC);
            ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(0x6B, 0x72, 0x80);
            ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 8.25F);
            ColumnHeadersDefaultCellStyle.SelectionBackColor = ColumnHeadersDefaultCellStyle.BackColor;
            ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 0, 0);
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight = 32;
            RowTemplate.Height = 30;
            GridColor = Color.FromArgb(0xEF, 0xF0, 0xF5);
            DefaultCellStyle.Padding = new Padding(6, 0, 0, 0);
            DefaultCellStyle.ForeColor = Palette.Ink;
            DefaultCellStyle.SelectionBackColor = Theme.Selection;
            DefaultCellStyle.SelectionForeColor = Palette.Ink;
            ShowCellToolTips = true;
            StandardTab = true; // Tab leaves the grid instead of moving between cells
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        }

        /// <summary>An indigo bar marks the selected row, so selection doesn't rely on the soft tint alone.</summary>
        protected override void OnRowPostPaint(DataGridViewRowPostPaintEventArgs e)
        {
            base.OnRowPostPaint(e);
            if (e.RowIndex >= 0 && e.RowIndex < Rows.Count && Rows[e.RowIndex].Selected)
                using (var b = new SolidBrush(Theme.Accent))
                    e.Graphics.FillRectangle(b, e.RowBounds.X, e.RowBounds.Y + 3, 3, e.RowBounds.Height - 6);
        }

        public DataGridViewTextBoxColumn AddColumn(string name, string header, float fillWeight = 100, int minWidth = 60)
        {
            var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header.ToUpperInvariant(), FillWeight = fillWeight, MinimumWidth = minWidth, SortMode = DataGridViewColumnSortMode.NotSortable };
            Columns.Add(c);
            return c;
        }
    }

    internal static class ToolStripFactory
    {
        public static ToolStripButton Button(string text, string tooltip, EventHandler click, bool bold = false)
        {
            var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tooltip };
            if (bold) b.Font = Fonts.Bold;
            if (click != null) b.Click += click;
            return b;
        }

        /// <summary>A toolbar toggle shown as ☑/☐ text (a CheckBox hosted in a ToolStrip doesn't reliably receive clicks).</summary>
        public static ToolStripButton Toggle(string text, string tooltip, bool initial, Action<bool> changed = null)
        {
            var b = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Text, CheckOnClick = true, Checked = initial, ToolTipText = tooltip };
            void Refresh() => b.Text = (b.Checked ? "☑ " : "☐ ") + text;
            b.CheckedChanged += (s, e) =>
            {
                Refresh();
                changed?.Invoke(b.Checked);
            };
            Refresh();
            return b;
        }
    }

    /// <summary>A coloured one-line message strip (info, warning, error). Hidden when the text is empty.</summary>
    internal sealed class Banner : Label
    {
        public enum Kind { Info, Ok, Warning, Error }

        public Banner()
        {
            AutoSize = false;
            Dock = DockStyle.Top;
            Height = 28;
            Padding = new Padding(8, 0, 8, 0);
            TextAlign = ContentAlignment.MiddleLeft;
            Font = Fonts.Body;
            Visible = false;
        }

        public void Show(Kind kind, string text)
        {
            if (string.IsNullOrEmpty(text)) { Visible = false; return; }
            string icon;
            switch (kind)
            {
                case Kind.Ok: BackColor = Palette.OkTint; ForeColor = Palette.Ok; icon = "✓ "; break;
                case Kind.Warning: BackColor = Palette.WarnBack; ForeColor = Palette.WarnFore; icon = "⚠ "; break;
                case Kind.Error: BackColor = Palette.ErrorBack; ForeColor = Palette.ErrorFore; icon = "✕ "; break;
                default: BackColor = Palette.InfoBack; ForeColor = Palette.InfoFore; icon = "ℹ "; break;
            }
            Text = icon + text; // the icon carries the meaning too, not only the colour
            Visible = true;
        }
    }

    internal static class Ui
    {
        public static Label Text(string text, Font font = null, Color? color = null, bool autoSize = true) =>
            new Label { UseMnemonic = false /* show "&" literally, e.g. "Roles & Teams" */, Text = text, Font = font ?? Fonts.Body, ForeColor = color ?? Palette.Ink, AutoSize = autoSize, Margin = new Padding(0, 2, 0, 2) };

        public static Button Button(string text, EventHandler click, bool primary = false)
        {
            var b = new ModernButton(primary) { Text = text, AutoSize = true, Font = primary ? Fonts.Bold : Fonts.Body, Margin = new Padding(0, 0, 8, 0) };
            if (click != null) b.Click += click;
            return b;
        }

        /// <summary>A vertical, auto-sizing stack that fills its parent's width.</summary>
        public static FlowLayoutPanel Stack() =>
            new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12) };
    }
}
