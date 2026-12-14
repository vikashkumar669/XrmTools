using System;
using System.Linq;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Flow;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Tests
{
    public static class ClonePlannerTests
    {
        [Test]
        public static void Plan_ExcludesSystemCalculatedAndUnwritableColumns()
        {
            var metadata = new FakeMetadata();
            var source = new FakeRecords().Store[Samples.ContosoId];
            source.Raw["createdon"] = DateTime.UtcNow;
            source.Raw["parentaccountidname"] = "Parent";
            source.Raw["accountid"] = Samples.ContosoId;
            source.Raw["ownerid"] = "someone";
            source.Raw["entityimage"] = new byte[3];
            source.Raw["opendeals_date"] = DateTime.UtcNow;
            var plan = ClonePlanner.Build(metadata.AccountAttributes, source);
            var included = plan.Included.Select(a => a.LogicalName).OrderBy(x => x).ToArray();
            Assert.Equal("name,telephone1", string.Join(",", included));
            foreach (var col in new[] { "accountid", "ownerid", "statecode", "statuscode", "createdon", "parentaccountidname", "opendeals", "entityimage", "opendeals_date" })
                Assert.True(plan.Excluded.Any(e => e.Attribute.LogicalName == col), col + " is excluded");
            Assert.True(plan.Excluded.All(e => !string.IsNullOrEmpty(e.Reason)), "every exclusion has a reason");
        }
    }

    public static class RecordActionTests
    {
        private static ActionInputs Record(string table = "account", Guid? id = null)
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, table);
            inputs.Set(RecordActionBase.RecordKey, new RecordReference(table, id ?? Samples.ContosoId, "Contoso Ltd."));
            return inputs;
        }

        [Test]
        public static void Clone_OffersCopyableColumns_AndCreatesTheCopy()
        {
            var records = new FakeRecords();
            var action = new CloneRecordAction();
            var inputs = Record();
            inputs.Set(CloneRecordAction.OwnerKey, CloneRecordAction.OwnerMe);
            var ctx = Samples.Context(inputs, records: records);
            var options = Samples.Run(action.GetOptionsAsync(CloneRecordAction.ColumnsKey, ctx, default));
            Assert.Equal(2, options.Count);
            inputs.Set(CloneRecordAction.ColumnsKey, options.Select(o => o.Value).ToArray());

            var validation = Samples.Run(ValidationPipeline.RunAsync(action, ctx, default));
            Assert.False(validation.HasErrors, string.Join("; ", validation.Errors.Select(e => e.Message)));

            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.Equal(3, records.Store.Count);
            var copy = records.Store.Values.Single(v => v.Record.Id != Samples.ContosoId && v.Record.TableLogicalName == "account");
            Assert.Equal("555-0100", copy.Raw["telephone1"]);
            Assert.False(copy.Raw.ContainsKey("statecode"), "status isn't copied");
            Assert.True(result.Details.Any(d => d.Key == "New record ID"));
        }

        [Test]
        public static void Clone_RejectsUnknownOrNoColumns()
        {
            var action = new CloneRecordAction();
            var inputs = Record();
            inputs.Set(CloneRecordAction.ColumnsKey, new string[0]);
            var r1 = Samples.Run(action.ValidateAsync(Samples.Context(inputs), default));
            Assert.True(r1.Errors.Any(e => e.InputKey == CloneRecordAction.ColumnsKey));
            inputs.Set(CloneRecordAction.ColumnsKey, new[] { "statecode" });
            var r2 = Samples.Run(action.ValidateAsync(Samples.Context(inputs), default));
            Assert.Contains("can't be copied", r2.Errors.Single().Message);
        }

        [Test]
        public static void SetState_ListsValidStatuses_BlocksSameStatusAndSpecialTables()
        {
            var action = new SetRecordStateAction();
            var inputs = Record();
            var ctx = Samples.Context(inputs);
            var options = Samples.Run(action.GetOptionsAsync(SetRecordStateAction.StatusKey, ctx, default));
            Assert.Equal("0:1,1:2", string.Join(",", options.Select(o => o.Value)));

            inputs.Set(SetRecordStateAction.StatusKey, "0:1");
            Assert.Contains("already has status", Samples.Run(action.ValidateAsync(ctx, default)).Errors.Single().Message);

            var opp = Record("opportunity");
            opp.Set(SetRecordStateAction.StatusKey, "1:2");
            Assert.Contains("specific request", Samples.Run(action.ValidateAsync(Samples.Context(opp), default)).Errors.Single().Message);
        }

        [Test]
        public static void SetState_UpdatesAndConfirms()
        {
            var records = new FakeRecords();
            var action = new SetRecordStateAction();
            var inputs = Record();
            inputs.SetChoice(SetRecordStateAction.StatusKey, "1:2", "Inactive · Inactive");
            var ctx = Samples.Context(inputs, records: records);
            Assert.False(Samples.Run(action.ValidateAsync(ctx, default)).HasErrors);
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.Equal(2, records.Store[Samples.ContosoId].Raw["statuscode"]);
            Assert.Contains("Inactive", result.Summary);
        }

        [Test]
        public static void SetState_TryParse()
        {
            Assert.True(SetRecordStateAction.TryParse("1:2", out var state, out var status));
            Assert.Equal(1, state);
            Assert.Equal(2, status);
            Assert.False(SetRecordStateAction.TryParse("x", out _, out _));
            Assert.False(SetRecordStateAction.TryParse(null, out _, out _));
        }

        [Test]
        public static void Delete_RemovesAndConfirms_MissingRecordFailsValidation()
        {
            var records = new FakeRecords();
            var action = new DeleteRecordAction();
            var ctx = Samples.Context(Record(), records: records);
            Assert.False(Samples.Run(action.ValidateAsync(ctx, default)).HasErrors);
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.False(records.Store.ContainsKey(Samples.ContosoId), "deleted");
            Assert.True(result.Steps.Any(s => s.Message.Contains("no longer exists")));
            Assert.True(Samples.Run(action.ValidateAsync(ctx, default)).HasErrors, "a missing record fails validation");
            Assert.Equal(ConfirmationLevel.TypeToConfirm, SafetyPolicy.For(action, Samples.Dev()));
        }

        [Test]
        public static void Rollup_ListsRollupColumns_AndRecalculates()
        {
            var records = new FakeRecords();
            var action = new RecalculateRollupAction();
            var inputs = Record();
            var ctx = Samples.Context(inputs, records: records);
            var options = Samples.Run(action.GetOptionsAsync(RecalculateRollupAction.ColumnKey, ctx, default));
            Assert.Equal("opendeals,openrevenue", string.Join(",", options.Select(o => o.Value).OrderBy(v => v)));  // not openrevenue_base
            inputs.Set(RecalculateRollupAction.ColumnKey, "telephone1");
            Assert.True(Samples.Run(action.ValidateAsync(ctx, default)).HasErrors, "non-rollup column");
            inputs.Set(RecalculateRollupAction.ColumnKey, "opendeals");
            Assert.False(Samples.Run(action.ValidateAsync(ctx, default)).HasErrors);
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal("3", result.Details.Single(d => d.Key == "Before").Value);
            Assert.Equal("7", result.Details.Single(d => d.Key == "After").Value);
        }
    }

    public static class SecurityActionTests
    {
        private static ActionInputs ShareInputs(params AccessRights[] rights)
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, "account");
            inputs.Set(RecordActionBase.RecordKey, Samples.Contoso);
            inputs.Set(PrincipalActionBase.PrincipalTypeKey, "systemuser");
            inputs.Set(PrincipalActionBase.PrincipalKey, Samples.User);
            foreach (var r in rights) inputs.Set(ShareRecordAction.RightKey(r), true);
            return inputs;
        }

        [Test]
        public static void Share_GrantsThenModifies_AndBlocksNoChange()
        {
            var security = new FakeSecurity();
            var action = new ShareRecordAction();
            var ctx = Samples.Context(ShareInputs(AccessRights.Read, AccessRights.Write), security: security);
            Assert.False(Samples.Run(ValidationPipeline.RunAsync(action, ctx, default)).HasErrors);
            var r1 = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, r1.Status);
            Assert.Equal("Grant Read, Write", security.Calls.Last());

            Assert.Contains("already has exactly", Samples.Run(action.ValidateAsync(ctx, default)).Errors.Single().Message);

            var ctx2 = Samples.Context(ShareInputs(AccessRights.Read), security: security);
            Samples.Run(action.ExecuteAsync(ctx2, default));
            Assert.Equal("Modify Read", security.Calls.Last());
        }

        [Test]
        public static void Share_RequiresARight_AndUserOwnedTable()
        {
            var action = new ShareRecordAction();
            Assert.Contains("at least one", Samples.Run(action.ValidateAsync(Samples.Context(ShareInputs()), default)).Errors.Single().Message);
            var metadata = new FakeMetadata();
            metadata.Tables[0].OwnershipType = "OrganizationOwned";
            Assert.Contains("can't be shared", Samples.Run(action.ValidateAsync(Samples.Context(ShareInputs(AccessRights.Read), metadata: metadata), default)).Errors.Single().Message);
        }

        [Test]
        public static void Share_DefaultsToRead_AndPrincipalFollowsTypeChoice()
        {
            var w = new OperationWizard(BuiltInActions.CreateRegistry());
            w.Open(ShareRecordAction.ActionId);
            Assert.True(w.Inputs.GetBool(ShareRecordAction.RightKey(AccessRights.Read)));
            Assert.False(w.Inputs.GetBool(ShareRecordAction.RightKey(AccessRights.Write)));
            Assert.Equal("systemuser", w.Inputs.GetText(PrincipalActionBase.PrincipalTypeKey));
            w.SetInput(PrincipalActionBase.PrincipalKey, Samples.User);
            w.SetInput(PrincipalActionBase.PrincipalTypeKey, "team", "A team");
            Assert.False(w.Inputs.HasValue(PrincipalActionBase.PrincipalKey), "a user doesn't fit a team input");
        }

        [Test]
        public static void Unshare_RevokesAndReportsRemainingAccess()
        {
            var security = new FakeSecurity();
            security.Shares[Samples.UserId] = AccessRights.Read | AccessRights.Write;
            var action = new UnshareRecordAction();
            var ctx = Samples.Context(ShareInputs(), security: security);
            Assert.False(Samples.Run(action.ValidateAsync(ctx, default)).HasErrors);
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Equal(OutcomeStatus.Succeeded, result.Status);
            Assert.Equal("Read", result.Details.Single(d => d.Key == "Remaining effective access").Value);
            Assert.Contains("nothing to remove", Samples.Run(action.ValidateAsync(ctx, default)).Errors.Single().Message);
        }

        [Test]
        public static void CheckRoles_ListsDirectAndTeamRoles()
        {
            var inputs = new ActionInputs();
            inputs.Set(CheckUserRolesAction.UserKey, Samples.User);
            var ctx = Samples.Context(inputs);
            var action = new CheckUserRolesAction();
            Assert.False(Samples.Run(ValidationPipeline.RunAsync(action, ctx, default)).HasErrors);
            var result = Samples.Run(action.ExecuteAsync(ctx, default));
            Assert.Contains("1 direct role(s), 1 role(s) through teams, 2 team(s)", result.Summary);
            Assert.Equal("Through team Sales Team · Contoso", result.Details.Single(d => d.Key == "Role: Basic User").Value);
            Assert.Equal(ConfirmationLevel.None, SafetyPolicy.For(action, Samples.Dev(production: true)));
        }

        [Test]
        public static void CheckRoles_RecordMustBeAUser()
        {
            var inputs = new ActionInputs();
            inputs.Set(CheckUserRolesAction.UserKey, Samples.Contoso);
            var result = Samples.Run(ValidationPipeline.RunAsync(new CheckUserRolesAction(), Samples.Context(inputs), default));
            Assert.True(result.HasErrors);
        }
    }

    public static class RelationshipActionTests
    {
        private static ActionInputs Inputs(string relationship, RecordReference a, RecordReference b)
        {
            var inputs = new ActionInputs();
            inputs.Set(RecordActionBase.TableKey, a.TableLogicalName);
            inputs.Set(RecordActionBase.RecordKey, a);
            inputs.Set(RelationshipActionBase.RelatedTableKey, b.TableLogicalName);
            inputs.Set(RelationshipActionBase.RelatedRecordKey, b);
            if (relationship != null) inputs.Set(RelationshipActionBase.RelationshipKey, relationship);
            return inputs;
        }

        [Test]
        public static void Options_OnlyRelationshipsBetweenTheTwoTables()
        {
            var ctx = Samples.Context(Inputs(null, Samples.Contoso, Samples.Yvonne));
            var options = Samples.Run(new AssociateRecordsAction().GetOptionsAsync(RelationshipActionBase.RelationshipKey, ctx, default));
            Assert.Equal("contact_customer_accounts", options.Single().Value);

            var self = Samples.Context(Inputs(null, Samples.Contoso, new RecordReference("account", Guid.NewGuid(), "Other")));
            Assert.Equal("account_parent_account", Samples.Run(new AssociateRecordsAction().GetOptionsAsync(RelationshipActionBase.RelationshipKey, self, default)).Single().Value);
        }

        [Test]
        public static void Associate_ThenDisassociate()
        {
            var records = new FakeRecords();
            var ctx = Samples.Context(Inputs("contact_customer_accounts", Samples.Contoso, Samples.Yvonne), records: records);
            var associate = new AssociateRecordsAction();
            var disassociate = new DisassociateRecordsAction();

            Assert.Contains("aren't linked", Samples.Run(disassociate.ValidateAsync(ctx, default)).Errors.Single().Message);
            var v = Samples.Run(associate.ValidateAsync(ctx, default));
            Assert.False(v.HasErrors);
            Assert.True(v.Items.Any(i => i.Message.Contains("Yvonne McKay") && i.Message.Contains("(the child)")), "explains which record gets the lookup");
            Assert.Equal(OutcomeStatus.Succeeded, Samples.Run(associate.ExecuteAsync(ctx, default)).Status);
            Assert.Contains("already linked", Samples.Run(associate.ValidateAsync(ctx, default)).Errors.Single().Message);

            Assert.False(Samples.Run(disassociate.ValidateAsync(ctx, default)).HasErrors);
            Assert.Equal(OutcomeStatus.Succeeded, Samples.Run(disassociate.ExecuteAsync(ctx, default)).Status);
            Assert.Equal(0, records.Links.Count);
        }

        [Test]
        public static void Associate_RejectsSameRecordAndWrongRelationship()
        {
            var action = new AssociateRecordsAction();
            var same = Samples.Run(action.ValidateAsync(Samples.Context(Inputs("account_parent_account", Samples.Contoso, Samples.Contoso)), default));
            Assert.Contains("two different records", same.Errors.Single().Message);
            var wrong = Samples.Run(action.ValidateAsync(Samples.Context(Inputs("account_parent_account", Samples.Contoso, Samples.Yvonne)), default));
            Assert.Contains("doesn't connect", wrong.Errors.Single().Message);
        }

        [Test]
        public static void FirstIsChild_FollowsLookupSide_SelfReferencingFirstIsParent()
        {
            var rels = new FakeMetadata().Relationships;
            Assert.True(rels[0].FirstIsChild("contact"));
            Assert.False(rels[0].FirstIsChild("account"));
            Assert.False(rels[1].FirstIsChild("account"));
            Assert.False(rels[2].FirstIsChild("account"));
        }

        [Test]
        public static void Wizard_ChangingEitherTable_ClearsRelationship()
        {
            var w = new OperationWizard(BuiltInActions.CreateRegistry());
            w.Open(AssociateRecordsAction.ActionId);
            w.SetInput("table", "account");
            w.SetInput("relatedTable", "contact");
            w.SetInput("relationship", "contact_customer_accounts", "contact_customer_accounts (one-to-many)");
            w.SetInput("relatedTable", "lead");
            Assert.False(w.Inputs.HasValue("relationship"));
            Assert.Equal(null, w.Inputs.LabelOf("relationship"));
        }
    }

    public static class CatalogueTests
    {
        [Test]
        public static void AllMvpActions_AreImplementedAndLaunchable()
        {
            var registry = BuiltInActions.CreateRegistry();
            foreach (var id in new[]
                     {
                         ViewRecordAction.ActionId, CloneRecordAction.ActionId, SetRecordStateAction.ActionId, DeleteRecordAction.ActionId,
                         ShareRecordAction.ActionId, UnshareRecordAction.ActionId, CheckUserRolesAction.ActionId,
                         AssociateRecordsAction.ActionId, DisassociateRecordsAction.ActionId, RecalculateRollupAction.ActionId
                     })
            {
                var action = registry.Find(id);
                Assert.True(action != null && ActionRegistry.IsLaunchable(action), id + " is launchable");
            }
        }

        [Test]
        public static void Wizard_RecordChange_ClearsCloneColumns()
        {
            var w = new OperationWizard(BuiltInActions.CreateRegistry());
            w.Open(CloneRecordAction.ActionId);
            w.SetInput("table", "account");
            w.SetInput("record", Samples.Contoso);
            w.SetInput("columns", new[] { "name" });
            w.SetInput("record", new RecordReference("account", Guid.NewGuid(), "Other"));
            Assert.False(w.Inputs.HasValue("columns"));
        }
    }
}
