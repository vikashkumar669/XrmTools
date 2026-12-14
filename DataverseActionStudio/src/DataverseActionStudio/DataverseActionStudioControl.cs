using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DataverseActionStudio.Abstractions;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Controls;
using DataverseActionStudio.Data;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Flow;
using DataverseActionStudio.Models;
using DataverseActionStudio.Reporting;
using McTools.Xrm.Connection;
using Microsoft.Xrm.Sdk;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;
using Label = System.Windows.Forms.Label;

namespace DataverseActionStudio
{
    /// <summary>
    /// Main UI shell: toolbar, environment strip, message banner, and either the action catalogue or the guided wizard
    /// (configure → review → result). The UI stays thin: flow rules live in <see cref="OperationWizard"/>, validation in
    /// the pipeline, execution in <see cref="ExecutionCoordinator"/> and all SDK calls in the Data adapter.
    /// </summary>
    public partial class DataverseActionStudioControl : PluginControlBase, IGitHubPlugin, IHelpPlugin
    {
        private const string AppName = "Dataverse Action Studio";

        // IGitHubPlugin / IHelpPlugin
        public string RepositoryName => "XrmTools";
        public string UserName => "vikashkumar669";
        public string HelpUrl => "https://github.com/vikashkumar669/XrmTools/tree/main/DataverseActionStudio#readme";

        // State
        private readonly ActionRegistry _registry = BuiltInActions.CreateRegistry();
        private readonly ExecutionHistory _history = new ExecutionHistory();
        private readonly OperationWizard _wizard;
        private readonly ExecutionCoordinator _coordinator;
        private readonly ILog _log;
        private ToolSettings _settings = new ToolSettings();
        private DataverseMetadataService _metadata;
        private DataverseServices _services;
        private IReadOnlyList<TableInfo> _tables;
        private int _generation; // bumped on every connection change, so late results from the old connection are ignored
        private bool _binding;   // true while the UI is being filled from code, so change events don't act

        // UI: shell
        private ToolStrip _toolbar;
        private ToolStripButton _tsbHome, _tsbExportHistory, _tsbProduction;
        private HeaderBand _header;
        private Banner _banner;
        private Panel _content;

        public DataverseActionStudioControl()
        {
            _log = new PluginLog((m, a) => LogInfo(m, a), (m, a) => LogWarning(m, a), (m, a) => LogError(m, a));
            _wizard = new OperationWizard(_registry);
            _coordinator = new ExecutionCoordinator(_history);
            BuildShell();
            BuildCatalogue();
            BuildWizard();
            _wizard.StepChanged += (s, e) => Render();
            _history.Changed += (s, e) => OnUiThread(BindHistory);
            UpdateEnvironment();
            Render();
        }

        // ============================== Connection & settings ==============================

        public override void UpdateConnection(IOrganizationService newService, ConnectionDetail detail, string actionName, object parameter)
        {
            var hadInputs = _wizard.Step != WizardStep.Catalogue;
            base.UpdateConnection(newService, detail, actionName, parameter);
            _generation++;
            _tables = null;
            _optionCache.Clear(); // options belong to the previous environment
            _optionsLoading.Clear();
            _settings = LoadSettings();
            if (newService == null)
            {
                _metadata = null;
                _services = null;
            }
            else
            {
                _metadata = new DataverseMetadataService(newService);
                _services = new DataverseServices(_metadata, new DataverseRecordService(newService), new DataverseSecurityService(newService), new DataverseOperationsService(newService));
            }
            _binding = true;
            try { _tsbProduction.Checked = _settings.MarkedAsProduction; }
            finally { _binding = false; }
            UpdateEnvironment();
            _wizard.ConnectionChanged();
            Render();
            if (newService != null)
                _banner.Show(Banner.Kind.Info, $"Connected to {CurrentEnvironment?.Label}." + (hadInputs ? " Inputs were cleared because they belonged to the previous connection." : ""));
        }

        private string SettingsKey => ConnectionDetail?.ConnectionId?.ToString() ?? "default";

        private ToolSettings LoadSettings()
        {
            try
            {
                if (SettingsManager.Instance.TryLoad(typeof(DataverseActionStudioPlugin), out ToolSettings saved, SettingsKey) && saved != null)
                    return saved;
            }
            catch (Exception ex)
            {
                LogWarning("Couldn't read settings: {0}", ex.Message);
            }
            return new ToolSettings();
        }

        private void SaveSettings()
        {
            try { SettingsManager.Instance.Save(typeof(DataverseActionStudioPlugin), _settings, SettingsKey); }
            catch (Exception ex) { LogWarning("Couldn't save settings: {0}", ex.Message); }
        }

        private EnvironmentInfo CurrentEnvironment
        {
            get
            {
                var detail = ConnectionDetail;
                if (detail == null || Service == null) return null;
                string org = null;
                try { org = detail.OrganizationFriendlyName; } catch { /* optional */ }
                return new EnvironmentInfo(detail.ConnectionName, org, EnvironmentUrl(detail), _settings.MarkedAsProduction);
            }
        }

        private static string EnvironmentUrl(ConnectionDetail detail)
        {
            if (detail == null) return null;
            try { return detail.WebApplicationUrl ?? detail.OriginalUrl; }
            catch { return null; }
        }

        private ActionContext CreateContext() =>
            new ActionContext(_wizard.Inputs?.Clone() ?? new ActionInputs(), CurrentEnvironment, _services, _log);

        private void UpdateEnvironment()
        {
            var env = CurrentEnvironment;
            if (env == null)
            {
                _header.EnvironmentText = "Not connected · use Connect in XrmToolBox";
                _header.EnvironmentUrl = null;
                _header.EnvironmentState = 0;
                _header.Invalidate();
                _tsbProduction.Enabled = false;
                return;
            }
            _tsbProduction.Enabled = true;
            _header.EnvironmentText = env.IsProduction ? $"PRODUCTION · {env.Label}" : env.Label;
            _header.EnvironmentUrl = env.Url + (env.IsProduction ? "  ·  sensitive actions need typed confirmation" : "");
            _header.EnvironmentState = env.IsProduction ? 2 : 1;
            _header.Invalidate();
        }

        // ============================== Shell ==============================

        private void BuildShell()
        {
            SuspendLayout();
            Font = Fonts.Body;
            BackColor = Theme.Canvas;

            _toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), Renderer = new ModernToolStripRenderer(), BackColor = Color.White };
            _tsbHome = ToolStripFactory.Button("⌂ Actions", "Back to the action catalogue", (s, e) => GoHome(), true);
            _tsbHome.ForeColor = Theme.Accent;
            _tsbExportHistory = ToolStripFactory.Button("⇩ Export history", "Save this session's operations as CSV (no secrets)", (s, e) => ExportHistory());
            _tsbProduction = ToolStripFactory.Toggle("Production environment",
                "Mark this connection as production. Changes then need a stronger confirmation. Saved for this connection.", false, OnProductionToggled);
            _toolbar.Items.AddRange(new ToolStripItem[] { _tsbHome, new ToolStripSeparator(), _tsbExportHistory, new ToolStripSeparator(), _tsbProduction });

            _header = new HeaderBand();
            _banner = new Banner();
            _banner.Click += (s, e) => _banner.Visible = false;
            _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas };

            Controls.Add(_content);
            Controls.Add(_banner);
            Controls.Add(_toolbar);
            Controls.Add(_header);
            ResumeLayout();
        }

        private void OnProductionToggled(bool on)
        {
            if (_binding) return;
            _settings.MarkedAsProduction = on;
            SaveSettings();
            UpdateEnvironment();
            if (_wizard.Step == WizardStep.Review) Render(); // the confirmation level depends on it
        }

        private void GoHome()
        {
            if (_wizard.Step != WizardStep.Catalogue) _wizard.BackToCatalogue();
            else Render();
        }

        private void Render()
        {
            var catalogue = _wizard.Step == WizardStep.Catalogue;
            _content.SuspendLayout();
            _catalogueView.Visible = catalogue;
            _wizardView.Visible = !catalogue;
            if (catalogue) BindCatalogue();
            else RenderWizard();
            _content.ResumeLayout();
            _tsbHome.Enabled = !catalogue;
            _tsbExportHistory.Enabled = _history.Count > 0;
        }

        private void OnUiThread(Action action)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                if (IsHandleCreated) BeginInvoke(action);
            }
            else action();
        }

        // ============================== Export ==============================

        private void ExportHistory()
        {
            if (_history.Count == 0) return;
            using (var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = $"ActionStudio-history-{DateTime.Now:yyyyMMdd-HHmm}.csv", Title = "Export operation history" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, ReportWriter.ToCsv(_history.Items), new System.Text.UTF8Encoding(true));
                    _banner.Show(Banner.Kind.Ok, $"History exported to {dlg.FileName}.");
                }
                catch (Exception ex)
                {
                    _banner.Show(Banner.Kind.Error, "Couldn't export the history: " + ex.Message);
                }
            }
        }

        private void ExportReport(ExecutionRecord record)
        {
            using (var dlg = new SaveFileDialog { Filter = "Text file (*.txt)|*.txt", FileName = $"ActionStudio-{record.ActionId}-{record.CompletedAt:yyyyMMdd-HHmmss}.txt", Title = "Export operation report" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, ReportWriter.ToText(record), new System.Text.UTF8Encoding(true));
                    _banner.Show(Banner.Kind.Ok, $"Report saved to {dlg.FileName}.");
                }
                catch (Exception ex)
                {
                    _banner.Show(Banner.Kind.Error, "Couldn't save the report: " + ex.Message);
                }
            }
        }

        private void CopyDiagnostics(ExecutionRecord record)
        {
            try
            {
                Clipboard.SetText(ReportWriter.ToText(record));
                _banner.Show(Banner.Kind.Ok, "Diagnostics copied to the clipboard (secrets are masked).");
            }
            catch (Exception ex)
            {
                _banner.Show(Banner.Kind.Error, "Couldn't copy: " + ex.Message);
            }
        }
    }
}
