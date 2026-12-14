using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Actions
{
    /// <summary>
    /// A catalogue entry for an action that is planned but not built. It shows its purpose, risk, prerequisites and
    /// feasibility so users and architects can see the roadmap, but it can never be launched or executed.
    /// </summary>
    public sealed class PlannedAction : ActionBase
    {
        private readonly string _id, _name, _category, _description, _api;
        private readonly RiskLevel _risk;
        private readonly SupportStatus _status;
        private readonly bool _destructive;
        private readonly IReadOnlyList<string> _keywords, _prerequisites, _limitations;

        public PlannedAction(string id, string name, string category, string description, RiskLevel risk, SupportStatus status,
            string apiApproach = null, IReadOnlyList<string> keywords = null, IReadOnlyList<string> prerequisites = null,
            IReadOnlyList<string> limitations = null, bool destructive = false)
        {
            _id = id;
            _name = name;
            _category = category;
            _description = description;
            _risk = risk;
            _status = status;
            _api = apiApproach;
            _keywords = keywords ?? new string[0];
            _prerequisites = prerequisites ?? new string[0];
            _limitations = limitations ?? new string[0];
            _destructive = destructive;
        }

        public override string Id => _id;
        public override string Name => _name;
        public override string Category => _category;
        public override string Description => _description;
        public override IReadOnlyList<string> Keywords => _keywords;
        public override RiskLevel RiskLevel => _risk;
        public override bool IsDestructive => _destructive;
        public override SupportStatus SupportStatus => _status;
        public override bool IsImplemented => false;
        public override IReadOnlyList<string> Prerequisites => _prerequisites;
        public override IReadOnlyList<string> Limitations => _limitations;
        public override string ApiApproach => _api;
        public override IReadOnlyList<InputField> Inputs => new InputField[0];

        public override Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException($"'{Name}' is planned and not implemented yet.");
    }
}
