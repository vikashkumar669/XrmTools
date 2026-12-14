# Feasibility matrix

Status values: **Supported**, **Supported with limitations**, **Needs verification**, **Not supported**.
"Built" means implemented in the tool. Preliminary statuses come from the product specification and must be confirmed
against current Microsoft documentation and a non-production environment before an action is built.

| Action | Id | Risk | Status | Built | API approach | Notes |
|---|---|---|---|---|---|---|
| View Record | records.view | Low | Supported | Yes | Retrieve (all columns) | Column security can hide values |
| Clone Record | records.clone | Medium | Supported with limitations | Yes | Retrieve + Create, read back | Excludes key, system, owner, status, calculated, rollup (and their _date/_state), _base, image and file columns |
| Set Record State | records.setstate | Medium | Supported with limitations | Yes | Update statecode/statuscode, read back | Opportunity, case, quote, order, invoice, lead, contract and activities are blocked (need specific requests) |
| Delete Record | records.delete | High (destructive) | Supported | Yes | Delete, then confirm gone | Type DELETE (or the environment name in production) |
| Share Record | security.share | High | Supported with limitations | Yes | GrantAccess / ModifyAccess, read back | Sets the explicit share to exactly the ticked rights; user- or team-owned tables only |
| Unshare Record | security.unshare | High | Supported with limitations | Yes | RevokeAccess + RetrievePrincipalAccess | Shows remaining effective access |
| Check User Roles & Teams | security.roles | Low | Supported with limitations | Yes | Query systemuserroles, teamroles, teammembership | Limited by caller privileges |
| Associate Records | relationships.associate | Medium | Supported | Yes | Associate (role set for self-referencing), confirm by query | 1:N sets the child's lookup; self-referencing: first record is the parent |
| Disassociate Records | relationships.disassociate | Medium | Supported | Yes | Disassociate, confirm by query | Required lookups can't be cleared |
| Recalculate Rollup Field | calculations.rollup | Medium | Supported with limitations | Yes | CalculateRollupFieldRequest | Verified live; base-currency companions aren't offered |
| Assign Security Role | security.assignrole | High | Supported with limitations | Yes | Associate via systemuserroles_association / teamroles_association, read back | Only roles of the principal's business unit that it doesn't hold |
| Remove Security Role | security.removerole | High | Supported with limitations | Yes | Disassociate, read back | Direct roles only; team-inherited roles are removed from the team |
| Add User to Team | security.addteammember | High | Supported with limitations | Yes | AddMembersTeamRequest, confirm via teammembership | Default BU teams and Entra group teams blocked |
| Remove User from Team | security.removeteammember | High | Supported with limitations | Yes | RemoveMembersTeamRequest, confirm | Same blocks as above |
| Recalculate Goal | calculations.goal | Medium | Supported with limitations | Yes | RecalculateRequest, before/after values | Active goals only |
| Add Record to Queue | queues.add | Medium | Supported with limitations | Yes | AddToQueueRequest (moves from current queue), confirm queue item | Queue-enabled tables only |
| Pick Queue Item | queues.pick | Medium | Supported | Yes | PickFromQueueRequest, read back worker | Optional remove after pick |
| Release Queue Item | queues.release | Medium | Supported | Yes | ReleaseToQueueRequest, read back | Requires a current worker |
| Remove from Queue | queues.remove | Medium | Supported | Yes | RemoveFromQueueRequest, confirm inactive | Record itself unchanged |
| Count Queue Items | queues.count | Low | Supported | Yes | FetchXML aggregate by type | Read-only |
| Apply Routing Rules | queues.route | Medium | Supported with limitations | Yes | ApplyRoutingRuleRequest, owner/queue before and after | Classic routing rule sets only; validation needs an active rule set |
| Add to Marketing List | marketing.addmember | Medium | Supported | Yes | AddMemberListRequest, confirm listmember | Static lists; member type must match |
| Remove from Marketing List | marketing.removemember | Medium | Supported | Yes | RemoveMemberListRequest, confirm | Static lists |
| Copy Marketing List Members | marketing.copymembers | Medium | Supported with limitations | Yes | CopyMembersListRequest, member count before/after | Same member type; target static |
| Add Marketing List to Campaign | marketing.addtocampaign | Medium | Supported with limitations | Yes | AddItemCampaignRequest, confirm campaignitem | |
| Qualify Lead | processes.qualifylead | High | Supported with limitations | Yes | QualifyLeadRequest, lists created records | Duplicate detection rules can block it (clear message shown) |
| Set Business Process Flow | processes.setprocess | Medium | Supported with limitations | Yes | SetProcessRequest | Active flows for the table only |
| Send Email | email.send | High | Supported with limitations | Yes | SendEmailRequest (IssueSend optional), read status | Drafts with recipients; never retried |
| Email Team | email.team | High | Supported with limitations | Yes | Create email to team members (+ SendEmailRequest) | Draft or send; disabled/no-address members skipped |
| Get Record Link | utilities.link | Low | Supported with limitations | Yes | Local (web + ms-dynamicsxrm:// mobile link) | Read-only |
| Who Am I | utilities.whoami | Low | Supported | Yes | WhoAmIRequest + systemuser + usersettings | Covers "user settings" and the desktop meaning of "initiating user" |
| Run FetchXML Query | utilities.fetchxml | Low | Supported | Yes | RetrieveMultiple (FetchExpression) | Capped at 50 rows; aggregates allowed |
| Check User Access | security.checkaccess | Low | Supported | Yes | RetrievePrincipalAccessRequest | Combined result; column security not included |
| View Audit History | utilities.audit | Low | Supported with limitations | Yes | RetrieveMultiple on audit | Latest 50 entries; auditing must be on |
| Compare Two Records | utilities.compare | Low | Supported | Yes | Retrieve ×2, compare formatted values | System columns left out |
| Copy Record as JSON | utilities.json | Low | Supported | Yes | Retrieve, JSON built locally | Formatted values; empty columns left out |
| Count Records | utilities.count | Low | Supported with limitations | Yes | FetchXML aggregate count by statecode | Stops at 50,000 (reported as "more than") |
| Table Details | utilities.tableinfo | Low | Supported | Yes | RetrieveEntity | Summary only |
| Environment Details | utilities.environment | Low | Supported | Yes | organization + aggregate counts | Summary only |
| Set Process Stage | processes.setstage | Medium | Needs verification | No | Process instance activestageid/traversedpath | Stage rules differ per flow |
| Attach Record Content to Email | email.attach | Medium | Needs verification | No | activitymimeattachment | File size and file-column storage to verify |
| Bulk Operations | utilities.bulk | High | Needs verification | No | ExecuteMultiple | Spec phase 5 |
| Geocode Address | utilities.geocode | Medium | Not supported | No | External provider | Third-party service, licence and consent out of scope |
| Text, JSON & Number Functions | utilities.functions | Low | Not supported | No | None (local helpers) | No Dataverse operation behind them |
| Encrypt / Decrypt Text | utilities.encrypt | High | Not supported | No | None (local crypto) | Key management out of scope |
| Get Initiating User | utilities.initiatinguser | Low | Not supported | No | Workflow context only | Use Who Am I |

Live verification on 11 Dec 2026 (D365 Env, non-production): the 10 MVP actions succeeded on a cloned test account,
which was deleted at the end. Negative paths checked: same-status blocked, unshare with no share blocked, invalid rollup
companion column reported as a validation error.

Second live pass, 11 Dec 2026 (D365 Env): Who Am I, Run FetchXML Query, Get Record Link, Count Queue Items, Add/Remove
User to Team, Assign/Remove Security Role, Email Team (draft), Send Email (marked sent, not delivered), Add to Queue,
Pick, Release, Remove from Queue, Set Business Process Flow, Qualify Lead and Recalculate Goal all succeeded on records
created for the test (a cloned team, a draft email, lead copies, a goal copy), all deleted afterwards. Apply Routing
Rules was checked to validation only: D365 Env has no active routing rule set, and the tool blocks it as designed. The
marketing list actions are unit-tested only: D365 Env has no marketing lists to copy from.

Third live pass, 11 Dec 2026 (D365 Env, read-only): Environment Details, Table Details (account), Count Records
(account: 24 active), Copy Record as JSON, View Audit History (no entries on the sample account), Compare Two Records
(15 differing columns) and Check User Access all succeeded. Nothing was written.

## Checklist per action (spec Appendix B)
- [ ] Intended user outcome documented
- [ ] Current official API or SDK request identified
- [ ] Table and platform/module constraints documented
- [ ] Required privileges identified
- [ ] Input schema and metadata checks defined
- [ ] Side effects, idempotency and retry behaviour documented
- [ ] Risk level and confirmation assigned
- [ ] Error states and diagnostics defined
- [ ] Unit tests and non-production integration tests
- [ ] Status confirmed
