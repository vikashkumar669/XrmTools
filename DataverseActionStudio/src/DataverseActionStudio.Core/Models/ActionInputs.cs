using System;
using System.Collections.Generic;
using System.Linq;

namespace DataverseActionStudio.Models
{
    /// <summary>The values the user entered for an action's inputs, by input key.</summary>
    public sealed class ActionInputs
    {
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<string> Keys => _values.Keys;

        public object this[string key]
        {
            get => key != null && _values.TryGetValue(key, out var v) ? v : null;
            set => Set(key, value);
        }

        public void Set(string key, object value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            _labels.Remove(key);
            if (value == null || (value is string s && s.Length == 0)) _values.Remove(key);
            else _values[key] = value is string[] list ? list.ToArray() : value; // copy lists so callers can't change them later
        }

        /// <summary>Sets a choice together with the label the user saw, so review and reports show the label.</summary>
        public void SetChoice(string key, string value, string label)
        {
            Set(key, value);
            if (value != null && !string.IsNullOrEmpty(label)) _labels[key] = label;
        }

        public string LabelOf(string key) => key != null && _labels.TryGetValue(key, out var l) ? l : null;

        public void Remove(string key)
        {
            _values.Remove(key);
            _labels.Remove(key);
        }

        /// <summary>True when the input has a usable value (non-blank text, a record, any bool, a non-empty list).</summary>
        public bool HasValue(string key)
        {
            var v = this[key];
            if (v is string s) return !string.IsNullOrWhiteSpace(s);
            if (v is string[] list) return list.Length > 0;
            return v != null;
        }

        public string GetText(string key) => (this[key] as string)?.Trim();
        public RecordReference GetRecord(string key) => this[key] as RecordReference;
        public bool GetBool(string key) => this[key] is bool b && b;
        public string[] GetList(string key) => (this[key] as string[]) ?? new string[0];

        public ActionInputs Clone()
        {
            var copy = new ActionInputs();
            foreach (var kv in _values) copy._values[kv.Key] = kv.Value;
            foreach (var kv in _labels) copy._labels[kv.Key] = kv.Value;
            return copy;
        }

        /// <summary>A stable text form of the given inputs, used to cache options that depend on them.</summary>
        public string Signature(IEnumerable<string> keys) =>
            string.Join("|", (keys ?? Enumerable.Empty<string>()).Select(k =>
            {
                var v = this[k];
                return k + "=" + (v is RecordReference r ? r.TableLogicalName + ":" + r.Id : v is string[] l ? string.Join(",", l) : v?.ToString());
            }));

        /// <summary>Text for review and reports: records as their display label, booleans as Yes/No.</summary>
        public string Describe(InputField field, IEnumerable<InputOption> options = null)
        {
            var v = this[field.Key];
            var known = options ?? field.Options ?? Enumerable.Empty<InputOption>();
            string OptionLabel(string value) => known.FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase))?.Label ?? value;
            switch (v)
            {
                case null: return "(not set)";
                case string _ when this.LabelOf(field.Key) != null: return this.LabelOf(field.Key);
                case RecordReference r: return r.Display;
                case bool b: return b ? "Yes" : "No";
                case string[] list: return list.Length == 0 ? "(none)" : $"{list.Length} selected: " + string.Join(", ", list.Take(12).Select(OptionLabel)) + (list.Length > 12 ? ", …" : "");
                case string s when field.Kind == InputKind.Choice || field.Kind == InputKind.DynamicChoice: return OptionLabel(s);
                default: return v.ToString();
            }
        }

        /// <summary>Creates inputs holding each field's default value.</summary>
        public static ActionInputs WithDefaults(IEnumerable<InputField> fields)
        {
            var inputs = new ActionInputs();
            foreach (var f in fields ?? Enumerable.Empty<InputField>())
                if (f.DefaultValue != null) inputs.Set(f.Key, f.DefaultValue);
            return inputs;
        }
    }
}
