using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Controls;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Reporting;

namespace DataverseActionStudio
{
    /// <summary>
    /// Home: summary tiles, search box, colour-coded category chips, the action list with the selected action's detail
    /// card (purpose, requirements, limitations, platform support, API) and the session's recent operations
    /// (spec wireframes A and E).
    /// </summary>
    public partial class DataverseActionStudioControl
    {
        private static readonly Font NameFont = new Font("Segoe UI Semibold", 9.25F);
        private static readonly Font BadgeFont = new Font("Segoe UI Semibold", 9F);
        private static readonly Font PillFont = new Font("Segoe UI Semibold", 8F);

        private Panel _catalogueView;
        private TextBox _txtSearch;
        private FlowLayoutPanel _categoryBar;
        private string _category; // null = all
        private FastGrid _actionsGrid, _historyGrid;
        private Label _lblHistoryEmpty;
        private StatTile _tileReady, _tileRun, _tileOk, _tileFailed;
        private int _hoverRow = -1;

        // detail card
        private CardPanel _detailCard;
        private DetailHeader _detailHeader;
        private Label _lblDetailPurpose, _lblDetailRequirements, _lblDetailLimitations, _lblDetailSupport, _lblDetailApi, _lblDetailWhy;
        private Button _btnOpenAction;
        private LinkLabel _lnkDocs;

        private void BuildCatalogue()
        {
            _catalogueView = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas };

            // ---------------- Top: title, tiles, search and categories
            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(18, 14, 18, 6), BackColor = Theme.Canvas };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = new Padding(0) };
            var title = Ui.Text("What would you like to do?", new Font("Segoe UI Semibold", 14F), Palette.Ink);
            left.Controls.Add(title);
            left.Controls.Add(Ui.Text("Search by name, purpose or business wording, e.g. \"copy\", \"permission\", \"link\".", Fonts.Small, Palette.Muted));

            var searchCard = new CardPanel { Size = new Size(560, 42), Padding = new Padding(38, 11, 12, 8), Margin = new Padding(0, 8, 0, 4) };
            searchCard.Paint += (s, e) => TextRenderer.DrawText(e.Graphics, "", new Font("Segoe MDL2 Assets", 11F), new Point(13, 13), Theme.Accent, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            _txtSearch = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 10.5F), AccessibleName = "Search actions", BackColor = Theme.Card };
            _txtSearch.HandleCreated += (s, e) => SendMessage(_txtSearch.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, "Search actions…  e.g. clone, share, queue, link");
            _txtSearch.TextChanged += (s, e) => BindActions();
            _txtSearch.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && _actionsGrid.Rows.Count > 0) { _actionsGrid.Focus(); e.Handled = true; }
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenSelectedAction(); }
            };
            searchCard.Controls.Add(_txtSearch);
            left.Controls.Add(searchCard);
            top.Controls.Add(left, 0, 0);

            var tiles = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(12, 4, 0, 0), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _tileReady = new StatTile("actions ready", Theme.Accent);
            _tileRun = new StatTile("run this session", Theme.CategoryColor(ActionCategories.Queues));
            _tileOk = new StatTile("succeeded", Theme.CategoryColor(ActionCategories.Processes));
            _tileFailed = new StatTile("failed or unknown", Theme.CategoryColor(ActionCategories.Security)) { Margin = new Padding(0) };
            tiles.Controls.AddRange(new Control[] { _tileReady, _tileRun, _tileOk, _tileFailed });
            top.Controls.Add(tiles, 1, 0);

            _categoryBar = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 0), BackColor = Theme.Canvas };
            AddCategoryChip("All", null, Theme.Accent, _registry.All.Count, true);
            foreach (var c in _registry.Categories) AddCategoryChip(c, c, Theme.CategoryColor(c), _registry.All.Count(a => a.Category == c), false);
            top.Controls.Add(_categoryBar, 0, 1);
            top.SetColumnSpan(_categoryBar, 2);

            // ---------------- Actions grid (in a card)
            _actionsGrid = new FastGrid { Dock = DockStyle.Fill, AccessibleName = "Actions" };
            _actionsGrid.RowTemplate.Height = 38;
            _actionsGrid.AddColumn("Name", "Action", 40, 160);
            _actionsGrid.AddColumn("Category", "Category", 18, 100);
            _actionsGrid.AddColumn("Risk", "Risk", 12, 80);
            _actionsGrid.AddColumn("Status", "Status", 30, 150);
            _actionsGrid.CellPainting += PaintActionCell;
            _actionsGrid.CellMouseEnter += (s, e) => SetHoverRow(e.RowIndex);
            _actionsGrid.MouseLeave += (s, e) => SetHoverRow(-1);
            _actionsGrid.SelectionChanged += (s, e) => ShowActionDetail(SelectedAction);
            _actionsGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) OpenSelectedAction(); };
            _actionsGrid.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenSelectedAction(); } };
            var gridCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(6, 8, 6, 8) };
            gridCard.Controls.Add(_actionsGrid);

            // ---------------- Detail card
            _detailCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 18, 14, 12) };
            var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoScroll = true, BackColor = Theme.Card };
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _detailHeader = new DetailHeader { Margin = new Padding(0, 0, 0, 6) };
            _lblDetailPurpose = Wrapping();
            _lblDetailRequirements = Wrapping();
            _lblDetailLimitations = Wrapping();
            _lblDetailSupport = Wrapping();
            _lblDetailApi = Wrapping(Palette.Muted);
            _lblDetailWhy = Wrapping(Palette.WarnFore);
            _btnOpenAction = Ui.Button("Open action  ›", (s, e) => OpenSelectedAction(), primary: true);
            _btnOpenAction.Margin = new Padding(0, 14, 0, 4);
            _lnkDocs = new LinkLabel { AutoSize = true, Text = "View Microsoft documentation ↗", Margin = new Padding(0, 6, 0, 0), LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentDark, LinkBehavior = LinkBehavior.HoverUnderline };
            _lnkDocs.LinkClicked += (s, e) => { var uri = SelectedAction?.DocumentationUri; if (uri != null) try { Process.Start(uri); } catch { } };
            foreach (Control c in new Control[] { _detailHeader, Heading("PURPOSE"), _lblDetailPurpose, Heading("REQUIREMENTS"), _lblDetailRequirements,
                                                  Heading("LIMITATIONS"), _lblDetailLimitations, Heading("PLATFORM SUPPORT"), _lblDetailSupport, _lblDetailApi, _lblDetailWhy, _btnOpenAction, _lnkDocs })
                detail.Controls.Add(c);
            detail.Resize += (s, e) =>
            {
                var w = Math.Max(160, detail.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
                _detailHeader.Width = w;
                foreach (Control c in detail.Controls) if (c is Label l && !(c is LinkLabel)) l.MaximumSize = new Size(w, 0);
            };
            _detailCard.Controls.Add(detail);

            var actionsSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 12, FixedPanel = FixedPanel.Panel2, BackColor = Theme.Canvas };
            actionsSplit.Panel1.Padding = new Padding(18, 4, 0, 4);
            actionsSplit.Panel2.Padding = new Padding(0, 4, 18, 4);
            actionsSplit.Panel1.Controls.Add(gridCard);
            actionsSplit.Panel2.Controls.Add(_detailCard);

            // ---------------- Recent operations (in a card)
            _historyGrid = new FastGrid { Dock = DockStyle.Fill, AccessibleName = "Recent operations" };
            _historyGrid.AddColumn("Time", "Time", 10, 70);
            _historyGrid.AddColumn("Action", "Action", 20, 110);
            _historyGrid.AddColumn("Target", "Target", 36, 140);
            _historyGrid.AddColumn("Environment", "Environment", 16, 90);
            _historyGrid.AddColumn("Status", "Status", 12, 100);
            _historyGrid.AddColumn("Duration", "Duration", 8, 60);
            _historyGrid.CellPainting += PaintHistoryCell;
            _historyGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && _historyGrid.Rows[e.RowIndex].Tag is ExecutionRecord r) _wizard.ShowResult(r); };
            _historyGrid.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && _historyGrid.CurrentRow?.Tag is ExecutionRecord r) { e.SuppressKeyPress = true; _wizard.ShowResult(r); } };
            _lblHistoryEmpty = new Label { Dock = DockStyle.Fill, Text = "No operations yet in this session. Run an action and it appears here.", ForeColor = Palette.Muted, TextAlign = ContentAlignment.TopLeft, Padding = new Padding(4, 8, 0, 0), BackColor = Theme.Card };
            var historyHeader = Ui.Text("Recent operations  ·  double-click to view", Fonts.Heading, Palette.Ink);
            historyHeader.Dock = DockStyle.Top;
            historyHeader.AutoSize = false;
            historyHeader.Height = 30;
            historyHeader.BackColor = Theme.Card;
            historyHeader.Padding = new Padding(4, 4, 0, 0);
            var historyCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(10, 10, 10, 10) };
            historyCard.Controls.Add(_historyGrid);
            historyCard.Controls.Add(_lblHistoryEmpty);
            historyCard.Controls.Add(historyHeader);
            var historyHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 4, 18, 14), BackColor = Theme.Canvas };
            historyHost.Controls.Add(historyCard);

            var mainSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 8, BackColor = Theme.Canvas };
            mainSplit.Panel1.Controls.Add(actionsSplit);
            mainSplit.Panel2.Controls.Add(historyHost);

            _catalogueView.Controls.Add(mainSplit);
            _catalogueView.Controls.Add(top);
            _content.Controls.Add(_catalogueView);

            // Splitter distances need a real size; set them once the control is laid out.
            _catalogueView.HandleCreated += (s, e) => BeginInvoke(new Action(() =>
            {
                try
                {
                    actionsSplit.SplitterDistance = Math.Max(200, actionsSplit.Width - 400);
                    mainSplit.SplitterDistance = Math.Max(160, (int)(mainSplit.Height * 0.64));
                }
                catch { /* too small: keep defaults */ }
            }));

            BindActions();
            BindHistory();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private static Label Wrapping(Color? color = null)
        {
            var l = Ui.Text("", null, color);
            l.MaximumSize = new Size(340, 0);
            return l;
        }

        private static Label Heading(string text)
        {
            var l = Ui.Text(text, new Font("Segoe UI Semibold", 7.75F), Palette.Muted);
            l.Margin = new Padding(0, 12, 0, 2);
            return l;
        }

        private void AddCategoryChip(string text, string category, Color color, int count, bool selected)
        {
            var chip = new Chip(text, color, count) { Checked = selected, Tag = category, AccessibleName = $"{text} ({count} actions)" };
            chip.CheckedChanged += (s, e) =>
            {
                if (!chip.Checked) return;
                _category = category;
                BindActions();
            };
            _categoryBar.Controls.Add(chip);
        }

        private void SetHoverRow(int row)
        {
            if (row == _hoverRow) return;
            var old = _hoverRow;
            _hoverRow = row;
            if (old >= 0 && old < _actionsGrid.Rows.Count) _actionsGrid.InvalidateRow(old);
            if (row >= 0 && row < _actionsGrid.Rows.Count) _actionsGrid.InvalidateRow(row);
        }

        private void PaintActionCell(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || !(_actionsGrid.Rows[e.RowIndex].Tag is IDataverseAction a)) return;
            var g = e.Graphics;
            var row = _actionsGrid.Rows[e.RowIndex];
            var back = row.Selected ? Theme.Selection : e.RowIndex == _hoverRow ? Theme.Hover : Theme.Card;
            using (var b = new SolidBrush(back)) g.FillRectangle(b, e.CellBounds);
            using (var p = new Pen(_actionsGrid.GridColor)) g.DrawLine(p, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
            Theme.Smooth(g);
            var launchable = ActionRegistry.IsLaunchable(a);
            var r = e.CellBounds;
            var text = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            switch (_actionsGrid.Columns[e.ColumnIndex].Name)
            {
                case "Name":
                    var badge = new Rectangle(r.X + 12, r.Y + (r.Height - 24) / 2, 24, 24);
                    if (launchable) Theme.Badge(g, badge, a.Category, BadgeFont);
                    else
                    {
                        Theme.FillRounded(g, Color.FromArgb(0xE5, 0xE7, 0xEB), badge, 7);
                        TextRenderer.DrawText(g, a.Category.Substring(0, 1), BadgeFont, badge, Palette.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    }
                    TextRenderer.DrawText(g, a.Name, NameFont, new Rectangle(badge.Right + 10, r.Y, r.Right - badge.Right - 14, r.Height), launchable ? Palette.Ink : Palette.Muted, text);
                    break;
                case "Category":
                    var color = launchable ? Theme.CategoryColor(a.Category) : Palette.Muted;
                    using (var b = new SolidBrush(color)) g.FillEllipse(b, r.X + 8, r.Y + r.Height / 2 - 4, 8, 8);
                    TextRenderer.DrawText(g, a.Category, Fonts.Body, new Rectangle(r.X + 22, r.Y, r.Width - 24, r.Height), launchable ? Theme.Darken(color, 0.15f) : Palette.Muted, text);
                    break;
                case "Risk":
                    Theme.RiskColors(a.RiskLevel, out var rb, out var rf);
                    Theme.Pill(g, new Rectangle(r.X + 6, r.Y, r.Width - 8, r.Height), a.RiskLevel.ToString(), PillFont, launchable ? rb : Color.FromArgb(0xF3, 0xF4, 0xF6), launchable ? rf : Palette.Muted);
                    break;
                case "Status":
                    var status = ActionRegistry.CatalogueStatus(a);
                    Theme.StatusColors(status, out var sb, out var sf);
                    Theme.Pill(g, new Rectangle(r.X + 6, r.Y, r.Width - 8, r.Height), status, PillFont, sb, sf);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        private void PaintHistoryCell(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || _historyGrid.Columns[e.ColumnIndex].Name != "Status" || !(_historyGrid.Rows[e.RowIndex].Tag is ExecutionRecord rec)) return;
            e.PaintBackground(e.CellBounds, _historyGrid.Rows[e.RowIndex].Selected);
            Theme.Smooth(e.Graphics);
            Palette.Outcome(rec.Status, out var back, out var fore);
            Theme.Pill(e.Graphics, new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y, e.CellBounds.Width - 8, e.CellBounds.Height), ActionResult.Label(rec.Status), PillFont, back, fore);
            e.Handled = true;
        }

        private IDataverseAction SelectedAction => _actionsGrid.CurrentRow?.Tag as IDataverseAction;

        private void BindCatalogue()
        {
            BindActions();
            BindHistory();
        }

        private void BindActions()
        {
            var keep = SelectedAction?.Id;
            var actions = _registry.Search(_txtSearch.Text, _category);
            if (actions.Count == 0 && _category != null && !string.IsNullOrWhiteSpace(_txtSearch.Text) && _registry.Search(_txtSearch.Text, null).Count > 0)
            {
                // Nothing in this category matches: widen to all categories rather than showing an empty list.
                ((RadioButton)_categoryBar.Controls[0]).Checked = true; // "All" rebinds
                return;
            }
            _actionsGrid.Rows.Clear();
            foreach (var a in actions)
            {
                var i = _actionsGrid.Rows.Add(a.Name, a.Category, a.RiskLevel.ToString(), ActionRegistry.CatalogueStatus(a));
                var row = _actionsGrid.Rows[i];
                row.Tag = a;
                row.Cells["Name"].ToolTipText = a.Description;
                if (a.Id == keep) _actionsGrid.CurrentCell = row.Cells[0];
            }
            if (_actionsGrid.CurrentRow == null && _actionsGrid.Rows.Count > 0) _actionsGrid.CurrentCell = _actionsGrid.Rows[0].Cells[0]; // always show a detail card
            _tileReady.Value = _registry.All.Count(ActionRegistry.IsLaunchable).ToString();
            ShowActionDetail(SelectedAction);
        }

        private void ShowActionDetail(IDataverseAction a)
        {
            var any = a != null;
            foreach (Control c in _detailHeader.Parent.Controls) c.Visible = any;
            _detailCard.AccentColor = any ? Theme.CategoryColor(a.Category) : (Color?)null;
            _detailCard.Invalidate();
            if (!any) return;
            _detailHeader.Action = a;
            _lblDetailPurpose.Text = a.Description;
            _lblDetailRequirements.Text = a.Prerequisites.Count == 0 ? "None beyond a connection." : string.Join("\n", a.Prerequisites.Select(p => "•  " + p));
            _lblDetailLimitations.Text = a.Limitations.Count == 0 ? "None known." : string.Join("\n", a.Limitations.Select(p => "•  " + p));
            _lblDetailSupport.Text = ActionRegistry.Label(a.SupportStatus) + (a.IsImplemented ? "" : "   ·   not built yet");
            _lblDetailApi.Text = string.IsNullOrEmpty(a.ApiApproach) ? "" : "API: " + a.ApiApproach;
            var why = ActionRegistry.WhyNotLaunchable(a);
            _lblDetailWhy.Text = why ?? "";
            _lblDetailWhy.Visible = why != null;
            _btnOpenAction.Enabled = why == null;
            _lnkDocs.Visible = !string.IsNullOrEmpty(a.DocumentationUri);
        }

        private void OpenSelectedAction()
        {
            var a = SelectedAction;
            if (a == null || !ActionRegistry.IsLaunchable(a)) return;
            _banner.Visible = false;
            _wizard.Open(a.Id);
        }

        private void BindHistory()
        {
            if (_historyGrid == null) return;
            _historyGrid.Rows.Clear();
            foreach (var r in _history.Items)
            {
                var i = _historyGrid.Rows.Add(r.CompletedAt.ToString("HH:mm:ss"), r.ActionName, r.Target, r.Environment,
                    ActionResult.Label(r.Status), ReportWriter.FormatDuration(r.Duration));
                _historyGrid.Rows[i].Tag = r;
            }
            _historyGrid.Visible = _history.Count > 0;
            _lblHistoryEmpty.Visible = _history.Count == 0;
            _tileRun.Value = _history.Count.ToString();
            _tileOk.Value = _history.Items.Count(r => r.Status == OutcomeStatus.Succeeded).ToString();
            _tileFailed.Value = _history.Items.Count(r => r.Status != OutcomeStatus.Succeeded && r.Status != OutcomeStatus.Cancelled).ToString();
            if (_tsbExportHistory != null) _tsbExportHistory.Enabled = _history.Count > 0;
        }
    }

    /// <summary>The detail card's header: a large category badge, the action name and its category and risk pills.</summary>
    internal sealed class DetailHeader : Control
    {
        private static readonly Font NameFont = new Font("Segoe UI Semibold", 13F);
        private static readonly Font BigBadge = new Font("Segoe UI Semibold", 15F);
        private static readonly Font PillFont = new Font("Segoe UI Semibold", 8F);
        private IDataverseAction _action;

        public DetailHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
            Size = new Size(340, 70);
        }

        /// <summary>Draws just the badge (the wizard header).</summary>
        public bool BadgeOnly { get; set; }

        public IDataverseAction Action
        {
            get => _action;
            set { _action = value; AccessibleName = value?.Name; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (_action == null) return;
            Theme.Smooth(g);
            var launchable = ActionRegistry.IsLaunchable(_action);
            var badge = new Rectangle(0, 4, 46, 46);
            if (launchable) Theme.Badge(g, badge, _action.Category, BigBadge);
            else
            {
                Theme.FillRounded(g, Color.FromArgb(0xE5, 0xE7, 0xEB), badge, 12);
                TextRenderer.DrawText(g, _action.Category.Substring(0, 1), BigBadge, badge, Palette.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            if (BadgeOnly) return;
            TextRenderer.DrawText(g, _action.Name, NameFont, new Rectangle(58, 2, Width - 60, 26), Palette.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var color = Theme.CategoryColor(_action.Category);
            var x = 58;
            x += Theme.Pill(g, new Rectangle(x, 30, Width - x, 24), _action.Category, PillFont, Theme.Tint(color, 0.85f), Theme.Darken(color, 0.2f)) + 6;
            Theme.RiskColors(_action.RiskLevel, out var rb, out var rf);
            Theme.Pill(g, new Rectangle(x, 30, Width - x, 24), $"{_action.RiskLevel} risk" + (_action.IsDestructive ? " · can't be undone" : ""), PillFont, rb, rf);
        }
    }
}
