using System.Collections.Generic;
using System.Linq;

namespace DataverseActionStudio.Validation
{
    /// <summary>Validation errors block the operation; warnings and information are shown on the review; passed checks reassure (spec §6.1).</summary>
    public enum ValidationSeverity
    {
        Error,
        Warning,
        Info,
        Passed
    }

    public sealed class ValidationItem
    {
        public ValidationItem(ValidationSeverity severity, string message, string inputKey = null)
        {
            Severity = severity;
            Message = message;
            InputKey = inputKey;
        }

        public ValidationSeverity Severity { get; }
        public string Message { get; }
        /// <summary>The input the item is about, so the UI can point at it (optional).</summary>
        public string InputKey { get; }

        public string Icon
        {
            get
            {
                switch (Severity)
                {
                    case ValidationSeverity.Error: return "✕";
                    case ValidationSeverity.Warning: return "⚠";
                    case ValidationSeverity.Info: return "ℹ";
                    default: return "✓";
                }
            }
        }

        public override string ToString() => $"[{Severity}] {Message}";
    }

    /// <summary>The outcome of preflight validation. It never guarantees that Dataverse will accept the operation (spec Appendix A).</summary>
    public sealed class ValidationResult
    {
        private readonly List<ValidationItem> _items = new List<ValidationItem>();

        public IReadOnlyList<ValidationItem> Items => _items;
        public bool HasErrors => _items.Any(i => i.Severity == ValidationSeverity.Error);
        public bool HasWarnings => _items.Any(i => i.Severity == ValidationSeverity.Warning);
        public IEnumerable<ValidationItem> Errors => _items.Where(i => i.Severity == ValidationSeverity.Error);

        public ValidationResult Error(string message, string inputKey = null) => Add(ValidationSeverity.Error, message, inputKey);
        public ValidationResult Warning(string message, string inputKey = null) => Add(ValidationSeverity.Warning, message, inputKey);
        public ValidationResult Info(string message, string inputKey = null) => Add(ValidationSeverity.Info, message, inputKey);
        public ValidationResult Passed(string message, string inputKey = null) => Add(ValidationSeverity.Passed, message, inputKey);

        public ValidationResult Add(ValidationSeverity severity, string message, string inputKey = null)
        {
            _items.Add(new ValidationItem(severity, message, inputKey));
            return this;
        }

        public ValidationResult Merge(ValidationResult other)
        {
            if (other != null) _items.AddRange(other._items);
            return this;
        }

        /// <summary>Items in display order: errors first, then warnings, information and passed checks.</summary>
        public IEnumerable<ValidationItem> Ordered() => _items.OrderBy(i => (int)i.Severity);
    }
}
