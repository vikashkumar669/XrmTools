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
    /// <summary>Inputs shared by share/unshare: the record, and a user or team.</summary>
    public abstract class PrincipalActionBase : RecordActionBase
    {
        public const string PrincipalTypeKey = "principalType";
        public const string PrincipalKey = "principal";

        protected static InputField PrincipalTypeInput() => new InputField(PrincipalTypeKey, "Share with", InputKind.Choice)
        {
            Options = new List<InputOption> { new InputOption("systemuser", "A user"), new InputOption("team", "A team") },
            DefaultValue = "systemuser"
        };

        protected static InputField PrincipalInput() => new InputField(PrincipalKey, "User or team", InputKind.Record)
        {
            TableInputKey = PrincipalTypeKey,
            Help = "Find the user or team by name."
        };

        protected static bool RequireSecurity(ActionContext c, ValidationResult result)
        {
            if (c.Services.Security != null) return true;
            result.Error("Security services aren't available for this connection.");
            return false;
        }

        protected static ShareEntry ExistingShare(ActionContext c, RecordReference record, RecordReference principal, CancellationToken ct) =>
            c.Services.Security.GetExplicitShares(record, ct).FirstOrDefault(s => s.Principal.Id == principal.Id);
    }

    // =====================================================================================================
    // Share Record
    // =====================================================================================================

    public sealed class ShareRecordAction : PrincipalActionBase
    {
        public const string ActionId = "security.share";

        private static IReadOnlyList<InputField> BuildFields()
        {
            var fields = new List<InputField> { TableInput(), RecordInput(), PrincipalTypeInput(), PrincipalInput() };
            foreach (var right in AccessRightsText.Shareable)
                fields.Add(new InputField(RightKey(right), "Grant " + (right == AccessRights.AppendTo ? "Append To" : right.ToString()), InputKind.Boolean, required: false)
                {
                    DefaultValue = right == AccessRights.Read
                });
            return fields;
        }

        private static readonly IReadOnlyList<InputField> Fields = BuildFields();

        public static string RightKey(AccessRights r) => "right" + r;

        public static AccessRights SelectedRights(ActionInputs inputs) =>
            AccessRightsText.Shareable.Where(r => inputs.GetBool(RightKey(r))).Aggregate(AccessRights.None, (a, r) => a | r);

        public override string Id => ActionId;
        public override string Name => "Share Record";
        public override string Category => ActionCategories.Security;
        public override string Description => "Gives a user or team explicit access rights to one record.";
        public override IReadOnlyList<string> Keywords => new[] { "grant", "access", "permission", "user", "team", "share" };
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Share privilege on the table, and the rights you grant yourself.", "The table must be user- or team-owned." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Sets the explicit share to exactly the ticked rights; an existing share is replaced.",
            "Effective access can also come from roles, ownership, hierarchy and other shares."
        };
        public override string ApiApproach => "GrantAccessRequest (new share) or ModifyAccessRequest (existing share), then RetrieveSharedPrincipalsAndAccess to confirm.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/security-sharing-assigning";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireSecurity(c, result)) return result;
                var table = CheckRecord(c, result, ct);
                if (table == null) return result;
                if (!table.IsUserOrTeamOwned) return result.Error($"{table.DisplayName} is {table.OwnershipType ?? "not user- or team-owned"}, so its records can't be shared.", TableKey);
                var rights = SelectedRights(c.Inputs);
                if (rights == AccessRights.None) return result.Error("Tick at least one access right.");
                var record = c.Inputs.GetRecord(RecordKey);
                var principal = c.Inputs.GetRecord(PrincipalKey);
                result.Passed($"{principal.Display} resolved");
                var existing = ExistingShare(c, record, principal, ct);
                if (existing == null) result.Info("No explicit share exists yet: a new one will be created");
                else if (existing.Rights == rights) result.Error($"{principal.Name ?? "This principal"} already has exactly these rights: {AccessRightsText.Describe(rights)}.");
                else result.Info($"Existing explicit share ({AccessRightsText.Describe(existing.Rights)}) will be replaced by: {AccessRightsText.Describe(rights)}");
                result.Warning("Effective access may also come from roles, ownership, hierarchy and other shares");
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Record", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Recipient", inputs.GetRecord(PrincipalKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Rights", AccessRightsText.Describe(SelectedRights(inputs)))
        };

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var principal = c.Inputs.GetRecord(PrincipalKey);
                var rights = SelectedRights(c.Inputs);
                var existing = ExistingShare(c, record, principal, ct);
                c.Services.Security.SetShare(record, principal, rights, existing != null, ct);
                var after = ExistingShare(c, record, principal, ct);
                var ok = after != null && after.Rights == rights;
                var result = ok
                    ? ActionResult.Succeeded($"Shared '{record.Name ?? record.Id.ToString()}' with {principal.Name ?? principal.Id.ToString()}: {AccessRightsText.Describe(rights)}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the share, but reading it back shows different rights.");
                result.Step(StepStatus.Ok, existing == null ? "Dataverse granted access" : "Dataverse modified the existing share");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, "Read back the explicit share: " + (after == null ? "none" : AccessRightsText.Describe(after.Rights)));
                result.Step(StepStatus.Info, "Effective access may also come from roles, ownership, hierarchy and other shares");
                result.Detail("Recipient", principal.Display);
                result.Detail("Explicit rights now", after == null ? "none" : AccessRightsText.Describe(after.Rights));
                if (existing != null) result.Detail("Explicit rights before", AccessRightsText.Describe(existing.Rights));
                result.TechnicalDetails = $"Request: {(existing == null ? "GrantAccess" : "ModifyAccess")}\r\nTarget: {record.TableLogicalName} {record.Id}\r\nPrincipal: {principal.TableLogicalName} {principal.Id}\r\nAccessMask: {(int)rights} ({rights})";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Unshare Record
    // =====================================================================================================

    public sealed class UnshareRecordAction : PrincipalActionBase
    {
        public const string ActionId = "security.unshare";
        private static readonly IReadOnlyList<InputField> Fields = new[] { TableInput(), RecordInput(), PrincipalTypeInputFor(), PrincipalInput() };

        private static InputField PrincipalTypeInputFor()
        {
            var f = PrincipalTypeInput();
            return new InputField(f.Key, "Remove share of", InputKind.Choice) { Options = f.Options, DefaultValue = f.DefaultValue };
        }

        public override string Id => ActionId;
        public override string Name => "Unshare Record";
        public override string Category => ActionCategories.Security;
        public override string Description => "Removes a user's or team's explicit share on one record.";
        public override IReadOnlyList<string> Keywords => new[] { "revoke", "remove access", "permission", "unshare" };
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Share privilege on the table." };
        public override IReadOnlyList<string> Limitations => new[] { "Only the explicit share is removed; access from roles, ownership, teams or hierarchy remains." };
        public override string ApiApproach => "RevokeAccessRequest, then RetrievePrincipalAccess to show remaining effective access.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/security-sharing-assigning";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireSecurity(c, result)) return result;
                if (CheckRecord(c, result, ct) == null) return result;
                var principal = c.Inputs.GetRecord(PrincipalKey);
                var existing = ExistingShare(c, c.Inputs.GetRecord(RecordKey), principal, ct);
                if (existing == null) return result.Error($"{principal.Name ?? "This user or team"} has no explicit share on this record, so there's nothing to remove.", PrincipalKey);
                result.Passed($"Explicit share found: {AccessRightsText.Describe(existing.Rights)}");
                result.Warning("Access from roles, ownership, teams or hierarchy isn't affected");
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Record", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Remove share of", inputs.GetRecord(PrincipalKey)?.Display ?? "")
        };

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var record = c.Inputs.GetRecord(RecordKey);
                var principal = c.Inputs.GetRecord(PrincipalKey);
                c.Services.Security.RevokeShare(record, principal, ct);
                var after = ExistingShare(c, record, principal, ct);
                var result = after == null
                    ? ActionResult.Succeeded($"Removed the explicit share of {principal.Name ?? principal.Id.ToString()} on '{record.Name ?? record.Id.ToString()}'.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the revoke, but an explicit share is still listed.");
                result.Step(StepStatus.Ok, "Dataverse revoked the share");
                result.Step(after == null ? StepStatus.Ok : StepStatus.Warning, after == null ? "Confirmed: no explicit share remains" : "An explicit share is still listed");
                try
                {
                    var effective = c.Services.Security.GetEffectiveAccess(record, principal, ct);
                    result.Step(StepStatus.Info, effective == AccessRights.None
                        ? "The recipient has no remaining access to this record"
                        : $"The recipient still has access through roles, ownership, teams or hierarchy: {AccessRightsText.Describe(effective)}");
                    result.Detail("Remaining effective access", AccessRightsText.Describe(effective));
                }
                catch (Exception ex)
                {
                    result.Step(StepStatus.Info, "Remaining effective access couldn't be checked: " + ex.Message);
                }
                result.Detail("Principal", principal.Display);
                result.TechnicalDetails = $"Request: RevokeAccess\r\nTarget: {record.TableLogicalName} {record.Id}\r\nRevokee: {principal.TableLogicalName} {principal.Id}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Check User Roles & Teams
    // =====================================================================================================

    public sealed class CheckUserRolesAction : ActionBase
    {
        public const string ActionId = "security.roles";
        public const string UserKey = "user";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(UserKey, "User", InputKind.Record) { FixedTable = "systemuser", Help = "Find the user by name." }
        };

        public override string Id => ActionId;
        public override string Name => "Check User Roles & Teams";
        public override string Category => ActionCategories.Security;
        public override string Description => "Shows the security roles and teams of a user, as far as your own privileges let you see them. Nothing is changed.";
        public override IReadOnlyList<string> Keywords => new[] { "security role", "role", "team", "membership", "permissions", "who" };
        public override RiskLevel RiskLevel => RiskLevel.Low;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Read on users, teams and security roles." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Visibility is limited by your own privileges and business unit; hidden roles or teams aren't listed.",
            "Roles inherited through teams are listed with the team they come from."
        };
        public override string ApiApproach => "Query systemuserroles, teammembership and teamroles (RetrieveMultiple with link-entities).";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override RetryPolicy RetryPolicy => RetryPolicy.Safe;
        public override string DocumentationUri => "https://learn.microsoft.com/power-platform/admin/security-roles-privileges";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            var result = new ValidationResult();
            if (c.Services.Security == null) return Task.FromResult(result.Error("Security services aren't available for this connection."));
            result.Passed("Read-only: nothing in Dataverse will change");
            return Task.FromResult(result);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var user = c.Inputs.GetRecord(UserKey);
                var roles = c.Services.Security.GetUserRoles(user.Id, ct);
                var teams = c.Services.Security.GetUserTeams(user.Id, ct);
                var direct = roles.Count(r => r.ViaTeam == null);
                var result = ActionResult.Succeeded($"{user.Name ?? user.Id.ToString()}: {direct} direct role(s), {roles.Count - direct} role(s) through teams, {teams.Count} team(s).");
                result.Step(StepStatus.Ok, "Dataverse returned the role and team memberships you can see");
                result.Step(StepStatus.Info, "Roles or teams outside your visibility aren't listed");
                if (roles.Count == 0) result.Step(StepStatus.Warning, "No roles visible: the user may not be able to sign in, or you can't see their roles");
                foreach (var r in roles.OrderBy(r => r.ViaTeam != null).ThenBy(r => r.RoleName))
                    result.Detail("Role: " + r.RoleName, (r.ViaTeam == null ? "Direct" : "Through team " + r.ViaTeam) + (string.IsNullOrEmpty(r.BusinessUnit) ? "" : " · " + r.BusinessUnit));
                foreach (var t in teams.OrderBy(t => t.TeamName))
                    result.Detail("Team: " + t.TeamName, $"{t.TeamType}{(t.IsDefault ? " (default business unit team)" : "")}{(string.IsNullOrEmpty(t.BusinessUnit) ? "" : " · " + t.BusinessUnit)}");
                result.TechnicalDetails = $"Queries: systemuserroles, teammembership, teamroles\r\nUser: {user.Id}";
                return result;
            }, ct);
        }

        public override string DescribeTarget(ActionInputs inputs) => inputs?.GetRecord(UserKey)?.Display ?? "";
    }

    // =====================================================================================================
    // Associate / Disassociate Records
    // =====================================================================================================

    public abstract class RelationshipActionBase : RecordActionBase
    {
        public const string RelatedTableKey = "relatedTable";
        public const string RelatedRecordKey = "relatedRecord";
        public const string RelationshipKey = "relationship";

        private readonly IReadOnlyList<InputField> _fields;

        protected RelationshipActionBase()
        {
            _fields = new[]
            {
                new InputField(TableKey, "First table", InputKind.Table),
                new InputField(RecordKey, "First record", InputKind.Record) { TableInputKey = TableKey },
                new InputField(RelatedTableKey, "Second table", InputKind.Table),
                new InputField(RelatedRecordKey, "Second record", InputKind.Record) { TableInputKey = RelatedTableKey },
                new InputField(RelationshipKey, "Relationship", InputKind.DynamicChoice)
                {
                    DependsOn = new List<string> { TableKey, RelatedTableKey },
                    Help = "Only relationships between the two tables are listed. For a self-referencing one, the first record is the parent."
                }
            };
        }

        public override IReadOnlyList<InputField> Inputs => _fields;
        public override string Category => ActionCategories.Relationships;
        public override RiskLevel RiskLevel => RiskLevel.Medium;
        public override SupportStatus SupportStatus => SupportStatus.Supported;
        public override IReadOnlyList<string> Prerequisites => new[] { "Append on one table and Append To on the other (Write on the record holding the lookup)." };

        public override Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext c, CancellationToken ct)
        {
            if (!string.Equals(inputKey, RelationshipKey, StringComparison.OrdinalIgnoreCase)) return base.GetOptionsAsync(inputKey, c, ct);
            return Task.Run(() => (IReadOnlyList<InputOption>)Relationships(c, ct)
                .Select(r => new InputOption(r.SchemaName, r.Describe())).ToList(), ct);
        }

        protected static IReadOnlyList<RelationshipInfo> Relationships(ActionContext c, CancellationToken ct)
        {
            var a = c.Inputs.GetText(TableKey);
            var b = c.Inputs.GetText(RelatedTableKey);
            return c.Services.Metadata.GetRelationships(a, ct).Where(r => r.Connects(a, b)).OrderBy(r => r.SchemaName).ToList();
        }

        protected static RelationshipInfo Chosen(ActionContext c, CancellationToken ct) =>
            Relationships(c, ct).FirstOrDefault(r => string.Equals(r.SchemaName, c.Inputs.GetText(RelationshipKey), StringComparison.OrdinalIgnoreCase));

        protected ValidationResult CheckCommon(ActionContext c, CancellationToken ct, out RelationshipInfo relationship)
        {
            relationship = null;
            var result = new ValidationResult();
            if (CheckRecord(c, result, ct) == null) return result;
            if (CheckRecord(c, result, ct, RelatedTableKey, RelatedRecordKey) == null) return result;
            var a = c.Inputs.GetRecord(RecordKey);
            var b = c.Inputs.GetRecord(RelatedRecordKey);
            if (a.Id == b.Id) return result.Error("Choose two different records.", RelatedRecordKey);
            relationship = Chosen(c, ct);
            if (relationship == null) return result.Error($"'{c.Inputs.GetText(RelationshipKey)}' doesn't connect {a.TableLogicalName} and {b.TableLogicalName}.", RelationshipKey);
            result.Passed($"Relationship {relationship.Describe()} connects the two tables");
            return result;
        }

        protected static string Explain(RelationshipInfo r, RecordReference a, RecordReference b)
        {
            if (r.Kind == RelationshipKind.ManyToMany) return "Adds or removes a row in the intersect table " + r.IntersectTable + ".";
            var childIsA = r.FirstIsChild(a.TableLogicalName);
            var child = childIsA ? a : b;
            var parent = childIsA ? b : a;
            return $"Sets or clears the lookup {r.ReferencingAttribute} on {child.Display} (the child); {parent.Display} is the parent.";
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("First record", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Second record", inputs.GetRecord(RelatedRecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Relationship", inputs.Describe(Inputs.First(f => f.Key == RelationshipKey)))
        };

        public override string DescribeTarget(ActionInputs inputs) =>
            $"{inputs?.GetRecord(RecordKey)?.Display} ↔ {inputs?.GetRecord(RelatedRecordKey)?.Display}";
    }

    public sealed class AssociateRecordsAction : RelationshipActionBase
    {
        public const string ActionId = "relationships.associate";
        public override string Id => ActionId;
        public override string Name => "Associate Records";
        public override string Description => "Links two records through a relationship that is valid for both tables.";
        public override IReadOnlyList<string> Keywords => new[] { "link", "relate", "many-to-many", "n:n", "associate", "parent" };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "For one-to-many relationships this sets the child's lookup, replacing any previous parent.",
            "Invalid table pairs are blocked before execution."
        };
        public override string ApiApproach => "AssociateRequest (Target, Relationship, RelatedEntities), then a query to confirm the link.";
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/org-service/entity-operations-associate-disassociate";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = CheckCommon(c, ct, out var r);
                if (r == null || result.HasErrors) return result;
                var a = c.Inputs.GetRecord(RecordKey);
                var b = c.Inputs.GetRecord(RelatedRecordKey);
                if (c.Services.Records.AreAssociated(r, a, b, ct)) return result.Error("These records are already linked through this relationship.");
                result.Passed("The records aren't linked yet");
                result.Info(Explain(r, a, b));
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var r = Chosen(c, ct) ?? throw new DataverseOperationException("The relationship no longer exists.");
                var a = c.Inputs.GetRecord(RecordKey);
                var b = c.Inputs.GetRecord(RelatedRecordKey);
                c.Services.Records.Associate(r, a, b, ct);
                var linked = c.Services.Records.AreAssociated(r, a, b, ct);
                var result = linked
                    ? ActionResult.Succeeded($"Linked {a.Display} and {b.Display} through {r.SchemaName}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the link couldn't be confirmed.");
                result.Step(StepStatus.Ok, "Dataverse associated the records");
                result.Step(linked ? StepStatus.Ok : StepStatus.Warning, linked ? "Confirmed: the records are linked" : "The link wasn't found when reading back");
                result.Detail("Relationship", r.Describe());
                result.TechnicalDetails = $"Request: Associate\r\nRelationship: {r.SchemaName}\r\nRecords: {a.TableLogicalName} {a.Id}, {b.TableLogicalName} {b.Id}";
                return result;
            }, ct);
        }
    }

    public sealed class DisassociateRecordsAction : RelationshipActionBase
    {
        public const string ActionId = "relationships.disassociate";
        public override string Id => ActionId;
        public override string Name => "Disassociate Records";
        public override string Description => "Removes the link between two records.";
        public override IReadOnlyList<string> Keywords => new[] { "unlink", "remove relationship", "disassociate" };
        public override IReadOnlyList<string> Limitations => new[] { "For one-to-many relationships this clears the child's lookup. Required lookups can't be cleared." };
        public override string ApiApproach => "DisassociateRequest, then a query to confirm the link is gone.";
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/org-service/entity-operations-associate-disassociate";

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = CheckCommon(c, ct, out var r);
                if (r == null || result.HasErrors) return result;
                var a = c.Inputs.GetRecord(RecordKey);
                var b = c.Inputs.GetRecord(RelatedRecordKey);
                if (!c.Services.Records.AreAssociated(r, a, b, ct)) return result.Error("These records aren't linked through this relationship.");
                result.Passed("The records are currently linked");
                result.Info(Explain(r, a, b));
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var r = Chosen(c, ct) ?? throw new DataverseOperationException("The relationship no longer exists.");
                var a = c.Inputs.GetRecord(RecordKey);
                var b = c.Inputs.GetRecord(RelatedRecordKey);
                c.Services.Records.Disassociate(r, a, b, ct);
                var linked = c.Services.Records.AreAssociated(r, a, b, ct);
                var result = !linked
                    ? ActionResult.Succeeded($"Unlinked {a.Display} and {b.Display} ({r.SchemaName}).")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the records still appear linked.");
                result.Step(StepStatus.Ok, "Dataverse disassociated the records");
                result.Step(!linked ? StepStatus.Ok : StepStatus.Warning, !linked ? "Confirmed: the link is gone" : "The link is still there when reading back");
                result.Detail("Relationship", r.Describe());
                result.TechnicalDetails = $"Request: Disassociate\r\nRelationship: {r.SchemaName}\r\nRecords: {a.TableLogicalName} {a.Id}, {b.TableLogicalName} {b.Id}";
                return result;
            }, ct);
        }
    }
}
