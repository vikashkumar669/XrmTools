using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Actions
{
    // Read-only "insight" utilities: nothing in Dataverse changes, so they need no confirmation.

    // =====================================================================================================
    // Audit History
    // =====================================================================================================

    public sealed class AuditHistoryAction : RecordActionBase
    {
        public const string ActionId = "utilities.audit";
        public const int MaxEntries = 50;
        private static readonly IReadOnlyList<InputField> Fields = new[] { TableInput(), RecordInput() };

        public override string Id => ActionId;
        public override string Name => "View Audit History";
        public override string Description => $"Shows who changed a record and when (the latest {MaxEntries} audit entries). Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "audit", "history", "who changed", "changes", "log", "trail" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "View Audit History privilege.", "Auditing turned on for the environment and the table." };
        public override IReadOnlyList<string> Limitations => new[] { $"The latest {MaxEntries} entries only.", "Changed values are shown as Dataverse stores them; deleted audit logs can't be shown." };
        public override string ApiApproach => "RetrieveMultiple on the audit table, filtered by the record.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/auditing/retrieve-audit-data";

        public static string BuildFetch(Guid id) =>
            $"<fetch top='{MaxEntries}'><entity name='audit'><attribute name='createdon'/><attribute name='action'/><attribute name='operation'/>" +
            "<attribute name='userid'/><attribute name='changedata'/>" +
            $"<filter><condition attribute='objectid' operator='eq' value='{id}'/></filter><order attribute='createdon' descending='true'/></entity></fetch>";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var result = new ValidationResult();
            if (CheckRecord(c, result, ct) == null) return result;
            return result.Passed("Read-only: nothing in Dataverse will change");
        }, ct);

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var record = c.Inputs.GetRecord(RecordKey);
            var rows = c.Services.Records.Query(BuildFetch(record.Id), ct);
            var result = ActionResult.Succeeded(rows.Count == 0
                ? $"'{Short(record)}' has no audit entries."
                : $"'{Short(record)}' has {rows.Count}{(rows.Count >= MaxEntries ? "+" : "")} audit entr{(rows.Count == 1 ? "y" : "ies")}, newest first.");
            result.Step(StepStatus.Ok, "Dataverse returned the audit log");
            if (rows.Count == 0) result.Step(StepStatus.Info, "Auditing may be off for the environment or this table, or the log was deleted");
            foreach (var row in rows)
            {
                var change = row.Text("changedata");
                if (change.Length > 300) change = change.Substring(0, 300) + "…";
                result.Detail($"{row.Text("createdon")} · {row.Text("action")}", $"{row.Text("userid")}{(string.IsNullOrEmpty(change) ? "" : " · " + change)}");
            }
            result.TechnicalDetails = "Request: RetrieveMultiple (audit)\r\n" + BuildFetch(record.Id);
            return result;
        }, ct);
    }

    // =====================================================================================================
    // Check User Access
    // =====================================================================================================

    public sealed class CheckAccessAction : PrincipalActionBase
    {
        public const string ActionId = "security.checkaccess";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            TableInput(), RecordInput(),
            new InputField(PrincipalTypeKey, "Check access of", InputKind.Choice) { Options = PrincipalTypeInput().Options, DefaultValue = "systemuser" },
            PrincipalInput()
        };

        public override string Id => ActionId;
        public override string Name => "Check User Access";
        public override string Description => "Shows what a user or team can do with a record (read, write, delete, share…) from all sources: roles, ownership, teams and shares. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "access", "permission", "can user", "why can't", "privilege", "effective access" };
        public override string Category => ActionCategories.Security;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on the record." };
        public override IReadOnlyList<string> Limitations => new[] { "Shows the combined result, not which role or share grants each right.", "Column-level security isn't included." };
        public override string ApiApproach => "RetrievePrincipalAccessRequest.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/dotnet/api/microsoft.crm.sdk.messages.retrieveprincipalaccessrequest";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var result = new ValidationResult();
            if (!RequireSecurity(c, result)) return result;
            var table = CheckRecord(c, result, ct);
            if (table == null) return result;
            if (!table.IsUserOrTeamOwned) result.Info("This table is organization-owned: access comes from security roles only");
            return result.Passed("Read-only: nothing in Dataverse will change");
        }, ct);

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var record = c.Inputs.GetRecord(RecordKey);
            var principal = c.Inputs.GetRecord(PrincipalKey);
            var rights = c.Services.Security.GetEffectiveAccess(record, principal, ct);
            var result = ActionResult.Succeeded($"{Short(principal)} has {AccessRightsText.Describe(rights)} on '{Short(record)}'.");
            result.Step(StepStatus.Ok, "Dataverse calculated the effective access");
            foreach (var r in new[] { AccessRights.Read, AccessRights.Write, AccessRights.Append, AccessRights.AppendTo, AccessRights.Delete, AccessRights.Share, AccessRights.Assign })
                result.Detail(r == AccessRights.AppendTo ? "Append To" : r.ToString(), (rights & r) == r ? "✓ Yes" : "✕ No");
            if ((rights & AccessRights.Read) == 0) result.Step(StepStatus.Warning, "No read access: the record is invisible to them");
            result.TechnicalDetails = $"Request: RetrievePrincipalAccess\r\nTarget: {record.TableLogicalName} {record.Id}\r\nPrincipal: {principal.TableLogicalName} {principal.Id}\r\nAccessMask: {(int)rights}";
            return result;
        }, ct);

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Record", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Access of", inputs.GetRecord(PrincipalKey)?.Display ?? "")
        };
    }

    // =====================================================================================================
    // Count Records
    // =====================================================================================================

    public sealed class CountRecordsAction : RecordActionBase
    {
        public const string ActionId = "utilities.count";
        public const int AggregateLimit = 50000;
        private static readonly IReadOnlyList<InputField> Fields = new[] { TableInput("The table to count.") };

        public override string Id => ActionId;
        public override string Name => "Count Records";
        public override string Description => "Counts the records in a table, split by status. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "count", "how many", "total", "rows", "size", "statistics" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on the table." };
        public override IReadOnlyList<string> Limitations => new[] { $"Counts only records you can see.", $"Dataverse stops aggregate counts at {AggregateLimit:N0} records." };
        public override string ApiApproach => "FetchXML aggregate count, grouped by statecode.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/fetchxml/aggregate-data";

        public static string BuildFetch(TableInfo t, bool byState) =>
            $"<fetch aggregate='true'><entity name='{Fetch.Escape(t.LogicalName)}'><attribute name='{Fetch.Escape(t.PrimaryIdAttribute)}' alias='total' aggregate='count'/>" +
            (byState ? "<attribute name='statecode' alias='state' groupby='true'/>" : "") + "</entity></fetch>";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var result = new ValidationResult();
            var t = Table(c, TableKey, ct);
            if (t == null) return result.Error($"Table '{c.Inputs.GetText(TableKey)}' wasn't found in this environment.", TableKey);
            result.Passed($"Table found: {t.Label}");
            return result.Passed("Read-only: nothing in Dataverse will change");
        }, ct);

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var t = RequireTable(c, c.Inputs.GetText(TableKey), ct);
            var byState = c.Services.Metadata.GetAttributes(t.LogicalName, ct).Any(a => a.LogicalName == "statecode");
            IReadOnlyList<QueryRow> rows;
            try { rows = c.Services.Records.Query(BuildFetch(t, byState), ct); }
            catch (DataverseOperationException ex) when (IsLimit(ex))
            {
                var big = ActionResult.Succeeded($"{t.DisplayName} has more than {AggregateLimit:N0} records.");
                big.Step(StepStatus.Info, $"Dataverse doesn't count past {AggregateLimit:N0} in one query");
                big.Detail("Records", $"> {AggregateLimit:N0}");
                return big;
            }
            long Count(QueryRow r) => Convert.ToInt64(r.Value("total") ?? 0);
            var total = rows.Sum(Count);
            var result = ActionResult.Succeeded($"{t.DisplayName} has {total:N0} record(s) you can see.");
            result.Step(StepStatus.Ok, "Dataverse counted the records");
            result.Detail("Total", total.ToString("N0"));
            if (byState) foreach (var r in rows) result.Detail("Status: " + (string.IsNullOrEmpty(r.Text("state")) ? "(none)" : r.Text("state")), Count(r).ToString("N0"));
            result.TechnicalDetails = "Request: RetrieveMultiple (aggregate)\r\n" + BuildFetch(t, byState);
            return result;
        }, ct);

        private static bool IsLimit(DataverseOperationException ex) =>
            ex.Message.IndexOf("AggregateQueryRecordLimit", StringComparison.OrdinalIgnoreCase) >= 0 ||
            string.Equals(ex.ErrorCode, "0x8004E023", StringComparison.OrdinalIgnoreCase);

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Table", inputs.GetText(TableKey) ?? "")
        };
    }

    // =====================================================================================================
    // Compare Two Records
    // =====================================================================================================

    public sealed class CompareRecordsAction : RecordActionBase
    {
        public const string ActionId = "utilities.compare";
        public const string SecondKey = "record2";

        /// <summary>System columns that always differ between records and say nothing about their content.</summary>
        private static readonly HashSet<string> Ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "createdon", "modifiedon", "createdby", "modifiedby", "createdonbehalfby", "modifiedonbehalfby", "versionnumber",
            "overriddencreatedon", "importsequencenumber", "timezoneruleversionnumber", "utcconversiontimezonecode"
        };

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            TableInput(),
            new InputField(RecordKey, "First record", InputKind.Record) { TableInputKey = TableKey, Help = "Find the record by its name, or paste its ID." },
            new InputField(SecondKey, "Second record", InputKind.Record) { TableInputKey = TableKey, Help = "The record to compare it with." }
        };

        public override string Id => ActionId;
        public override string Name => "Compare Two Records";
        public override string Description => "Lists the columns whose values differ between two records of the same table, e.g. to check a clone or find a duplicate. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "compare", "diff", "difference", "duplicate", "side by side", "clone check" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on both records." };
        public override IReadOnlyList<string> Limitations => new[] { "Created/modified dates, users and version numbers are left out.", "Columns you can't read are compared as empty." };
        public override string ApiApproach => "Retrieve both records (all columns) and compare their formatted values locally.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        /// <summary>Columns whose display values differ, ignoring keys and system columns.</summary>
        public static IReadOnlyList<string> Differences(RecordValues a, RecordValues b, string primaryId)
        {
            return a.Display.Keys.Union(b.Display.Keys, StringComparer.OrdinalIgnoreCase)
                .Where(k => !Ignored.Contains(k) && !string.Equals(k, primaryId, StringComparison.OrdinalIgnoreCase))
                .Where(k => !string.Equals(a.Text(k), b.Text(k), StringComparison.Ordinal))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var result = new ValidationResult();
            if (CheckRecord(c, result, ct) == null) return result;
            if (CheckRecord(c, result, ct, TableKey, SecondKey) == null) return result;
            if (c.Inputs.GetRecord(RecordKey).Id == c.Inputs.GetRecord(SecondKey).Id) return result.Error("Choose two different records.", SecondKey);
            return result.Passed("Read-only: nothing in Dataverse will change");
        }, ct);

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var t = RequireTable(c, c.Inputs.GetText(TableKey), ct);
            var first = c.Inputs.GetRecord(RecordKey);
            var second = c.Inputs.GetRecord(SecondKey);
            var a = c.Services.Records.RetrieveValues(t, first.Id, null, ct);
            var b = c.Services.Records.RetrieveValues(t, second.Id, null, ct);
            var labels = c.Services.Metadata.GetAttributes(t.LogicalName, ct).ToDictionary(x => x.LogicalName, x => x.DisplayName, StringComparer.OrdinalIgnoreCase);
            var diffs = Differences(a, b, t.PrimaryIdAttribute);
            var result = ActionResult.Succeeded(diffs.Count == 0
                ? $"'{Short(first)}' and '{Short(second)}' have the same values."
                : $"{diffs.Count} column(s) differ between '{Short(first)}' and '{Short(second)}'.");
            result.Step(StepStatus.Ok, "Dataverse returned both records");
            foreach (var k in diffs)
            {
                string Show(string v) => string.IsNullOrEmpty(v) ? "(empty)" : v.Length > 120 ? v.Substring(0, 120) + "…" : v;
                result.Detail(labels.TryGetValue(k, out var l) && l != k ? $"{l} ({k})" : k, $"{Show(a.Text(k))}   ≠   {Show(b.Text(k))}");
            }
            result.TechnicalDetails = $"Request: Retrieve ×2 (all columns)\r\nTable: {t.LogicalName}\r\nFirst: {first.Id}\r\nSecond: {second.Id}";
            return result;
        }, ct);

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Table", inputs.GetText(TableKey) ?? ""),
            new KeyValuePair<string, string>("First record", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Second record", inputs.GetRecord(SecondKey)?.Display ?? "")
        };
    }

    // =====================================================================================================
    // Table Details
    // =====================================================================================================

    public sealed class TableDetailsAction : RecordActionBase
    {
        public const string ActionId = "utilities.tableinfo";
        private static readonly IReadOnlyList<InputField> Fields = new[] { TableInput("The table to describe.") };

        public override string Id => ActionId;
        public override string Name => "Table Details";
        public override string Description => "Summarises a table's metadata: names, key columns, ownership, column types, relationships and status reasons. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "metadata", "table", "entity", "columns", "schema", "fields", "relationships" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "None beyond a connection." };
        public override IReadOnlyList<string> Limitations => new[] { "A summary only; use Metadata Browser for every property." };
        public override string ApiApproach => "RetrieveEntityRequest (table, columns and relationships).";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/entity-metadata";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var result = new ValidationResult();
            var t = Table(c, TableKey, ct);
            if (t == null) return result.Error($"Table '{c.Inputs.GetText(TableKey)}' wasn't found in this environment.", TableKey);
            result.Passed($"Table found: {t.Label}");
            return result.Passed("Read-only: nothing in Dataverse will change");
        }, ct);

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var t = RequireTable(c, c.Inputs.GetText(TableKey), ct);
            var columns = c.Services.Metadata.GetAttributes(t.LogicalName, ct).Where(a => string.IsNullOrEmpty(a.AttributeOf)).ToList();
            var relationships = c.Services.Metadata.GetRelationships(t.LogicalName, ct);
            var statuses = c.Services.Metadata.GetStatusOptions(t.LogicalName, ct);
            var result = ActionResult.Succeeded($"{t.DisplayName} has {columns.Count} columns and {relationships.Count} relationships.");
            result.Step(StepStatus.Ok, "Dataverse returned the table's metadata");
            result.Detail("Display name", t.DisplayName);
            result.Detail("Logical name", t.LogicalName);
            result.Detail("Primary key", t.PrimaryIdAttribute ?? "");
            result.Detail("Primary name column", t.PrimaryNameAttribute ?? "(none)");
            result.Detail("Ownership", t.OwnershipType ?? "");
            result.Detail("Columns", columns.Count.ToString());
            result.Detail("Calculated / rollup columns", $"{columns.Count(a => a.IsCalculated)} / {columns.Count(a => a.IsRollup)}");
            result.Detail("Custom columns", columns.Count(a => a.LogicalName.Contains("_") && !a.LogicalName.StartsWith("_")).ToString());
            foreach (var g in columns.GroupBy(a => string.IsNullOrEmpty(a.TypeName) || a.Type != "Virtual" ? a.Type : a.TypeName.Replace("Type", "")).OrderByDescending(g => g.Count()))
                result.Detail("Column type: " + g.Key, g.Count().ToString());
            result.Detail("Relationships (one-to-many / many-to-one / many-to-many)",
                $"{relationships.Count(r => r.Kind == RelationshipKind.OneToMany && string.Equals(r.ReferencedTable, t.LogicalName, StringComparison.OrdinalIgnoreCase))} / " +
                $"{relationships.Count(r => r.Kind == RelationshipKind.OneToMany && string.Equals(r.ReferencingTable, t.LogicalName, StringComparison.OrdinalIgnoreCase))} / " +
                $"{relationships.Count(r => r.Kind == RelationshipKind.ManyToMany)}");
            result.Detail("Status reasons", statuses.Count == 0 ? "(none)" : string.Join(", ", statuses.Select(s => s.Label)));
            result.TechnicalDetails = $"Request: RetrieveEntity\r\nTable: {t.LogicalName}";
            return result;
        }, ct);

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Table", inputs.GetText(TableKey) ?? "")
        };
    }

    // =====================================================================================================
    // Environment Details
    // =====================================================================================================

    public sealed class EnvironmentDetailsAction : ActionBase
    {
        public const string ActionId = "utilities.environment";

        public const string OrganizationFetch =
            "<fetch top='1'><entity name='organization'><attribute name='name'/><attribute name='basecurrencyid'/><attribute name='languagecode'/>" +
            "<attribute name='isauditenabled'/><attribute name='maxuploadfilesize'/><attribute name='plugintracelogsetting'/><attribute name='createdon'/></entity></fetch>";

        public const string UsersFetch =
            "<fetch aggregate='true'><entity name='systemuser'><attribute name='systemuserid' alias='n' aggregate='count'/>" +
            "<filter><condition attribute='isdisabled' operator='eq' value='0'/><condition attribute='accessmode' operator='eq' value='0'/></filter></entity></fetch>";

        public const string BusinessUnitsFetch =
            "<fetch aggregate='true'><entity name='businessunit'><attribute name='businessunitid' alias='n' aggregate='count'/></entity></fetch>";

        public override string Id => ActionId;
        public override string Name => "Environment Details";
        public override string Description => "Shows the connected environment's organisation settings: base currency, language, auditing, upload size, plug-in tracing and how many users and business units it has. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "environment", "organization", "org", "settings", "version", "currency", "audit enabled", "tracing" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on organization, users and business units." };
        public override IReadOnlyList<string> Limitations => new[] { "A summary; the Power Platform admin center has the full settings." };
        public override string ApiApproach => "RetrieveMultiple on organization, plus aggregate counts of active users and business units.";
        public override IReadOnlyList<InputField> Inputs => new InputField[0];
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/organization";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct) =>
            Task.FromResult(new ValidationResult().Passed("Read-only: nothing in Dataverse will change"));

        public static string TraceSetting(int? value) => value == 0 ? "Off" : value == 1 ? "Exceptions" : value == 2 ? "All" : "";

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var org = c.Services.Records.Query(OrganizationFetch, ct).FirstOrDefault();
            string Count(string fetch)
            {
                try { return Convert.ToInt64(c.Services.Records.Query(fetch, ct).FirstOrDefault()?.Value("n") ?? 0).ToString("N0"); }
                catch (DataverseOperationException) { return "(not available)"; }
            }
            var result = ActionResult.Succeeded($"Connected to {org?.Text("name") ?? c.Environment?.Label}.");
            result.Step(StepStatus.Ok, "Dataverse returned the organisation settings");
            result.Detail("Organisation", org?.Text("name") ?? "");
            result.Detail("Connection", c.Environment?.Label ?? "");
            result.Detail("URL", c.Environment?.Url ?? "");
            result.Detail("Marked as production in this tool", c.Environment?.IsProduction == true ? "Yes" : "No");
            if (org != null)
            {
                result.Detail("Base currency", QueueQueries.NameOf(org, "basecurrencyid"));
                result.Detail("Base language (LCID)", org.Text("languagecode"));
                result.Detail("Auditing", org.Bool("isauditenabled") ? "On" : "Off");
                var upload = org.Int("maxuploadfilesize");
                result.Detail("Max upload file size", upload.HasValue ? $"{upload.Value / 1024 / 1024} MB" : "");
                result.Detail("Plug-in trace log", TraceSetting(org.Int("plugintracelogsetting")));
                result.Detail("Created on", org.Text("createdon"));
            }
            result.Detail("Active licensed users", Count(UsersFetch));
            result.Detail("Business units", Count(BusinessUnitsFetch));
            result.TechnicalDetails = "Request: RetrieveMultiple (organization) + aggregate counts\r\n" + OrganizationFetch;
            return result;
        }, ct);

        public override string DescribeTarget(ActionInputs inputs) => "Connected environment";
    }

    // =====================================================================================================
    // Record as JSON
    // =====================================================================================================

    public sealed class RecordJsonAction : RecordActionBase
    {
        public const string ActionId = "utilities.json";
        private static readonly IReadOnlyList<InputField> Fields = new[] { TableInput(), RecordInput() };

        public override string Id => ActionId;
        public override string Name => "Copy Record as JSON";
        public override string Description => "Shows every column of a record as JSON, ready to copy into a test, a bug report or a script. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "json", "export", "copy", "values", "dump", "payload" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on the record." };
        public override IReadOnlyList<string> Limitations => new[] { "Values are the formatted text you see in the app (labels, names), not raw IDs.", "Empty columns are left out." };
        public override string ApiApproach => "Retrieve (all columns); JSON is built locally.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public static string ToJson(RecordValues values)
        {
            var sb = new StringBuilder("{\r\n");
            sb.Append($"  \"@table\": {Quote(values.Record.TableLogicalName)},\r\n  \"@id\": {Quote(values.Record.Id.ToString())}");
            foreach (var kv in values.Display.Where(kv => !string.IsNullOrEmpty(kv.Value)).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                sb.Append($",\r\n  {Quote(kv.Key)}: {Quote(kv.Value)}");
            return sb.Append("\r\n}").ToString();
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var ch in s ?? "")
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append($"\\u{(int)ch:x4}");
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var result = new ValidationResult();
            if (CheckRecord(c, result, ct) == null) return result;
            return result.Passed("Read-only: nothing in Dataverse will change");
        }, ct);

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct) => Task.Run(() =>
        {
            var t = RequireTable(c, c.Inputs.GetText(TableKey), ct);
            var record = c.Inputs.GetRecord(RecordKey);
            var values = c.Services.Records.RetrieveValues(t, record.Id, null, ct);
            var json = ToJson(values);
            var result = ActionResult.Succeeded($"'{Short(record)}' as JSON ({values.Display.Count(kv => !string.IsNullOrEmpty(kv.Value))} columns). Open Technical details to copy it.");
            result.Step(StepStatus.Ok, "Dataverse returned the record");
            result.Step(StepStatus.Info, "The JSON is in the Technical details tab: click in it, press Ctrl+A then Ctrl+C");
            result.Detail("Table", t.LogicalName);
            result.Detail("Record ID", record.Id.ToString());
            result.TechnicalDetails = json;
            return result;
        }, ct);
    }
}
