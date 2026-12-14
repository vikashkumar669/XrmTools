using System;
using System.Collections.Generic;

namespace DataverseActionStudio.Models
{
    /// <summary>Column metadata the actions need (clone rules, rollup columns, labels).</summary>
    public sealed class AttributeInfo
    {
        public AttributeInfo(string logicalName, string displayName, string type)
        {
            LogicalName = logicalName;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? logicalName : displayName;
            Type = type ?? "";
        }

        public string LogicalName { get; }
        public string DisplayName { get; }
        /// <summary>SDK AttributeTypeCode name: String, Lookup, Customer, Owner, State, Status, Picklist, Money, Virtual, PartyList, Uniqueidentifier…</summary>
        public string Type { get; }
        public bool IsValidForCreate { get; set; } = true;
        public bool IsValidForUpdate { get; set; } = true;
        public bool IsValidForRead { get; set; } = true;
        public bool IsPrimaryId { get; set; }
        public bool IsPrimaryName { get; set; }
        /// <summary>0 simple, 1 calculated, 2 rollup (SDK SourceType).</summary>
        public int SourceType { get; set; }
        /// <summary>Set for columns that belong to another column (e.g. a lookup's name), which can't be written directly.</summary>
        public string AttributeOf { get; set; }
        /// <summary>Virtual type name, e.g. "ImageType", "FileType", "MultiSelectPicklistType".</summary>
        public string TypeName { get; set; }
        public IList<string> Targets { get; set; } = new List<string>();

        public bool IsCalculated => SourceType == 1;
        public bool IsRollup => SourceType == 2;
        public string Label => string.Equals(DisplayName, LogicalName, StringComparison.Ordinal) ? LogicalName : $"{DisplayName} ({LogicalName})";
        public override string ToString() => Label;
    }

    /// <summary>A status reason and the state it belongs to (statuscode option with its statecode).</summary>
    public sealed class StatusOption
    {
        public StatusOption(int state, string stateLabel, int status, string statusLabel)
        {
            State = state;
            StateLabel = stateLabel ?? state.ToString();
            Status = status;
            StatusLabel = statusLabel ?? status.ToString();
        }

        public int State { get; }
        public string StateLabel { get; }
        public int Status { get; }
        public string StatusLabel { get; }
        public string Key => $"{State}:{Status}";
        public string Label => $"{StateLabel} · {StatusLabel}";
    }

    public enum RelationshipKind { OneToMany, ManyToMany }

    /// <summary>A relationship between two tables. For one-to-many, the referencing table holds the lookup.</summary>
    public sealed class RelationshipInfo
    {
        public string SchemaName { get; set; }
        public RelationshipKind Kind { get; set; }
        /// <summary>One-to-many: the "one" (parent) table.</summary>
        public string ReferencedTable { get; set; }
        /// <summary>One-to-many: the "many" (child) table, which has the lookup column.</summary>
        public string ReferencingTable { get; set; }
        public string ReferencingAttribute { get; set; }
        /// <summary>Many-to-many: the two tables and the intersect table.</summary>
        public string Table1 { get; set; }
        public string Table2 { get; set; }
        public string IntersectTable { get; set; }
        public string Table1IntersectAttribute { get; set; }
        public string Table2IntersectAttribute { get; set; }

        public bool Connects(string a, string b)
        {
            bool Eq(string x, string y) => string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
            return Kind == RelationshipKind.OneToMany
                ? (Eq(ReferencedTable, a) && Eq(ReferencingTable, b)) || (Eq(ReferencedTable, b) && Eq(ReferencingTable, a))
                : (Eq(Table1, a) && Eq(Table2, b)) || (Eq(Table1, b) && Eq(Table2, a));
        }

        public bool IsSelfReferencing => Kind == RelationshipKind.OneToMany
            ? string.Equals(ReferencedTable, ReferencingTable, StringComparison.OrdinalIgnoreCase)
            : string.Equals(Table1, Table2, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// One-to-many: true when the first record (of <paramref name="firstTable"/>) is the child holding the lookup.
        /// For a self-referencing relationship the first record is always the parent. Many-to-many: false.
        /// </summary>
        public bool FirstIsChild(string firstTable) =>
            Kind == RelationshipKind.OneToMany && !IsSelfReferencing && string.Equals(ReferencingTable, firstTable, StringComparison.OrdinalIgnoreCase);

        public string Describe() => Kind == RelationshipKind.ManyToMany
            ? $"{SchemaName} (many-to-many: {Table1} ↔ {Table2})"
            : $"{SchemaName} (one-to-many: {ReferencedTable} → {ReferencingTable}.{ReferencingAttribute})";
    }

    /// <summary>Record access rights; values match the Dataverse AccessRights enumeration.</summary>
    [Flags]
    public enum AccessRights
    {
        None = 0,
        Read = 1,
        Write = 2,
        Append = 4,
        AppendTo = 16,
        Create = 32,
        Delete = 65536,
        Share = 262144,
        Assign = 524288
    }

    public static class AccessRightsText
    {
        public static readonly AccessRights[] Shareable =
            { AccessRights.Read, AccessRights.Write, AccessRights.Append, AccessRights.AppendTo, AccessRights.Delete, AccessRights.Share, AccessRights.Assign };

        public static string Describe(AccessRights rights)
        {
            if (rights == AccessRights.None) return "none";
            var parts = new List<string>();
            foreach (var r in new[] { AccessRights.Read, AccessRights.Write, AccessRights.Append, AccessRights.AppendTo, AccessRights.Create, AccessRights.Delete, AccessRights.Share, AccessRights.Assign })
                if ((rights & r) == r) parts.Add(r == AccessRights.AppendTo ? "Append To" : r.ToString());
            return string.Join(", ", parts);
        }
    }

    /// <summary>A user's or team's explicit share on a record.</summary>
    public sealed class ShareEntry
    {
        public ShareEntry(RecordReference principal, AccessRights rights)
        {
            Principal = principal;
            Rights = rights;
        }

        public RecordReference Principal { get; }
        public AccessRights Rights { get; }
    }

    /// <summary>A security role held by a user, directly or through a team.</summary>
    public sealed class RoleAssignment
    {
        public string RoleName { get; set; }
        public string BusinessUnit { get; set; }
        /// <summary>Null when assigned directly; else the team it comes from.</summary>
        public string ViaTeam { get; set; }
    }

    public sealed class TeamMembership
    {
        public string TeamName { get; set; }
        public string TeamType { get; set; }
        public string BusinessUnit { get; set; }
        public bool IsDefault { get; set; }
    }

    /// <summary>One row of a FetchXML query: raw values (SDK types, aliased values unwrapped) and display text.</summary>
    public sealed class QueryRow
    {
        public QueryRow(string table, Guid id)
        {
            Table = table;
            Id = id;
        }

        public string Table { get; }
        /// <summary>Empty for aggregate rows.</summary>
        public Guid Id { get; }
        public Dictionary<string, object> Raw { get; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Display { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Text(string column) => Display.TryGetValue(column, out var v) ? v : "";
        public object Value(string column) => Raw.TryGetValue(column, out var v) ? v : null;

        /// <summary>The id of a lookup column (an SDK EntityReference exposes Id), or of a Guid column.</summary>
        public Guid? RefId(string column)
        {
            var v = Value(column);
            if (v is Guid g) return g;
            return v?.GetType().GetProperty("Id")?.GetValue(v) as Guid?;
        }

        /// <summary>An int value, from an int, an option set (Value) or a bool.</summary>
        public int? Int(string column)
        {
            var v = Value(column);
            if (v is int i) return i;
            if (v is bool b) return b ? 1 : 0;
            return v?.GetType().GetProperty("Value")?.GetValue(v) as int?;
        }

        public bool Bool(string column) => Value(column) is bool b ? b : Int(column) == 1;
    }

    /// <summary>XML-safe values for FetchXML built in the core.</summary>
    public static class Fetch
    {
        public static string Escape(string value) => System.Security.SecurityElement.Escape(value ?? "");
    }

    /// <summary>A record's raw column values (SDK types, opaque to the core) plus display text, for writes such as clone.</summary>
    public sealed class RecordValues
    {
        public RecordValues(RecordReference record)
        {
            Record = record ?? throw new ArgumentNullException(nameof(record));
        }

        public RecordReference Record { get; }
        public Dictionary<string, object> Raw { get; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Display { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Text(string column) => Display.TryGetValue(column, out var v) ? v : "";
    }
}
