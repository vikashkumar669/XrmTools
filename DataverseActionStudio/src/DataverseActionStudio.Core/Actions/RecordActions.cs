using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Actions
{
    /// <summary>Shared inputs and checks for actions that work on one record of a chosen table.</summary>
    public abstract class RecordActionBase : ActionBase
    {
        public const string TableKey = "table";
        public const string RecordKey = "record";

        protected static InputField TableInput(string help = "The table the record belongs to.") =>
            new InputField(TableKey, "Table", InputKind.Table) { Help = help };

        protected static InputField RecordInput(string help = "Find the record by its name, or paste its ID.") =>
            new InputField(RecordKey, "Record", InputKind.Record) { TableInputKey = TableKey, Help = help };

        protected static TableInfo Table(ActionContext c, string key, CancellationToken ct) =>
            c.Services.Metadata.GetTable(c.Inputs.GetText(key), ct);

        protected static TableInfo RequireTable(ActionContext c, string tableName, CancellationToken ct) =>
            c.Services.Metadata.GetTable(tableName, ct) ?? throw new DataverseOperationException($"Table '{tableName}' wasn't found.");

        /// <summary>Checks the table and record exist; adds passed checks or errors. Returns the table, or null on error.</summary>
        protected static TableInfo CheckRecord(ActionContext c, ValidationResult result, CancellationToken ct, string tableKey = TableKey, string recordKey = RecordKey)
        {
            var table = Table(c, tableKey, ct);
            if (table == null)
            {
                result.Error($"Table '{c.Inputs.GetText(tableKey)}' wasn't found in this environment.", tableKey);
                return null;
            }
            var record = c.Inputs.GetRecord(recordKey);
            try
            {
                var values = c.Services.Records.RetrieveValues(table, record.Id, PrimaryColumns(table), ct);
                result.Passed($"Record found: {RecordName(table, values) ?? record.Id.ToString()}");
                return table;
            }
            catch (DataverseOperationException ex)
            {
                result.Error($"The record couldn't be read: {ex.Message}", recordKey);
                return null;
            }
        }

        protected static string[] PrimaryColumns(TableInfo t) =>
            string.IsNullOrEmpty(t.PrimaryNameAttribute) ? new[] { t.PrimaryIdAttribute } : new[] { t.PrimaryIdAttribute, t.PrimaryNameAttribute };

        protected static string RecordName(TableInfo t, RecordValues v) =>
            string.IsNullOrEmpty(t.PrimaryNameAttribute) ? null : (string.IsNullOrEmpty(v.Text(t.PrimaryNameAttribute)) ? null : v.Text(t.PrimaryNameAttribute));

        /// <summary>A model-driven app link to the record, from the environment URL.</summary>
        protected static string RecordUrl(ActionContext c, string table, Guid id)
        {
            var url = c.Environment?.Url;
            if (string.IsNullOrWhiteSpace(url)) return null;
            return url.TrimEnd('/') + $"/main.aspx?pagetype=entityrecord&etn={Uri.EscapeDataString(table)}&id={id}";
        }

        /// <summary>
        /// Checks that the record of a fixed-table input (queue, lead, list, email…) exists and returns the requested columns,
        /// or adds an error and returns null. A missing table usually means the module that provides it isn't installed.
        /// </summary>
        protected static QueryRow CheckFixedRecord(ActionContext c, ValidationResult result, string recordKey, string tableName, CancellationToken ct, params string[] columns)
        {
            var table = c.Services.Metadata.GetTable(tableName, ct);
            if (table == null)
            {
                result.Error($"The {tableName} table isn't available in this environment (the app or module that provides it may not be installed).", recordKey);
                return null;
            }
            var record = c.Inputs.GetRecord(recordKey);
            if (record == null) return null;
            try
            {
                var values = c.Services.Records.RetrieveValues(table, record.Id, PrimaryColumns(table).Concat(columns ?? new string[0]), ct);
                var row = new QueryRow(table.LogicalName, record.Id);
                foreach (var kv in values.Raw) row.Raw[kv.Key] = kv.Value;
                foreach (var kv in values.Display) row.Display[kv.Key] = kv.Value;
                result.Passed($"{table.DisplayName} found: {RecordName(table, values) ?? record.Id.ToString()}");
                return row;
            }
            catch (DataverseOperationException ex)
            {
                result.Error($"The {table.DisplayName.ToLowerInvariant()} couldn't be read: {ex.Message}", recordKey);
                return null;
            }
        }

        protected static bool RequireOperations(ActionContext c, ValidationResult result)
        {
            if (c.Services.Operations != null) return true;
            result.Error("This connection can't run business operations.");
            return false;
        }

        protected static Abstractions.IOperationsService Ops(ActionContext c) =>
            c.Services.Operations ?? throw new InvalidOperationException("This connection can't run business operations.");

        protected static string Short(RecordReference r) => r?.Name ?? r?.Id.ToString() ?? "";

        public override string DescribeTarget(ActionInputs inputs)
        {
            var r = inputs?.GetRecord(RecordKey);
            return r == null ? inputs?.GetText(TableKey) ?? "" : r.Display;
        }
    }

    // =====================================================================================================
    // Clone Record
    // =====================================================================================================

    /// <summary>Creates a copy of one record with the columns the user keeps ticked (spec §7.1, §9.4).</summary>
    public sealed class CloneRecordAction : RecordActionBase
    {
        public const string ActionId = "records.clone";
        public const string OwnerKey = "owner";
        public const string ColumnsKey = "columns";
        public const string NewNameKey = "newName";
        public const string OwnerMe = "me";
        public const string OwnerSource = "source";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            TableInput(),
            RecordInput("The source record. It isn't changed."),
            new InputField(OwnerKey, "Owner of the copy", InputKind.Choice)
            {
                Options = new List<InputOption> { new InputOption(OwnerMe, "Me (the connected user)"), new InputOption(OwnerSource, "Same owner as the source") },
                DefaultValue = OwnerMe,
                Help = "Keeping the source owner needs Assign privilege on that owner's records."
            },
            new InputField(ColumnsKey, "Columns to copy", InputKind.MultiChoice)
            {
                DependsOn = new List<string> { RecordKey },
                Help = "Only columns that can be copied are listed. Untick any you don't want on the copy."
            },
            new InputField(NewNameKey, "Name of the copy", InputKind.Text, required: false)
            {
                Help = "Optional. Leave empty to keep the source's name. Ignored for tables whose name is computed (e.g. contact full name)."
            }
        };

        public override string Id => ActionId;
        public override string Name => "Clone Record";
        public override string Category => ActionCategories.Records;
        public override string Description => "Creates a copy of one record with the columns you choose. The source record isn't changed.";
        public override IReadOnlyList<string> Keywords => new[] { "copy", "duplicate", "clone" };
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on the source table and Create on the table.", "Assign privilege if the copy keeps the source owner." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Primary key, system-managed, calculated, rollup, status, image and file columns are never copied.",
            "Related records, notes and activities aren't cloned.",
            "Plug-ins and flows on Create run for the copy as for any new record."
        };
        public override string ApiApproach => "Retrieve the chosen columns, build a new Entity, Create; then Retrieve the copy to confirm.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/org-service/entity-operations-create";

        public override Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext c, CancellationToken ct)
        {
            if (!string.Equals(inputKey, ColumnsKey, StringComparison.OrdinalIgnoreCase)) return base.GetOptionsAsync(inputKey, c, ct);
            return Task.Run(() =>
            {
                var plan = BuildPlan(c, ct, out var source);
                return (IReadOnlyList<InputOption>)plan.Included
                    .Select(a => new InputOption(a.LogicalName, $"{a.Label} = {Short(source.Text(a.LogicalName))}"))
                    .ToList();
            }, ct);
        }

        private static ClonePlanner.Plan BuildPlan(ActionContext c, CancellationToken ct, out RecordValues source)
        {
            var record = c.Inputs.GetRecord(RecordKey);
            var table = RequireTable(c, record.TableLogicalName, ct);
            source = c.Services.Records.RetrieveValues(table, record.Id, null, ct);
            return ClonePlanner.Build(c.Services.Metadata.GetAttributes(table.LogicalName, ct), source);
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (CheckRecord(c, result, ct) == null) return result;
                var plan = BuildPlan(c, ct, out _);
                var chosen = c.Inputs.GetList(ColumnsKey);
                var unknown = chosen.Where(k => !plan.Included.Any(a => string.Equals(a.LogicalName, k, StringComparison.OrdinalIgnoreCase))).ToList();
                if (chosen.Length == 0) result.Error("Choose at least one column to copy.", ColumnsKey);
                else if (unknown.Count > 0) result.Error("These columns can't be copied: " + string.Join(", ", unknown), ColumnsKey);
                else result.Passed($"{chosen.Length} of {plan.Included.Count} copyable columns will be copied");
                if (plan.Excluded.Count > 0)
                    result.Info($"{plan.Excluded.Count} columns with values are never copied: " +
                                string.Join("; ", plan.Excluded.Take(8).Select(e => $"{e.Attribute.LogicalName} ({e.Reason})")) +
                                (plan.Excluded.Count > 8 ? "; …" : ""));
                result.Passed("The source record won't be changed");
                result.Warning("Plug-ins, flows and duplicate detection rules on Create run for the copy");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var table = RequireTable(c, record.TableLogicalName, ct);
                var columns = c.Inputs.GetList(ColumnsKey).ToList();
                var keepOwner = c.Inputs.GetText(OwnerKey) == OwnerSource;
                var read = keepOwner ? columns.Concat(new[] { "ownerid" }).ToList() : columns;
                var source = c.Services.Records.RetrieveValues(table, record.Id, read, ct);

                var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var col in columns)
                    if (source.Raw.TryGetValue(col, out var v) && v != null) values[col] = v;
                if (keepOwner && source.Raw.TryGetValue("ownerid", out var owner) && owner != null) values["ownerid"] = owner;
                var newName = c.Inputs.GetText(NewNameKey);
                var renamed = false;
                if (!string.IsNullOrEmpty(newName) && !string.IsNullOrEmpty(table.PrimaryNameAttribute) &&
                    c.Services.Metadata.GetAttributes(table.LogicalName, ct).Any(a => string.Equals(a.LogicalName, table.PrimaryNameAttribute, StringComparison.OrdinalIgnoreCase) && a.IsValidForCreate))
                {
                    values[table.PrimaryNameAttribute] = newName;
                    renamed = true;
                }

                var newId = c.Services.Records.Create(table.LogicalName, values, ct);
                var result = ActionResult.Succeeded($"Created a copy of {table.DisplayName} '{record.Name ?? record.Id.ToString()}'.");
                result.Step(StepStatus.Ok, $"Dataverse created the copy with {values.Count} columns");
                try
                {
                    var copy = c.Services.Records.RetrieveValues(table, newId, PrimaryColumns(table), ct);
                    result.Step(StepStatus.Ok, $"Read back the copy: {RecordName(table, copy) ?? newId.ToString()}");
                }
                catch (Exception ex)
                {
                    result.Step(StepStatus.Warning, "The copy was created but couldn't be read back: " + ex.Message);
                }
                result.Step(StepStatus.Info, "Related records, notes and activities weren't copied");
                if (renamed) result.Detail("Name of the copy", newName);
                else if (!string.IsNullOrEmpty(newName)) result.Step(StepStatus.Info, $"The name wasn't changed: {table.PrimaryNameAttribute} can't be set directly");
                result.Detail("New record ID", newId.ToString());
                var url = RecordUrl(c, table.LogicalName, newId);
                if (url != null) result.Detail("Open in browser", url);
                result.Detail("Owner", keepOwner ? "Same as the source" : "Connected user");
                foreach (var col in values.Keys.OrderBy(k => k)) result.Detail("Copied: " + col, source.Text(col));
                result.TechnicalDetails = $"Request: Create\r\nTable: {table.LogicalName}\r\nSource: {record.Id}\r\nNew id: {newId}\r\nColumns: {string.Join(", ", values.Keys)}";
                return result;
            }, ct);
        }

        private static string Short(string s) => string.IsNullOrEmpty(s) ? "(empty)" : s.Length > 60 ? s.Substring(0, 60) + "…" : s;
    }

    // =====================================================================================================
    // Set Record State
    // =====================================================================================================

    public sealed class SetRecordStateAction : RecordActionBase
    {
        public const string ActionId = "records.setstate";
        public const string StatusKey = "status";

        /// <summary>Tables whose status must change through a specific request (close, win/lose, qualify, fulfil…), not an Update.</summary>
        public static readonly HashSet<string> SpecialTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "opportunity", "incident", "quote", "salesorder", "invoice", "lead", "contract", "contractdetail",
            "appointment", "phonecall", "email", "task", "letter", "fax", "serviceappointment", "campaignresponse", "campaignactivity",
            "recurringappointmentmaster", "socialactivity", "knowledgearticle", "msdyn_workorder"
        };

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            TableInput(),
            RecordInput(),
            new InputField(StatusKey, "New status", InputKind.DynamicChoice)
            {
                DependsOn = new List<string> { TableKey },
                Help = "Only status reasons valid for this table are listed (state · status reason)."
            }
        };

        public override string Id => ActionId;
        public override string Name => "Set Record State";
        public override string Category => ActionCategories.Records;
        public override string Description => "Changes a record's status (for example deactivates or reactivates it), offering only valid status reasons.";
        public override IReadOnlyList<string> Keywords => new[] { "status", "deactivate", "activate", "reactivate", "inactive", "statecode", "statuscode" };
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Write on the table." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Tables that need a specific request (opportunity, case, quote, order, invoice, lead, activities…) are blocked.",
            "Status transition rules configured on the table are enforced by Dataverse."
        };
        public override string ApiApproach => "Update statecode and statuscode (SetStateRequest is deprecated), then read them back.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/special-update-operation-behavior";

        public override Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext c, CancellationToken ct)
        {
            if (!string.Equals(inputKey, StatusKey, StringComparison.OrdinalIgnoreCase)) return base.GetOptionsAsync(inputKey, c, ct);
            return Task.Run(() => (IReadOnlyList<InputOption>)c.Services.Metadata.GetStatusOptions(c.Inputs.GetText(TableKey), ct)
                .Select(o => new InputOption(o.Key, o.Label)).ToList(), ct);
        }

        public static bool TryParse(string key, out int state, out int status)
        {
            state = status = 0;
            var parts = (key ?? "").Split(':');
            return parts.Length == 2 && int.TryParse(parts[0], out state) && int.TryParse(parts[1], out status);
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var tableName = c.Inputs.GetText(TableKey);
                if (SpecialTables.Contains(tableName ?? ""))
                    return result.Error($"{tableName} records change status through a specific request (close, win, qualify…). This action doesn't support them.", TableKey);
                var table = CheckRecord(c, result, ct);
                if (table == null) return result;

                var options = c.Services.Metadata.GetStatusOptions(table.LogicalName, ct);
                if (options.Count == 0) return result.Error($"{table.DisplayName} has no status columns.", TableKey);
                var chosen = options.FirstOrDefault(o => o.Key == c.Inputs.GetText(StatusKey));
                if (chosen == null) return result.Error("Choose one of the listed statuses.", StatusKey);

                var record = c.Inputs.GetRecord(RecordKey);
                var current = c.Services.Records.RetrieveValues(table, record.Id, new[] { "statecode", "statuscode" }, ct);
                result.Info($"Current status: {current.Text("statecode")} · {current.Text("statuscode")}");
                if (current.Raw.TryGetValue("statuscode", out var raw) && StatusValue(raw) == chosen.Status)
                    result.Error($"The record already has status {chosen.Label}.", StatusKey);
                else
                    result.Passed($"{chosen.Label} is a valid status for {table.DisplayName}");
                return result;
            }, ct);
        }

        /// <summary>The status value from a raw column value (an option set value exposes Value; plain ints are accepted too).</summary>
        private static int? StatusValue(object raw)
        {
            if (raw is int i) return i;
            var p = raw?.GetType().GetProperty("Value");
            return p?.GetValue(raw) is int v ? v : (int?)null;
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var table = RequireTable(c, record.TableLogicalName, ct);
                if (!TryParse(c.Inputs.GetText(StatusKey), out var state, out var status)) throw new InvalidOperationException("Invalid status.");
                c.Services.Records.SetState(table.LogicalName, record.Id, state, status, ct);
                var after = c.Services.Records.RetrieveValues(table, record.Id, new[] { "statecode", "statuscode" }, ct);
                var label = c.Inputs.LabelOf(StatusKey) ?? $"{state}:{status}";
                var confirmed = after.Raw.TryGetValue("statuscode", out var raw) && StatusValue(raw) == status;
                var result = confirmed
                    ? ActionResult.Succeeded($"{record.Name ?? record.Id.ToString()} now has status {label}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the update, but reading the record back shows a different status.")
                    { SuggestedAction = "A plug-in or flow may have changed the status again. Check the record." };
                result.Step(StepStatus.Ok, "Dataverse accepted the update");
                result.Step(confirmed ? StepStatus.Ok : StepStatus.Warning, $"Read back: {after.Text("statecode")} · {after.Text("statuscode")}");
                result.Detail("Status", label);
                var url = RecordUrl(c, table.LogicalName, record.Id);
                if (url != null) result.Detail("Open in browser", url);
                result.TechnicalDetails = $"Request: Update\r\nTable: {table.LogicalName}\r\nId: {record.Id}\r\nstatecode: {state}\r\nstatuscode: {status}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Delete Record
    // =====================================================================================================

    public sealed class DeleteRecordAction : RecordActionBase
    {
        public const string ActionId = "records.delete";
        private static readonly IReadOnlyList<InputField> Fields = new[] { TableInput(), RecordInput() };

        public override string Id => ActionId;
        public override string Name => "Delete Record";
        public override string Category => ActionCategories.Records;
        public override string Description => "Permanently deletes one record after a confirmation that names the table, record and environment.";
        public override IReadOnlyList<string> Keywords => new[] { "remove", "erase", "delete" };
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override bool IsDestructive => true;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Delete on the table." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Cannot be undone by this tool. The recycle bin, if enabled in the environment, may allow restoring.",
            "Cascade rules may delete, reassign or unlink related records."
        };
        public override string ApiApproach => "SDK Delete, then Retrieve to confirm the record is gone.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/org-service/entity-operations-update-delete";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (CheckRecord(c, result, ct) == null) return result;
                result.Warning("This permanently deletes the record. Cascade rules may also delete or reassign related records.");
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs)
        {
            var r = inputs.GetRecord(RecordKey);
            return new[]
            {
                new KeyValuePair<string, string>("Action", "Delete permanently"),
                new KeyValuePair<string, string>("Table", r?.TableLogicalName ?? inputs.GetText(TableKey)),
                new KeyValuePair<string, string>("Record", r?.Name ?? "(no name)"),
                new KeyValuePair<string, string>("Record ID", r?.Id.ToString() ?? "")
            };
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var table = RequireTable(c, record.TableLogicalName, ct);
                c.Services.Records.Delete(table.LogicalName, record.Id, ct);
                var result = ActionResult.Succeeded($"Deleted {table.DisplayName} '{record.Name ?? record.Id.ToString()}'.");
                result.Step(StepStatus.Ok, "Dataverse deleted the record");
                try
                {
                    c.Services.Records.RetrieveValues(table, record.Id, new[] { table.PrimaryIdAttribute }, ct);
                    result = new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the delete, but the record can still be read.")
                    { SuggestedAction = "Check the record in Dataverse." };
                    result.Step(StepStatus.Warning, "The record can still be read");
                }
                catch (DataverseOperationException)
                {
                    result.Step(StepStatus.Ok, "Confirmed: the record no longer exists");
                }
                result.Detail("Table", table.LogicalName);
                result.Detail("Record", record.Name ?? "");
                result.Detail("Record ID", record.Id.ToString());
                result.TechnicalDetails = $"Request: Delete\r\nTable: {table.LogicalName}\r\nId: {record.Id}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Recalculate Rollup Field
    // =====================================================================================================

    public sealed class RecalculateRollupAction : RecordActionBase
    {
        public const string ActionId = "calculations.rollup";
        public const string ColumnKey = "column";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            TableInput(),
            RecordInput(),
            new InputField(ColumnKey, "Rollup column", InputKind.DynamicChoice)
            {
                DependsOn = new List<string> { TableKey },
                Help = "Only rollup columns of the table are listed."
            }
        };

        public override string Id => ActionId;
        public override string Name => "Recalculate Rollup Field";
        public override string Category => ActionCategories.Calculations;
        public override string Description => "Recalculates one rollup column on one record now instead of waiting for the scheduled job.";
        public override IReadOnlyList<string> Keywords => new[] { "rollup", "calculate", "refresh", "aggregate", "recalculate" };
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Write on the table." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Only rollup columns (SourceType 2) can be recalculated.",
            "The value reflects the related records you and the system job can see at that moment."
        };
        public override string ApiApproach => "CalculateRollupFieldRequest (Target, FieldName).";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override RetryPolicy RetryPolicy => RetryPolicy.Safe; // recalculating again gives the same result
        public override string DocumentationUri => "https://learn.microsoft.com/dotnet/api/microsoft.crm.sdk.messages.calculaterollupfieldrequest";

        public override Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext c, CancellationToken ct)
        {
            if (!string.Equals(inputKey, ColumnKey, StringComparison.OrdinalIgnoreCase)) return base.GetOptionsAsync(inputKey, c, ct);
            return Task.Run(() => (IReadOnlyList<InputOption>)RollupColumns(c.Services.Metadata.GetAttributes(c.Inputs.GetText(TableKey), ct))
                .OrderBy(a => a.DisplayName)
                .Select(a => new InputOption(a.LogicalName, a.Label)).ToList(), ct);
        }

        /// <summary>Rollup columns that can be recalculated: not companions such as the base-currency copy of a rollup money column.</summary>
        public static IEnumerable<AttributeInfo> RollupColumns(IReadOnlyList<AttributeInfo> all) =>
            all.Where(a => a.IsRollup && string.IsNullOrEmpty(a.AttributeOf) && ClonePlanner.DerivedFrom(a, all) == null);

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var table = CheckRecord(c, result, ct);
                if (table == null) return result;
                var attributes = c.Services.Metadata.GetAttributes(table.LogicalName, ct);
                var column = RollupColumns(attributes)
                    .FirstOrDefault(a => string.Equals(a.LogicalName, c.Inputs.GetText(ColumnKey), StringComparison.OrdinalIgnoreCase));
                if (column == null) return result.Error($"'{c.Inputs.GetText(ColumnKey)}' isn't a rollup column of {table.DisplayName} that can be recalculated.", ColumnKey);
                var read = new List<string> { column.LogicalName };
                if (attributes.Any(a => string.Equals(a.LogicalName, column.LogicalName + "_date", StringComparison.OrdinalIgnoreCase))) read.Add(column.LogicalName + "_date");
                var current = c.Services.Records.RetrieveValues(table, c.Inputs.GetRecord(RecordKey).Id, read, ct);
                result.Passed($"{column.Label} is a rollup column");
                result.Info($"Current value: {Show(current.Text(column.LogicalName))}" +
                            (string.IsNullOrEmpty(current.Text(column.LogicalName + "_date")) ? "" : $", last calculated {current.Text(column.LogicalName + "_date")}"));
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var table = RequireTable(c, record.TableLogicalName, ct);
                var column = c.Inputs.GetText(ColumnKey);
                var before = c.Services.Records.RetrieveValues(table, record.Id, new[] { column }, ct).Text(column);
                var value = c.Services.Records.CalculateRollup(record, column, ct);
                var result = ActionResult.Succeeded($"Recalculated {column} on '{record.Name ?? record.Id.ToString()}': {Show(value)}.");
                result.Step(StepStatus.Ok, "Dataverse recalculated the rollup column");
                result.Detail("Column", column);
                result.Detail("Before", Show(before));
                result.Detail("After", Show(value));
                result.TechnicalDetails = $"Request: CalculateRollupField\r\nTable: {table.LogicalName}\r\nId: {record.Id}\r\nFieldName: {column}";
                return result;
            }, ct);
        }

        private static string Show(string v) => string.IsNullOrEmpty(v) ? "(empty)" : v;
    }
}
