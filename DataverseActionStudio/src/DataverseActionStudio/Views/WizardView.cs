using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Controls;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Flow;
using DataverseActionStudio.Models;
using DataverseActionStudio.Reporting;
using DataverseActionStudio.Validation;
using XrmToolBox.Extensibility;

namespace DataverseActionStudio
{
    /// <summary>
    /// The guided wizard (spec wireframes B, C and D): a header with the step strip, a body rebuilt for each step from the
    /// action's declared inputs, and a footer with the step's buttons.
    /// </summary>
    public partial class DataverseActionStudioControl
    {
        private Panel _wizardView, _wizardBody;
        private FlowLayoutPanel _footerLeft, _footerRight;
        private Label _lblWizardTitle, _lblStepCount;
        private Stepper _stepper;
        private DetailHeader _wizardBadge;

        private void BuildWizard()
        {
            _wizardView = new Panel { Dock = DockStyle.Fill, Visible = false, BackColor = Theme.Card };

            var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(14, 12, 18, 6), BackColor = Theme.Card };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var back = new LinkLabel { Text = "‹ Back to actions", AutoSize = true, Margin = new Padding(4, 12, 18, 0), LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentDark, LinkBehavior = LinkBehavior.HoverUnderline };
            back.LinkClicked += (s, e) => GoHome();
            _wizardBadge = new DetailHeader { Size = new Size(46, 54), Margin = new Padding(0, 0, 10, 0), BadgeOnly = true };
            _lblWizardTitle = Ui.Text("", new Font("Segoe UI Semibold", 15F), Palette.Ink);
            _lblWizardTitle.Margin = new Padding(0, 8, 0, 0);
            _lblStepCount = Ui.Text("", Fonts.Bold, Palette.Muted);
            _lblStepCount.Margin = new Padding(0, 14, 0, 0);
            header.Controls.Add(back, 0, 0);
            header.Controls.Add(_wizardBadge, 1, 0);
            header.Controls.Add(_lblWizardTitle, 2, 0);
            header.Controls.Add(_lblStepCount, 3, 0);

            _stepper = new Stepper();

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(16, 12, 16, 10), BackColor = Color.FromArgb(0xFA, 0xFA, 0xFD) };
            footer.Paint += (s, e) => { using (var p = new Pen(Theme.CardBorder)) e.Graphics.DrawLine(p, 0, 0, footer.Width, 0); };
            _footerLeft = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = footer.BackColor };
            _footerRight = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, BackColor = footer.BackColor };
            footer.Controls.Add(_footerRight);
            footer.Controls.Add(_footerLeft);

            _wizardBody = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
            var steps = _stepper;

            _wizardView.Controls.Add(_wizardBody);
            _wizardView.Controls.Add(footer);
            _wizardView.Controls.Add(steps);
            _wizardView.Controls.Add(header);
            _content.Controls.Add(_wizardView);
        }

        private void RenderWizard()
        {
            var action = _wizard.Action;
            _lblWizardTitle.Text = action?.Name ?? _wizard.LastExecution?.ActionName ?? "";
            _lblStepCount.Text = _wizard.StepNumber > 0 ? $"Step {_wizard.StepNumber} of {OperationWizard.TotalSteps}" : "";
            _stepper.Titles = _wizard.StepTitles.ToList();
            _stepper.Current = _wizard.StepNumber;
            _stepper.Invalidate();
            _wizardBadge.Action = action ?? (_wizard.LastExecution != null ? _registry.All.FirstOrDefault(a => a.Id == _wizard.LastExecution.ActionId) : null);

            _wizardBody.SuspendLayout();
            foreach (Control c in _wizardBody.Controls.Cast<Control>().ToList()) c.Dispose();
            _wizardBody.Controls.Clear();
            _footerLeft.Controls.Clear();
            _footerRight.Controls.Clear();
            switch (_wizard.Step)
            {
                case WizardStep.Configure: RenderConfigure(); break;
                case WizardStep.Review: RenderReview(); break;
                case WizardStep.Result: RenderResult(); break;
            }
            _wizardBody.ResumeLayout();
        }

        // ============================== Step 1: configure ==============================

        private void RenderConfigure()
        {
            var action = _wizard.Action;
            var stack = Ui.Stack();
            stack.Controls.Add(Wide(Ui.Text(action.Description)));
            var meta = Ui.Text(RiskSentence(action), Fonts.Small, Palette.Fore(action.RiskLevel));
            meta.Margin = new Padding(0, 0, 0, 12);
            stack.Controls.Add(meta);

            var needsTables = action.Inputs.Any(f => f.Kind == InputKind.Table);
            if (needsTables && _tables == null && _services != null) LoadTables();

            var errors = _wizard.Validation?.Errors.ToList() ?? new List<ValidationItem>();
            foreach (var field in action.Inputs)
            {
                if (field.Kind != InputKind.Boolean) // a tick box carries its own label
                    stack.Controls.Add(Ui.Text(field.Label + (field.Required ? " *" : ""), Fonts.Bold));
                stack.Controls.Add(CreateEditor(field));
                if (!string.IsNullOrEmpty(field.Help)) stack.Controls.Add(Ui.Text(field.Help, Fonts.Small, Palette.Muted));
                foreach (var e in errors.Where(e => string.Equals(e.InputKey, field.Key, StringComparison.OrdinalIgnoreCase)))
                    stack.Controls.Add(Ui.Text("✕ " + e.Message, Fonts.Body, Palette.ErrorFore));
                stack.Controls.Add(new Label { Height = 8, AutoSize = false });
            }

            var general = _wizard.Validation?.Ordered()
                .Where(i => string.IsNullOrEmpty(i.InputKey) && i.Severity == ValidationSeverity.Error).ToList();
            if (general != null && general.Count > 0)
            {
                stack.Controls.Add(Ui.Text("Fix these before continuing:", Fonts.Bold, Palette.ErrorFore));
                AddValidationItems(stack, general);
            }

            if (_services == null)
                stack.Controls.Add(Ui.Text("ℹ Not connected. Next will ask you to connect to an environment.", Fonts.Body, Palette.InfoFore));

            _wizardBody.Controls.Add(stack);
            _footerLeft.Controls.Add(Ui.Button("Cancel", (s, e) => GoHome()));
            var next = Ui.Button("Next: Review ›", (s, e) => ExecuteMethod(RunValidation), primary: true);
            _footerRight.Controls.Add(next);
        }

        private Control CreateEditor(InputField field)
        {
            var inputs = _wizard.Inputs;
            switch (field.Kind)
            {
                case InputKind.Table:
                {
                    var combo = new ComboBox
                    {
                        Width = 420, DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                        AutoCompleteSource = AutoCompleteSource.CustomSource, AccessibleName = field.Label, MaxDropDownItems = 20
                    };
                    var current = inputs.GetText(field.Key);
                    if (_tables != null)
                    {
                        combo.Items.AddRange(_tables.Cast<object>().ToArray());
                        // Suggest logical names as well as labels, so typing "incident" isn't completed to "Incident Type (msdyn_incidenttype)".
                        var suggestions = new AutoCompleteStringCollection();
                        suggestions.AddRange(_tables.SelectMany(t => new[] { t.ToString(), t.LogicalName }).Distinct().ToArray());
                        combo.AutoCompleteCustomSource = suggestions;
                        combo.SelectedItem = _tables.FirstOrDefault(t => string.Equals(t.LogicalName, current, StringComparison.OrdinalIgnoreCase));
                    }
                    else combo.Text = current ?? "";
                    if (combo.SelectedItem == null && !string.IsNullOrEmpty(current)) combo.Text = current;

                    void Commit()
                    {
                        var table = combo.SelectedItem as TableInfo ?? FindTable(combo.Text);
                        var value = table?.LogicalName ?? combo.Text.Trim();
                        if (string.Equals(value, inputs.GetText(field.Key), StringComparison.OrdinalIgnoreCase)) return;
                        _banner.Visible = false; // a message about the previous table no longer applies
                        _wizard.SetInput(field.Key, value);
                        BeginInvoke(new Action(RenderWizard)); // dependent record inputs may have been cleared
                    }
                    combo.SelectionChangeCommitted += (s, e) => Commit();
                    combo.Validated += (s, e) => Commit();
                    return combo;
                }

                case InputKind.Record:
                {
                    var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
                    var record = inputs.GetRecord(field.Key);
                    var box = new TextBox { Width = 420, ReadOnly = true, Text = record?.Display ?? "", AccessibleName = field.Label, BackColor = SystemColors.Window };
                    var find = Ui.Button("Find…", (s, e) => PickRecord(field));
                    find.Margin = new Padding(6, 0, 0, 0);
                    row.Controls.Add(box);
                    row.Controls.Add(find);
                    if (record != null)
                    {
                        var clear = Ui.Button("Clear", (s, e) => { _wizard.SetInput(field.Key, null); RenderWizard(); });
                        clear.Margin = new Padding(4, 0, 0, 0);
                        row.Controls.Add(clear);
                    }
                    return row;
                }

                case InputKind.Choice:
                    return ChoiceCombo(field, field.Options);

                case InputKind.DynamicChoice:
                case InputKind.MultiChoice:
                {
                    var missing = MissingDependencies(field);
                    if (missing != null) return Ui.Text($"Choose {missing} first.", Fonts.Body, Palette.Muted);
                    if (!_optionCache.TryGetValue(OptionCacheKey(field), out var options))
                    {
                        if (_services != null) LoadOptions(field);
                        return Ui.Text(_services == null ? "Connect to load the choices." : "Loading choices…", Fonts.Body, Palette.Muted);
                    }
                    if (options.Count == 0) return Ui.Text("Nothing to choose: no valid options were found.", Fonts.Body, Palette.ErrorFore);
                    return field.Kind == InputKind.DynamicChoice ? ChoiceCombo(field, options) : MultiChoiceList(field, options);
                }

                case InputKind.Boolean:
                {
                    var check = new CheckBox { Text = field.Label, AutoSize = true, Checked = inputs.GetBool(field.Key) };
                    check.CheckedChanged += (s, e) => _wizard.SetInput(field.Key, check.Checked);
                    return check;
                }

                default:
                {
                    var text = new TextBox { Width = field.Multiline ? 640 : 420, Text = inputs[field.Key] as string ?? "", AccessibleName = field.Label };
                    if (field.Multiline)
                    {
                        text.Multiline = true;
                        text.Height = 140;
                        text.ScrollBars = ScrollBars.Vertical;
                        text.AcceptsReturn = true;
                        text.Font = field.Key == FetchXmlQueryAction.FetchKey ? Fonts.Mono : Fonts.Body;
                    }
                    text.TextChanged += (s, e) => _wizard.SetInput(field.Key, text.Text);
                    return text;
                }
            }
        }

        private Control ChoiceCombo(InputField field, IList<InputOption> options)
        {
            var combo = new ComboBox { Width = 520, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = field.Label, MaxDropDownItems = 20 };
            combo.Items.AddRange(options.Cast<object>().ToArray());
            var current = _wizard.Inputs.GetText(field.Key);
            combo.SelectedItem = options.FirstOrDefault(o => string.Equals(o.Value, current, StringComparison.OrdinalIgnoreCase));
            var others = DependentsOf(field.Key);
            combo.SelectionChangeCommitted += (s, e) =>
            {
                var option = combo.SelectedItem as InputOption;
                _wizard.SetInput(field.Key, option?.Value, option?.Label);
                if (others) BeginInvoke(new Action(RenderWizard)); // e.g. a user/team picker that follows this choice
            };
            return combo;
        }

        private Control MultiChoiceList(InputField field, IList<InputOption> options)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
            var list = new CheckedListBox { Width = 640, Height = Math.Min(260, 20 + options.Count * 18), CheckOnClick = true, AccessibleName = field.Label, IntegralHeight = false };
            var chosen = new HashSet<string>(_wizard.Inputs.GetList(field.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var o in options) list.Items.Add(o, chosen.Contains(o.Value));
            var count = Ui.Text("", Fonts.Small, Palette.Muted);
            void Count(int delta = 0) => count.Text = $"{list.CheckedItems.Count + delta} of {options.Count} selected";
            Count();
            list.ItemCheck += (s, e) =>
            {
                // ItemCheck fires before the change: build the new selection from the pending state
                var values = options.Where((o, i) => i == e.Index ? e.NewValue == CheckState.Checked : list.GetItemChecked(i)).Select(o => o.Value).ToArray();
                _wizard.SetInput(field.Key, values);
                Count(e.NewValue == CheckState.Checked ? 1 : -1);
            };
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
            buttons.Controls.Add(Ui.Button("Select all", (s, e) => SetAll(true)));
            buttons.Controls.Add(Ui.Button("Clear all", (s, e) => SetAll(false)));
            buttons.Controls.Add(count);
            void SetAll(bool value)
            {
                _wizard.SetInput(field.Key, value ? options.Select(o => o.Value).ToArray() : new string[0]);
                RenderWizard();
            }
            panel.Controls.Add(list);
            panel.Controls.Add(buttons);
            return panel;
        }

        // ---- dynamic options ----

        private readonly Dictionary<string, IList<InputOption>> _optionCache = new Dictionary<string, IList<InputOption>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _optionsLoading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private string OptionCacheKey(InputField field) =>
            _wizard.Action.Id + "|" + field.Key + "|" + _wizard.Inputs.Signature(field.DependsOn ?? new string[0]);

        private string MissingDependencies(InputField field)
        {
            var missing = (field.DependsOn ?? new string[0]).Where(k => !_wizard.Inputs.HasValue(k))
                .Select(k => _wizard.Action.Inputs.FirstOrDefault(f => f.Key == k)?.Label.ToLowerInvariant() ?? k).ToList();
            return missing.Count == 0 ? null : string.Join(" and ", missing);
        }

        private bool DependentsOf(string key) => _wizard.Action.Inputs.Any(f =>
            string.Equals(f.TableInputKey, key, StringComparison.OrdinalIgnoreCase) ||
            (f.DependsOn ?? new string[0]).Any(d => string.Equals(d, key, StringComparison.OrdinalIgnoreCase)));

        private void LoadOptions(InputField field)
        {
            var cacheKey = OptionCacheKey(field);
            if (!_optionsLoading.Add(cacheKey)) return;
            var action = _wizard.Action;
            var context = CreateContext();
            var generation = _generation;
            WorkAsync(new WorkAsyncInfo
            {
                Message = $"Loading {field.Label.ToLowerInvariant()}...",
                Work = (worker, args) => args.Result = action.GetOptionsAsync(field.Key, context, CancellationToken.None).GetAwaiter().GetResult(),
                PostWorkCallBack = args =>
                {
                    _optionsLoading.Remove(cacheKey);
                    if (generation != _generation) return;
                    if (args.Error != null)
                    {
                        _banner.Show(Banner.Kind.Error, $"Couldn't load {field.Label.ToLowerInvariant()}: " + Redactor.Redact(args.Error.Message));
                        _optionCache[cacheKey] = new List<InputOption>();
                    }
                    else _optionCache[cacheKey] = ((IReadOnlyList<InputOption>)args.Result).ToList();
                    if (_wizard.Step != WizardStep.Configure || _wizard.Action != action) return;
                    // Multi-select inputs start with the options the action ticks by default
                    if (field.Kind == InputKind.MultiChoice && !_wizard.Inputs.HasValue(field.Key) && OptionCacheKey(field) == cacheKey)
                        _wizard.SetInput(field.Key, _optionCache[cacheKey].Where(o => o.Selected).Select(o => o.Value).ToArray());
                    RenderWizard();
                }
            });
        }

        private TableInfo FindTable(string text) => TableInfo.Resolve(_tables, text);

        private bool _tablesLoading;

        private void LoadTables()
        {
            if (_tablesLoading) return; // the configure step re-renders while the list loads
            _tablesLoading = true;
            var metadata = _metadata;
            var generation = _generation;
            WorkAsync(new WorkAsyncInfo
            {
                Message = "Loading tables...",
                Work = (worker, args) => args.Result = metadata.GetTables(CancellationToken.None),
                PostWorkCallBack = args =>
                {
                    _tablesLoading = false;
                    if (generation != _generation) return;
                    if (args.Error != null)
                    {
                        _banner.Show(Banner.Kind.Error, "Couldn't load the table list: " + Redactor.Redact(args.Error.Message) + " You can still type a table's logical name.");
                        _tables = new List<TableInfo>();
                    }
                    else _tables = (IReadOnlyList<TableInfo>)args.Result;
                    if (_wizard.Step == WizardStep.Configure) RenderWizard();
                }
            });
        }

        private void PickRecord(InputField field)
        {
            if (_services == null)
            {
                ExecuteMethod(() => PickRecord(field));
                return;
            }
            var tableName = field.TableFor(_wizard.Inputs);
            if (string.IsNullOrEmpty(tableName))
            {
                var tableField = _wizard.Action.Inputs.FirstOrDefault(f => f.Key == field.TableInputKey);
                _banner.Show(Banner.Kind.Warning, $"Choose the {tableField?.Label.ToLowerInvariant() ?? "table"} first.");
                return;
            }
            var table = FindTable(tableName);
            if (table == null)
            {
                try { table = _metadata.GetTable(tableName, CancellationToken.None); }
                catch (Exception ex) { _banner.Show(Banner.Kind.Error, "Couldn't read the table: " + Redactor.Redact(ex.Message)); return; }
            }
            if (table == null)
            {
                _banner.Show(Banner.Kind.Error, $"Table '{tableName}' wasn't found in this environment.");
                return;
            }

            var records = _services.Records;
            using (var dlg = new RecordPickerDialog(table, (text, ct) => records.SearchRecords(table, text, RecordPickerDialog.PageSize, ct)))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Selected == null) return;
                _wizard.SetInput(field.Key, dlg.Selected);
                RenderWizard();
            }
        }

        private void RunValidation()
        {
            var action = _wizard.Action;
            if (action == null || _wizard.Step != WizardStep.Configure) return;
            Validate(); // commit the focused editor (e.g. a typed table name)
            var version = _wizard.InputsVersion;
            var context = CreateContext();
            var generation = _generation;
            WorkAsync(new WorkAsyncInfo
            {
                Message = "Validating...",
                Work = (worker, args) => args.Result = ValidationPipeline.RunAsync(action, context, CancellationToken.None).GetAwaiter().GetResult(),
                PostWorkCallBack = args =>
                {
                    if (generation != _generation) return;
                    if (args.Error != null)
                    {
                        _banner.Show(Banner.Kind.Error, "Validation couldn't run: " + Redactor.Redact(args.Error.Message));
                        return;
                    }
                    _banner.Visible = false;
                    _wizard.CompleteValidation(version, (ValidationResult)args.Result);
                }
            });
        }

        // ============================== Step 2: review and confirm ==============================

        private void RenderReview()
        {
            var action = _wizard.Action;
            var env = CurrentEnvironment;
            var level = SafetyPolicy.For(action, env);
            var phrase = SafetyPolicy.RequiredPhrase(action, env);

            var stack = Ui.Stack();
            stack.Controls.Add(Ui.Text("Review the operation", new Font("Segoe UI Semibold", 13F), Palette.Ink));
            stack.Controls.Add(Ui.Text("This is exactly what will run. Nothing has been sent to Dataverse yet.", Fonts.Small, Palette.Muted));

            var facts = new FastGrid { Width = 640, ColumnHeadersVisible = false, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, AccessibleName = "Operation summary" };
            facts.AddColumn("Item", "Item", 30, 120).DefaultCellStyle.Font = Fonts.Bold;
            facts.AddColumn("Value", "Value", 70, 200);
            foreach (var line in action.BuildReview(_wizard.Inputs)) facts.Rows.Add(line.Key, line.Value);
            facts.Rows.Add("Risk", action.RiskLevel + (action.IsDestructive ? " (cannot be undone)" : ""));
            facts.Rows.Add("Retry", action.RetryPolicy == RetryPolicy.Safe ? "Safe to run again" : action.RetryPolicy == RetryPolicy.Never ? "Never retried automatically" : "Check the target before retrying");
            facts.Height = facts.ColumnHeadersHeight + facts.Rows.Count * facts.RowTemplate.Height + 4;
            facts.Margin = new Padding(0, 8, 0, 8);
            stack.Controls.Add(facts);

            stack.Controls.Add(Ui.Text("Validation", Fonts.Bold));
            AddValidationItems(stack, _wizard.Validation?.Ordered() ?? Enumerable.Empty<ValidationItem>());

            var envLabel = new Label
            {
                AutoSize = true, Padding = new Padding(8, 5, 8, 5), Margin = new Padding(0, 12, 0, 8), Font = Fonts.Bold,
                Text = env == null ? "Not connected" : $"Environment: {env.Label}   ·   {env.Url}" + (env.IsProduction ? "   ·   PRODUCTION" : ""),
                BackColor = env?.IsProduction == true ? Palette.ErrorBack : Palette.BrandLight,
                ForeColor = env?.IsProduction == true ? Palette.ErrorFore : Palette.Brand
            };
            stack.Controls.Add(envLabel);

            CheckBox ack = null;
            TextBox typed = null;
            if (level == ConfirmationLevel.Explicit || level == ConfirmationLevel.TypeToConfirm)
            {
                ack = new CheckBox
                {
                    AutoSize = true, Margin = new Padding(0, 4, 0, 4),
                    Text = action.IsDestructive
                        ? $"I understand this permanently changes data in {env?.Label} and cannot be undone."
                        : $"I understand this changes {(action.Category == ActionCategories.Security ? "access" : "data")} in {env?.Label}."
                };
                stack.Controls.Add(ack);
            }
            if (level == ConfirmationLevel.TypeToConfirm)
            {
                stack.Controls.Add(Ui.Text($"Type {phrase} to confirm:", Fonts.Bold));
                typed = new TextBox { Width = 300, AccessibleName = "Confirmation text" };
                stack.Controls.Add(typed);
            }

            _wizardBody.Controls.Add(stack);

            _footerLeft.Controls.Add(Ui.Button("‹ Back to edit", (s, e) => _wizard.BackToEdit()));
            var run = Ui.Button(level == ConfirmationLevel.None ? "Run ›" : "Confirm and execute ›", (s, e) => ExecuteMethod(RunExecution), primary: true);
            void Refresh() => run.Enabled = SafetyPolicy.IsConfirmed(level, ack?.Checked == true, typed?.Text, phrase);
            if (ack != null) ack.CheckedChanged += (s, e) => Refresh();
            if (typed != null) typed.TextChanged += (s, e) => Refresh();
            Refresh();
            _footerRight.Controls.Add(run);
        }

        private void RunExecution()
        {
            var action = _wizard.Action;
            var validation = _wizard.Validation;
            if (action == null || _wizard.Step != WizardStep.Review || validation == null) return;
            var context = CreateContext();
            var generation = _generation;
            WorkAsync(new WorkAsyncInfo
            {
                Message = $"Running {action.Name}...",
                Work = (worker, args) => args.Result = _coordinator.ExecuteAsync(action, context, validation, CancellationToken.None).GetAwaiter().GetResult(),
                PostWorkCallBack = args =>
                {
                    if (args.Error != null)
                    {
                        _banner.Show(Banner.Kind.Error, "The operation couldn't start: " + Redactor.Redact(args.Error.Message));
                        return;
                    }
                    var record = (ExecutionRecord)args.Result;
                    if (generation != _generation || _wizard.Step != WizardStep.Review)
                    {
                        _banner.Show(Banner.Kind.Warning, $"{record.ActionName} finished ({ActionResult.Label(record.Status)}) after the connection changed. See Recent operations.");
                        return;
                    }
                    _wizard.CompleteExecution(record);
                }
            });
        }

        // ============================== Step 3: result ==============================

        private void RenderResult()
        {
            var record = _wizard.LastExecution;
            if (record == null) return;
            var r = record.Result;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(16, 12, 16, 8) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var top = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill };
            Palette.Outcome(r.Status, out var back, out var fore);
            var icon = r.Status == OutcomeStatus.Succeeded ? "✓" : r.Status == OutcomeStatus.Failed ? "✕" : r.Status == OutcomeStatus.Cancelled ? "■" : "⚠";
            top.Controls.Add(new Label
            {
                AutoSize = true, Padding = new Padding(14, 8, 14, 8), Margin = new Padding(0, 0, 0, 10), Font = new Font("Segoe UI Semibold", 12F),
                BackColor = back, ForeColor = fore, Text = $"{icon} {ActionResult.Label(r.Status)}"
            });
            top.Controls.Add(Wide(Ui.Text(r.Summary, Fonts.Bold)));
            top.Controls.Add(Ui.Text($"Target: {record.Target}   ·   Environment: {record.Environment}", Fonts.Body, Palette.Muted));
            top.Controls.Add(Ui.Text($"Completed: {record.CompletedAt:yyyy-MM-dd HH:mm:ss}   ·   Duration: {ReportWriter.FormatDuration(record.Duration)}", Fonts.Body, Palette.Muted));
            if (r.Steps.Count > 0)
            {
                var stepsHeading = Ui.Text("Steps", Fonts.Bold);
                stepsHeading.Margin = new Padding(0, 8, 0, 0);
                top.Controls.Add(stepsHeading);
                foreach (var s in r.Steps) top.Controls.Add(Ui.Text($"{s.Icon} {s.Message}", Fonts.Body, Palette.Fore(s.Status)));
            }
            if (!string.IsNullOrEmpty(r.LikelyCause)) top.Controls.Add(Wide(Ui.Text("Likely cause: " + r.LikelyCause)));
            if (!string.IsNullOrEmpty(r.SuggestedAction)) top.Controls.Add(Wide(Ui.Text("Suggested action: " + r.SuggestedAction, Fonts.Body, Palette.InfoFore)));
            layout.Controls.Add(top, 0, 0);

            var tabs = new TabControl { Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
            if (r.Details.Count > 0)
            {
                var details = new FastGrid { Dock = DockStyle.Fill, AccessibleName = "Result details" };
                details.AddColumn("Name", "Name", 30, 120);
                details.AddColumn("Value", "Value", 70, 200);
                foreach (var d in r.Details) details.Rows.Add(d.Key, d.Value);
                details.ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText;
                details.MultiSelect = true;
                var page = new TabPage($"Details ({r.Details.Count})");
                page.Controls.Add(details);
                tabs.TabPages.Add(page);
            }
            var tech = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = Fonts.Mono, BackColor = SystemColors.Window,
                Text = Redactor.Redact(string.Join("\r\n", new[]
                {
                    $"Action id: {record.ActionId}",
                    string.IsNullOrEmpty(r.ErrorCode) ? null : $"Error code: {r.ErrorCode}",
                    r.TechnicalDetails
                }.Where(x => !string.IsNullOrEmpty(x))))
            };
            var techPage = new TabPage("Technical details");
            techPage.Controls.Add(tech);
            tabs.TabPages.Add(techPage);
            layout.Controls.Add(tabs, 0, 1);

            _wizardBody.Controls.Add(layout);

            _footerLeft.Controls.Add(Ui.Button("Export report", (s, e) => ExportReport(record)));
            _footerLeft.Controls.Add(Ui.Button("Copy diagnostics", (s, e) => CopyDiagnostics(record)));
            if (_wizard.CanEditAndRunAgain) _footerRight.Controls.Add(Ui.Button("Edit and run again", (s, e) => _wizard.BackToEdit()));
            _footerRight.Controls.Add(Ui.Button("New operation", (s, e) => GoHome(), primary: true));
        }

        // ============================== Helpers ==============================

        private static string RiskSentence(IDataverseAction action)
        {
            switch (action.RiskLevel)
            {
                case RiskLevel.Low: return "Risk: Low · read-only, runs after validation.";
                case RiskLevel.Medium: return "Risk: Medium · changes data; you'll review the exact change before it runs.";
                default: return "Risk: High · " + (action.IsDestructive ? "cannot be undone; " : "") + "needs explicit confirmation.";
            }
        }

        private void AddValidationItems(Control parent, IEnumerable<ValidationItem> items)
        {
            foreach (var i in items)
                parent.Controls.Add(Wide(Ui.Text($"{i.Icon} {i.Message}", Fonts.Body, Palette.Fore(i.Severity))));
        }

        private Label Wide(Label label)
        {
            label.MaximumSize = new Size(Math.Max(400, _content.Width - 60), 0);
            return label;
        }
    }
}
