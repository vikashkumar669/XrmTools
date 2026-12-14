using System;
using System.Collections.Generic;
using System.Linq;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Actions
{
    /// <summary>
    /// Decides which columns of a source record can be copied to a new record, and why the others can't (spec §9.4).
    /// Clone is never "copy every attribute": keys, system-managed, calculated and rollup columns, status, owner and
    /// columns that can't be set on create are excluded with a reason the user sees.
    /// </summary>
    public static class ClonePlanner
    {
        public sealed class Exclusion
        {
            public Exclusion(AttributeInfo attribute, string reason)
            {
                Attribute = attribute;
                Reason = reason;
            }

            public AttributeInfo Attribute { get; }
            public string Reason { get; }
            public override string ToString() => $"{Attribute.Label}: {Reason}";
        }

        public sealed class Plan
        {
            public List<AttributeInfo> Included { get; } = new List<AttributeInfo>();
            public List<Exclusion> Excluded { get; } = new List<Exclusion>();
        }

        /// <summary>Columns Dataverse manages itself; copying them would fail or misstate the copy's history.</summary>
        public static readonly HashSet<string> SystemColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "createdon", "createdby", "createdonbehalfby", "modifiedon", "modifiedby", "modifiedonbehalfby",
            "overriddencreatedon", "importsequencenumber", "versionnumber", "timezoneruleversionnumber", "utcconversiontimezonecode",
            "owningbusinessunit", "owninguser", "owningteam", "owneridtype", "ownerid",
            "processid", "stageid", "traversedpath", "exchangerate", "statecode", "statuscode",
            "entityimageid", "entityimage_timestamp", "entityimage_url", "entityimage"
        };

        private static readonly HashSet<string> NotCopyableTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Uniqueidentifier", "PartyList", "CalendarRules", "ManagedProperty", "EntityName"
        };

        public static Plan Build(IEnumerable<AttributeInfo> attributes, RecordValues source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var plan = new Plan();
            var all = (attributes ?? Enumerable.Empty<AttributeInfo>()).ToList();
            foreach (var a in all.OrderBy(a => a.LogicalName, StringComparer.OrdinalIgnoreCase))
            {
                if (!source.Raw.TryGetValue(a.LogicalName, out var value) || value == null) continue; // empty on the source: nothing to copy
                var reason = WhyExcluded(a) ?? DerivedFrom(a, all);
                if (reason == null) plan.Included.Add(a);
                else plan.Excluded.Add(new Exclusion(a, reason));
            }
            return plan;
        }

        /// <summary>The reason a column is never copied, or null when it can be.</summary>
        public static string WhyExcluded(AttributeInfo a)
        {
            if (a.IsPrimaryId) return "primary key: the copy gets a new ID";
            if (string.Equals(a.LogicalName, "ownerid", StringComparison.OrdinalIgnoreCase) || a.Type == "Owner") return "owner: set by the Owner option";
            if (a.Type == "State" || a.Type == "Status") return "status: the copy starts in its default status";
            if (SystemColumns.Contains(a.LogicalName)) return "system-managed";
            if (a.IsCalculated) return "calculated column: Dataverse computes it";
            if (a.IsRollup) return "rollup column: Dataverse recalculates it";
            if (!string.IsNullOrEmpty(a.AttributeOf)) return $"part of column {a.AttributeOf}";
            if (string.Equals(a.TypeName, "ImageType", StringComparison.OrdinalIgnoreCase)) return "image columns aren't copied";
            if (string.Equals(a.TypeName, "FileType", StringComparison.OrdinalIgnoreCase)) return "file columns aren't copied";
            if (NotCopyableTypes.Contains(a.Type)) return $"{a.Type} columns can't be copied";
            if (a.Type == "Virtual" && !string.Equals(a.TypeName, "MultiSelectPicklistType", StringComparison.OrdinalIgnoreCase)) return "virtual column";
            if (!a.IsValidForCreate) return "can't be set when creating a record";
            return null;
        }

        /// <summary>
        /// Companion columns Dataverse maintains for another column: the base-currency copy of a money column (x_base) and the
        /// last-calculated time and state of a rollup (x_date, x_state). Returns the reason, or null for an ordinary column.
        /// </summary>
        public static string DerivedFrom(AttributeInfo a, IEnumerable<AttributeInfo> all)
        {
            AttributeInfo Owner(string suffix) =>
                a.LogicalName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                    ? all.FirstOrDefault(o => string.Equals(o.LogicalName, a.LogicalName.Substring(0, a.LogicalName.Length - suffix.Length), StringComparison.OrdinalIgnoreCase))
                    : null;
            var money = Owner("_base");
            if (money != null && (money.Type == "Money" || a.Type == "Money")) return $"base-currency amount of {money.LogicalName}: Dataverse computes it";
            var rollup = Owner("_date") ?? Owner("_state");
            if (rollup != null && rollup.IsRollup) return $"rollup bookkeeping for {rollup.LogicalName}";
            return null;
        }
    }
}
