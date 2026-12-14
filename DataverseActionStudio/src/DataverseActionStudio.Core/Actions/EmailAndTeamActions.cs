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
    // Send Email
    // =====================================================================================================

    public sealed class SendEmailAction : RecordActionBase
    {
        public const string ActionId = "email.send";
        public const string DeliverKey = "deliver";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(RecordKey, "Draft email", InputKind.Record) { FixedTable = "email", Help = "Find the draft email by its subject." },
            new InputField(DeliverKey, "Deliver it through the email server (untick to only mark it as sent)", InputKind.Boolean, required: false) { DefaultValue = true }
        };

        public override string Id => ActionId;
        public override string Name => "Send Email";
        public override string Description => "Sends a draft email activity to its recipients.";
        public override IReadOnlyList<string> Keywords => new[] { "email", "send", "mail", "message", "draft" };
        public override string Category => ActionCategories.Email;
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Send Email as Another User when the sender isn't you.", "Server-side synchronization configured for the sender's mailbox to deliver." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "A sent email can't be recalled.",
            "Delivery is asynchronous: Dataverse queues the email and the mailbox sends it later.",
            "Never retried automatically, to avoid duplicate sends."
        };
        public override string ApiApproach => "SendEmailRequest (EmailId, IssueSend, TrackingToken), then read the email's status back.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override RetryPolicy RetryPolicy => RetryPolicy.Never;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/email-activity-entities";

        public static int RecipientCount(ActionContext c, Guid emailId, CancellationToken ct) =>
            c.Services.Records.Query("<fetch><entity name='activityparty'><attribute name='activitypartyid'/><filter>" +
                                     $"<condition attribute='activityid' operator='eq' value='{emailId}'/>" +
                                     "<condition attribute='participationtypemask' operator='in'><value>2</value><value>3</value><value>4</value></condition></filter></entity></fetch>", ct).Count;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                var email = CheckFixedRecord(c, result, RecordKey, "email", ct, "statecode", "statuscode", "from", "subject");
                if (email == null) return result;
                if (email.Int("statecode") != 0 || email.Int("statuscode") != 1) return result.Error($"Only draft emails can be sent; this one is {email.Text("statuscode")}.", RecordKey);
                var recipients = RecipientCount(c, email.Id, ct);
                if (recipients == 0) return result.Error("The email has no To, Cc or Bcc recipients.", RecordKey);
                result.Passed($"{recipients} recipient(s)");
                if (c.Inputs.GetBool(DeliverKey)) result.Warning("The recipients will receive this email. It can't be recalled.");
                else result.Info("The email will be marked as sent without being delivered");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var email = c.Inputs.GetRecord(RecordKey);
                var deliver = c.Inputs.GetBool(DeliverKey);
                Ops(c).SendEmail(email.Id, deliver, ct);
                var after = c.Services.Records.RetrieveValues(RequireTable(c, "email", ct), email.Id, new[] { "statecode", "statuscode" }, ct);
                var result = ActionResult.Succeeded(deliver ? $"Sent '{Short(email)}'." : $"Marked '{Short(email)}' as sent without delivering it.");
                result.Step(StepStatus.Ok, deliver ? "Dataverse accepted the email for sending" : "Dataverse marked the email as sent");
                result.Step(StepStatus.Ok, $"Read back: {after.Text("statecode")} · {after.Text("statuscode")}");
                if (deliver) result.Step(StepStatus.Info, "Delivery is asynchronous: check the email's status later if it stays Pending Send");
                var url = RecordUrl(c, "email", email.Id);
                if (url != null) result.Detail("Open in browser", url);
                result.TechnicalDetails = $"Request: SendEmail\r\nEmailId: {email.Id}\r\nIssueSend: {deliver}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Email Team
    // =====================================================================================================

    public sealed class EmailTeamAction : RecordActionBase
    {
        public const string ActionId = "email.team";
        public const string SubjectKey = "subject";
        public const string BodyKey = "body";
        public const string ModeKey = "mode";
        public const string ModeDraft = "draft";
        public const string ModeSend = "send";

        private static readonly IReadOnlyList<InputField> Fields = new[]
        {
            new InputField(RecordKey, "Team", InputKind.Record) { FixedTable = "team", Help = "Every enabled member with an email address becomes a recipient." },
            new InputField(SubjectKey, "Subject", InputKind.Text),
            new InputField(BodyKey, "Message", InputKind.Text) { Multiline = true },
            new InputField(ModeKey, "When done", InputKind.Choice)
            {
                Options = new List<InputOption> { new InputOption(ModeDraft, "Save as a draft for me to review"), new InputOption(ModeSend, "Send now") },
                DefaultValue = ModeDraft
            }
        };

        public override string Id => ActionId;
        public override string Name => "Email Team";
        public override string Description => "Writes an email from you to every member of a team, and saves it as a draft or sends it.";
        public override IReadOnlyList<string> Keywords => new[] { "email", "team", "notify", "message", "send" };
        public override string Category => ActionCategories.Email;
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Create on email activities; a mailbox configured for sending." };
        public override IReadOnlyList<string> Limitations => new[]
        {
            "Recipients are the team's users at the time of writing; later members don't get it.",
            "Disabled users and users without a primary email address are skipped.",
            "Never retried automatically, to avoid duplicate sends."
        };
        public override string ApiApproach => "Create an email activity (from = you, to = team members), then SendEmailRequest when sending.";
        public override IReadOnlyList<InputField> Inputs => Fields;
        public override RetryPolicy RetryPolicy => RetryPolicy.Never;
        public override string DocumentationUri => "https://learn.microsoft.com/power-apps/developer/data-platform/email-activity-entities";

        public static IReadOnlyList<QueryRow> Members(ActionContext c, Guid teamId, CancellationToken ct) =>
            c.Services.Records.Query("<fetch><entity name='systemuser'><attribute name='systemuserid'/><attribute name='fullname'/><attribute name='internalemailaddress'/><attribute name='isdisabled'/>" +
                                     $"<link-entity name='teammembership' from='systemuserid' to='systemuserid' intersect='true'><filter><condition attribute='teamid' operator='eq' value='{teamId}'/></filter></link-entity>" +
                                     "</entity></fetch>", ct);

        private static List<QueryRow> Recipients(IEnumerable<QueryRow> members) =>
            members.Where(m => !m.Bool("isdisabled") && !string.IsNullOrWhiteSpace(m.Text("internalemailaddress"))).ToList();

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                if (!RequireOperations(c, result)) return result;
                if (c.Services.Security == null) return result.Error("Security services aren't available for this connection.");
                if (CheckFixedRecord(c, result, RecordKey, "team", ct) == null) return result;
                var members = Members(c, c.Inputs.GetRecord(RecordKey).Id, ct);
                var recipients = Recipients(members);
                if (recipients.Count == 0) return result.Error("The team has no enabled members with an email address.", RecordKey);
                result.Passed($"{recipients.Count} recipient(s)");
                if (members.Count > recipients.Count) result.Info($"{members.Count - recipients.Count} member(s) are disabled or have no email address and will be skipped");
                if (c.Inputs.GetText(ModeKey) == ModeSend) result.Warning($"{recipients.Count} people will receive this email. It can't be recalled.");
                else result.Info("The email will be saved as a draft; nothing is sent");
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", inputs.GetText(ModeKey) == ModeSend ? "Write and send an email" : "Write a draft email"),
            new KeyValuePair<string, string>("To", "Members of " + (inputs.GetRecord(RecordKey)?.Display ?? "")),
            new KeyValuePair<string, string>("Subject", inputs.GetText(SubjectKey) ?? ""),
            new KeyValuePair<string, string>("Message", Preview(inputs.GetText(BodyKey)))
        };

        private static string Preview(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var flat = s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            return flat.Length > 120 ? flat.Substring(0, 120) + "…" : flat;
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var team = c.Inputs.GetRecord(RecordKey);
                var send = c.Inputs.GetText(ModeKey) == ModeSend;
                var me = new RecordReference("systemuser", c.Services.Security.GetCurrentUserId(ct));
                var recipients = Recipients(Members(c, team.Id, ct));
                var to = recipients.Select(r => new RecordReference("systemuser", r.Id, r.Text("fullname"))).ToList();
                var body = (c.Inputs.GetText(BodyKey) ?? "").Replace("\r\n", "\n");
                var html = System.Net.WebUtility.HtmlEncode(body).Replace("\n", "<br/>");
                var emailId = Ops(c).CreateEmail(me, to, c.Inputs.GetText(SubjectKey), html, ct);
                var result = ActionResult.Succeeded(send ? $"Sent an email to {to.Count} member(s) of {Short(team)}." : $"Saved a draft email to {to.Count} member(s) of {Short(team)}.");
                result.Step(StepStatus.Ok, $"Dataverse created the email with {to.Count} recipient(s)");
                if (send)
                {
                    try
                    {
                        Ops(c).SendEmail(emailId, true, ct);
                        result.Step(StepStatus.Ok, "Dataverse accepted the email for sending");
                    }
                    catch (DataverseOperationException ex)
                    {
                        result = new ActionResult(OutcomeStatus.PartiallySucceeded, "The email was created as a draft, but sending it failed: " + ex.Message)
                        { SuggestedAction = "Open the draft, check the sender's mailbox, and send it with Send Email.", ErrorCode = ex.ErrorCode };
                        result.Step(StepStatus.Ok, "Dataverse created the draft email");
                        result.Step(StepStatus.Failed, "Sending failed");
                    }
                }
                result.Detail("Email ID", emailId.ToString());
                var url = RecordUrl(c, "email", emailId);
                if (url != null) result.Detail("Open in browser", url);
                foreach (var r in recipients) result.Detail("To", $"{r.Text("fullname")} <{r.Text("internalemailaddress")}>");
                result.TechnicalDetails = $"Request: Create email{(send ? " + SendEmail" : "")}\r\nTeam: {team.Id}\r\nRecipients: {to.Count}\r\nEmailId: {emailId}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Team membership
    // =====================================================================================================

    public abstract class TeamMemberActionBase : RecordActionBase
    {
        public const string UserKey = "user";

        protected static IReadOnlyList<InputField> TeamFields(string userLabel) => new[]
        {
            new InputField(RecordKey, "Team", InputKind.Record) { FixedTable = "team", Help = "Owner and access teams only." },
            new InputField(UserKey, userLabel, InputKind.Record) { FixedTable = "systemuser" }
        };

        protected static bool IsMember(ActionContext c, Guid teamId, Guid userId, CancellationToken ct) =>
            c.Services.Records.Query("<fetch top='1'><entity name='teammembership'><attribute name='teammembershipid'/><filter>" +
                                     $"<condition attribute='teamid' operator='eq' value='{teamId}'/><condition attribute='systemuserid' operator='eq' value='{userId}'/></filter></entity></fetch>", ct).Count > 0;

        protected static QueryRow CheckTeam(ActionContext c, ValidationResult result, CancellationToken ct)
        {
            if (!RequireOperations(c, result)) return null;
            var team = CheckFixedRecord(c, result, RecordKey, "team", ct, "teamtype", "isdefault", "businessunitid");
            if (team == null) return null;
            if (team.Bool("isdefault")) { result.Error("This is a business unit's default team: Dataverse manages its members from the users' business unit.", RecordKey); return null; }
            var type = team.Int("teamtype");
            if (type == 2 || type == 3) { result.Error("This team's members come from a Microsoft Entra group; change the group instead.", RecordKey); return null; }
            if (CheckFixedRecord(c, result, UserKey, "systemuser", ct, "isdisabled") == null) return null;
            return team;
        }

        public override string Category => ActionCategories.Security;
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Write and Append To on the team, and Read on users." };
        public override string DocumentationUri => "https://learn.microsoft.com/power-platform/admin/manage-teams";

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>("Team", inputs.GetRecord(RecordKey)?.Display ?? ""),
            new KeyValuePair<string, string>("User", inputs.GetRecord(UserKey)?.Display ?? "")
        };
    }

    public sealed class AddTeamMemberAction : TeamMemberActionBase
    {
        public const string ActionId = "security.addteammember";
        private static readonly IReadOnlyList<InputField> Fields = TeamFields("User to add");

        public override string Id => ActionId;
        public override string Name => "Add User to Team";
        public override string Description => "Makes a user a member of an owner or access team, giving them the team's roles and shared access.";
        public override IReadOnlyList<string> Keywords => new[] { "team", "member", "add user", "membership", "join" };
        public override IReadOnlyList<string> Limitations => new[] { "Default business unit teams and Microsoft Entra group teams can't be changed here." };
        public override string ApiApproach => "AddMembersTeamRequest (TeamId, MemberIds), then query teammembership to confirm.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var team = CheckTeam(c, result, ct);
                if (team == null) return result;
                var user = c.Inputs.GetRecord(UserKey);
                if (IsMember(c, team.Id, user.Id, ct)) return result.Error($"{Short(user)} is already a member.", UserKey);
                result.Passed($"{Short(user)} isn't a member yet");
                result.Warning("The user gets the team's security roles and everything shared with the team");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var team = c.Inputs.GetRecord(RecordKey);
                var user = c.Inputs.GetRecord(UserKey);
                Ops(c).AddTeamMembers(team.Id, new[] { user.Id }, ct);
                var ok = IsMember(c, team.Id, user.Id, ct);
                var result = ok
                    ? ActionResult.Succeeded($"Added {Short(user)} to {Short(team)}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the membership couldn't be confirmed.");
                result.Step(StepStatus.Ok, "Dataverse added the member");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, ok ? "Confirmed: the user is a member" : "The membership wasn't found when reading back");
                result.TechnicalDetails = $"Request: AddMembersTeam\r\nTeamId: {team.Id}\r\nMemberIds: {user.Id}";
                return result;
            }, ct);
        }
    }

    public sealed class RemoveTeamMemberAction : TeamMemberActionBase
    {
        public const string ActionId = "security.removeteammember";
        private static readonly IReadOnlyList<InputField> Fields = TeamFields("User to remove");

        public override string Id => ActionId;
        public override string Name => "Remove User from Team";
        public override string Description => "Removes a user from an owner or access team. They lose the access the team gave them.";
        public override IReadOnlyList<string> Keywords => new[] { "team", "member", "remove user", "membership", "leave" };
        public override IReadOnlyList<string> Limitations => new[] { "Default business unit teams and Microsoft Entra group teams can't be changed here.", "Records the team owns stay with the team." };
        public override string ApiApproach => "RemoveMembersTeamRequest (TeamId, MemberIds), then query teammembership to confirm.";
        public override IReadOnlyList<InputField> Inputs => Fields;

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var team = CheckTeam(c, result, ct);
                if (team == null) return result;
                var user = c.Inputs.GetRecord(UserKey);
                if (!IsMember(c, team.Id, user.Id, ct)) return result.Error($"{Short(user)} isn't a member of this team.", UserKey);
                result.Passed($"{Short(user)} is a member");
                result.Warning("The user loses the team's security roles and everything shared with the team");
                return result;
            }, ct);
        }

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var team = c.Inputs.GetRecord(RecordKey);
                var user = c.Inputs.GetRecord(UserKey);
                Ops(c).RemoveTeamMembers(team.Id, new[] { user.Id }, ct);
                var gone = !IsMember(c, team.Id, user.Id, ct);
                var result = gone
                    ? ActionResult.Succeeded($"Removed {Short(user)} from {Short(team)}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but the user is still a member.");
                result.Step(StepStatus.Ok, "Dataverse removed the member");
                result.Step(gone ? StepStatus.Ok : StepStatus.Warning, gone ? "Confirmed: the user is no longer a member" : "The membership is still there");
                result.TechnicalDetails = $"Request: RemoveMembersTeam\r\nTeamId: {team.Id}\r\nMemberIds: {user.Id}";
                return result;
            }, ct);
        }
    }

    // =====================================================================================================
    // Security role assignment
    // =====================================================================================================

    public abstract class RoleActionBase : PrincipalActionBase
    {
        public const string RoleKey = "role";

        protected IReadOnlyList<InputField> RoleFields(string typeLabel) => new[]
        {
            new InputField(PrincipalTypeKey, typeLabel, InputKind.Choice)
            {
                Options = new List<InputOption> { new InputOption("systemuser", "A user"), new InputOption("team", "A team") },
                DefaultValue = "systemuser"
            },
            PrincipalInput(),
            new InputField(RoleKey, "Security role", InputKind.DynamicChoice)
            {
                DependsOn = new List<string> { PrincipalKey },
                Help = AssignMode ? "Roles of the principal's business unit that they don't have yet." : "Roles assigned directly to the principal."
            }
        };

        protected abstract bool AssignMode { get; }

        /// <summary>The N:N relationship between the principal's table and role (systemuserroles_association / teamroles_association).</summary>
        protected static RelationshipInfo Relationship(ActionContext c, string principalTable, CancellationToken ct)
        {
            var schema = principalTable == "team" ? "teamroles_association" : "systemuserroles_association";
            return c.Services.Metadata.GetRelationships(principalTable, ct).FirstOrDefault(r => string.Equals(r.SchemaName, schema, StringComparison.OrdinalIgnoreCase))
                   ?? throw new DataverseOperationException($"The relationship {schema} wasn't found.");
        }

        protected static Guid? BusinessUnit(ActionContext c, RecordReference principal, CancellationToken ct)
        {
            var table = RequireTable(c, principal.TableLogicalName, ct);
            var v = c.Services.Records.RetrieveValues(table, principal.Id, new[] { "businessunitid" }, ct);
            var row = new QueryRow(principal.TableLogicalName, principal.Id);
            foreach (var kv in v.Raw) row.Raw[kv.Key] = kv.Value;
            return row.RefId("businessunitid");
        }

        /// <summary>Roles assigned directly to the principal.</summary>
        protected static IReadOnlyList<QueryRow> HeldRoles(ActionContext c, RecordReference principal, CancellationToken ct)
        {
            var link = principal.TableLogicalName == "team"
                ? $"<link-entity name='teamroles' from='roleid' to='roleid' intersect='true'><filter><condition attribute='teamid' operator='eq' value='{principal.Id}'/></filter></link-entity>"
                : $"<link-entity name='systemuserroles' from='roleid' to='roleid' intersect='true'><filter><condition attribute='systemuserid' operator='eq' value='{principal.Id}'/></filter></link-entity>";
            return c.Services.Records.Query($"<fetch><entity name='role'><attribute name='roleid'/><attribute name='name'/><order attribute='name'/>{link}</entity></fetch>", ct);
        }

        protected static IReadOnlyList<QueryRow> RolesOfUnit(ActionContext c, Guid businessUnitId, CancellationToken ct) =>
            c.Services.Records.Query("<fetch><entity name='role'><attribute name='roleid'/><attribute name='name'/><order attribute='name'/>" +
                                     $"<filter><condition attribute='businessunitid' operator='eq' value='{businessUnitId}'/></filter></entity></fetch>", ct);

        protected IReadOnlyList<QueryRow> Candidates(ActionContext c, CancellationToken ct)
        {
            var principal = c.Inputs.GetRecord(PrincipalKey);
            var held = HeldRoles(c, principal, ct);
            if (!AssignMode) return held;
            var unit = BusinessUnit(c, principal, ct);
            if (unit == null) return new QueryRow[0];
            var heldIds = new HashSet<Guid>(held.Select(r => r.Id));
            return RolesOfUnit(c, unit.Value, ct).Where(r => !heldIds.Contains(r.Id)).ToList();
        }

        public override Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext c, CancellationToken ct)
        {
            if (!string.Equals(inputKey, RoleKey, StringComparison.OrdinalIgnoreCase)) return base.GetOptionsAsync(inputKey, c, ct);
            return Task.Run(() => (IReadOnlyList<InputOption>)Candidates(c, ct).Select(r => new InputOption(r.Id.ToString(), r.Text("name"))).ToList(), ct);
        }

        public override Task<ValidationResult> ValidateAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var result = new ValidationResult();
                var principal = c.Inputs.GetRecord(PrincipalKey);
                var row = CheckFixedRecord(c, result, PrincipalKey, principal.TableLogicalName, ct, principal.TableLogicalName == "team" ? "teamtype" : "isdisabled");
                if (row == null) return result;
                var roleId = c.Inputs.GetText(RoleKey);
                var role = Candidates(c, ct).FirstOrDefault(r => r.Id.ToString() == roleId);
                if (role == null)
                    return result.Error(AssignMode ? "That role isn't available: it belongs to another business unit or is already assigned." : "That role isn't assigned directly to this principal.", RoleKey);
                result.Passed(AssignMode ? $"{role.Text("name")} isn't assigned yet" : $"{role.Text("name")} is assigned directly");
                if (principal.TableLogicalName == "systemuser" && row.Bool("isdisabled")) result.Warning("This user is disabled");
                result.Warning(AssignMode
                    ? $"{Short(principal)} gains every privilege of {role.Text("name")}"
                    : $"{Short(principal)} loses the privileges of {role.Text("name")} unless another role or team gives them");
                return result;
            }, ct);
        }

        public override IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs) => new[]
        {
            new KeyValuePair<string, string>("Action", Name),
            new KeyValuePair<string, string>(AssignMode ? "Assign to" : "Remove from", inputs.GetRecord(PrincipalKey)?.Display ?? ""),
            new KeyValuePair<string, string>("Security role", inputs.LabelOf(RoleKey) ?? inputs.GetText(RoleKey) ?? "")
        };

        public override string DescribeTarget(ActionInputs inputs) => inputs?.GetRecord(PrincipalKey)?.Display ?? "";

        public override Task<ActionResult> ExecuteAsync(ActionContext c, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var principal = c.Inputs.GetRecord(PrincipalKey);
                var roleName = c.Inputs.LabelOf(RoleKey) ?? c.Inputs.GetText(RoleKey);
                var role = new RecordReference("role", Guid.Parse(c.Inputs.GetText(RoleKey)), roleName);
                var rel = Relationship(c, principal.TableLogicalName, ct);
                if (AssignMode) c.Services.Records.Associate(rel, principal, role, ct);
                else c.Services.Records.Disassociate(rel, principal, role, ct);
                var held = HeldRoles(c, principal, ct).Any(r => r.Id == role.Id);
                var ok = held == AssignMode;
                var result = ok
                    ? ActionResult.Succeeded(AssignMode ? $"Assigned {roleName} to {Short(principal)}." : $"Removed {roleName} from {Short(principal)}.")
                    : new ActionResult(OutcomeStatus.PartiallySucceeded, "Dataverse accepted the request, but reading the roles back doesn't show the change.");
                result.Step(StepStatus.Ok, AssignMode ? "Dataverse assigned the role" : "Dataverse removed the role");
                result.Step(ok ? StepStatus.Ok : StepStatus.Warning, ok ? "Confirmed by reading the principal's roles" : "The roles read back unchanged");
                result.Detail("Principal", principal.Display);
                result.Detail("Security role", roleName);
                result.TechnicalDetails = $"Request: {(AssignMode ? "Associate" : "Disassociate")}\r\nRelationship: {rel.SchemaName}\r\nPrincipal: {principal.TableLogicalName} {principal.Id}\r\nRole: {role.Id}";
                return result;
            }, ct);
        }

        public override string Category => ActionCategories.Security;
        public override RiskLevel RiskLevel => RiskLevel.High;
        public override SupportStatus SupportStatus => SupportStatus.SupportedWithLimitations;
        public override IReadOnlyList<string> Prerequisites => new[] { "Assign Role privilege, and every privilege in the role you assign (Dataverse blocks privilege escalation)." };
        public override string DocumentationUri => "https://learn.microsoft.com/power-platform/admin/assign-security-roles";
    }

    public sealed class AssignRoleAction : RoleActionBase
    {
        public const string ActionId = "security.assignrole";
        private readonly IReadOnlyList<InputField> _fields;
        public AssignRoleAction() { _fields = RoleFields("Assign to"); }
        protected override bool AssignMode => true;
        public override string Id => ActionId;
        public override string Name => "Assign Security Role";
        public override string Description => "Gives a user or team a security role from their business unit.";
        public override IReadOnlyList<string> Keywords => new[] { "security role", "assign role", "grant role", "permissions", "privileges" };
        public override IReadOnlyList<string> Limitations => new[] { "Only roles of the principal's own business unit are offered.", "You can't assign a role with privileges you don't have." };
        public override string ApiApproach => "Associate through systemuserroles_association or teamroles_association, then read the roles back.";
        public override IReadOnlyList<InputField> Inputs => _fields;
    }

    public sealed class RemoveRoleAction : RoleActionBase
    {
        public const string ActionId = "security.removerole";
        private readonly IReadOnlyList<InputField> _fields;
        public RemoveRoleAction() { _fields = RoleFields("Remove from"); }
        protected override bool AssignMode => false;
        public override string Id => ActionId;
        public override string Name => "Remove Security Role";
        public override string Description => "Takes a directly assigned security role away from a user or team.";
        public override IReadOnlyList<string> Keywords => new[] { "security role", "remove role", "revoke role", "permissions", "privileges" };
        public override IReadOnlyList<string> Limitations => new[] { "Roles a user gets through a team are removed from the team, not the user.", "A user left with no role can't sign in." };
        public override string ApiApproach => "Disassociate through systemuserroles_association or teamroles_association, then read the roles back.";
        public override IReadOnlyList<InputField> Inputs => _fields;
    }
}
