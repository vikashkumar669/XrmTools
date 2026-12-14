using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.ServiceModel;
using System.Threading;
using DataverseActionStudio.Abstractions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using AccessRights = DataverseActionStudio.Models.AccessRights;
using SdkAccessRights = Microsoft.Crm.Sdk.Messages.AccessRights;

namespace DataverseActionStudio.Data
{
    /// <summary>
    /// Dataverse adapter: the only place that talks to the SDK. Translates SDK faults into core exceptions so the execution
    /// coordinator can report failed vs. unknown outcomes honestly.
    /// </summary>
    internal static class SdkCall
    {
        /// <param name="hasSideEffects">For writes, a timeout or dropped connection means the outcome is unknown, not failed.</param>
        public static T Run<T>(Func<T> call, bool hasSideEffects = false)
        {
            try
            {
                return call();
            }
            catch (FaultException<OrganizationServiceFault> ex)
            {
                var code = ex.Detail == null ? null : "0x" + ex.Detail.ErrorCode.ToString("X8", CultureInfo.InvariantCulture);
                throw new DataverseOperationException(ex.Detail?.Message ?? ex.Message, code, ex);
            }
            catch (Exception ex) when (ex is TimeoutException || ex is CommunicationException)
            {
                if (hasSideEffects) throw new OutcomeUnknownException(ex.Message, ex);
                throw new DataverseOperationException("Dataverse didn't answer in time: " + ex.Message, null, ex);
            }
        }

        public static void Write(Action call) => Run(() => { call(); return true; }, hasSideEffects: true);
    }

    internal static class SdkFormat
    {
        public static string Value(Entity entity, string key, object value)
        {
            if (entity.FormattedValues.TryGetValue(key, out var formatted))
            {
                switch (value)
                {
                    case EntityReference r: return $"{formatted} ({r.LogicalName} · {r.Id})";
                    case OptionSetValue o: return $"{formatted} ({o.Value})";
                    default: return formatted;
                }
            }
            switch (value)
            {
                case null: return "";
                case EntityReference r: return $"{r.Name ?? "(no name)"} ({r.LogicalName} · {r.Id})";
                case OptionSetValue o: return o.Value.ToString(CultureInfo.InvariantCulture);
                case OptionSetValueCollection oc: return string.Join(", ", oc.Select(o => o.Value));
                case Money m: return m.Value.ToString(CultureInfo.CurrentCulture);
                case AliasedValue av: return Value(new Entity(), key, av.Value);
                case DateTime d: return d.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
                case EntityCollection ec: return $"({ec.Entities.Count} records)";
                case byte[] bytes: return $"(binary, {bytes.Length:N0} bytes)";
                case bool b: return b ? "Yes" : "No";
                case IFormattable f: return f.ToString(null, CultureInfo.CurrentCulture);
                default: return value.ToString();
            }
        }

        public static string Label(Label label) => label?.UserLocalizedLabel?.Label ?? label?.LocalizedLabels?.FirstOrDefault()?.Label;
    }

    internal sealed class DataverseMetadataService : IMetadataService
    {
        private readonly IOrganizationService _service;
        private readonly object _lock = new object();
        private List<TableInfo> _tables;
        private readonly Dictionary<string, TableInfo> _single = new Dictionary<string, TableInfo>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, EntityMetadata> _attributes = new Dictionary<string, EntityMetadata>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, EntityMetadata> _relationships = new Dictionary<string, EntityMetadata>(StringComparer.OrdinalIgnoreCase);

        public DataverseMetadataService(IOrganizationService service)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
        }

        public bool TablesLoaded
        {
            get { lock (_lock) return _tables != null; }
        }

        public IReadOnlyList<TableInfo> GetTables(CancellationToken cancellationToken)
        {
            lock (_lock) if (_tables != null) return _tables;
            var response = SdkCall.Run(() => (RetrieveAllEntitiesResponse)_service.Execute(new RetrieveAllEntitiesRequest
            {
                EntityFilters = EntityFilters.Entity,
                RetrieveAsIfPublished = false
            }));
            cancellationToken.ThrowIfCancellationRequested();
            var tables = response.EntityMetadata
                .Where(m => m.IsIntersect != true && !string.IsNullOrEmpty(m.PrimaryIdAttribute))
                .Select(Map)
                .OrderBy(t => t.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            lock (_lock) _tables = tables;
            return tables;
        }

        public TableInfo GetTable(string logicalName, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(logicalName)) return null;
            lock (_lock)
            {
                var cached = _tables?.FirstOrDefault(t => string.Equals(t.LogicalName, logicalName, StringComparison.OrdinalIgnoreCase));
                if (cached != null) return cached;
                if (_single.TryGetValue(logicalName, out cached)) return cached;
            }
            var metadata = TryRetrieve(logicalName, EntityFilters.Entity, cancellationToken);
            if (metadata == null) return null;
            var table = Map(metadata);
            lock (_lock) _single[logicalName] = table;
            return table;
        }

        public IReadOnlyList<AttributeInfo> GetAttributes(string table, CancellationToken cancellationToken)
        {
            var metadata = Cached(_attributes, table, EntityFilters.Attributes, cancellationToken);
            if (metadata?.Attributes == null) return new AttributeInfo[0];
            return metadata.Attributes.Select(MapAttribute).OrderBy(a => a.LogicalName).ToList();
        }

        public IReadOnlyList<StatusOption> GetStatusOptions(string table, CancellationToken cancellationToken)
        {
            var metadata = Cached(_attributes, table, EntityFilters.Attributes, cancellationToken);
            var status = metadata?.Attributes?.OfType<StatusAttributeMetadata>().FirstOrDefault(a => a.LogicalName == "statuscode");
            var state = metadata?.Attributes?.OfType<StateAttributeMetadata>().FirstOrDefault(a => a.LogicalName == "statecode");
            if (status?.OptionSet?.Options == null) return new StatusOption[0];
            string StateLabel(int value) => SdkFormat.Label(state?.OptionSet?.Options?.FirstOrDefault(o => o.Value == value)?.Label) ?? value.ToString(CultureInfo.InvariantCulture);
            return status.OptionSet.Options.OfType<StatusOptionMetadata>()
                .Where(o => o.Value.HasValue && o.State.HasValue)
                .OrderBy(o => o.State).ThenBy(o => o.Value)
                .Select(o => new StatusOption(o.State.Value, StateLabel(o.State.Value), o.Value.Value, SdkFormat.Label(o.Label)))
                .ToList();
        }

        public IReadOnlyList<RelationshipInfo> GetRelationships(string table, CancellationToken cancellationToken)
        {
            var metadata = Cached(_relationships, table, EntityFilters.Relationships, cancellationToken);
            if (metadata == null) return new RelationshipInfo[0];
            var list = new List<RelationshipInfo>();
            foreach (var r in (metadata.OneToManyRelationships ?? new OneToManyRelationshipMetadata[0])
                     .Concat(metadata.ManyToOneRelationships ?? new OneToManyRelationshipMetadata[0]))
            {
                if (list.Any(x => x.SchemaName == r.SchemaName)) continue; // self-referencing ones appear in both lists
                list.Add(new RelationshipInfo
                {
                    SchemaName = r.SchemaName,
                    Kind = RelationshipKind.OneToMany,
                    ReferencedTable = r.ReferencedEntity,
                    ReferencingTable = r.ReferencingEntity,
                    ReferencingAttribute = r.ReferencingAttribute
                });
            }
            foreach (var r in metadata.ManyToManyRelationships ?? new ManyToManyRelationshipMetadata[0])
            {
                if (list.Any(x => x.SchemaName == r.SchemaName)) continue;
                list.Add(new RelationshipInfo
                {
                    SchemaName = r.SchemaName,
                    Kind = RelationshipKind.ManyToMany,
                    Table1 = r.Entity1LogicalName,
                    Table2 = r.Entity2LogicalName,
                    IntersectTable = r.IntersectEntityName,
                    Table1IntersectAttribute = r.Entity1IntersectAttribute,
                    Table2IntersectAttribute = r.Entity2IntersectAttribute
                });
            }
            return list;
        }

        private EntityMetadata Cached(Dictionary<string, EntityMetadata> cache, string table, EntityFilters filters, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(table)) return null;
            lock (_lock) if (cache.TryGetValue(table, out var hit)) return hit;
            var metadata = TryRetrieve(table, filters, ct);
            if (metadata != null) lock (_lock) cache[table] = metadata;
            return metadata;
        }

        private EntityMetadata TryRetrieve(string logicalName, EntityFilters filters, CancellationToken ct)
        {
            try
            {
                var response = SdkCall.Run(() => (RetrieveEntityResponse)_service.Execute(new RetrieveEntityRequest
                {
                    LogicalName = logicalName.Trim().ToLowerInvariant(),
                    EntityFilters = filters
                }));
                ct.ThrowIfCancellationRequested();
                return response.EntityMetadata;
            }
            catch (DataverseOperationException ex) when (ex.Message.IndexOf("Could not find", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                         ex.ErrorCode == "0x80041102" /* EntityMetadata not found */)
            {
                return null;
            }
        }

        private static TableInfo Map(EntityMetadata m) =>
            new TableInfo(m.LogicalName, m.DisplayName?.UserLocalizedLabel?.Label, m.PrimaryIdAttribute, m.PrimaryNameAttribute)
            {
                OwnershipType = m.OwnershipType?.ToString()
            };

        private static AttributeInfo MapAttribute(AttributeMetadata a)
        {
            // SourceType (calculated/rollup) is declared on the typed metadata classes, not on AttributeMetadata itself
            var sourceType = a.GetType().GetProperty("SourceType")?.GetValue(a) as int?;
            return new AttributeInfo(a.LogicalName, SdkFormat.Label(a.DisplayName), a.AttributeType?.ToString())
            {
                IsValidForCreate = a.IsValidForCreate == true,
                IsValidForUpdate = a.IsValidForUpdate == true,
                IsValidForRead = a.IsValidForRead == true,
                IsPrimaryId = a.IsPrimaryId == true,
                IsPrimaryName = a.IsPrimaryName == true,
                SourceType = sourceType ?? 0,
                AttributeOf = a.AttributeOf,
                TypeName = a.AttributeTypeName?.Value,
                Targets = (a as LookupAttributeMetadata)?.Targets?.ToList() ?? new List<string>()
            };
        }
    }

    internal sealed class DataverseRecordService : IRecordService
    {
        private readonly IOrganizationService _service;

        public DataverseRecordService(IOrganizationService service)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
        }

        public IReadOnlyList<RecordReference> SearchRecords(TableInfo table, string text, int top, CancellationToken cancellationToken)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            var query = new QueryExpression(table.LogicalName) { TopCount = Math.Max(1, Math.Min(top, 5000)), NoLock = true };
            query.ColumnSet = string.IsNullOrEmpty(table.PrimaryNameAttribute)
                ? new ColumnSet(table.PrimaryIdAttribute)
                : new ColumnSet(table.PrimaryIdAttribute, table.PrimaryNameAttribute);

            text = (text ?? "").Trim();
            if (Guid.TryParse(text, out var id))
                query.Criteria.AddCondition(table.PrimaryIdAttribute, ConditionOperator.Equal, id);
            else if (text.Length > 0 && !string.IsNullOrEmpty(table.PrimaryNameAttribute))
                query.Criteria.AddCondition(table.PrimaryNameAttribute, ConditionOperator.Like, "%" + EscapeLike(text) + "%");
            if (!string.IsNullOrEmpty(table.PrimaryNameAttribute)) query.AddOrder(table.PrimaryNameAttribute, OrderType.Ascending);

            var result = SdkCall.Run(() => _service.RetrieveMultiple(query));
            cancellationToken.ThrowIfCancellationRequested();
            return result.Entities
                .Select(e => new RecordReference(table.LogicalName, e.Id,
                    string.IsNullOrEmpty(table.PrimaryNameAttribute) ? null : e.GetAttributeValue<string>(table.PrimaryNameAttribute)))
                .ToList();
        }

        public RecordSnapshot Retrieve(TableInfo table, Guid id, CancellationToken cancellationToken)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            var entity = SdkCall.Run(() => _service.Retrieve(table.LogicalName, id, new ColumnSet(true)));
            cancellationToken.ThrowIfCancellationRequested();
            var name = string.IsNullOrEmpty(table.PrimaryNameAttribute) ? null : entity.GetAttributeValue<string>(table.PrimaryNameAttribute);
            var columns = entity.Attributes
                .Select(a => new KeyValuePair<string, string>(a.Key, SdkFormat.Value(entity, a.Key, a.Value)))
                .ToList();
            return new RecordSnapshot(new RecordReference(table.LogicalName, id, name), columns);
        }

        public RecordValues RetrieveValues(TableInfo table, Guid id, IEnumerable<string> columns, CancellationToken cancellationToken)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            var set = columns == null ? new ColumnSet(true) : new ColumnSet(columns.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            var entity = SdkCall.Run(() => _service.Retrieve(table.LogicalName, id, set));
            cancellationToken.ThrowIfCancellationRequested();
            var name = string.IsNullOrEmpty(table.PrimaryNameAttribute) ? null : entity.GetAttributeValue<string>(table.PrimaryNameAttribute);
            var values = new RecordValues(new RecordReference(table.LogicalName, id, name));
            foreach (var a in entity.Attributes)
            {
                values.Raw[a.Key] = a.Value;
                values.Display[a.Key] = SdkFormat.Value(entity, a.Key, a.Value);
            }
            return values;
        }

        public Guid Create(string table, IDictionary<string, object> values, CancellationToken cancellationToken)
        {
            var entity = new Entity(table);
            foreach (var kv in values) entity[kv.Key] = kv.Value;
            return SdkCall.Run(() => _service.Create(entity), hasSideEffects: true);
        }

        public void SetState(string table, Guid id, int state, int status, CancellationToken cancellationToken)
        {
            var entity = new Entity(table, id)
            {
                ["statecode"] = new OptionSetValue(state),
                ["statuscode"] = new OptionSetValue(status)
            };
            SdkCall.Write(() => _service.Update(entity));
        }

        public void Delete(string table, Guid id, CancellationToken cancellationToken) =>
            SdkCall.Write(() => _service.Delete(table, id));

        public void Associate(RelationshipInfo relationship, RecordReference a, RecordReference b, CancellationToken cancellationToken) =>
            SdkCall.Write(() => _service.Execute(Link(new AssociateRequest(), relationship, a, b)));

        public void Disassociate(RelationshipInfo relationship, RecordReference a, RecordReference b, CancellationToken cancellationToken) =>
            SdkCall.Write(() => _service.Execute(Link(new DisassociateRequest(), relationship, a, b)));

        /// <summary>
        /// Fills an Associate/Disassociate request. One-to-many: the target is the parent and the related entity the child.
        /// Self-referencing relationships need the role of the target; the first record is the parent / the Entity1 side.
        /// </summary>
        private static OrganizationRequest Link(OrganizationRequest request, RelationshipInfo r, RecordReference a, RecordReference b)
        {
            RecordReference target = a, related = b;
            if (r.Kind == RelationshipKind.OneToMany && r.FirstIsChild(a.TableLogicalName)) { target = b; related = a; }
            var relationship = new Relationship(r.SchemaName);
            if (r.IsSelfReferencing)
                relationship.PrimaryEntityRole = r.Kind == RelationshipKind.OneToMany ? EntityRole.Referenced : EntityRole.Referencing;
            request["Target"] = new EntityReference(target.TableLogicalName, target.Id);
            request["Relationship"] = relationship;
            request["RelatedEntities"] = new EntityReferenceCollection { new EntityReference(related.TableLogicalName, related.Id) };
            return request;
        }

        public bool AreAssociated(RelationshipInfo r, RecordReference a, RecordReference b, CancellationToken cancellationToken)
        {
            if (r.Kind == RelationshipKind.OneToMany)
            {
                var childIsA = r.FirstIsChild(a.TableLogicalName);
                var child = childIsA ? a : b;
                var parent = childIsA ? b : a;
                var entity = SdkCall.Run(() => _service.Retrieve(child.TableLogicalName, child.Id, new ColumnSet(r.ReferencingAttribute)));
                return entity.GetAttributeValue<EntityReference>(r.ReferencingAttribute)?.Id == parent.Id;
            }

            bool Exists(Guid first, Guid second)
            {
                var query = new QueryExpression(r.IntersectTable) { TopCount = 1, ColumnSet = new ColumnSet(false) };
                query.Criteria.AddCondition(r.Table1IntersectAttribute, ConditionOperator.Equal, first);
                query.Criteria.AddCondition(r.Table2IntersectAttribute, ConditionOperator.Equal, second);
                return SdkCall.Run(() => _service.RetrieveMultiple(query)).Entities.Count > 0;
            }

            if (r.IsSelfReferencing) return Exists(a.Id, b.Id) || Exists(b.Id, a.Id);
            var aIsTable1 = string.Equals(r.Table1, a.TableLogicalName, StringComparison.OrdinalIgnoreCase);
            return aIsTable1 ? Exists(a.Id, b.Id) : Exists(b.Id, a.Id);
        }

        public string CalculateRollup(RecordReference record, string column, CancellationToken cancellationToken)
        {
            var response = SdkCall.Run(() => (CalculateRollupFieldResponse)_service.Execute(new CalculateRollupFieldRequest
            {
                Target = new EntityReference(record.TableLogicalName, record.Id),
                FieldName = column
            }), hasSideEffects: true);
            var entity = response.Entity;
            return entity != null && entity.Attributes.TryGetValue(column, out var value) ? SdkFormat.Value(entity, column, value) : "";
        }

        public IReadOnlyList<QueryRow> Query(string fetchXml, CancellationToken cancellationToken)
        {
            var result = SdkCall.Run(() => _service.RetrieveMultiple(new FetchExpression(fetchXml)));
            cancellationToken.ThrowIfCancellationRequested();
            return result.Entities.Select(e =>
            {
                var row = new QueryRow(e.LogicalName, e.Id);
                foreach (var a in e.Attributes)
                {
                    row.Raw[a.Key] = a.Value is AliasedValue av ? av.Value : a.Value;
                    row.Display[a.Key] = SdkFormat.Value(e, a.Key, a.Value);
                }
                return row;
            }).ToList();
        }

        /// <summary>Dataverse LIKE treats %, _ and [ as wildcards; escape them so the user's text is matched literally.</summary>
        private static string EscapeLike(string text) => text.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
    }

    internal sealed class DataverseOperationsService : IOperationsService
    {
        private readonly IOrganizationService _service;

        public DataverseOperationsService(IOrganizationService service)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
        }

        private void Write(OrganizationRequest request) => SdkCall.Write(() => _service.Execute(request));
        private static EntityReference Ref(RecordReference r) => new EntityReference(r.TableLogicalName, r.Id);

        public Guid AddToQueue(RecordReference target, Guid queueId, Guid? sourceQueueId, CancellationToken cancellationToken)
        {
            var request = new AddToQueueRequest { Target = Ref(target), DestinationQueueId = queueId };
            if (sourceQueueId.HasValue) request.SourceQueueId = sourceQueueId.Value;
            return SdkCall.Run(() => ((AddToQueueResponse)_service.Execute(request)).QueueItemId, hasSideEffects: true);
        }

        public void PickFromQueue(Guid queueItemId, Guid workerId, bool removeQueueItem, CancellationToken cancellationToken) =>
            Write(new PickFromQueueRequest { QueueItemId = queueItemId, WorkerId = workerId, RemoveQueueItem = removeQueueItem });

        public void ReleaseToQueue(Guid queueItemId, CancellationToken cancellationToken) => Write(new ReleaseToQueueRequest { QueueItemId = queueItemId });

        public void RemoveFromQueue(Guid queueItemId, CancellationToken cancellationToken) => Write(new RemoveFromQueueRequest { QueueItemId = queueItemId });

        public IReadOnlyList<RecordReference> QualifyLead(Guid leadId, bool createAccount, bool createContact, bool createOpportunity, int status, CancellationToken cancellationToken)
        {
            var response = SdkCall.Run(() => (QualifyLeadResponse)_service.Execute(new QualifyLeadRequest
            {
                LeadId = new EntityReference("lead", leadId),
                CreateAccount = createAccount,
                CreateContact = createContact,
                CreateOpportunity = createOpportunity,
                Status = new OptionSetValue(status)
            }), hasSideEffects: true);
            return (response.CreatedEntities ?? new EntityReferenceCollection())
                .Select(r => new RecordReference(r.LogicalName, r.Id, r.Name)).ToList();
        }

        public void ApplyRoutingRule(RecordReference target, CancellationToken cancellationToken) => Write(new ApplyRoutingRuleRequest { Target = Ref(target) });

        public void AddListMember(Guid listId, Guid memberId, CancellationToken cancellationToken) => Write(new AddMemberListRequest { ListId = listId, EntityId = memberId });

        public void RemoveListMember(Guid listId, Guid memberId, CancellationToken cancellationToken) => Write(new RemoveMemberListRequest { ListId = listId, EntityId = memberId });

        public void CopyListMembers(Guid sourceListId, Guid targetListId, CancellationToken cancellationToken) =>
            Write(new CopyMembersListRequest { SourceListId = sourceListId, TargetListId = targetListId });

        public void AddItemToCampaign(Guid campaignId, RecordReference item, CancellationToken cancellationToken) =>
            Write(new AddItemCampaignRequest { CampaignId = campaignId, EntityId = item.Id, EntityName = item.TableLogicalName });

        public Guid CreateEmail(RecordReference from, IReadOnlyList<RecordReference> to, string subject, string body, CancellationToken cancellationToken)
        {
            Entity Party(RecordReference r) => new Entity("activityparty") { ["partyid"] = Ref(r) };
            var email = new Entity("email")
            {
                ["from"] = new EntityCollection(new List<Entity> { Party(from) }),
                ["to"] = new EntityCollection(to.Select(Party).ToList()),
                ["subject"] = subject,
                ["description"] = body,
                ["directioncode"] = true
            };
            return SdkCall.Run(() => _service.Create(email), hasSideEffects: true);
        }

        public void SendEmail(Guid emailId, bool issueSend, CancellationToken cancellationToken) =>
            Write(new SendEmailRequest { EmailId = emailId, IssueSend = issueSend, TrackingToken = "" });

        public void AddTeamMembers(Guid teamId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken) =>
            Write(new AddMembersTeamRequest { TeamId = teamId, MemberIds = userIds.ToArray() });

        public void RemoveTeamMembers(Guid teamId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken) =>
            Write(new RemoveMembersTeamRequest { TeamId = teamId, MemberIds = userIds.ToArray() });

        public void SetProcess(RecordReference target, Guid processId, CancellationToken cancellationToken) =>
            Write(new SetProcessRequest { Target = Ref(target), NewProcess = new EntityReference("workflow", processId) });

        public void RecalculateGoal(Guid goalId, CancellationToken cancellationToken) => Write(new RecalculateRequest { Target = new EntityReference("goal", goalId) });
    }

    internal sealed class DataverseSecurityService : ISecurityService
    {
        private readonly IOrganizationService _service;
        private Guid? _currentUser;

        public DataverseSecurityService(IOrganizationService service)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
        }

        public IReadOnlyList<ShareEntry> GetExplicitShares(RecordReference record, CancellationToken cancellationToken)
        {
            var response = SdkCall.Run(() => (RetrieveSharedPrincipalsAndAccessResponse)_service.Execute(new RetrieveSharedPrincipalsAndAccessRequest
            {
                Target = new EntityReference(record.TableLogicalName, record.Id)
            }));
            return (response.PrincipalAccesses ?? new PrincipalAccess[0])
                .Select(p => new ShareEntry(new RecordReference(p.Principal.LogicalName, p.Principal.Id, p.Principal.Name), (AccessRights)(int)p.AccessMask))
                .ToList();
        }

        public AccessRights GetEffectiveAccess(RecordReference record, RecordReference principal, CancellationToken cancellationToken)
        {
            var response = SdkCall.Run(() => (RetrievePrincipalAccessResponse)_service.Execute(new RetrievePrincipalAccessRequest
            {
                Principal = new EntityReference(principal.TableLogicalName, principal.Id),
                Target = new EntityReference(record.TableLogicalName, record.Id)
            }));
            return (AccessRights)(int)response.AccessRights;
        }

        public void SetShare(RecordReference record, RecordReference principal, AccessRights rights, bool alreadyShared, CancellationToken cancellationToken)
        {
            var access = new PrincipalAccess
            {
                Principal = new EntityReference(principal.TableLogicalName, principal.Id),
                AccessMask = (SdkAccessRights)(int)rights
            };
            var target = new EntityReference(record.TableLogicalName, record.Id);
            OrganizationRequest request = alreadyShared
                ? (OrganizationRequest)new ModifyAccessRequest { PrincipalAccess = access, Target = target }
                : new GrantAccessRequest { PrincipalAccess = access, Target = target };
            SdkCall.Write(() => _service.Execute(request));
        }

        public void RevokeShare(RecordReference record, RecordReference principal, CancellationToken cancellationToken) =>
            SdkCall.Write(() => _service.Execute(new RevokeAccessRequest
            {
                Revokee = new EntityReference(principal.TableLogicalName, principal.Id),
                Target = new EntityReference(record.TableLogicalName, record.Id)
            }));

        public IReadOnlyList<RoleAssignment> GetUserRoles(Guid userId, CancellationToken cancellationToken)
        {
            var roles = new List<RoleAssignment>();

            // Direct: role ← systemuserroles (systemuserid)
            var direct = new QueryExpression("role") { ColumnSet = new ColumnSet("name", "businessunitid"), NoLock = true };
            var sur = direct.AddLink("systemuserroles", "roleid", "roleid");
            sur.LinkCriteria.AddCondition("systemuserid", ConditionOperator.Equal, userId);
            foreach (var e in SdkCall.Run(() => _service.RetrieveMultiple(direct)).Entities)
                roles.Add(new RoleAssignment { RoleName = e.GetAttributeValue<string>("name"), BusinessUnit = e.GetAttributeValue<EntityReference>("businessunitid")?.Name });
            cancellationToken.ThrowIfCancellationRequested();

            // Through teams: role ← teamroles ← team ← teammembership (systemuserid)
            var viaTeam = new QueryExpression("role") { ColumnSet = new ColumnSet("name", "businessunitid"), NoLock = true };
            var tr = viaTeam.AddLink("teamroles", "roleid", "roleid");
            var team = tr.AddLink("team", "teamid", "teamid");
            team.EntityAlias = "t";
            team.Columns = new ColumnSet("name");
            var tm = team.AddLink("teammembership", "teamid", "teamid");
            tm.LinkCriteria.AddCondition("systemuserid", ConditionOperator.Equal, userId);
            foreach (var e in SdkCall.Run(() => _service.RetrieveMultiple(viaTeam)).Entities)
                roles.Add(new RoleAssignment
                {
                    RoleName = e.GetAttributeValue<string>("name"),
                    BusinessUnit = e.GetAttributeValue<EntityReference>("businessunitid")?.Name,
                    ViaTeam = e.GetAttributeValue<AliasedValue>("t.name")?.Value as string ?? "(team)"
                });
            return roles;
        }

        public IReadOnlyList<TeamMembership> GetUserTeams(Guid userId, CancellationToken cancellationToken)
        {
            var query = new QueryExpression("team") { ColumnSet = new ColumnSet("name", "teamtype", "businessunitid", "isdefault"), NoLock = true };
            var tm = query.AddLink("teammembership", "teamid", "teamid");
            tm.LinkCriteria.AddCondition("systemuserid", ConditionOperator.Equal, userId);
            return SdkCall.Run(() => _service.RetrieveMultiple(query)).Entities
                .Select(e => new TeamMembership
                {
                    TeamName = e.GetAttributeValue<string>("name"),
                    TeamType = e.FormattedValues.TryGetValue("teamtype", out var t) ? t : e.GetAttributeValue<OptionSetValue>("teamtype")?.Value.ToString(),
                    BusinessUnit = e.GetAttributeValue<EntityReference>("businessunitid")?.Name,
                    IsDefault = e.GetAttributeValue<bool>("isdefault")
                })
                .ToList();
        }

        public Guid GetCurrentUserId(CancellationToken cancellationToken)
        {
            if (_currentUser.HasValue) return _currentUser.Value;
            var id = SdkCall.Run(() => ((WhoAmIResponse)_service.Execute(new WhoAmIRequest())).UserId);
            _currentUser = id;
            return id;
        }
    }

    /// <summary>Routes core log calls to the XrmToolBox log. Messages and record names only: never secrets.</summary>
    internal sealed class PluginLog : ILog
    {
        private readonly Action<string, object[]> _info, _warn, _error;

        public PluginLog(Action<string, object[]> info, Action<string, object[]> warn, Action<string, object[]> error)
        {
            _info = info;
            _warn = warn;
            _error = error;
        }

        public void Info(string message, params object[] args) => Safe(_info, message, args);
        public void Warn(string message, params object[] args) => Safe(_warn, message, args);

        public void Error(Exception exception, string message, params object[] args)
        {
            var text = args == null || args.Length == 0 ? message : string.Format(message, args);
            Safe(_error, "{0}\r\n{1}", new object[] { text, Reporting.Redactor.Redact(exception?.ToString()) });
        }

        private static void Safe(Action<string, object[]> sink, string message, object[] args)
        {
            try { sink?.Invoke(message, args ?? new object[0]); }
            catch { /* logging must never break the tool */ }
        }
    }
}
