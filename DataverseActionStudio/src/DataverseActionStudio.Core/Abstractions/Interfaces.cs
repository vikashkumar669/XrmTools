using System;
using System.Collections.Generic;
using System.Threading;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Abstractions
{
    /// <summary>Logging sink. Messages and record names only: never connection strings, tokens or passwords.</summary>
    public interface ILog
    {
        void Info(string message, params object[] args);
        void Warn(string message, params object[] args);
        void Error(Exception exception, string message, params object[] args);
    }

    public sealed class NullLog : ILog
    {
        public static readonly NullLog Instance = new NullLog();
        public void Info(string message, params object[] args) { }
        public void Warn(string message, params object[] args) { }
        public void Error(Exception exception, string message, params object[] args) { }
    }

    /// <summary>Table metadata, read only as needed (spec §9.2). Implemented by the Dataverse adapter in the plugin.</summary>
    public interface IMetadataService
    {
        IReadOnlyList<TableInfo> GetTables(CancellationToken cancellationToken);
        /// <summary>The table, or null when it doesn't exist in this environment.</summary>
        TableInfo GetTable(string logicalName, CancellationToken cancellationToken);
        IReadOnlyList<AttributeInfo> GetAttributes(string table, CancellationToken cancellationToken);
        /// <summary>Valid state/status combinations from the statuscode metadata (empty when the table has none).</summary>
        IReadOnlyList<StatusOption> GetStatusOptions(string table, CancellationToken cancellationToken);
        /// <summary>One-to-many (both directions) and many-to-many relationships the table takes part in.</summary>
        IReadOnlyList<RelationshipInfo> GetRelationships(string table, CancellationToken cancellationToken);
    }

    /// <summary>Record reads and writes. Writes report "outcome unknown" on timeouts (see the adapter).</summary>
    public interface IRecordService
    {
        /// <summary>Records whose primary name contains the text (or whose ID is the text), at most <paramref name="top"/>.</summary>
        IReadOnlyList<RecordReference> SearchRecords(TableInfo table, string text, int top, CancellationToken cancellationToken);
        RecordSnapshot Retrieve(TableInfo table, Guid id, CancellationToken cancellationToken);
        /// <summary>Raw values for writing back (clone); all columns when <paramref name="columns"/> is null.</summary>
        RecordValues RetrieveValues(TableInfo table, Guid id, IEnumerable<string> columns, CancellationToken cancellationToken);
        Guid Create(string table, IDictionary<string, object> values, CancellationToken cancellationToken);
        void SetState(string table, Guid id, int state, int status, CancellationToken cancellationToken);
        void Delete(string table, Guid id, CancellationToken cancellationToken);
        /// <summary>Links the records. For one-to-many, <paramref name="a"/>/<paramref name="b"/> may be given in either order.</summary>
        void Associate(RelationshipInfo relationship, RecordReference a, RecordReference b, CancellationToken cancellationToken);
        void Disassociate(RelationshipInfo relationship, RecordReference a, RecordReference b, CancellationToken cancellationToken);
        bool AreAssociated(RelationshipInfo relationship, RecordReference a, RecordReference b, CancellationToken cancellationToken);
        /// <summary>Recalculates a rollup column now and returns its new value as text.</summary>
        string CalculateRollup(RecordReference record, string column, CancellationToken cancellationToken);
        /// <summary>Runs a FetchXML query (reads only).</summary>
        IReadOnlyList<QueryRow> Query(string fetchXml, CancellationToken cancellationToken);
    }

    /// <summary>Business operations of Phase 3+ (queues, leads, routing, marketing lists, email, teams, processes, goals).</summary>
    public interface IOperationsService
    {
        /// <summary>Adds (or moves, when <paramref name="sourceQueueId"/> is set) the record to a queue; returns the queue item.</summary>
        Guid AddToQueue(RecordReference target, Guid queueId, Guid? sourceQueueId, CancellationToken cancellationToken);
        void PickFromQueue(Guid queueItemId, Guid workerId, bool removeQueueItem, CancellationToken cancellationToken);
        void ReleaseToQueue(Guid queueItemId, CancellationToken cancellationToken);
        void RemoveFromQueue(Guid queueItemId, CancellationToken cancellationToken);
        /// <summary>Qualifies a lead; returns the records Dataverse created.</summary>
        IReadOnlyList<RecordReference> QualifyLead(Guid leadId, bool createAccount, bool createContact, bool createOpportunity, int status, CancellationToken cancellationToken);
        void ApplyRoutingRule(RecordReference target, CancellationToken cancellationToken);
        void AddListMember(Guid listId, Guid memberId, CancellationToken cancellationToken);
        void RemoveListMember(Guid listId, Guid memberId, CancellationToken cancellationToken);
        void CopyListMembers(Guid sourceListId, Guid targetListId, CancellationToken cancellationToken);
        void AddItemToCampaign(Guid campaignId, RecordReference item, CancellationToken cancellationToken);
        /// <summary>Creates a draft email from one user to users; returns its id.</summary>
        Guid CreateEmail(RecordReference from, IReadOnlyList<RecordReference> to, string subject, string body, CancellationToken cancellationToken);
        /// <summary>Sends a draft email. With <paramref name="issueSend"/> false it is only marked as sent, not delivered.</summary>
        void SendEmail(Guid emailId, bool issueSend, CancellationToken cancellationToken);
        void AddTeamMembers(Guid teamId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken);
        void RemoveTeamMembers(Guid teamId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken);
        void SetProcess(RecordReference target, Guid processId, CancellationToken cancellationToken);
        void RecalculateGoal(Guid goalId, CancellationToken cancellationToken);
    }

    /// <summary>Sharing and security inspection.</summary>
    public interface ISecurityService
    {
        IReadOnlyList<ShareEntry> GetExplicitShares(RecordReference record, CancellationToken cancellationToken);
        /// <summary>Effective access of a user or team on the record, from all sources (roles, ownership, shares).</summary>
        AccessRights GetEffectiveAccess(RecordReference record, RecordReference principal, CancellationToken cancellationToken);
        /// <summary>Sets the principal's explicit share to exactly <paramref name="rights"/> (grant when none existed).</summary>
        void SetShare(RecordReference record, RecordReference principal, AccessRights rights, bool alreadyShared, CancellationToken cancellationToken);
        void RevokeShare(RecordReference record, RecordReference principal, CancellationToken cancellationToken);
        IReadOnlyList<RoleAssignment> GetUserRoles(Guid userId, CancellationToken cancellationToken);
        IReadOnlyList<TeamMembership> GetUserTeams(Guid userId, CancellationToken cancellationToken);
        /// <summary>The connected user, for "me" defaults and owner explanations.</summary>
        Guid GetCurrentUserId(CancellationToken cancellationToken);
    }

    /// <summary>The Dataverse services available to actions for the current connection.</summary>
    public sealed class DataverseServices
    {
        public DataverseServices(IMetadataService metadata, IRecordService records, ISecurityService security = null, IOperationsService operations = null)
        {
            Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
            Records = records ?? throw new ArgumentNullException(nameof(records));
            Security = security;
            Operations = operations;
        }

        public IMetadataService Metadata { get; }
        public IRecordService Records { get; }
        public ISecurityService Security { get; }
        public IOperationsService Operations { get; }
    }
}
