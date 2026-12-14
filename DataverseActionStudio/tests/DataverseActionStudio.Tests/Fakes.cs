using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Abstractions;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Tests
{
    internal sealed class FakeMetadata : IMetadataService
    {
        public readonly List<TableInfo> Tables = new List<TableInfo>
        {
            new TableInfo("account", "Account", "accountid", "name") { OwnershipType = "UserOwned" },
            new TableInfo("contact", "Contact", "contactid", "fullname") { OwnershipType = "UserOwned" },
            new TableInfo("systemuser", "User", "systemuserid", "fullname") { OwnershipType = "BusinessOwned" },
            new TableInfo("team", "Team", "teamid", "name") { OwnershipType = "BusinessOwned" },
            new TableInfo("opportunity", "Opportunity", "opportunityid", "name") { OwnershipType = "UserOwned" },
            new TableInfo("lead", "Lead", "leadid", "fullname") { OwnershipType = "UserOwned" },
            new TableInfo("list", "Marketing List", "listid", "listname") { OwnershipType = "UserOwned" },
            new TableInfo("queue", "Queue", "queueid", "name") { OwnershipType = "BusinessOwned" },
            new TableInfo("queueitem", "Queue Item", "queueitemid", "title") { OwnershipType = "None" },
            new TableInfo("email", "Email", "activityid", "subject") { OwnershipType = "UserOwned" }
        };

        /// <summary>The primary name column the fake store fills for each table.</summary>
        public static string NameColumn(string table)
        {
            switch (table)
            {
                case "contact": case "systemuser": case "lead": return "fullname";
                case "list": return "listname";
                case "queueitem": return "title";
                case "email": return "subject";
                default: return "name";
            }
        }

        public readonly List<AttributeInfo> AccountAttributes = new List<AttributeInfo>
        {
            new AttributeInfo("accountid", "Account", "Uniqueidentifier") { IsPrimaryId = true },
            new AttributeInfo("name", "Account Name", "String") { IsPrimaryName = true },
            new AttributeInfo("telephone1", "Main Phone", "String"),
            new AttributeInfo("ownerid", "Owner", "Owner"),
            new AttributeInfo("statecode", "Status", "State"),
            new AttributeInfo("statuscode", "Status Reason", "Status"),
            new AttributeInfo("createdon", "Created On", "DateTime") { IsValidForCreate = false },
            new AttributeInfo("parentaccountidname", "Parent name", "String") { AttributeOf = "parentaccountid" },
            new AttributeInfo("opendeals", "Open Deals", "Integer") { SourceType = 2, IsValidForCreate = false },
            new AttributeInfo("opendeals_date", "Open Deals (Last Updated On)", "DateTime"),
            new AttributeInfo("openrevenue", "Open Revenue", "Money") { SourceType = 2, IsValidForCreate = false },
            new AttributeInfo("openrevenue_base", "Open Revenue (Base)", "Money") { SourceType = 2, IsValidForCreate = false },
            new AttributeInfo("entityimage", "Image", "Virtual") { TypeName = "ImageType" }
        };

        public readonly List<RelationshipInfo> Relationships = new List<RelationshipInfo>
        {
            new RelationshipInfo { SchemaName = "contact_customer_accounts", Kind = RelationshipKind.OneToMany, ReferencedTable = "account", ReferencingTable = "contact", ReferencingAttribute = "parentcustomerid" },
            new RelationshipInfo { SchemaName = "account_parent_account", Kind = RelationshipKind.OneToMany, ReferencedTable = "account", ReferencingTable = "account", ReferencingAttribute = "parentaccountid" },
            new RelationshipInfo { SchemaName = "accountleads_association", Kind = RelationshipKind.ManyToMany, Table1 = "account", Table2 = "lead", IntersectTable = "accountleads" }
        };

        public Exception Throw;

        public IReadOnlyList<TableInfo> GetTables(CancellationToken ct) => Tables;

        public TableInfo GetTable(string logicalName, CancellationToken ct)
        {
            if (Throw != null) throw Throw;
            return Tables.FirstOrDefault(t => string.Equals(t.LogicalName, logicalName, StringComparison.OrdinalIgnoreCase));
        }

        public IReadOnlyList<AttributeInfo> GetAttributes(string table, CancellationToken ct) =>
            table == "account" ? AccountAttributes : new List<AttributeInfo>();

        public IReadOnlyList<StatusOption> GetStatusOptions(string table, CancellationToken ct) =>
            table == "account" || table == "opportunity"
                ? new[] { new StatusOption(0, "Active", 1, "Active"), new StatusOption(1, "Inactive", 2, "Inactive") }
                : table == "lead"
                    ? new[] { new StatusOption(0, "Open", 1, "New"), new StatusOption(1, "Qualified", 3, "Qualified"), new StatusOption(2, "Disqualified", 4, "Lost") }
                    : new StatusOption[0];

        public IReadOnlyList<RelationshipInfo> GetRelationships(string table, CancellationToken ct) =>
            Relationships.Where(r => new[] { r.ReferencedTable, r.ReferencingTable, r.Table1, r.Table2 }
                .Any(t => string.Equals(t, table, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>An in-memory record store. Values are plain .NET objects; statuscode is stored as an int.</summary>
    internal sealed class FakeRecords : IRecordService
    {
        public Exception Throw;
        public int RetrieveCalls;
        public readonly Dictionary<Guid, RecordValues> Store = new Dictionary<Guid, RecordValues>();
        public readonly HashSet<string> Links = new HashSet<string>();
        public readonly List<string> Calls = new List<string>();
        public Func<string, object> Rollup = column => 7;

        public FakeRecords()
        {
            Add("account", Samples.ContosoId, "Contoso Ltd.", ("telephone1", "555-0100"), ("statecode", 0), ("statuscode", 1), ("opendeals", 3));
            Add("contact", Samples.ContactId, "Yvonne McKay");
        }

        public RecordValues Add(string table, Guid id, string name, params (string Key, object Value)[] values)
        {
            var v = new RecordValues(new RecordReference(table, id, name));
            var nameColumn = FakeMetadata.NameColumn(table);
            v.Raw[nameColumn] = name;
            v.Display[nameColumn] = name;
            foreach (var (key, value) in values)
            {
                v.Raw[key] = value;
                v.Display[key] = value?.ToString() ?? "";
            }
            Store[id] = v;
            return v;
        }

        public IReadOnlyList<RecordReference> SearchRecords(TableInfo table, string text, int top, CancellationToken ct) =>
            new[] { new RecordReference(table.LogicalName, Samples.ContosoId, "Contoso Ltd.") };

        public RecordSnapshot Retrieve(TableInfo table, Guid id, CancellationToken ct)
        {
            RetrieveCalls++;
            if (Throw != null) throw Throw;
            return new RecordSnapshot(new RecordReference(table.LogicalName, id, "Contoso Ltd."), new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("name", "Contoso Ltd."),
                new KeyValuePair<string, string>("accountid", id.ToString())
            });
        }

        public RecordValues RetrieveValues(TableInfo table, Guid id, IEnumerable<string> columns, CancellationToken ct)
        {
            RetrieveCalls++;
            if (Throw != null) throw Throw;
            if (!Store.TryGetValue(id, out var stored) || stored.Record.TableLogicalName != table.LogicalName)
                throw new DataverseOperationException($"{table.LogicalName} With Id = {id} Does Not Exist", "0x80040217");
            if (columns == null) return stored;
            var copy = new RecordValues(stored.Record);
            foreach (var c in columns)
            {
                if (stored.Raw.TryGetValue(c, out var raw)) copy.Raw[c] = raw;
                if (stored.Display.TryGetValue(c, out var d)) copy.Display[c] = d;
            }
            return copy;
        }

        public Guid Create(string table, IDictionary<string, object> values, CancellationToken ct)
        {
            Calls.Add("Create " + table);
            var id = Guid.NewGuid();
            values.TryGetValue(table == "contact" ? "fullname" : "name", out var name);
            Add(table, id, name as string, values.Select(kv => (kv.Key, kv.Value)).ToArray());
            return id;
        }

        public void SetState(string table, Guid id, int state, int status, CancellationToken ct)
        {
            Calls.Add($"SetState {state}:{status}");
            var v = Store[id];
            v.Raw["statecode"] = state;
            v.Raw["statuscode"] = status;
            v.Display["statecode"] = state.ToString();
            v.Display["statuscode"] = status.ToString();
        }

        public void Delete(string table, Guid id, CancellationToken ct)
        {
            Calls.Add("Delete " + id);
            Store.Remove(id);
        }

        private static string Key(RelationshipInfo r, RecordReference a, RecordReference b)
        {
            var ids = new[] { a.Id, b.Id }.OrderBy(g => g).ToArray();
            return r.SchemaName + ":" + ids[0] + ":" + ids[1];
        }

        public void Associate(RelationshipInfo r, RecordReference a, RecordReference b, CancellationToken ct)
        {
            Calls.Add("Associate " + r.SchemaName);
            Links.Add(Key(r, a, b));
        }

        public void Disassociate(RelationshipInfo r, RecordReference a, RecordReference b, CancellationToken ct)
        {
            Calls.Add("Disassociate " + r.SchemaName);
            Links.Remove(Key(r, a, b));
        }

        public bool AreAssociated(RelationshipInfo r, RecordReference a, RecordReference b, CancellationToken ct) => Links.Contains(Key(r, a, b));

        public string CalculateRollup(RecordReference record, string column, CancellationToken ct)
        {
            Calls.Add("Rollup " + column);
            var value = Rollup(column);
            Store[record.Id].Raw[column] = value;
            Store[record.Id].Display[column] = value?.ToString();
            return value?.ToString();
        }

        /// <summary>Answers FetchXML queries; tests set it to return the rows a query should see.</summary>
        public Func<string, IReadOnlyList<QueryRow>> OnQuery = fetch => new QueryRow[0];
        public readonly List<string> Queries = new List<string>();

        public IReadOnlyList<QueryRow> Query(string fetchXml, CancellationToken ct)
        {
            Queries.Add(fetchXml);
            return OnQuery(fetchXml);
        }
    }

    internal sealed class FakeOperations : IOperationsService
    {
        public readonly List<string> Calls = new List<string>();
        public Action<string> OnCall = s => { };
        private void Log(string s) { Calls.Add(s); OnCall(s); }

        public Guid AddToQueue(RecordReference target, Guid queueId, Guid? sourceQueueId, CancellationToken ct) { Log($"AddToQueue {queueId} from {sourceQueueId}"); return Guid.NewGuid(); }
        public void PickFromQueue(Guid queueItemId, Guid workerId, bool removeQueueItem, CancellationToken ct) => Log($"Pick {workerId} {removeQueueItem}");
        public void ReleaseToQueue(Guid queueItemId, CancellationToken ct) => Log("Release");
        public void RemoveFromQueue(Guid queueItemId, CancellationToken ct) => Log("RemoveFromQueue");
        public IReadOnlyList<RecordReference> QualifyLead(Guid leadId, bool acct, bool contact, bool opp, int status, CancellationToken ct)
        {
            Log($"Qualify {acct} {contact} {opp} {status}");
            var created = new List<RecordReference>();
            if (acct) created.Add(new RecordReference("account", Guid.NewGuid(), "New account"));
            if (contact) created.Add(new RecordReference("contact", Guid.NewGuid(), "New contact"));
            return created;
        }
        public void ApplyRoutingRule(RecordReference target, CancellationToken ct) => Log("Route");
        public void AddListMember(Guid listId, Guid memberId, CancellationToken ct) => Log("AddMember " + memberId);
        public void RemoveListMember(Guid listId, Guid memberId, CancellationToken ct) => Log("RemoveMember " + memberId);
        public void CopyListMembers(Guid src, Guid tgt, CancellationToken ct) => Log("CopyMembers");
        public void AddItemToCampaign(Guid campaignId, RecordReference item, CancellationToken ct) => Log("AddToCampaign");
        public Guid CreateEmail(RecordReference from, IReadOnlyList<RecordReference> to, string subject, string body, CancellationToken ct) { Log($"CreateEmail {to.Count} {body}"); return Guid.NewGuid(); }
        public void SendEmail(Guid emailId, bool issueSend, CancellationToken ct) => Log("SendEmail " + issueSend);
        public void AddTeamMembers(Guid teamId, IReadOnlyList<Guid> ids, CancellationToken ct) => Log("AddTeamMembers " + ids.Count);
        public void RemoveTeamMembers(Guid teamId, IReadOnlyList<Guid> ids, CancellationToken ct) => Log("RemoveTeamMembers " + ids.Count);
        public void SetProcess(RecordReference target, Guid processId, CancellationToken ct) => Log("SetProcess " + processId);
        public void RecalculateGoal(Guid goalId, CancellationToken ct) => Log("RecalculateGoal");
    }

    internal sealed class FakeSecurity : ISecurityService
    {
        public readonly Dictionary<Guid, AccessRights> Shares = new Dictionary<Guid, AccessRights>();
        public AccessRights FromRoles = AccessRights.Read;
        public readonly List<string> Calls = new List<string>();

        public IReadOnlyList<ShareEntry> GetExplicitShares(RecordReference record, CancellationToken ct) =>
            Shares.Select(kv => new ShareEntry(new RecordReference("systemuser", kv.Key, "Someone"), kv.Value)).ToList();

        public AccessRights GetEffectiveAccess(RecordReference record, RecordReference principal, CancellationToken ct) =>
            FromRoles | (Shares.TryGetValue(principal.Id, out var r) ? r : AccessRights.None);

        public void SetShare(RecordReference record, RecordReference principal, AccessRights rights, bool alreadyShared, CancellationToken ct)
        {
            Calls.Add((alreadyShared ? "Modify " : "Grant ") + rights);
            Shares[principal.Id] = rights;
        }

        public void RevokeShare(RecordReference record, RecordReference principal, CancellationToken ct)
        {
            Calls.Add("Revoke");
            Shares.Remove(principal.Id);
        }

        public IReadOnlyList<RoleAssignment> GetUserRoles(Guid userId, CancellationToken ct) => new[]
        {
            new RoleAssignment { RoleName = "Salesperson", BusinessUnit = "Contoso" },
            new RoleAssignment { RoleName = "Basic User", BusinessUnit = "Contoso", ViaTeam = "Sales Team" }
        };

        public IReadOnlyList<TeamMembership> GetUserTeams(Guid userId, CancellationToken ct) => new[]
        {
            new TeamMembership { TeamName = "Contoso", TeamType = "Owner", IsDefault = true },
            new TeamMembership { TeamName = "Sales Team", TeamType = "Owner" }
        };

        public Guid GetCurrentUserId(CancellationToken ct) => Samples.UserId;
    }

    /// <summary>A configurable implemented action for coordinator and safety tests.</summary>
    internal sealed class StubAction : ActionBase
    {
        public string IdValue = "test.stub";
        public RiskLevel Risk = RiskLevel.Medium;
        public bool Destructive;
        public SupportStatus Status = SupportStatus.Supported;
        public Func<ActionContext, CancellationToken, Task<ActionResult>> Run = (c, t) => Task.FromResult(ActionResult.Succeeded("done"));
        public Func<ActionContext, ValidationResult> Check = c => new ValidationResult();
        public RetryPolicy Retry = RetryPolicy.VerifyFirst;
        public List<InputField> Fields = new List<InputField> { new InputField("name", "Name", InputKind.Text) };

        public override string Id => IdValue;
        public override string Name => "Stub Action";
        public override string Category => "Tests";
        public override string Description => "For tests";
        public override RiskLevel RiskLevel => Risk;
        public override bool IsDestructive => Destructive;
        public override SupportStatus SupportStatus => Status;
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override RetryPolicy RetryPolicy => Retry;

        public override Task<ValidationResult> ValidateAsync(ActionContext context, CancellationToken ct) => Task.FromResult(Check(context));
        public override Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken ct) => Run(context, ct);
    }

    internal static class Samples
    {
        public static readonly Guid ContosoId = new Guid("9a1b5c3e-0000-4d6f-8a21-1234567a7a21");
        public static readonly Guid ContactId = new Guid("1c2d3e4f-0000-4d6f-8a21-1234567a0c0c");
        public static readonly Guid UserId = new Guid("5e5e5e5e-0000-4d6f-8a21-1234567a0005");

        public static RecordReference Contoso => new RecordReference("account", ContosoId, "Contoso Ltd.");
        public static RecordReference Yvonne => new RecordReference("contact", ContactId, "Yvonne McKay");
        public static RecordReference User => new RecordReference("systemuser", UserId, "Alex Wu");

        public static EnvironmentInfo Dev(bool production = false) =>
            new EnvironmentInfo("VNETIX DEV", "vnetixdev", "https://vnetixdev.crm.dynamics.com", production);

        public static ActionContext Context(ActionInputs inputs, bool connected = true, FakeMetadata metadata = null, FakeRecords records = null, FakeSecurity security = null, FakeOperations operations = null) =>
            connected
                ? new ActionContext(inputs, Dev(), new DataverseServices(metadata ?? new FakeMetadata(), records ?? new FakeRecords(), security ?? new FakeSecurity(), operations ?? new FakeOperations()))
                : new ActionContext(inputs, null, null);

        public static ActionInputs ViewInputs()
        {
            var inputs = new ActionInputs();
            inputs.Set(ViewRecordAction.TableKey, "account");
            inputs.Set(ViewRecordAction.RecordKey, new RecordReference("account", ContosoId, "Contoso Ltd."));
            return inputs;
        }

        public static PlannedAction Planned() => new PlannedAction("test.planned", "Planned Thing", ActionCategories.Utilities,
            "Not built yet.", RiskLevel.Medium, SupportStatus.Supported, "Some request.");

        public static ValidationResult Passing() => new ValidationResult().Passed("ok");

        public static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();
    }
}
