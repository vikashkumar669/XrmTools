using System;
using System.Collections.Generic;
using System.Linq;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Tests
{
    /// <summary>Phase 3 and 4 actions: queues, processes, marketing, email, teams, roles and utilities.</summary>
    public static class BusinessActionTests
    {
        private static readonly Guid ListId = new Guid("11111111-0000-4d6f-8a21-000000000001");
        private static readonly Guid QueueId = new Guid("22222222-0000-4d6f-8a21-000000000002");
        private static readonly Guid OtherQueueId = new Guid("22222222-0000-4d6f-8a21-000000000003");
        private static readonly Guid LeadId = new Guid("33333333-0000-4d6f-8a21-000000000004");
        private static readonly Guid TeamId = new Guid("44444444-0000-4d6f-8a21-000000000005");
        private static readonly Guid EmailId = new Guid("55555555-0000-4d6f-8a21-000000000006");

        private static QueryRow Row(string table, Guid id, params (string Key, object Value)[] values)
        {
            var row = new QueryRow(table, id);
            foreach (var (k, v) in values)
            {
                row.Raw[k] = v;
                row.Display[k] = v?.ToString() ?? "";
            }
            return row;
        }

        private static ValidationResult Validate(IDataverseAction action, ActionContext ctx) => Samples.Run(ValidationPipeline.RunAsync(action, ctx, default));
        private static string Errors(ValidationResult r) => string.Join("; ", r.Errors.Select(e => e.Message));

        // ---------------------------------------------------------------- Marketing lists

        private static ActionInputs ListInputs(string memberTable, RecordReference member)
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.RecordKey, new RecordReference("list", ListId, "Spring list"));
            inputs.Set(MarketingListActionBase.MemberTableKey, memberTable);
            inputs.Set(MarketingListActionBase.MemberKey, member);
            return inputs;
        }

        [Test]
        public static void AddListMember_AddsAndConfirms()
        {
            var records = new FakeRecords();
            records.Add("list", ListId, "Spring list", ("type", false), ("createdfromcode", 2), ("lockstatus", false), ("statecode", 0));
            var ops = new FakeOperations();
            var added = false;
            ops.OnCall = s => added |= s.StartsWith("AddMember");
            records.OnQuery = f => f.Contains("listmember") && added ? new[] { Row("listmember", Guid.NewGuid()) } : new QueryRow[0];
            var action = new AddListMemberAction();
            var ctx = Samples.Context(ListInputs("contact", Samples.Yvonne), records: records, operations: ops);

            var validation = Validate(action, ctx);
            Assert.False(validation.HasErrors, Errors(validation));
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.Equal("AddMember " + Samples.ContactId, ops.Calls.Single());
        }

        [Test]
        public static void AddListMember_RejectsDynamicListsAndWrongMemberType()
        {
            var records = new FakeRecords();
            records.Add("list", ListId, "Spring list", ("type", true), ("createdfromcode", 2), ("statecode", 0));
            var action = new AddListMemberAction();
            Assert.Contains("dynamic list", Errors(Validate(action, Samples.Context(ListInputs("contact", Samples.Yvonne), records: records))));

            records.Add("list", ListId, "Spring list", ("type", false), ("createdfromcode", 1), ("statecode", 0));
            Assert.Contains("holds account records", Errors(Validate(action, Samples.Context(ListInputs("contact", Samples.Yvonne), records: records))));
        }

        [Test]
        public static void RemoveListMember_RequiresMembership()
        {
            var records = new FakeRecords();
            records.Add("list", ListId, "Spring list", ("type", false), ("createdfromcode", 2), ("statecode", 0));
            var validation = Validate(new RemoveListMemberAction(), Samples.Context(ListInputs("contact", Samples.Yvonne), records: records));
            Assert.Contains("isn't on this list", Errors(validation));
        }

        // ---------------------------------------------------------------- Qualify lead

        private static ActionInputs LeadInputs(bool account, bool contact)
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.RecordKey, new RecordReference("lead", LeadId, "Test Lead"));
            inputs.Set(QualifyLeadAction.AccountKey, account);
            inputs.Set(QualifyLeadAction.ContactKey, contact);
            inputs.Set(QualifyLeadAction.OpportunityKey, false);
            inputs.Set(QualifyLeadAction.StatusKey, "3");
            return inputs;
        }

        [Test]
        public static void QualifyLead_OffersQualifiedStatusesOnly()
        {
            var options = Samples.Run(new QualifyLeadAction().GetOptionsAsync(QualifyLeadAction.StatusKey, Samples.Context(new ActionInputs()), default));
            Assert.Equal("3", string.Join(",", options.Select(o => o.Value)));
        }

        [Test]
        public static void QualifyLead_NeedsCompanyForAccount_AndReportsCreatedRecords()
        {
            var records = new FakeRecords();
            records.Add("lead", LeadId, "Test Lead", ("statecode", 0), ("lastname", "Lead"), ("companyname", ""));
            var action = new QualifyLeadAction();
            Assert.Contains("no company name", Errors(Validate(action, Samples.Context(LeadInputs(true, true), records: records))));

            var ops = new FakeOperations();
            var ctx = Samples.Context(LeadInputs(false, true), records: records, operations: ops);
            var validation = Validate(action, ctx);
            Assert.False(validation.HasErrors, Errors(validation));
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal("Qualify False True False 3", ops.Calls.Single());
            Assert.True(result.Details.Any(d => d.Key == "Created contact"), "created contact is listed");
        }

        [Test]
        public static void QualifyLead_RejectsClosedLead()
        {
            var records = new FakeRecords();
            records.Add("lead", LeadId, "Test Lead", ("statecode", 1));
            Assert.Contains("already qualified", Errors(Validate(new QualifyLeadAction(), Samples.Context(LeadInputs(false, false), records: records))));
        }

        // ---------------------------------------------------------------- Queues

        private static ActionInputs QueueInputs()
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, "account");
            inputs.Set(RecordActionBase.RecordKey, Samples.Contoso);
            inputs.Set(AddToQueueAction.QueueKey, new RecordReference("queue", QueueId, "Support"));
            return inputs;
        }

        [Test]
        public static void AddToQueue_RejectsSameQueue_AndMovesFromAnother()
        {
            var records = new FakeRecords();
            records.Add("queue", QueueId, "Support");
            var action = new AddToQueueAction();

            records.OnQuery = f => new[] { Row("queueitem", Guid.NewGuid(), ("queueid", QueueId)) };
            Assert.Contains("already in Support", Errors(Validate(action, Samples.Context(QueueInputs(), records: records))));

            var ops = new FakeOperations();
            var moved = false;
            ops.OnCall = s => moved = true;
            records.OnQuery = f => new[] { Row("queueitem", Guid.NewGuid(), ("queueid", moved ? QueueId : OtherQueueId)) };
            var ctx = Samples.Context(QueueInputs(), records: records, operations: ops);
            var validation = Validate(action, ctx);
            Assert.False(validation.HasErrors, Errors(validation));
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.Equal($"AddToQueue {QueueId} from {OtherQueueId}", ops.Calls.Single());
        }

        // ---------------------------------------------------------------- Teams and roles

        private static ActionInputs TeamInputs()
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.RecordKey, new RecordReference("team", TeamId, "Test Team"));
            inputs.Set(TeamMemberActionBase.UserKey, Samples.User);
            return inputs;
        }

        [Test]
        public static void AddTeamMember_RejectsDefaultAndEntraTeams()
        {
            var records = new FakeRecords();
            records.Add("systemuser", Samples.UserId, "Alex Wu", ("isdisabled", false));
            var action = new AddTeamMemberAction();
            records.Add("team", TeamId, "Test Team", ("teamtype", 0), ("isdefault", true));
            Assert.Contains("default team", Errors(Validate(action, Samples.Context(TeamInputs(), records: records))));
            records.Add("team", TeamId, "Test Team", ("teamtype", 2), ("isdefault", false));
            Assert.Contains("Entra group", Errors(Validate(action, Samples.Context(TeamInputs(), records: records))));
            records.Add("team", TeamId, "Test Team", ("teamtype", 0), ("isdefault", false));
            var validation = Validate(action, Samples.Context(TeamInputs(), records: records));
            Assert.False(validation.HasErrors, Errors(validation));
        }

        [Test]
        public static void AssignRole_OffersOnlyUnheldRolesOfTheBusinessUnit()
        {
            var bu = Guid.NewGuid();
            var held = Guid.NewGuid();
            var other = Guid.NewGuid();
            var records = new FakeRecords();
            records.Add("systemuser", Samples.UserId, "Alex Wu", ("businessunitid", bu), ("isdisabled", false));
            records.OnQuery = f => f.Contains("systemuserroles")
                ? new[] { Row("role", held, ("name", "Salesperson")) }
                : new[] { Row("role", held, ("name", "Salesperson")), Row("role", other, ("name", "Marketing")) };
            var inputs = new ActionInputs();
            inputs.Set(PrincipalActionBase.PrincipalTypeKey, "systemuser");
            inputs.Set(PrincipalActionBase.PrincipalKey, Samples.User);
            var ctx = Samples.Context(inputs, records: records);

            var assign = Samples.Run(new AssignRoleAction().GetOptionsAsync(RoleActionBase.RoleKey, ctx, default));
            Assert.Equal("Marketing", string.Join(",", assign.Select(o => o.Label)));
            var remove = Samples.Run(new RemoveRoleAction().GetOptionsAsync(RoleActionBase.RoleKey, ctx, default));
            Assert.Equal("Salesperson", string.Join(",", remove.Select(o => o.Label)));

            inputs.Set(RoleActionBase.RoleKey, held.ToString());
            Assert.Contains("isn't available", Errors(Validate(new AssignRoleAction(), ctx)));
        }

        // ---------------------------------------------------------------- Email

        [Test]
        public static void EmailTeam_SkipsDisabledAndAddresslessMembers_AndEncodesTheBody()
        {
            var records = new FakeRecords();
            records.Add("team", TeamId, "Test Team");
            records.OnQuery = f => new[]
            {
                Row("systemuser", Guid.NewGuid(), ("fullname", "A"), ("internalemailaddress", "a@contoso.com"), ("isdisabled", false)),
                Row("systemuser", Guid.NewGuid(), ("fullname", "B"), ("internalemailaddress", ""), ("isdisabled", false)),
                Row("systemuser", Guid.NewGuid(), ("fullname", "C"), ("internalemailaddress", "c@contoso.com"), ("isdisabled", true))
            };
            var ops = new FakeOperations();
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.RecordKey, new RecordReference("team", TeamId, "Test Team"));
            inputs.Set(EmailTeamAction.SubjectKey, "Hello");
            inputs.Set(EmailTeamAction.BodyKey, "Line 1\r\n<b>Line 2</b>");
            inputs.Set(EmailTeamAction.ModeKey, EmailTeamAction.ModeDraft);
            var ctx = Samples.Context(inputs, records: records, operations: ops);
            var action = new EmailTeamAction();

            var validation = Validate(action, ctx);
            Assert.False(validation.HasErrors, Errors(validation));
            Assert.True(validation.Items.Any(i => i.Message.Contains("2 member(s) are disabled")), "skipped members are reported");
            Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal("CreateEmail 1 Line 1<br/>&lt;b&gt;Line 2&lt;/b&gt;", ops.Calls.Single());
        }

        [Test]
        public static void SendEmail_RequiresDraftWithRecipients_AndNeverRetries()
        {
            var records = new FakeRecords();
            records.Add("email", EmailId, "Test", ("statecode", 0), ("statuscode", 1));
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.RecordKey, new RecordReference("email", EmailId, "Test"));
            inputs.Set(SendEmailAction.DeliverKey, false);
            var action = new SendEmailAction();
            Assert.Equal(RetryPolicy.Never, action.RetryPolicy);
            Assert.Contains("no To, Cc or Bcc", Errors(Validate(action, Samples.Context(inputs, records: records))));

            records.OnQuery = f => new[] { Row("activityparty", Guid.NewGuid()) };
            var ops = new FakeOperations();
            var ctx = Samples.Context(inputs, records: records, operations: ops);
            var validation = Validate(action, ctx);
            Assert.False(validation.HasErrors, Errors(validation));
            Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal("SendEmail False", ops.Calls.Single());
        }

        // ---------------------------------------------------------------- Utilities

        [Test]
        public static void FetchXml_CapsRowsAndRejectsBadXml()
        {
            var capped = FetchXmlQueryAction.Normalize("<fetch top='5000'><entity name='account'/></fetch>", out var table, out var error);
            Assert.Equal("account", table);
            Assert.Contains("top=\"50\"", capped);
            var added = FetchXmlQueryAction.Normalize("<fetch><entity name='account'/></fetch>", out _, out _);
            Assert.Contains("top=\"50\"", added);
            var aggregate = FetchXmlQueryAction.Normalize("<fetch aggregate='true'><entity name='account'/></fetch>", out _, out _);
            Assert.False(aggregate.Contains("top="), "aggregate queries aren't capped");
            Assert.True(FetchXmlQueryAction.Normalize("<fetch><entity", out _, out error) == null, "bad XML is rejected");
            Assert.Contains("valid XML", error);
            Assert.True(FetchXmlQueryAction.Normalize("<fetch/>", out _, out error) == null, "entity required");
        }

        [Test]
        public static void RecordLink_BuildsWebAndMobileLinks()
        {
            var ctx = Samples.Context(Samples.ViewInputs());
            var result = Samples.Run(new RecordLinkAction().ExecuteAsync(ctx, default));
            Assert.Contains("ms-dynamicsxrm://?pagetype=entity&etn=account&id=" + Samples.ContosoId, result.Details.Single(d => d.Key == "Mobile app").Value);
            Assert.Contains("vnetixdev.crm.dynamics.com", result.Details.Single(d => d.Key == "Browser").Value);
        }

        [Test]
        public static void KnownErrors_GetSpecificGuidance()
        {
            Assert.Contains("duplicate detection rule", ExecutionCoordinator.KnownError("0x80048533").Cause);
            Assert.Contains("privilege", ExecutionCoordinator.KnownError("0x80040220").Cause);
            Assert.Contains("Dataverse rejected the request", ExecutionCoordinator.KnownError("0x12345678").Cause);
            Assert.Contains("Dataverse rejected the request", ExecutionCoordinator.KnownError(null).Cause);
        }

        [Test]
        public static void SetProcess_ListsOnlyFlowsForTheTable()
        {
            var records = new FakeRecords();
            records.OnQuery = f => new[]
            {
                Row("workflow", Guid.NewGuid(), ("name", "Lead to Opportunity"), ("primaryentity", "lead")),
                Row("workflow", Guid.NewGuid(), ("name", "Phone to Case"), ("primaryentity", "incident"))
            };
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, "lead");
            var options = Samples.Run(new SetProcessAction().GetOptionsAsync(SetProcessAction.ProcessKey, Samples.Context(inputs, records: records), default));
            Assert.Equal("Lead to Opportunity", string.Join(",", options.Select(o => o.Label)));
            Assert.False(records.Queries.Single().Contains("primaryentity' operator"), "primaryentity isn't filtered in FetchXML");
        }

        // ---------------------------------------------------------------- Insight utilities

        private static ActionInputs AccountInputs()
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, "account");
            inputs.Set(RecordActionBase.RecordKey, Samples.Contoso);
            return inputs;
        }

        [Test]
        public static void CompareRecords_ListsOnlyRealDifferences()
        {
            var records = new FakeRecords();
            var copyId = Guid.NewGuid();
            records.Add("account", copyId, "Contoso Ltd.", ("telephone1", "555-0199"), ("statecode", 0), ("statuscode", 1), ("opendeals", 3), ("modifiedon", "today"));
            var inputs = AccountInputs();
            inputs.Set(CompareRecordsAction.SecondKey, new RecordReference("account", copyId, "Contoso Ltd."));
            var action = new CompareRecordsAction();
            var ctx = Samples.Context(inputs, records: records);

            var validation = Validate(action, ctx);
            Assert.False(validation.HasErrors, Errors(validation));
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.Equal(1, result.Details.Count); // telephone1 only: modifiedon is a system column
            Assert.Contains("555-0100", result.Details[0].Value);
            Assert.Contains("555-0199", result.Details[0].Value);
        }

        [Test]
        public static void CompareRecords_SameRecordTwice_IsBlocked()
        {
            var inputs = AccountInputs();
            inputs.Set(CompareRecordsAction.SecondKey, Samples.Contoso);
            var validation = Validate(new CompareRecordsAction(), Samples.Context(inputs));
            Assert.Contains("two different records", Errors(validation));
        }

        [Test]
        public static void RecordJson_EscapesValues()
        {
            var v = new RecordValues(Samples.Contoso);
            v.Display["description"] = "Line \"one\"\r\nback\\slash";
            v.Display["empty"] = "";
            var json = RecordJsonAction.ToJson(v);
            Assert.Contains("\"description\": \"Line \\\"one\\\"\\r\\nback\\\\slash\"", json);
            Assert.False(json.Contains("\"empty\""), "empty columns are left out");
            Assert.Contains("\"@table\": \"account\"", json);
        }

        [Test]
        public static void CountRecords_SumsStatusGroups_AndReportsTheLimit()
        {
            var records = new FakeRecords();
            records.OnQuery = f => new[] { Row("account", Guid.Empty, ("total", 7), ("state", "Active")), Row("account", Guid.Empty, ("total", 3), ("state", "Inactive")) };
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, "account");
            var action = new CountRecordsAction();
            var result = Samples.Run(action.ExecuteAsync(Samples.Context(inputs, records: records), default));
            Assert.Equal("10", result.Details.Single(d => d.Key == "Total").Value);
            Assert.Equal("7", result.Details.Single(d => d.Key == "Status: Active").Value);
            Assert.Contains("aggregate='count'", records.Queries.Single());

            records.OnQuery = f => throw new DataverseOperationException("AggregateQueryRecordLimit exceeded", "0x8004E023");
            var big = Samples.Run(action.ExecuteAsync(Samples.Context(inputs, records: records), default));
            Assert.Equal(OutcomeStatus.Succeeded, big.Status);
            Assert.Contains("more than 50,000", big.Summary);
        }

        [Test]
        public static void CheckAccess_ListsEachRight()
        {
            var security = new FakeSecurity { FromRoles = AccessRights.Read | AccessRights.Write };
            var inputs = AccountInputs();
            inputs.Set(PrincipalActionBase.PrincipalTypeKey, "systemuser");
            inputs.Set(PrincipalActionBase.PrincipalKey, Samples.User);
            var action = new CheckAccessAction();
            var ctx = Samples.Context(inputs, security: security);
            var validation = Validate(action, ctx);
            Assert.False(validation.HasErrors, Errors(validation));
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal("✓ Yes", result.Details.Single(d => d.Key == "Write").Value);
            Assert.Equal("✕ No", result.Details.Single(d => d.Key == "Delete").Value);
        }

        [Test]
        public static void AuditHistory_NoEntries_ExplainsWhy()
        {
            var records = new FakeRecords();
            var action = new AuditHistoryAction();
            var result = Samples.Run(action.ExecuteAsync(Samples.Context(AccountInputs(), records: records), default));
            Assert.Contains("no audit entries", result.Summary);
            Assert.True(result.Steps.Any(s => s.Message.Contains("Auditing may be off")));
            Assert.Contains($"value='{Samples.ContosoId}'", records.Queries.Single());
        }

        [Test]
        public static void EnvironmentDetails_ShowsSettings()
        {
            var records = new FakeRecords();
            records.OnQuery = f => f.Contains("'organization'")
                ? new[] { Row("organization", Guid.NewGuid(), ("name", "Contoso Org"), ("isauditenabled", true), ("plugintracelogsetting", 1), ("maxuploadfilesize", 5242880)) }
                : new[] { Row("x", Guid.Empty, ("n", 12)) };
            var result = Samples.Run(new EnvironmentDetailsAction().ExecuteAsync(Samples.Context(new ActionInputs(), records: records), default));
            Assert.Equal("On", result.Details.Single(d => d.Key == "Auditing").Value);
            Assert.Equal("Exceptions", result.Details.Single(d => d.Key == "Plug-in trace log").Value);
            Assert.Equal("5 MB", result.Details.Single(d => d.Key == "Max upload file size").Value);
            Assert.Equal("12", result.Details.Single(d => d.Key == "Active licensed users").Value);
        }

        [Test]
        public static void TableDetails_SummarisesMetadata()
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, "account");
            var result = Samples.Run(new TableDetailsAction().ExecuteAsync(Samples.Context(inputs), default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.Equal("account", result.Details.Single(d => d.Key == "Logical name").Value);
            Assert.True(result.Details.Any(d => d.Key.StartsWith("Column type: ")));
        }

        // ---------------------------------------------------------------- Catalogue

        [Test]
        public static void Catalogue_BuildsAllSpecActions_AndBlocksInfeasibleOnes()
        {
            var registry = BuiltInActions.CreateRegistry();
            var launchable = registry.All.Where(ActionRegistry.IsLaunchable).ToList();
            Assert.Equal(39, launchable.Count);
            foreach (var id in new[] { "utilities.geocode", "utilities.functions", "utilities.encrypt", "utilities.initiatinguser" })
            {
                var a = registry.Find(id);
                Assert.Equal("Not supported", ActionRegistry.CatalogueStatus(a));
                Assert.False(ActionRegistry.IsLaunchable(a), id + " can't be launched");
            }
            Assert.Equal("Planned", ActionRegistry.CatalogueStatus(registry.Find("processes.setstage")));
            foreach (var a in launchable)
            {
                Assert.True(a.Inputs != null && a.Limitations != null && !string.IsNullOrEmpty(a.ApiApproach), a.Id + " documents itself");
            }
        }
    }
}
