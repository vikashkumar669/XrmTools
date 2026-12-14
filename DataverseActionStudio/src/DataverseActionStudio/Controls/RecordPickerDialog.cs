using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Controls
{
    /// <summary>
    /// Finds one record of a table by (part of) its primary name, or by pasting its ID. Searches run off the UI thread;
    /// results show the name and full ID so records with the same name can be told apart.
    /// </summary>
    internal sealed class RecordPickerDialog : Form
    {
        private const int MaxResults = 50;
        private readonly TableInfo _table;
        private readonly Func<string, CancellationToken, IReadOnlyList<RecordReference>> _search;
        private readonly TextBox _txtSearch;
        private readonly Button _btnFind, _btnOk;
        private readonly FastGrid _grid;
        private readonly Label _lblStatus;
        private CancellationTokenSource _cts;

        public RecordPickerDialog(TableInfo table, Func<string, CancellationToken, IReadOnlyList<RecordReference>> search)
        {
            _table = table ?? throw new ArgumentNullException(nameof(table));
            _search = search ?? throw new ArgumentNullException(nameof(search));

            Text = $"Find {table.DisplayName} record";
            Font = Fonts.Body;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(720, 480);
            MinimumSize = new Size(480, 320);
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;

            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 64, ColumnCount = 2, Padding = new Padding(12, 10, 12, 0) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(Ui.Text(string.IsNullOrEmpty(table.PrimaryNameAttribute)
                ? $"Paste the {table.DisplayName} ID, or search to list records:"
                : $"Search {table.DisplayName} by {table.PrimaryNameAttribute} (contains), or paste an ID:"), 0, 0);
            top.SetColumnSpan(top.GetControlFromPosition(0, 0), 2);
            _txtSearch = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Search text" };
            _txtSearch.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunSearch(); } };
            _btnFind = Ui.Button("Find", (s, e) => RunSearch());
            top.Controls.Add(_txtSearch, 0, 1);
            top.Controls.Add(_btnFind, 1, 1);

            _grid = new FastGrid { Dock = DockStyle.Fill, AccessibleName = "Matching records" };
            _grid.AddColumn("Name", "Name", 60);
            _grid.AddColumn("Id", "ID", 40, 240);
            _grid.SelectionChanged += (s, e) => _btnOk.Enabled = Selected != null;
            _grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && Selected != null) { DialogResult = DialogResult.OK; Close(); } };

            _lblStatus = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Palette.Muted, Padding = new Padding(12, 4, 0, 0) };

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 44, Padding = new Padding(8) };
            var cancel = Ui.Button("Cancel", null);
            cancel.DialogResult = DialogResult.Cancel;
            _btnOk = Ui.Button("Select", null, primary: true);
            _btnOk.DialogResult = DialogResult.OK;
            _btnOk.Enabled = false;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(_btnOk);
            AcceptButton = _btnOk;
            CancelButton = cancel;

            var gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 0) };
            gridHost.Controls.Add(_grid);
            Controls.Add(gridHost);
            Controls.Add(_lblStatus);
            Controls.Add(buttons);
            Controls.Add(top);

            Shown += (s, e) => { _txtSearch.Focus(); RunSearch(); };
            FormClosed += (s, e) => _cts?.Cancel();
        }

        public RecordReference Selected => _grid.CurrentRow?.Tag as RecordReference;

        /// <summary>Enter in the search box searches; it must not trigger the accept button and pick whatever row is current.</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter && _txtSearch.Focused)
            {
                RunSearch();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private async void RunSearch()
        {
            _cts?.Cancel();
            var cts = _cts = new CancellationTokenSource();
            var text = _txtSearch.Text;
            _btnFind.Enabled = false;
            _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Text = "Searching…";
            try
            {
                var results = await Task.Run(() => _search(text, cts.Token), cts.Token);
                if (cts.IsCancellationRequested || IsDisposed) return;
                _grid.Rows.Clear();
                foreach (var r in results)
                {
                    var i = _grid.Rows.Add(string.IsNullOrWhiteSpace(r.Name) ? "(no name)" : r.Name, r.Id.ToString("D"));
                    _grid.Rows[i].Tag = r;
                }
                _lblStatus.Text = results.Count == 0 ? "No matching records you can read."
                    : results.Count >= MaxResults ? $"First {MaxResults} matches shown. Type more of the name to narrow the list."
                    : $"{results.Count} match{(results.Count == 1 ? "" : "es")}.";
                _btnOk.Enabled = Selected != null;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _lblStatus.ForeColor = Palette.ErrorFore;
                _lblStatus.Text = "✕ Search failed: " + Reporting.Redactor.Redact(ex.Message);
            }
            finally
            {
                if (!IsDisposed && ReferenceEquals(cts, _cts)) _btnFind.Enabled = true;
            }
        }

        public static int PageSize => MaxResults;
    }
}
