using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Abstractions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Actions
{
    /// <summary>Everything an action needs to validate and run: the inputs, the environment and the Dataverse services.</summary>
    public sealed class ActionContext
    {
        public ActionContext(ActionInputs inputs, EnvironmentInfo environment, DataverseServices services, ILog log = null)
        {
            Inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            Environment = environment;
            Services = services;
            Log = log ?? NullLog.Instance;
        }

        public ActionInputs Inputs { get; }
        /// <summary>Null when not connected.</summary>
        public EnvironmentInfo Environment { get; }
        /// <summary>Null when not connected.</summary>
        public DataverseServices Services { get; }
        public ILog Log { get; }
        public bool IsConnected => Environment != null && Services != null;
    }

    /// <summary>
    /// The action contract (spec §8.3 and Appendix A). Each operation declares its metadata, inputs, risk, validation and
    /// execution, so new operations can be added to the registry without changing the UI.
    /// </summary>
    public interface IDataverseAction
    {
        /// <summary>Stable internal identifier, e.g. "records.view".</summary>
        string Id { get; }
        string Name { get; }
        string Category { get; }
        /// <summary>Business purpose and expected result.</summary>
        string Description { get; }
        /// <summary>Extra business wording matched by catalogue search.</summary>
        IReadOnlyList<string> Keywords { get; }
        RiskLevel RiskLevel { get; }
        /// <summary>Delete-like: cannot be undone. Requires the strongest confirmation.</summary>
        bool IsDestructive { get; }
        SupportStatus SupportStatus { get; }
        /// <summary>False for catalogue entries that are planned but not built yet; they can be browsed but not launched.</summary>
        bool IsImplemented { get; }
        /// <summary>Required connection, table, permissions or configuration.</summary>
        IReadOnlyList<string> Prerequisites { get; }
        IReadOnlyList<string> Limitations { get; }
        /// <summary>The verified SDK request or Web API operation (technical details panel).</summary>
        string ApiApproach { get; }
        IReadOnlyList<InputField> Inputs { get; }
        RetryPolicy RetryPolicy { get; }
        string DocumentationUri { get; }

        /// <summary>Options of a DynamicChoice or MultiChoice input, loaded once its DependsOn inputs are set.</summary>
        Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext context, CancellationToken cancellationToken);

        /// <summary>Preflight checks specific to this action. Must not claim to guarantee server acceptance.</summary>
        Task<ValidationResult> ValidateAsync(ActionContext context, CancellationToken cancellationToken);

        /// <summary>Performs the Dataverse operation. Only called after validation passed and the user confirmed.</summary>
        Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken);

        /// <summary>The target in one line for review, history and reports, e.g. "Account — Contoso Ltd.".</summary>
        string DescribeTarget(ActionInputs inputs);

        /// <summary>The exact intended operation, line by line, for the review step (spec §6.4).</summary>
        IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs);
    }

    /// <summary>Defaults shared by all actions: no extra validation, review lists every input, target is the first record input.</summary>
    public abstract class ActionBase : IDataverseAction
    {
        private static readonly IReadOnlyList<string> None = new string[0];

        public abstract string Id { get; }
        public abstract string Name { get; }
        public abstract string Category { get; }
        public abstract string Description { get; }
        public virtual IReadOnlyList<string> Keywords => None;
        public abstract RiskLevel RiskLevel { get; }
        public virtual bool IsDestructive => false;
        public abstract SupportStatus SupportStatus { get; }
        public virtual bool IsImplemented => true;
        public virtual IReadOnlyList<string> Prerequisites => None;
        public virtual IReadOnlyList<string> Limitations => None;
        public virtual string ApiApproach => null;
        public abstract IReadOnlyList<InputField> Inputs { get; }
        public virtual RetryPolicy RetryPolicy => RiskLevel == RiskLevel.Low ? RetryPolicy.Safe : RetryPolicy.VerifyFirst;
        public virtual string DocumentationUri => null;

        public virtual Task<IReadOnlyList<InputOption>> GetOptionsAsync(string inputKey, ActionContext context, CancellationToken cancellationToken)
        {
            var field = Inputs.FirstOrDefault(f => string.Equals(f.Key, inputKey, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult<IReadOnlyList<InputOption>>(field?.Options?.ToList() ?? new List<InputOption>());
        }

        public virtual Task<ValidationResult> ValidateAsync(ActionContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new ValidationResult());

        public abstract Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken);

        public virtual string DescribeTarget(ActionInputs inputs)
        {
            if (inputs == null) return "";
            var record = Inputs.Where(f => f.Kind == InputKind.Record).Select(f => inputs.GetRecord(f.Key)).FirstOrDefault(r => r != null);
            if (record != null) return record.Display;
            var table = Inputs.Where(f => f.Kind == InputKind.Table).Select(f => inputs.GetText(f.Key)).FirstOrDefault(t => !string.IsNullOrEmpty(t));
            return table ?? "";
        }

        public virtual IReadOnlyList<KeyValuePair<string, string>> BuildReview(ActionInputs inputs)
        {
            var lines = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("Action", Name) };
            foreach (var field in Inputs)
                lines.Add(new KeyValuePair<string, string>(field.Label, inputs?.Describe(field) ?? ""));
            return lines;
        }
    }
}
