using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Actions
{
    // =====================================================================================================
    // Get Record Link
    // =====================================================================================================

    public sealed class RecordLinkAction : RecordActionBase
    {
        public const string ActionId = "utilities.link";
        private static readonly IReadOnlyList<InputField> Fields = new[] { TableInput(), RecordInput() };

        public override string Id => ActionId;
        public override string Name => "Get Record Link";
        public override string Description => "Builds links to open a record in the browser or the mobile app, ready to copy. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "link", "url", "deep link", "mobile", "share link", "navigation" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on the record." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "The browser link opens the record in the environment's default app.",
            "The mobile link targets the Dynamics 365 mobile app; Power Apps mobile needs the app's own ID."
        };
        public override string ApiApproach => "Retrieve to confirm the record exists; the links are built locally.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/model-driven-apps/open-forms-views-dialogs-reports-url";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (CheckRecord(c, result, ct) == null) return result;
                if (string.IsNullOrWhiteSpace(c.Environment?.Url)) result.Warning("The environment URL is unknown, so only the mobile link can be built");
                result.Passed("Read-only: nothing in Dataverse will change");
                return result;
            }, ct);
        }

        public static string MobileLink(string table, Guid id) => $"ms-dynamicsxrm://?pagetype=entity&etn={Uri.EscapeDataString(table)}&id={id}";

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            var record = c.Inputs.GetRecord(RecordKey);
            var web = RecordUrl(c, record.TableLogicalName, record.Id);
            var result = ActionResult.Succeeded($"Links for '{Short(record)}' are ready to copy.");
            result.Step(StepStatus.Ok, "The record exists");
            if (web != null) result.Detail("Browser", web);
            result.Detail("Mobile app", MobileLink(record.TableLogicalName, record.Id));
            result.Detail("Table", record.TableLogicalName);
            result.Detail("Record ID", record.Id.ToString());
            result.Step(StepStatus.Info, "Select a row in Details and press Ctrl+C to copy it");
            result.TechnicalDetails = $"Links built locally\r\nTable: {record.TableLogicalName}\r\nId: {record.Id}";
            return Task.FromResult(result);
        }
    }

    // =====================================================================================================
    // Who Am I (user settings and the desktop equivalent of "initiating user")
    // =====================================================================================================

    public sealed class WhoAmIAction : ActionBase
    {
        public const string ActionId = "utilities.whoami";

        public override string Id => ActionId;
        public override string Name => "Who Am I";
        public override string Description => "Shows the user you're connected as, their business unit and their personal settings. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "who am i", "current user", "initiating user", "user settings", "time zone", "language", "business unit" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "None beyond signing in." };
        public override IReadOnlyList<string> Limitations => new[] { "This is the connected user; a desktop tool has no workflow \"initiating user\"." };
        public override string ApiApproach => "WhoAmIRequest, then Retrieve the user and query usersettings.";
        public override IReadOnlyList<InputField> Inputs => new InputField[0];
        public override string DocumentationUri => "https://learn.microsoft.com/dotnet/api/microsoft.crm.sdk.messages.whoamirequest";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            var result = new ValidationResult();
            if (c.Services.Security == null) return Task.FromResult(result.Error("Security services aren't available for this connection."));
            return Task.FromResult(result.Passed("Read-only: nothing in Dataverse will change"));
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var id = c.Services.Security.GetCurrentUserId(ct);
                var user = c.Services.Records.Query("<fetch><entity name='systemuser'><attribute name='fullname'/><attribute name='domainname'/><attribute name='internalemailaddress'/>" +
                                                    "<attribute name='businessunitid'/><attribute name='accessmode'/>" +
                                                    $"<filter><condition attribute='systemuserid' operator='eq' value='{id}'/></filter></entity></fetch>", ct).FirstOrDefault();
                var settings = c.Services.Records.Query("<fetch><entity name='usersettings'><attribute name='timezonecode'/><attribute name='uilanguageid'/><attribute name='localeid'/>" +
                                                        "<attribute name='dateformatstring'/><attribute name='timeformatstring'/><attribute name='currencysymbol'/><attribute name='paginglimit'/>" +
                                                        $"<filter><condition attribute='systemuserid' operator='eq' value='{id}'/></filter></entity></fetch>", ct).FirstOrDefault();
                var result = ActionResult.Succeeded($"You're connected as {user?.Text("fullname") ?? id.ToString()}.");
                result.Step(StepStatus.Ok, "Dataverse identified the connected user");
                result.Detail("User", user?.Text("fullname") ?? "");
                result.Detail("User ID", id.ToString());
                result.Detail("Sign-in name", user?.Text("domainname") ?? "");
                result.Detail("Email", user?.Text("internalemailaddress") ?? "");
                result.Detail("Business unit", user?.Text("businessunitid") ?? "");
                result.Detail("Access mode", user?.Text("accessmode") ?? "");
                result.Detail("Environment", c.Environment?.Label ?? "");
                if (settings != null)
                {
                    result.Detail("Time zone code", settings.Text("timezonecode"));
                    result.Detail("UI language (LCID)", settings.Text("uilanguageid"));
                    result.Detail("Locale (LCID)", settings.Text("localeid"));
                    result.Detail("Date format", settings.Text("dateformatstring"));
                    result.Detail("Time format", settings.Text("timeformatstring"));
                    result.Detail("Currency symbol", settings.Text("currencysymbol"));
                    result.Detail("Records per page", settings.Text("paginglimit"));
                }
                else result.Step(StepStatus.Info, "Your user settings couldn't be read");
                result.TechnicalDetails = $"Request: WhoAmI\r\nUserId: {id}";
                return result;
            }, ct);
        }

        public override string DescribeTarget(ActionInputs inputs) => "Connected user";
    }

    // =====================================================================================================
    // Run FetchXML Query
    // =====================================================================================================

    public sealed class FetchXmlQueryAction : ActionBase
    {
        public const string ActionId = "utilities.fetchxml";
        public const string FetchKey = "fetch";
        public const int MaxRows = 50;

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(FetchKey, "FetchXML", InputKind.Text)
            {
                Multiline = true,
                Help = $"Paste a FetchXML query. At most {MaxRows} rows are returned; aggregate queries are allowed."
            }
        };

        public override string Id => ActionId;
        public override string Name => "Run FetchXML Query";
        public override string Description => $"Runs a read-only FetchXML query and shows up to {MaxRows} rows. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "query", "fetchxml", "fetch", "values", "find", "count", "aggregate" };
        public override string Category => ActionCategories.Utilities;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on the queried tables." };
        public override IReadOnlyList<string> Limitations => new[] { $"At most {MaxRows} rows; use FetchXML Builder for larger or paged queries.", "Returns only rows and columns you're allowed to see." };
        public override string ApiApproach => "RetrieveMultiple with FetchExpression.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/fetchxml/overview";

        /// <summary>Parses the query and caps it at <see cref="MaxRows"/> rows. Returns null and an error message when invalid.</summary>
        public static string Normalize(string fetchXml, out string table, out string error)
        {
            table = null;
            error = null;
            XDocument doc;
            try { doc = XDocument.Parse(fetchXml ?? ""); }
            catch (Exception ex)
            {
                error = "This isn't valid XML: " + ex.Message;
                return null;
            }
            var fetch = doc.Root;
            if (fetch == null || fetch.Name.LocalName != "fetch") { error = "The query must start with <fetch>."; return null; }
            table = fetch.Element("entity")?.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(table)) { error = "The query needs an <entity name='…'> element."; return null; }
            var aggregate = string.Equals(fetch.Attribute("aggregate")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            if (!aggregate)
            {
                var top = fetch.Attribute("top");
                var count = fetch.Attribute("count");
                if (top != null && (!int.TryParse(top.Value, out var t) || t > MaxRows)) top.Value = MaxRows.ToString();
                if (count != null && (!int.TryParse(count.Value, out var n) || n > MaxRows)) count.Value = MaxRows.ToString();
                if (top == null && count == null) fetch.SetAttributeValue("top", MaxRows);
            }
            return doc.ToString(SaveOptions.DisableFormatting);
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var normalized = Normalize(c.Inputs.GetText(FetchKey), out var table, out var error);
                if (normalized == null) return result.Error(error, FetchKey);
                if (c.Services.Metadata.GetTable(table, ct) == null) return result.Error($"Table '{table}' wasn't found in this environment.", FetchKey);
                result.Passed($"Valid FetchXML on {table}");
                result.Passed("Read-only: nothing in Dataverse will change");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var normalized = Normalize(c.Inputs.GetText(FetchKey), out var table, out var error) ?? throw new InvalidOperationException(error);
                var rows = c.Services.Records.Query(normalized, ct);
                var result = ActionResult.Succeeded($"The query on {table} returned {rows.Count} row(s)" + (rows.Count >= MaxRows ? $" (capped at {MaxRows})." : "."));
                result.Step(StepStatus.Ok, "Dataverse ran the query");
                var i = 0;
                foreach (var row in rows)
                {
                    i++;
                    var cells = row.Display.Where(kv => !string.IsNullOrEmpty(kv.Value)).Select(kv => $"{kv.Key} = {kv.Value}");
                    result.Detail($"Row {i}", string.Join("; ", cells));
                }
                result.TechnicalDetails = "Request: RetrieveMultiple (FetchExpression)\r\n" + normalized;
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs)
        {
            Normalize(inputs.GetText(FetchKey), out var table, out _);
            return new[]
            {
                new KeyValuePair<string, string>("Action", Name),
                new KeyValuePair<string, string>("Table", table ?? ""),
                new KeyValuePair<string, string>("Rows", $"Up to {MaxRows}")
            };
        }

        public override string DescribeTarget(ActionInputs inputs)
        {
            Normalize(inputs?.GetText(FetchKey), out var table, out _);
            return "FetchXML on " + (table ?? "?");
        }
    }

    /// <summary>Spec items that are planned, need verification, or aren't feasible for this tool (shown in the catalogue, never launchable).</summary>
    public static class RoadmapActions
    {
        public static IEnumerable<IDataverseAction> All()
        {
            yield return new PlannedAction("processes.setstage", "Set Process Stage", ActionCategories.Processes,
                "Moves a record's business process flow to another stage.",
                RiskLevel.Medium, SupportStatus.NeedsVerification,
                "Update the process instance's activestageid and traversedpath.",
                keywords: new[] { "stage", "bpf", "process", "next stage" },
                limitations: new[] { "Stage order, branching and required steps differ per process; each needs verification before it can be offered safely." });

            yield return new PlannedAction("email.attach", "Attach Record Content to Email", ActionCategories.Email,
                "Attaches a note's file or a record's document to a draft email.",
                RiskLevel.Medium, SupportStatus.NeedsVerification,
                "Create activitymimeattachment from an annotation or file column.",
                keywords: new[] { "attachment", "attach", "file", "email" },
                limitations: new[] { "File size limits and file-column storage need verification." });

            yield return new PlannedAction("utilities.bulk", "Bulk Operations", ActionCategories.Utilities,
                "Runs an action on many records at once (spec phase 5).",
                RiskLevel.High, SupportStatus.NeedsVerification,
                "ExecuteMultiple with per-record results.",
                keywords: new[] { "bulk", "many records", "batch", "mass update" },
                limitations: new[] { "Out of scope until the single-record flow is proven: needs partial-failure reporting and throttling." });

            yield return new PlannedAction("utilities.geocode", "Geocode Address", ActionCategories.Utilities,
                "Converts an address to coordinates using an external map provider.",
                RiskLevel.Medium, SupportStatus.NotSupported,
                "External provider API (not Dataverse).",
                keywords: new[] { "geocode", "map", "latitude", "longitude", "address" },
                limitations: new[] { "Sends data to a third-party service and needs its own licence, credentials and consent, which this tool doesn't manage." });

            yield return new PlannedAction("utilities.functions", "Text, JSON & Number Functions", ActionCategories.Utilities,
                "String, JSON and arithmetic helpers from workflow toolkits.",
                RiskLevel.Low, SupportStatus.NotSupported,
                "Local functions with no Dataverse operation.",
                keywords: new[] { "json", "string", "regex", "math", "format" },
                limitations: new[] { "These are workflow-step helpers with no Dataverse operation behind them; outside a guided Dataverse tool's purpose." });

            yield return new PlannedAction("utilities.encrypt", "Encrypt / Decrypt Text", ActionCategories.Utilities,
                "Encrypts or decrypts a text value.",
                RiskLevel.High, SupportStatus.NotSupported,
                "Local cryptography (not Dataverse).",
                keywords: new[] { "encrypt", "decrypt", "hash", "secret" },
                limitations: new[] { "Key management is out of scope; handling secrets in a desktop tool is a security risk." });

            yield return new PlannedAction("utilities.initiatinguser", "Get Initiating User", ActionCategories.Utilities,
                "Returns the user who started a workflow.",
                RiskLevel.Low, SupportStatus.NotSupported,
                "Workflow execution context only.",
                keywords: new[] { "initiating user", "workflow context", "caller" },
                limitations: new[] { "A desktop tool has no workflow context. Use Who Am I for the connected user." });
        }
    }
}
