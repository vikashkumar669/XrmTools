using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Actions
{
    /// <summary>
    /// View Record: reads one record with all its columns. Read-only (Low risk), so it exercises the whole guided flow
    /// (catalogue, record picker, validation, review, execution, result, history) without changing any data.
    /// </summary>
    public sealed class ViewRecordAction : ActionBase
    {
        public const string ActionId = "records.view";
        public const string TableKey = "table";
        public const string RecordKey = "record";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(TableKey, "Table", InputKind.Table) { Help = "The table the record belongs to." },
            new InputField(RecordKey, "Record", InputKind.Record) { TableInputKey = TableKey, Help = "Find the record by its name, or paste its ID." }
        };

        public override string Id => ActionId;
        public override string Name => "View Record";
        public override string Category => ActionCategories.Records;
        public override string Description => "Shows every column of one record as Dataverse returns it to you. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "retrieve", "inspect", "read", "open", "details", "columns", "fields", "lookup" };
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read privilege on the table and access to the record." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Only columns you can read are returned; column-level security can hide values.",
            "Values are shown as text (formatted values where Dataverse provides them)."
        };
        public override string ApiApproach => "SDK Retrieve with all columns (IOrganizationService.Retrieve).";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override RetryPolicy RetryPolicy => RetryPolicy.Safe;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/org-service/entity-operations-retrieve";

        public override Task<ValidationResult> ValidateAsync(ActionContext context, CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var tableName = context.Inputs.GetText(TableKey);
                var table = context.Services.Metadata.GetTable(tableName, cancellationToken);
                if (table == null)
                    return result.Error($"Table '{tableName}' wasn't found in this environment.", TableKey);
                result.Passed($"Table {table.Label} found");
                result.Passed("Read-only: nothing in Dataverse will change");
                return result;
            }, cancellationToken);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                var record = context.Inputs.GetRecord(RecordKey);
                var table = context.Services.Metadata.GetTable(record.TableLogicalName, cancellationToken)
                            ?? throw new DataverseOperationException($"Table '{record.TableLogicalName}' wasn't found.");
                var snapshot = context.Services.Records.Retrieve(table, record.Id, cancellationToken);

                var label = string.IsNullOrWhiteSpace(snapshot.Record.Name) ? record.Id.ToString() : snapshot.Record.Name;
                var result = ActionResult.Succeeded($"Retrieved {snapshot.Columns.Count} columns of {table.DisplayName} '{label}'.");
                result.Step(StepStatus.Ok, "Dataverse returned the record");
                if (snapshot.Columns.Count == 0)
                    result.Step(StepStatus.Warning, "No readable columns were returned");
                result.Step(StepStatus.Info, "Only columns you're allowed to read are shown");
                foreach (var c in snapshot.Columns.OrderBy(c => c.Key, System.StringComparer.OrdinalIgnoreCase))
                    result.Detail(c.Key, c.Value);
                result.TechnicalDetails = $"Request: Retrieve\r\nTable: {table.LogicalName}\r\nId: {record.Id}\r\nColumns: all";
                return result;
            }, cancellationToken);
        }

        public override string DescribeTarget(ActionInputs inputs)
        {
            var r = inputs?.GetRecord(RecordKey);
            return r == null ? inputs?.GetText(TableKey) ?? "" : r.Display;
        }
    }
}
