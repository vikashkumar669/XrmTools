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
    // =====================================================================================================
    // Qualify Lead
    // =====================================================================================================

    public sealed class QualifyLeadAction : RecordActionBase
    {
        public const string ActionId = "processes.qualifylead";
        public const string AccountKey = "createAccount";
        public const string ContactKey = "createContact";
        public const string OpportunityKey = "createOpportunity";
        public const string StatusKey = "status";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(RecordKey, "Lead", InputKind.Record) { FixedTable = "lead", Help = "Find the lead by name or paste its ID." },
            new InputField(AccountKey, "Create an account from the lead's company", InputKind.Boolean, required: false) { DefaultValue = true },
            new InputField(ContactKey, "Create a contact from the lead's person", InputKind.Boolean, required: false) { DefaultValue = true },
            new InputField(OpportunityKey, "Create an opportunity", InputKind.Boolean, required: false) { DefaultValue = false },
            new InputField(StatusKey, "Qualified status", InputKind.DynamicChoice) { Help = "The status reason the lead gets when it's closed as qualified." }
        };

        public override string Id => ActionId;
        public override string Name => "Qualify Lead";
        public override string Description => "Closes a lead as qualified and creates the account, contact and opportunity you choose.";
        public override IReadOnlyList<string> Keywords => new[] { "lead", "qualify", "convert", "opportunity", "sales" };
        public override string Category => ActionCategories.Processes;
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Dynamics 365 Sales (the lead table).", "Write on the lead and Create on the records to create." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "The lead is closed; reopening it is a separate step in the app.",
            "Duplicate detection and plug-ins on the new records run as usual.",
            "A lead already linked to an existing account or contact can't create another one."
        };
        public override string ApiApproach => "QualifyLeadRequest (LeadId, CreateAccount, CreateContact, CreateOpportunity, Status); returns the created records.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/dotnet/api/microsoft.crm.sdk.messages.qualifyleadrequest";

        public override Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext c, CancellationToken ct)
        {
            if (!string.Equals(inputKey, StatusKey, StringComparison.OrdinalIgnoreCase)) return base.GetOptionsAsync(inputKey, c, ct);
            return Task.Run(() => (IReadOnlyList<InputOption>)c.Services.Metadata.GetStatusOptions("lead", ct)
                .Where(o => o.State == 1).Select(o => new InputOption(o.Status.ToString(), o.StatusLabel)).ToList(), ct);
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var lead = CheckFixedRecord(c, result, RecordKey, "lead", ct, "statecode", "companyname", "lastname", "parentaccountid", "parentcontactid");
                if (lead == null) return result;
                if (lead.Int("statecode") != 0) return result.Error("This lead is already qualified or disqualified.", RecordKey);
                var account = c.Inputs.GetBool(AccountKey);
                var contact = c.Inputs.GetBool(ContactKey);
                var opportunity = c.Inputs.GetBool(OpportunityKey);
                if (account && string.IsNullOrWhiteSpace(lead.Text("companyname"))) result.Error("The lead has no company name, so an account can't be created. Untick it or fill in the company.", AccountKey);
                if (account && lead.RefId("parentaccountid") != null) result.Error($"The lead is already linked to the account {lead.Text("parentaccountid")}. Untick “Create an account”.", AccountKey);
                if (contact && string.IsNullOrWhiteSpace(lead.Text("lastname"))) result.Error("The lead has no last name, so a contact can't be created.", ContactKey);
                if (contact && lead.RefId("parentcontactid") != null) result.Error($"The lead is already linked to the contact {lead.Text("parentcontactid")}. Untick “Create a contact”.", ContactKey);
                if (!int.TryParse(c.Inputs.GetText(StatusKey), out _)) result.Error("Choose a qualified status.", StatusKey);
                if (result.HasErrors) return result;
                var creates = new[] { account ? "an account" : null, contact ? "a contact" : null, opportunity ? "an opportunity" : null }.Where(x => x != null).ToList();
                result.Info(creates.Count == 0 ? "No records will be created: the lead is only closed as qualified" : "Dataverse will create " + string.Join(", ", creates));
                result.Warning("The lead will be closed as qualified");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var lead = c.Inputs.GetRecord(RecordKey);
                var status = int.Parse(c.Inputs.GetText(StatusKey));
                var created = Ops(c).QualifyLead(lead.Id, c.Inputs.GetBool(AccountKey), c.Inputs.GetBool(ContactKey), c.Inputs.GetBool(OpportunityKey), status, ct);
                var after = c.Services.Records.RetrieveValues(RequireTable(c, "lead", ct), lead.Id, new[] { "statecode", "statuscode" }, ct);
                var result = ActionResult.Succeeded($"Qualified '{Short(lead)}'" + (created.Count == 0 ? "." : $" and created {created.Count} record(s)."));
                result.Step(StepStatus.Ok, "Dataverse qualified the lead");
                result.Step(StepStatus.Ok, $"Read back the lead: {after.Text("statecode")} · {after.Text("statuscode")}");
                foreach (var r in created)
                {
                    result.Detail($"Created {r.TableLogicalName}", r.Display);
                    var url = RecordUrl(c, r.TableLogicalName, r.Id);
                    if (url != null) result.Detail($"Open {r.TableLogicalName}", url);
                }
                result.TechnicalDetails = $"Request: QualifyLead\r\nLeadId: {lead.Id}\r\nCreateAccount: {c.Inputs.GetBool(AccountKey)}\r\nCreateContact: {c.Inputs.GetBool(ContactKey)}\r\n" +
                                          $"CreateOpportunity: {c.Inputs.GetBool(OpportunityKey)}\r\nStatus: {status}\r\nCreated: {string.Join(", ", created.Select(r => r.TableLogicalName + " " + r.Id))}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Set Business Process Flow
    // =====================================================================================================

    public sealed class SetProcessAction : RecordActionBase
    {
        public const string ActionId = "processes.setprocess";
        public const string ProcessKey = "process";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            TableInput(),
            RecordInput(),
            new InputField(ProcessKey, "Business process flow", InputKind.DynamicChoice)
            {
                DependsOn = new List<string> { TableKey },
                Help = "Only active business process flows that start on this table are listed."
            }
        };

        public override string Id => ActionId;
        public override string Name => "Set Business Process Flow";
        public override string Description => "Switches the business process flow shown on a record.";
        public override IReadOnlyList<string> Keywords => new[] { "process", "bpf", "business process flow", "switch process", "stage" };
        public override string Category => ActionCategories.Processes;
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on the process and Write on the record." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "The record starts the chosen process at its first stage, or where an earlier instance of that process stopped.",
            "Moving between stages of a process isn't supported yet."
        };
        public override string ApiApproach => "SetProcessRequest (Target, NewProcess).";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/model-business-process-flows";

        // primaryentity is an EntityName column: FetchXML compares it as an object type code, not a logical name,
        // so the active flows are read and filtered by table here.
        private static IReadOnlyList<QueryRow> Processes(ActionContext c, string table, CancellationToken ct) =>
            c.Services.Records.Query("<fetch><entity name='workflow'><attribute name='workflowid'/><attribute name='name'/><attribute name='primaryentity'/><order attribute='name'/>" +
                                     "<filter><condition attribute='category' operator='eq' value='4'/><condition attribute='statecode' operator='eq' value='1'/>" +
                                     "<condition attribute='type' operator='eq' value='1'/></filter></entity></fetch>", ct)
                .Where(p => string.Equals(p.Value("primaryentity") as string ?? p.Text("primaryentity"), table, StringComparison.OrdinalIgnoreCase))
                .ToList();

        public override Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext c, CancellationToken ct)
        {
            if (!string.Equals(inputKey, ProcessKey, StringComparison.OrdinalIgnoreCase)) return base.GetOptionsAsync(inputKey, c, ct);
            return Task.Run(() => (IReadOnlyList<InputOption>)Processes(c, c.Inputs.GetText(TableKey), ct)
                .Select(p => new InputOption(p.Id.ToString(), p.Text("name"))).ToList(), ct);
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var table = CheckRecord(c, result, ct);
                if (table == null) return result;
                var processes = Processes(c, table.LogicalName, ct);
                var chosen = processes.FirstOrDefault(p => p.Id.ToString() == c.Inputs.GetText(ProcessKey));
                if (chosen == null) return result.Error(processes.Count == 0 ? $"{table.DisplayName} has no active business process flows." : "Choose one of the listed processes.", ProcessKey);
                result.Passed($"{chosen.Text("name")} is an active business process flow for {table.DisplayName}");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var processId = Guid.Parse(c.Inputs.GetText(ProcessKey));
                var name = c.Inputs.LabelOf(ProcessKey) ?? processId.ToString();
                Ops(c).SetProcess(record, processId, ct);
                var result = ActionResult.Succeeded($"'{Short(record)}' now uses the business process flow {name}.");
                result.Step(StepStatus.Ok, "Dataverse switched the process");
                result.Step(StepStatus.Info, "Open the record to see the active stage");
                result.Detail("Process", name);
                var url = RecordUrl(c, record.TableLogicalName, record.Id);
                if (url != null) result.Detail("Open in browser", url);
                result.TechnicalDetails = $"Request: SetProcess\r\nTarget: {record.TableLogicalName} {record.Id}\r\nNewProcess: workflow {processId}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Recalculate Goal
    // =====================================================================================================

    public sealed class RecalculateGoalAction : RecordActionBase
    {
        public const string ActionId = "calculations.goal";
        private static readonly string[] Columns = { "statecode", "percentage", "actualmoney", "actualinteger", "actualdecimal", "lastrolledupdate" };
        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(RecordKey, "Goal", InputKind.Record) { FixedTable = "goal", Help = "Find the goal by name." }
        };

        public override string Id => ActionId;
        public override string Name => "Recalculate Goal";
        public override string Description => "Recalculates a goal's actual and in-progress values now instead of waiting for the scheduled rollup.";
        public override IReadOnlyList<string> Keywords => new[] { "goal", "target", "recalculate", "rollup", "metric" };
        public override string Category => ActionCategories.Calculations;
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Dynamics 365 Sales goal management (the goal table).", "Write on the goal." };
        public override IReadOnlyList<string> Limitations => new[] { "Child goals roll up into their parent when the parent is recalculated." };
        public override string ApiApproach => "RecalculateRequest (Target goal), then read the goal back.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override RetryPolicy RetryPolicy => RetryPolicy.Safe;
        public override string DocumentationUri => "https://learn.microsoft.com/dotnet/api/microsoft.crm.sdk.messages.recalculaterequest";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var goal = CheckFixedRecord(c, result, RecordKey, "goal", ct, Columns);
                if (goal == null) return result;
                if (goal.Int("statecode") != 0) return result.Error("Only active goals can be recalculated.", RecordKey);
                result.Info($"Now {Progress(goal)}" + (string.IsNullOrEmpty(goal.Text("lastrolledupdate")) ? "" : $", last calculated {goal.Text("lastrolledupdate")}"));
                return result;
            }, ct);
        }

        private static string Progress(QueryRow g)
        {
            var actual = new[] { "actualmoney", "actualinteger", "actualdecimal" }.Select(g.Text).FirstOrDefault(t => !string.IsNullOrEmpty(t)) ?? "(none)";
            return $"actual {actual}, {(string.IsNullOrEmpty(g.Text("percentage")) ? "0" : g.Text("percentage"))}% achieved";
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var goal = c.Inputs.GetRecord(RecordKey);
                var table = RequireTable(c, "goal", ct);
                QueryRow Read()
                {
                    var v = c.Services.Records.RetrieveValues(table, goal.Id, Columns, ct);
                    var row = new QueryRow("goal", goal.Id);
                    foreach (var kv in v.Display) row.Display[kv.Key] = kv.Value;
                    return row;
                }
                var before = Read();
                Ops(c).RecalculateGoal(goal.Id, ct);
                var after = Read();
                var result = ActionResult.Succeeded($"Recalculated '{Short(goal)}': {Progress(after)}.");
                result.Step(StepStatus.Ok, "Dataverse recalculated the goal");
                result.Detail("Before", Progress(before));
                result.Detail("After", Progress(after));
                result.TechnicalDetails = $"Request: Recalculate\r\nTarget: goal {goal.Id}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Marketing lists
    // =====================================================================================================

    public abstract class MarketingListActionBase : RecordActionBase
    {
        public const string MemberTableKey = "memberTable";
        public const string MemberKey = "member";

        protected static InputField ListInput(string key = RecordKey, string label = "Marketing list") =>
            new InputField(key, label, InputKind.Record) { FixedTable = "list", Help = "Find the marketing list by name." };

        protected static InputField MemberTableInput() => new InputField(MemberTableKey, "Member type", InputKind.Choice)
        {
            Options = new List<InputOption> { new InputOption("account", "Account"), new InputOption("contact", "Contact"), new InputOption("lead", "Lead") },
            DefaultValue = "contact"
        };

        protected static InputField MemberInput() => new InputField(MemberKey, "Member", InputKind.Record) { TableInputKey = MemberTableKey, Help = "Find the account, contact or lead." };

        /// <summary>The member table of a list (createdfromcode: 1 account, 2 contact, 4 lead).</summary>
        public static string MemberTable(int? createdFromCode)
        {
            switch (createdFromCode)
            {
                case 1: return "account";
                case 2: return "contact";
                case 4: return "lead";
                default: return null;
            }
        }

        protected static QueryRow CheckList(ActionContext c, ValidationResult result, string key, CancellationToken ct, bool mustBeStatic)
        {
            var list = CheckFixedRecord(c, result, key, "list", ct, "type", "createdfromcode", "lockstatus", "statecode", "membercount");
            if (list == null) return null;
            if (list.Int("statecode") != 0) { result.Error("This marketing list is inactive.", key); return null; }
            if (mustBeStatic && list.Bool("type")) { result.Error("This is a dynamic list: its members come from its query and can't be changed one by one.", key); return null; }
            if (mustBeStatic && list.Bool("lockstatus")) { result.Error("This marketing list is locked.", key); return null; }
            return list;
        }

        protected static bool IsMember(ActionContext c, Guid listId, Guid memberId, CancellationToken ct) =>
            c.Services.Records.Query("<fetch top='1'><entity name='listmember'><attribute name='listmemberid'/><filter>" +
                                     $"<condition attribute='listid' operator='eq' value='{listId}'/><condition attribute='entityid' operator='eq' value='{memberId}'/></filter></entity></fetch>", ct).Count > 0;

        public override string Category => ActionCategories.Marketing;
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override IReadOnlyList<string> Prerequisites => new[] { "Dynamics 365 marketing lists (the list table).", "Write on the list and Read on the members." };
        public override string DocumentationUri => "https://learn.microsoft.com/dynamics365/sales/create-marketing-list-using-sales-hub";
    }

    public sealed class AddListMemberAction : MarketingListActionBase
    {
        public const string ActionId = "marketing.addmember";
        private static readonly IReadOnlyList<InputField> Fields = new[] { ListInput(), MemberTableInput(), MemberInput() };

        public override string Id => ActionId;
        public override string Name => "Add to Marketing List";
        public override string Description => "Adds an account, contact or lead to a static marketing list.";
        public override IReadOnlyList<string> Keywords => new[] { "marketing list", "add member", "static list", "campaign", "list member" };
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Limitations => new[] { "Static lists only; the member's type must match the list's member type." };
        public override string ApiApproach => "AddMemberListRequest (ListId, EntityId), then query listmember to confirm.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var list = CheckList(c, result, RecordKey, ct, mustBeStatic: true);
                if (list == null) return result;
                var member = c.Inputs.GetRecord(MemberKey);
                var expected = MemberTable(list.Int("createdfromcode"));
                if (!string.Equals(expected, member.TableLogicalName, StringComparison.OrdinalIgnoreCase))
                    return result.Error($"This list holds {expected ?? "another type"} records, not {member.TableLogicalName} records.", MemberKey);
                if (IsMember(c, list.Id, member.Id, ct)) return result.Error($"{Short(member)} is already on this list.", MemberKey);
                result.Passed($"{Short(member)} isn't on the list yet");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var list = c.Inputs.GetRecord(RecordKey);
                var member = c.Inputs.GetRecord(MemberKey);
                Ops(c).AddListMember(list.Id, member.Id, ct);
                var ok = IsMember(c, list.Id, member.Id, ct);
                var result = ok
                    ? ActionResult.Succeeded($"Added {Short(member)} to '{Short(list)}'.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the member couldn't be found on the list.");
                result.Step(StepStatus.Ok, "Dataverse added the member");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, ok ? "Confirmed: the member is on the list" : "The member isn't listed when reading back");
                result.Detail("Member", member.Display);
                result.TechnicalDetails = $"Request: AddMemberList\r\nListId: {list.Id}\r\nEntityId: {member.Id}";
                return result;
            }, ct);
        }
    }

    public sealed class RemoveListMemberAction : MarketingListActionBase
    {
        public const string ActionId = "marketing.removemember";
        private static readonly IReadOnlyList<InputField> Fields = new[] { ListInput(), MemberTableInput(), MemberInput() };

        public override string Id => ActionId;
        public override string Name => "Remove from Marketing List";
        public override string Description => "Removes an account, contact or lead from a static marketing list. The record itself isn't changed.";
        public override IReadOnlyList<string> Keywords => new[] { "marketing list", "remove member", "static list", "unsubscribe" };
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Limitations => new[] { "Static lists only." };
        public override string ApiApproach => "RemoveMemberListRequest (ListId, EntityId), then query listmember to confirm.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var list = CheckList(c, result, RecordKey, ct, mustBeStatic: true);
                if (list == null) return result;
                var member = c.Inputs.GetRecord(MemberKey);
                if (!IsMember(c, list.Id, member.Id, ct)) return result.Error($"{Short(member)} isn't on this list.", MemberKey);
                result.Passed($"{Short(member)} is on the list");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var list = c.Inputs.GetRecord(RecordKey);
                var member = c.Inputs.GetRecord(MemberKey);
                Ops(c).RemoveListMember(list.Id, member.Id, ct);
                var gone = !IsMember(c, list.Id, member.Id, ct);
                var result = gone
                    ? ActionResult.Succeeded($"Removed {Short(member)} from '{Short(list)}'.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the member is still on the list.");
                result.Step(StepStatus.Ok, "Dataverse removed the member");
                result.Step(gone ? StepStatus.Ok : StepStatus.Warning, gone ? "Confirmed: the member is no longer on the list" : "The member is still listed");
                result.TechnicalDetails = $"Request: RemoveMemberList\r\nListId: {list.Id}\r\nEntityId: {member.Id}";
                return result;
            }, ct);
        }
    }

    public sealed class CopyListMembersAction : MarketingListActionBase
    {
        public const string ActionId = "marketing.copymembers";
        public const string TargetKey = "targetList";
        private static readonly IReadOnlyList<InputField> Fields = new[] { ListInput(RecordKey, "Copy members from"), ListInput(TargetKey, "Into list") };

        public override string Id => ActionId;
        public override string Name => "Copy Marketing List Members";
        public override string Description => "Copies all members of one marketing list into another static list of the same member type.";
        public override IReadOnlyList<string> Keywords => new[] { "marketing list", "copy list", "merge lists", "members" };
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Limitations => new[] { "The target must be a static list; members already on it are kept once.", "The source list isn't changed." };
        public override string ApiApproach => "CopyMembersListRequest (SourceListId, TargetListId), then read the member count back.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var source = CheckList(c, result, RecordKey, ct, mustBeStatic: false);
                var target = source == null ? null : CheckList(c, result, TargetKey, ct, mustBeStatic: true);
                if (target == null) return result;
                if (source.Id == target.Id) return result.Error("Choose two different lists.", TargetKey);
                if (source.Int("createdfromcode") != target.Int("createdfromcode"))
                    return result.Error($"The lists hold different member types ({MemberTable(source.Int("createdfromcode"))} and {MemberTable(target.Int("createdfromcode"))}).", TargetKey);
                result.Info($"The source has {source.Text("membercount")} member(s); the target has {target.Text("membercount")}");
                result.Passed("The source list won't be changed");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var source = c.Inputs.GetRecord(RecordKey);
                var target = c.Inputs.GetRecord(TargetKey);
                var table = RequireTable(c, "list", ct);
                var before = c.Services.Records.RetrieveValues(table, target.Id, new[] { "membercount" }, ct).Text("membercount");
                Ops(c).CopyListMembers(source.Id, target.Id, ct);
                var after = c.Services.Records.RetrieveValues(table, target.Id, new[] { "membercount" }, ct).Text("membercount");
                var result = ActionResult.Succeeded($"Copied the members of '{Short(source)}' into '{Short(target)}'.");
                result.Step(StepStatus.Ok, "Dataverse copied the members");
                result.Detail("Target members before", before);
                result.Detail("Target members after", after);
                result.TechnicalDetails = $"Request: CopyMembersList\r\nSourceListId: {source.Id}\r\nTargetListId: {target.Id}";
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("From", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Into", inputs.GetRecord(TargetKey)?.Display ?? "")
        };
    }

    public sealed class AddListToCampaignAction : MarketingListActionBase
    {
        public const string ActionId = "marketing.addtocampaign";
        public const string CampaignKey = "campaign";
        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            ListInput(),
            new InputField(CampaignKey, "Campaign", InputKind.Record) { FixedTable = "campaign", Help = "Find the campaign by name." }
        };

        public override string Id => ActionId;
        public override string Name => "Add Marketing List to Campaign";
        public override string Description => "Associates a marketing list with a campaign so the campaign can target its members.";
        public override IReadOnlyList<string> Keywords => new[] { "campaign", "marketing list", "target", "associate" };
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Limitations => new[] { "Campaign activities that were already distributed aren't updated." };
        public override string ApiApproach => "AddItemCampaignRequest (CampaignId, EntityId, EntityName = list), then query campaignitem to confirm.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        private static bool Linked(ActionContext c, Guid campaignId, Guid listId, CancellationToken ct) =>
            c.Services.Records.Query("<fetch top='1'><entity name='campaignitem'><attribute name='campaignitemid'/><filter>" +
                                     $"<condition attribute='campaignid' operator='eq' value='{campaignId}'/><condition attribute='entityid' operator='eq' value='{listId}'/></filter></entity></fetch>", ct).Count > 0;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var list = CheckList(c, result, RecordKey, ct, mustBeStatic: false);
                if (list == null) return result;
                if (CheckFixedRecord(c, result, CampaignKey, "campaign", ct) == null) return result;
                if (Linked(c, c.Inputs.GetRecord(CampaignKey).Id, list.Id, ct)) return result.Error("This list is already on the campaign.", CampaignKey);
                result.Passed("The list isn't on the campaign yet");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var list = c.Inputs.GetRecord(RecordKey);
                var campaign = c.Inputs.GetRecord(CampaignKey);
                Ops(c).AddItemToCampaign(campaign.Id, list, ct);
                var ok = Linked(c, campaign.Id, list.Id, ct);
                var result = ok
                    ? ActionResult.Succeeded($"Added '{Short(list)}' to the campaign '{Short(campaign)}'.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the link couldn't be confirmed.");
                result.Step(StepStatus.Ok, "Dataverse added the list to the campaign");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, ok ? "Confirmed: the campaign lists it" : "The link wasn't found when reading back");
                result.TechnicalDetails = $"Request: AddItemCampaign\r\nCampaignId: {campaign.Id}\r\nEntityId: {list.Id}\r\nEntityName: list";
                return result;
            }, ct);
        }
    }
}
