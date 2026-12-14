using System;
using System.Collections.Generic;

namespace DataverseActionStudio.Models
{
    /// <summary>How much an action can change. Drives the review and confirmation the user must go through (spec §10.1).</summary>
    public enum RiskLevel
    {
        /// <summary>Read-only inspection or metadata lookup.</summary>
        Low,
        /// <summary>Changes data in a recoverable way (associate, clone, rollup).</summary>
        Medium,
        /// <summary>Destructive, security-changing or externally visible (delete, share, role changes, email).</summary>
        High
    }

    /// <summary>Platform support of an action, from its feasibility review (spec Appendix B).</summary>
    public enum SupportStatus
    {
        Supported,
        SupportedWithLimitations,
        NeedsVerification,
        NotSupported
    }

    /// <summary>Whether a failed or unknown outcome may be retried, and how (spec §9.5).</summary>
    public enum RetryPolicy
    {
        /// <summary>No side effects (reads): running it again is harmless.</summary>
        Safe,
        /// <summary>Has side effects: the user must check the target before running it again.</summary>
        VerifyFirst,
        /// <summary>External side effects (e.g. email): never offer a retry.</summary>
        Never
    }

    public enum InputKind
    {
        Text,
        /// <summary>A Dataverse table (value: logical name).</summary>
        Table,
        /// <summary>A record of the table chosen in <see cref="InputField.TableInputKey"/> (value: <see cref="RecordReference"/>).</summary>
        Record,
        /// <summary>One of <see cref="InputField.Options"/> (value: the option's Value).</summary>
        Choice,
        /// <summary>A yes/no flag (value: bool).</summary>
        Boolean,
        /// <summary>One option loaded from Dataverse by the action once <see cref="InputField.DependsOn"/> inputs are set (value: option Value).</summary>
        DynamicChoice,
        /// <summary>Several options loaded like <see cref="DynamicChoice"/> (value: string[] of option Values).</summary>
        MultiChoice
    }

    public sealed class InputOption
    {
        public InputOption(string value, string label, bool selected = true)
        {
            Value = value;
            Label = label ?? value;
            Selected = selected;
        }

        public string Value { get; }
        public string Label { get; }
        /// <summary>For multi-select inputs: ticked by default.</summary>
        public bool Selected { get; }
        public override string ToString() => Label;
    }

    /// <summary>One operation-specific input, declared by an action (part of its InputDefinition, spec Appendix A).</summary>
    public sealed class InputField
    {
        public InputField(string key, string label, InputKind kind, bool required = true)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("An input needs a key.", nameof(key));
            Key = key;
            Label = label ?? key;
            Kind = kind;
            Required = required;
        }

        public string Key { get; }
        public string Label { get; }
        public InputKind Kind { get; }
        public bool Required { get; }
        /// <summary>Short guidance shown under the input.</summary>
        public string Help { get; set; }
        /// <summary>For <see cref="InputKind.Record"/>: the key of the Table input this record belongs to.</summary>
        public string TableInputKey { get; set; }
        /// <summary>For <see cref="InputKind.Choice"/>.</summary>
        public IList<InputOption> Options { get; set; } = new List<InputOption>();
        /// <summary>For <see cref="InputKind.Record"/>: a fixed table (e.g. systemuser) instead of a table input.</summary>
        public string FixedTable { get; set; }
        /// <summary>Inputs this one is derived from: when one changes, this input is cleared (and dynamic options reloaded).</summary>
        public IList<string> DependsOn { get; set; } = new List<string>();
        /// <summary>For Record inputs: the table the record must belong to, from <see cref="FixedTable"/> or the table input.</summary>
        public string TableFor(ActionInputs inputs) => !string.IsNullOrEmpty(FixedTable) ? FixedTable : inputs?.GetText(TableInputKey);
        public bool IsDynamic => Kind == InputKind.DynamicChoice || Kind == InputKind.MultiChoice;
        /// <summary>For <see cref="InputKind.Text"/>: a multi-line box (email body, FetchXML).</summary>
        public bool Multiline { get; set; }
        /// <summary>Initial value when the action is opened (string for Text/Table/Choice, bool for Boolean).</summary>
        public object DefaultValue { get; set; }
    }

    /// <summary>A reference to one Dataverse record, with the label shown to the user.</summary>
    public sealed class RecordReference : IEquatable<RecordReference>
    {
        public RecordReference(string tableLogicalName, Guid id, string name = null)
        {
            if (string.IsNullOrWhiteSpace(tableLogicalName)) throw new ArgumentException("A record needs a table.", nameof(tableLogicalName));
            if (id == Guid.Empty) throw new ArgumentException("A record needs an ID.", nameof(id));
            TableLogicalName = tableLogicalName;
            Id = id;
            Name = name;
        }

        public string TableLogicalName { get; }
        public Guid Id { get; }
        public string Name { get; }

        /// <summary>"Contoso Ltd. (account · …7a21)": the name and enough of the ID to tell records apart.</summary>
        public string Display
        {
            get
            {
                var id = Id.ToString("D");
                var shortId = "…" + id.Substring(id.Length - 4);
                return string.IsNullOrWhiteSpace(Name)
                    ? $"{TableLogicalName} · {id}"
                    : $"{Name} ({TableLogicalName} · {shortId})";
            }
        }

        public bool Equals(RecordReference other) =>
            other != null && Id == other.Id && string.Equals(TableLogicalName, other.TableLogicalName, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object obj) => Equals(obj as RecordReference);
        public override int GetHashCode() => Id.GetHashCode();
        public override string ToString() => Display;
    }

    /// <summary>The table metadata the flow needs (display name, key and primary name columns).</summary>
    public sealed class TableInfo
    {
        public TableInfo(string logicalName, string displayName, string primaryIdAttribute, string primaryNameAttribute)
        {
            LogicalName = logicalName;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? logicalName : displayName;
            PrimaryIdAttribute = primaryIdAttribute;
            PrimaryNameAttribute = primaryNameAttribute;
        }

        public string LogicalName { get; }
        public string DisplayName { get; }
        public string PrimaryIdAttribute { get; }
        public string PrimaryNameAttribute { get; }
        /// <summary>SDK OwnershipType name: UserOwned, TeamOwned, OrganizationOwned, BusinessOwned, None.</summary>
        public string OwnershipType { get; set; }
        /// <summary>Only user- or team-owned tables support sharing and assigning.</summary>
        public bool IsUserOrTeamOwned => OwnershipType == "UserOwned" || OwnershipType == "TeamOwned";

        /// <summary>"Account (account)": display name and logical name, so both can be recognised and typed.</summary>
        public string Label => string.Equals(DisplayName, LogicalName, StringComparison.Ordinal)
            ? LogicalName
            : $"{DisplayName} ({LogicalName})";

        /// <summary>
        /// Finds the table the user typed: its logical name, its label ("Account (account)"), its display name, or any text
        /// ending in "(logicalname)". Null when nothing matches.
        /// </summary>
        public static TableInfo Resolve(IEnumerable<TableInfo> tables, string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || tables == null) return null;
            var list = tables as IList<TableInfo> ?? new List<TableInfo>(tables);
            TableInfo Find(Func<TableInfo, bool> match) { foreach (var t in list) if (match(t)) return t; return null; }

            var found = Find(t => string.Equals(t.LogicalName, text, StringComparison.OrdinalIgnoreCase))
                        ?? Find(t => string.Equals(t.Label, text, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
            var open = text.LastIndexOf('(');
            if (open >= 0 && text.EndsWith(")"))
            {
                var logical = text.Substring(open + 1, text.Length - open - 2).Trim();
                found = Find(t => string.Equals(t.LogicalName, logical, StringComparison.OrdinalIgnoreCase));
                if (found != null) return found;
            }
            return Find(t => string.Equals(t.DisplayName, text, StringComparison.OrdinalIgnoreCase));
        }

        public override string ToString() => Label;
    }

    /// <summary>One retrieved record: its reference and its columns as display text.</summary>
    public sealed class RecordSnapshot
    {
        public RecordSnapshot(RecordReference record, IList<KeyValuePair<string, string>> columns)
        {
            Record = record ?? throw new ArgumentNullException(nameof(record));
            Columns = columns ?? new List<KeyValuePair<string, string>>();
        }

        public RecordReference Record { get; }
        public IList<KeyValuePair<string, string>> Columns { get; }
    }

    /// <summary>The connected environment, as shown before every operation (spec §9.1).</summary>
    public sealed class EnvironmentInfo
    {
        public EnvironmentInfo(string connectionName, string organizationName, string url, bool isProduction)
        {
            ConnectionName = connectionName;
            OrganizationName = organizationName;
            Url = url;
            IsProduction = isProduction;
        }

        public string ConnectionName { get; }
        public string OrganizationName { get; }
        public string Url { get; }
        /// <summary>True only when the user marked this connection as production (never guessed from the name or URL).</summary>
        public bool IsProduction { get; }

        /// <summary>The name the user knows the environment by.</summary>
        public string Label =>
            !string.IsNullOrWhiteSpace(ConnectionName) ? ConnectionName
            : !string.IsNullOrWhiteSpace(OrganizationName) ? OrganizationName
            : Url ?? "(unknown environment)";
    }

    /// <summary>Settings saved per connection.</summary>
    public class ToolSettings
    {
        /// <summary>The user marked this connection as a production environment: sensitive actions need typed confirmation.</summary>
        public bool MarkedAsProduction { get; set; }
    }
}
