using System;
using System.Collections.Generic;

namespace DataverseActionStudio.Execution
{
    /// <summary>Result states (spec §11.1). Never report Succeeded before Dataverse has returned a successful response.</summary>
    public enum OutcomeStatus
    {
        Succeeded,
        Failed,
        PartiallySucceeded,
        /// <summary>A timeout or interruption means the server outcome could not be confirmed.</summary>
        OutcomeUnknown,
        /// <summary>The client stopped; an already submitted request is not rolled back.</summary>
        Cancelled
    }

    public enum StepStatus { Ok, Warning, Info, Failed }

    public sealed class ResultStep
    {
        public ResultStep(StepStatus status, string message)
        {
            Status = status;
            Message = message;
        }

        public StepStatus Status { get; }
        public string Message { get; }

        public string Icon
        {
            get
            {
                switch (Status)
                {
                    case StepStatus.Ok: return "✓";
                    case StepStatus.Warning: return "⚠";
                    case StepStatus.Failed: return "✕";
                    default: return "ℹ";
                }
            }
        }
    }

    /// <summary>What an action returns, in the error format of spec §11.2: summary, likely cause, suggested action, technical details.</summary>
    public sealed class ActionResult
    {
        public ActionResult(OutcomeStatus status, string summary)
        {
            Status = status;
            Summary = summary;
        }

        public OutcomeStatus Status { get; }
        public string Summary { get; }
        public string LikelyCause { get; set; }
        public string SuggestedAction { get; set; }
        /// <summary>Controlled diagnostic text. Redacted before it is shown, copied or exported.</summary>
        public string TechnicalDetails { get; set; }
        /// <summary>Dataverse error code, if one was returned.</summary>
        public string ErrorCode { get; set; }
        public List<ResultStep> Steps { get; } = new List<ResultStep>();
        /// <summary>User-facing facts about the outcome (e.g. the columns of a retrieved record).</summary>
        public List<KeyValuePair<string, string>> Details { get; } = new List<KeyValuePair<string, string>>();

        public bool IsSuccess => Status == OutcomeStatus.Succeeded;

        public ActionResult Step(StepStatus status, string message)
        {
            Steps.Add(new ResultStep(status, message));
            return this;
        }

        public ActionResult Detail(string name, string value)
        {
            Details.Add(new KeyValuePair<string, string>(name, value));
            return this;
        }

        public static ActionResult Succeeded(string summary) => new ActionResult(OutcomeStatus.Succeeded, summary);

        public static ActionResult Failed(string summary, string likelyCause = null, string suggestedAction = null) =>
            new ActionResult(OutcomeStatus.Failed, summary) { LikelyCause = likelyCause, SuggestedAction = suggestedAction };

        public static string Label(OutcomeStatus status)
        {
            switch (status)
            {
                case OutcomeStatus.Succeeded: return "Succeeded";
                case OutcomeStatus.Failed: return "Failed";
                case OutcomeStatus.PartiallySucceeded: return "Partially succeeded";
                case OutcomeStatus.OutcomeUnknown: return "Outcome unknown";
                case OutcomeStatus.Cancelled: return "Cancelled";
                default: return status.ToString();
            }
        }
    }

    /// <summary>A Dataverse request returned a definitive error. Thrown by the Dataverse adapter.</summary>
    public class DataverseOperationException : Exception
    {
        public DataverseOperationException(string message, string errorCode = null, Exception inner = null)
            : base(message, inner)
        {
            ErrorCode = errorCode;
        }

        public string ErrorCode { get; }
    }

    /// <summary>
    /// The request may or may not have reached Dataverse (timeout, dropped connection after sending). Thrown by the adapter for
    /// operations with side effects, so the result shows "Outcome unknown" instead of a retry-inviting failure (spec §9.5).
    /// </summary>
    public sealed class OutcomeUnknownException : Exception
    {
        public OutcomeUnknownException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>One finished operation, as kept in the session history and written to reports (spec §11.3).</summary>
    public sealed class ExecutionRecord
    {
        public ExecutionRecord(string actionId, string actionName, string environment, string target,
            DateTime startedAt, DateTime completedAt, ActionResult result)
        {
            ActionId = actionId;
            ActionName = actionName;
            Environment = environment;
            Target = target;
            StartedAt = startedAt;
            CompletedAt = completedAt;
            Result = result ?? throw new ArgumentNullException(nameof(result));
        }

        public string ActionId { get; }
        public string ActionName { get; }
        public string Environment { get; }
        public string Target { get; }
        public DateTime StartedAt { get; }
        public DateTime CompletedAt { get; }
        public TimeSpan Duration => CompletedAt - StartedAt;
        public ActionResult Result { get; }
        public OutcomeStatus Status => Result.Status;
    }
}
