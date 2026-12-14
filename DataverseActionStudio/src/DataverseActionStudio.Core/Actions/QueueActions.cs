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
    internal static class QueueQueries
    {
        /// <summary>Active queue items of a record (a record is normally in at most one queue).</summary>
        public static IReadOnlyList<QueryRow> ActiveItemsOf(ActionContext c, Guid objectId, CancellationToken ct) =>
            c.Services.Records.Query(
                "<fetch top='10'><entity name='queueitem'><attribute name='queueitemid'/><attribute name='queueid'/><attribute name='workerid'/><attribute name='title'/>" +
                $"<filter><condition attribute='objectid' operator='eq' value='{objectId}'/><condition attribute='statecode' operator='eq' value='0'/></filter></entity></fetch>", ct);

        public static string QueueName(QueryRow item) => NameOf(item, "queueid");

        /// <summary>A lookup's name without the "(table - id)" suffix the display format adds.</summary>
        public static string NameOf(QueryRow row, string column)
        {
            var t = row.Text(column);
            var i = t.LastIndexOf(" (", StringComparison.Ordinal);
            return i > 0 && t.EndsWith(")", StringComparison.Ordinal) ? t.Substring(0, i) : t;
        }
    }

    // =====================================================================================================
    // Add Record to Queue
    // =====================================================================================================

    public sealed class AddToQueueAction : RecordActionBase
    {
        public const string ActionId = "queues.add";
        public const string QueueKey = "queue";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            TableInput("A queue-enabled table, such as Case, Email, Task or Phone Call."),
            RecordInput(),
            new InputField(QueueKey, "Queue", InputKind.Record) { FixedTable = "queue", Help = "Find the destination queue by name." }
        };

        public override string Id => ActionId;
        public override string Name => "Add Record to Queue";
        public override string Category => ActionCategories.Queues;
        public override string Description => "Puts a record (for example a case or an email) into a queue, or moves it from its current queue.";
        public override IReadOnlyList<string> Keywords => new[] { "queue", "route", "move to queue", "assign queue", "work item" };
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Append To on the queue and Append on the record; the table must have Queues enabled." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Only tables with Queues enabled can be queued; Dataverse rejects others.",
            "If the record is already in another queue, it is moved, not copied."
        };
        public override string ApiApproach => "AddToQueueRequest (Target, DestinationQueueId, SourceQueueId when moving), then a query to confirm the queue item.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/queue-entities";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                if (CheckRecord(c, result, ct) == null) return result;
                if (CheckFixedRecord(c, result, QueueKey, "queue", ct) == null) return result;
                var queue = c.Inputs.GetRecord(QueueKey);
                var current = QueueQueries.ActiveItemsOf(c, c.Inputs.GetRecord(RecordKey).Id, ct);
                if (current.Any(i => i.RefId("queueid") == queue.Id)) return result.Error($"The record is already in {Short(queue)}.", QueueKey);
                if (current.Count > 0) result.Info($"The record is currently in {QueueQueries.QueueName(current[0])}: Dataverse will move it to {Short(queue)}");
                else result.Info("The record isn't in a queue yet");
                result.Warning("Only tables with Queues enabled can be queued; Dataverse rejects others");
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Record", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Queue", inputs.GetRecord(QueueKey)?.Display ?? "")
        };

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var queue = c.Inputs.GetRecord(QueueKey);
                var source = QueueQueries.ActiveItemsOf(c, record.Id, ct).FirstOrDefault();
                var itemId = Ops(c).AddToQueue(record, queue.Id, source?.RefId("queueid"), ct);
                var after = QueueQueries.ActiveItemsOf(c, record.Id, ct);
                var confirmed = after.Any(i => i.RefId("queueid") == queue.Id);
                var result = confirmed
                    ? ActionResult.Succeeded($"{Short(record)} is now in {Short(queue)}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the queue item couldn't be found when reading back.");
                result.Step(StepStatus.Ok, source == null ? "Dataverse added the record to the queue" : $"Dataverse moved the record from {QueueQueries.QueueName(source)}");
                result.Step(confirmed ? StepStatus.Ok : StepStatus.Warning, confirmed ? "Confirmed: an active queue item exists in the queue" : "No active queue item found in that queue");
                result.Detail("Queue", queue.Display);
                result.Detail("Queue item ID", itemId.ToString());
                result.TechnicalDetails = $"Request: AddToQueue\r\nTarget: {record.TableLogicalName} {record.Id}\r\nDestinationQueueId: {queue.Id}\r\nSourceQueueId: {source?.RefId("queueid")}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Queue item operations: pick, release, remove
    // =====================================================================================================

    public abstract class QueueItemActionBase : RecordActionBase
    {
        protected static InputField ItemInput() => new InputField(RecordKey, "Queue item", InputKind.Record)
        {
            FixedTable = "queueitem",
            Help = "Find the queue item by its title (usually the subject of the case or activity)."
        };

        protected static QueryRow CheckItem(ActionContext c, ValidationResult result, CancellationToken ct)
        {
            if (!RequireOperations(c, result)) return null;
            var item = CheckFixedRecord(c, result, RecordKey, "queueitem", ct, "queueid", "objectid", "workerid", "statecode");
            if (item == null) return null;
            if (item.Int("statecode") != 0)
            {
                result.Error("This queue item is inactive: the record is no longer in the queue.", RecordKey);
                return null;
            }
            result.Info($"Queue: {QueueQueries.QueueName(item)} · Item: {QueueQueries.NameOf(item, "objectid")}" + (item.RefId("workerid") == null ? " · Nobody is working on it" : $" · Worked by {QueueQueries.NameOf(item, "workerid")}"));
            return item;
        }

        protected static QueryRow ReadItem(ActionContext c, Guid id, CancellationToken ct) =>
            c.Services.Records.Query("<fetch><entity name='queueitem'><attribute name='workerid'/><attribute name='statecode'/><attribute name='queueid'/>" +
                                     $"<filter><condition attribute='queueitemid' operator='eq' value='{id}'/></filter></entity></fetch>", ct).FirstOrDefault();

        public override IReadOnlyList<string> Prerequisites => new[] { "Read and Append To on the queue item and its queue." };
        public override string Category => ActionCategories.Queues;
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/queue-entities";
    }

    public sealed class PickQueueItemAction : QueueItemActionBase
    {
        public const string ActionId = "queues.pick";
        public const string WorkerKey = "worker";
        public const string RemoveKey = "remove";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            ItemInput(),
            new InputField(WorkerKey, "Worked by", InputKind.Record) { FixedTable = "systemuser", Help = "Usually yourself." },
            new InputField(RemoveKey, "Remove the item from the queue after picking it", InputKind.Boolean, required: false) { DefaultValue = false }
        };

        public override string Id => ActionId;
        public override string Name => "Pick Queue Item";
        public override string Description => "Assigns a queue item to a user to work on, optionally removing it from the queue.";
        public override IReadOnlyList<string> Keywords => new[] { "pick", "work on", "assign", "queue item", "claim" };
        public override IReadOnlyList<string> Limitations => new[] { "Picking an item someone else is working on reassigns it to the new worker." };
        public override string ApiApproach => "PickFromQueueRequest (QueueItemId, WorkerId, RemoveQueueItem), then read the queue item back.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var item = CheckItem(c, result, ct);
                if (item == null) return result;
                var worker = c.Inputs.GetRecord(WorkerKey);
                if (item.RefId("workerid") == worker.Id) return result.Error($"{Short(worker)} is already working on this item.", WorkerKey);
                if (item.RefId("workerid") != null) result.Warning($"{QueueQueries.NameOf(item, "workerid")} is working on it now; picking reassigns it");
                if (c.Inputs.GetBool(RemoveKey)) result.Info("The item will also be removed from the queue");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var item = c.Inputs.GetRecord(RecordKey);
                var worker = c.Inputs.GetRecord(WorkerKey);
                var remove = c.Inputs.GetBool(RemoveKey);
                Ops(c).PickFromQueue(item.Id, worker.Id, remove, ct);
                var after = ReadItem(c, item.Id, ct);
                var ok = remove ? after == null || after.Int("statecode") != 0 || after.RefId("workerid") == worker.Id : after?.RefId("workerid") == worker.Id;
                var result = ok
                    ? ActionResult.Succeeded($"{Short(worker)} is now working on '{Short(item)}'.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the queue item shows a different worker.");
                result.Step(StepStatus.Ok, "Dataverse picked the queue item");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, "Read back: " + (after == null ? "the item was removed" : $"worked by {QueueQueries.NameOf(after, "workerid")}" + (after.Int("statecode") != 0 ? ", inactive" : "")));
                result.Detail("Worker", worker.Display);
                result.TechnicalDetails = $"Request: PickFromQueue\r\nQueueItemId: {item.Id}\r\nWorkerId: {worker.Id}\r\nRemoveQueueItem: {remove}";
                return result;
            }, ct);
        }
    }

    public sealed class ReleaseQueueItemAction : QueueItemActionBase
    {
        public const string ActionId = "queues.release";
        private static readonly IReadOnlyList<InputField> Fields = new[] { ItemInput() };

        public override string Id => ActionId;
        public override string Name => "Release Queue Item";
        public override string Description => "Releases a queue item back to its queue so anyone can pick it.";
        public override IReadOnlyList<string> Keywords => new[] { "release", "unassign", "queue item", "return to queue" };
        public override string ApiApproach => "ReleaseToQueueRequest (QueueItemId), then read the queue item back.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var item = CheckItem(c, result, ct);
                if (item == null) return result;
                if (item.RefId("workerid") == null) return result.Error("Nobody is working on this item, so there's nothing to release.", RecordKey);
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var item = c.Inputs.GetRecord(RecordKey);
                Ops(c).ReleaseToQueue(item.Id, ct);
                var after = ReadItem(c, item.Id, ct);
                var ok = after != null && after.RefId("workerid") == null;
                var result = ok
                    ? ActionResult.Succeeded($"Released '{Short(item)}' back to {QueueQueries.QueueName(after)}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the item still shows a worker.");
                result.Step(StepStatus.Ok, "Dataverse released the queue item");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, ok ? "Confirmed: nobody is working on it" : "Read back: worked by " + (after == null ? "" : QueueQueries.NameOf(after, "workerid")));
                result.TechnicalDetails = $"Request: ReleaseToQueue\r\nQueueItemId: {item.Id}";
                return result;
            }, ct);
        }
    }

    public sealed class RemoveFromQueueAction : QueueItemActionBase
    {
        public const string ActionId = "queues.remove";
        private static readonly IReadOnlyList<InputField> Fields = new[] { ItemInput() };

        public override string Id => ActionId;
        public override string Name => "Remove from Queue";
        public override string Description => "Takes a record out of its queue. The record itself isn't changed or deleted.";
        public override IReadOnlyList<string> Keywords => new[] { "remove", "dequeue", "queue item", "take out of queue" };
        public override string ApiApproach => "RemoveFromQueueRequest (QueueItemId), then read the queue item back.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (CheckItem(c, result, ct) == null) return result;
                result.Passed("The record itself won't be changed");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var item = c.Inputs.GetRecord(RecordKey);
                Ops(c).RemoveFromQueue(item.Id, ct);
                var after = ReadItem(c, item.Id, ct);
                var ok = after == null || after.Int("statecode") != 0;
                var result = ok
                    ? ActionResult.Succeeded($"Removed '{Short(item)}' from its queue.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the queue item is still active.");
                result.Step(StepStatus.Ok, "Dataverse removed the item from the queue");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, ok ? "Confirmed: the queue item is no longer active" : "The queue item is still active");
                result.TechnicalDetails = $"Request: RemoveFromQueue\r\nQueueItemId: {item.Id}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Queue item count
    // =====================================================================================================

    public sealed class QueueItemCountAction : RecordActionBase
    {
        public const string ActionId = "queues.count";
        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(RecordKey, "Queue", InputKind.Record) { FixedTable = "queue", Help = "Find the queue by name." }
        };

        public override string Id => ActionId;
        public override string Name => "Count Queue Items";
        public override string Description => "Counts the active items in a queue, by type, and how many are being worked on. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "queue", "count", "backlog", "how many", "items" };
        public override string Category => ActionCategories.Queues;
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on queues and queue items." };
        public override IReadOnlyList<string> Limitations => new[] { "Counts only the items you're allowed to see." };
        public override string ApiApproach => "FetchXML aggregate count of active queue items, grouped by type.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (CheckFixedRecord(c, result, RecordKey, "queue", ct) == null) return result;
                result.Passed("Read-only: nothing in Dataverse will change");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var queue = c.Inputs.GetRecord(RecordKey);
                string Fetch(string extra) =>
                    "<fetch aggregate='true'><entity name='queueitem'><attribute name='queueitemid' alias='total' aggregate='count'/>" +
                    "<attribute name='objecttypecode' alias='type' groupby='true'/>" +
                    $"<filter><condition attribute='queueid' operator='eq' value='{queue.Id}'/><condition attribute='statecode' operator='eq' value='0'/>{extra}</filter></entity></fetch>";
                var all = c.Services.Records.Query(Fetch(""), ct);
                var worked = c.Services.Records.Query(Fetch("<condition attribute='workerid' operator='not-null'/>"), ct);
                var total = all.Sum(r => r.Int("total") ?? 0);
                var busy = worked.Sum(r => r.Int("total") ?? 0);
                var result = ActionResult.Succeeded($"{Short(queue)}: {total} active item(s), {busy} being worked on, {total - busy} waiting.");
                result.Step(StepStatus.Ok, "Dataverse counted the queue items you can see");
                foreach (var row in all.OrderByDescending(r => r.Int("total")))
                {
                    var type = string.IsNullOrEmpty(row.Text("type")) ? "(unknown type)" : row.Text("type");
                    var w = worked.FirstOrDefault(x => x.Text("type") == row.Text("type"))?.Int("total") ?? 0;
                    result.Detail(type, $"{row.Int("total")} active, {w} being worked on");
                }
                result.TechnicalDetails = "Query: FetchXML aggregate count on queueitem\r\nQueue: " + queue.Id;
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Apply Routing Rules
    // =====================================================================================================

    public sealed class ApplyRoutingRulesAction : RecordActionBase
    {
        public const string ActionId = "queues.route";
        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(RecordKey, "Case", InputKind.Record) { FixedTable = "incident", Help = "Find the case by its title or paste its ID." }
        };

        public override string Id => ActionId;
        public override string Name => "Apply Routing Rules";
        public override string Description => "Runs the active routing rule set on one case, which may move it to a queue or assign it.";
        public override IReadOnlyList<string> Keywords => new[] { "route", "routing", "case", "incident", "rule", "queue" };
        public override string Category => ActionCategories.Queues;
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Dynamics 365 Customer Service (the case table).", "An active routing rule set.", "Write on the case." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Works on cases with the classic routing rule sets; unified routing (Omnichannel) isn't driven by this request.",
            "The outcome depends on the rule set: the case may not move if no rule matches."
        };
        public override string ApiApproach => "ApplyRoutingRuleRequest (Target), then read the case's owner and queue back.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/dotnet/api/microsoft.crm.sdk.messages.applyroutingrulerequest";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var incident = CheckFixedRecord(c, result, RecordKey, "incident", ct, "statecode", "ownerid");
                if (incident == null) return result;
                if (incident.Int("statecode") != 0) return result.Error("Only active cases can be routed.", RecordKey);
                var rules = c.Services.Records.Query("<fetch top='5'><entity name='routingrule'><attribute name='name'/>" +
                                                     "<filter><condition attribute='statecode' operator='eq' value='1'/></filter></entity></fetch>", ct);
                if (rules.Count == 0) return result.Error("No routing rule set is active in this environment, so there's nothing to apply.");
                result.Passed("Active routing rule set: " + string.Join(", ", rules.Select(r => r.Text("name"))));
                result.Info("Current owner: " + incident.Text("ownerid"));
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var table = RequireTable(c, "incident", ct);
                var before = c.Services.Records.RetrieveValues(table, record.Id, new[] { "ownerid" }, ct);
                var queueBefore = QueueQueries.ActiveItemsOf(c, record.Id, ct).FirstOrDefault();
                Ops(c).ApplyRoutingRule(record, ct);
                var after = c.Services.Records.RetrieveValues(table, record.Id, new[] { "ownerid" }, ct);
                var queueAfter = QueueQueries.ActiveItemsOf(c, record.Id, ct).FirstOrDefault();
                var changed = before.Text("ownerid") != after.Text("ownerid") || queueBefore?.RefId("queueid") != queueAfter?.RefId("queueid");
                var result = ActionResult.Succeeded(changed ? $"Routing rules moved or reassigned '{Short(record)}'." : $"Routing rules ran on '{Short(record)}'; no rule changed its owner or queue.");
                result.Step(StepStatus.Ok, "Dataverse applied the routing rules");
                result.Step(changed ? StepStatus.Ok : StepStatus.Info, changed ? "The case's owner or queue changed" : "No matching rule: owner and queue are unchanged");
                result.Detail("Owner before", before.Text("ownerid"));
                result.Detail("Owner after", after.Text("ownerid"));
                result.Detail("Queue before", queueBefore == null ? "(none)" : QueueQueries.QueueName(queueBefore));
                result.Detail("Queue after", queueAfter == null ? "(none)" : QueueQueries.QueueName(queueAfter));
                result.TechnicalDetails = $"Request: ApplyRoutingRule\r\nTarget: incident {record.Id}";
                return result;
            }, ct);
        }
    }
}
