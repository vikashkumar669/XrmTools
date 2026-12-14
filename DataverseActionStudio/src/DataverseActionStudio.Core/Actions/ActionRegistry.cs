using System;
using System.Collections.Generic;
using System.Linq;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Actions
{
    /// <summary>Catalogue categories, grouped by user intent rather than SDK message (spec §3).</summary>
    public static class ActionCategories
    {
        public const string Records = "Records";
        public const string Security = "Security";
        public const string Relationships = "Relationships";
        public const string Calculations = "Calculations";
        public const string Queues = "Queues";
        public const string Marketing = "Marketing";
        public const string Processes = "Processes";
        public const string Email = "Email";
        public const string Utilities = "Utilities";
    }

    /// <summary>
    /// Holds every action the catalogue offers, in registration order, and answers catalogue search.
    /// Adding an operation means registering one more <see cref="IDataverseAction"/>; nothing else changes.
    /// </summary>
    public sealed class ActionRegistry
    {
        private readonly List<IDataverseAction> _actions = new List<IDataverseAction>();
        private readonly Dictionary<string, IDataverseAction> _byId = new Dictionary<string, IDataverseAction>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<IDataverseAction> All => _actions;

        public ActionRegistry Register(IDataverseAction action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (string.IsNullOrWhiteSpace(action.Id)) throw new ArgumentException("An action needs an Id.", nameof(action));
            if (string.IsNullOrWhiteSpace(action.Name)) throw new ArgumentException($"Action '{action.Id}' needs a Name.", nameof(action));
            if (_byId.ContainsKey(action.Id)) throw new InvalidOperationException($"An action with Id '{action.Id}' is already registered.");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in action.Inputs ?? new InputField[0])
            {
                if (!keys.Add(input.Key)) throw new InvalidOperationException($"Action '{action.Id}' declares input '{input.Key}' twice.");
                var all = action.Inputs ?? new InputField[0];
                if (input.Kind == InputKind.Record)
                {
                    if (string.IsNullOrEmpty(input.FixedTable) && string.IsNullOrEmpty(input.TableInputKey))
                        throw new InvalidOperationException($"Action '{action.Id}': record input '{input.Key}' needs a FixedTable or a TableInputKey.");
                    if (!string.IsNullOrEmpty(input.TableInputKey) &&
                        !all.Any(f => (f.Kind == InputKind.Table || f.Kind == InputKind.Choice) && string.Equals(f.Key, input.TableInputKey, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException($"Action '{action.Id}': record input '{input.Key}' refers to missing table input '{input.TableInputKey}'.");
                }
                foreach (var dep in input.DependsOn ?? new string[0])
                    if (!all.Any(f => string.Equals(f.Key, dep, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException($"Action '{action.Id}': input '{input.Key}' depends on missing input '{dep}'.");
            }
            _actions.Add(action);
            _byId[action.Id] = action;
            return this;
        }

        public IDataverseAction Find(string id) => id != null && _byId.TryGetValue(id, out var a) ? a : null;

        /// <summary>Categories in the order their first action was registered.</summary>
        public IReadOnlyList<string> Categories =>
            _actions.Select(a => a.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// Catalogue search: every word of the query must appear in the action's name, description, category or keywords.
        /// Name matches rank first, then launchable actions, then registration order. A null category means all categories.
        /// </summary>
        public IReadOnlyList<IDataverseAction> Search(string query, string category = null)
        {
            var words = (query ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return _actions
                .Select((a, index) => new { a, index })
                .Where(x => category == null || string.Equals(x.a.Category, category, StringComparison.OrdinalIgnoreCase))
                .Where(x => words.All(w => Haystack(x.a).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(x => NameRank(x.a, words))
                .ThenBy(x => IsLaunchable(x.a) ? 0 : 1)
                .ThenBy(x => x.index)
                .Select(x => x.a)
                .ToList();
        }

        /// <summary>Only implemented actions with a verified platform status can be opened as if supported (spec §6.2).</summary>
        public static bool IsLaunchable(IDataverseAction action) =>
            action != null && action.IsImplemented &&
            (action.SupportStatus == SupportStatus.Supported || action.SupportStatus == SupportStatus.SupportedWithLimitations);

        /// <summary>Why an action can't be opened, or null when it can.</summary>
        public static string WhyNotLaunchable(IDataverseAction action)
        {
            if (action == null) return "No action selected.";
            if (!action.IsImplemented) return "Planned: this action is in the catalogue but not built yet.";
            switch (action.SupportStatus)
            {
                case SupportStatus.NeedsVerification: return "Needs verification: the Dataverse API for this action hasn't been confirmed yet.";
                case SupportStatus.NotSupported: return "Not supported by Dataverse in a way this tool can run safely.";
                default: return null;
            }
        }

        public static string Label(SupportStatus status)
        {
            switch (status)
            {
                case SupportStatus.Supported: return "Supported";
                case SupportStatus.SupportedWithLimitations: return "Supported with limitations";
                case SupportStatus.NeedsVerification: return "Needs verification";
                default: return "Not supported";
            }
        }

        /// <summary>The status shown on catalogue entries: "Planned" for unbuilt actions, else the platform status.</summary>
        public static string CatalogueStatus(IDataverseAction action) =>
            action == null ? "" : action.SupportStatus == SupportStatus.NotSupported ? "Not supported" : !action.IsImplemented ? "Planned" : Label(action.SupportStatus);

        private static string Haystack(IDataverseAction a) =>
            string.Join(" ", new[] { a.Name, a.Description, a.Category }.Concat(a.Keywords ?? new string[0]));

        private static int NameRank(IDataverseAction a, string[] words)
        {
            if (words.Length == 0) return 0;
            var name = a.Name ?? "";
            if (name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase)) return 0;
            if (words.All(w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) return 1;
            return 2;
        }
    }
}
