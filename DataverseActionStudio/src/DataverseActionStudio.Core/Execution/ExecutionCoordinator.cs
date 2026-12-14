using System;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Reporting;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Execution
{
    /// <summary>
    /// Runs one confirmed action and turns whatever happens into an honest <see cref="ExecutionRecord"/>: success only when the
    /// action returned normally, "outcome unknown" for timeouts, "cancelled" when the user stopped waiting, and a failure
    /// with guidance otherwise. Diagnostics are redacted and every run is added to the session history.
    /// </summary>
    public sealed class ExecutionCoordinator
    {
        private readonly ExecutionHistory _history;
        private readonly Func<DateTime> _clock;

        public ExecutionCoordinator(ExecutionHistory history, Func<DateTime> clock = null)
        {
            _history = history ?? throw new ArgumentNullException(nameof(history));
            _clock = clock ?? (() => DateTime.Now);
        }

        /// <param name="validation">The validation the user reviewed. Execution is refused if it is missing or has errors.</param>
        public async Task<ExecutionRecord> ExecuteAsync(IDataverseAction action, ActionContext context, ValidationResult validation, CancellationToken cancellationToken)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (!ActionRegistry.IsLaunchable(action)) throw new InvalidOperationException($"'{action.Name}' can't be run: {ActionRegistry.WhyNotLaunchable(action)}");
            if (validation == null || validation.HasErrors) throw new InvalidOperationException("The operation must pass validation before it can run.");
            if (!context.IsConnected) throw new InvalidOperationException("Not connected.");

            var started = _clock();
            var target = action.DescribeTarget(context.Inputs);
            ActionResult result;

            if (cancellationToken.IsCancellationRequested)
            {
                result = new ActionResult(OutcomeStatus.Cancelled, "Cancelled before anything was sent to Dataverse.");
            }
            else
            {
                try
                {
                    context.Log.Info("Running {0} on {1}", action.Id, target);
                    result = await action.ExecuteAsync(context, cancellationToken).ConfigureAwait(false)
                             ?? ActionResult.Failed("The action finished without reporting a result.", "A defect in the action.", "Report this issue.");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    result = new ActionResult(OutcomeStatus.Cancelled, "You stopped waiting for this operation.")
                    {
                        SuggestedAction = "A request that was already sent may still complete. Check the target in Dataverse."
                    };
                }
                catch (Exception ex) when (ex is OutcomeUnknownException || ex is TimeoutException)
                {
                    context.Log.Warn("{0}: outcome unknown ({1})", action.Id, ex.Message);
                    result = new ActionResult(OutcomeStatus.OutcomeUnknown, "The connection was interrupted, so the result couldn't be confirmed.")
                    {
                        LikelyCause = "A timeout or network interruption while waiting for Dataverse.",
                        TechnicalDetails = Describe(ex)
                    };
                }
                catch (DataverseOperationException ex)
                {
                    context.Log.Warn("{0} failed: {1}", action.Id, ex.Message);
                    var (cause, suggestion) = KnownError(ex.ErrorCode);
                    result = ActionResult.Failed($"{action.Name} failed: {ex.Message}", cause, suggestion);
                    result.ErrorCode = ex.ErrorCode;
                    result.TechnicalDetails = Describe(ex);
                }
                catch (Exception ex)
                {
                    context.Log.Error(ex, "{0} failed unexpectedly", action.Id);
                    result = ActionResult.Failed($"{action.Name} failed: {ex.Message}", "An unexpected error.", "Copy the diagnostics and report the issue.");
                    result.TechnicalDetails = Describe(ex);
                }
            }

            if (result.Status != OutcomeStatus.Succeeded && string.IsNullOrEmpty(result.SuggestedAction))
                result.SuggestedAction = SafetyPolicy.RetryGuidance(action.RetryPolicy, result.Status);
            else if (result.Status != OutcomeStatus.Succeeded)
                result.SuggestedAction += " " + SafetyPolicy.RetryGuidance(action.RetryPolicy, result.Status);

            result.TechnicalDetails = Redactor.Redact(result.TechnicalDetails);
            var record = new ExecutionRecord(action.Id, action.Name, context.Environment.Label, target, started, _clock(), result);
            _history.Add(record);
            return record;
        }

        /// <summary>Plain-language cause and next step for Dataverse error codes users commonly hit.</summary>
        public static (string Cause, string Suggestion) KnownError(string errorCode)
        {
            switch ((errorCode ?? "").ToLowerInvariant())
            {
                case "0x80048533":
                    return ("A duplicate detection rule matched an existing record, so Dataverse refused to create or update it.",
                            "Check for the duplicate record, or ask an administrator about the duplicate detection rules for this table.");
                case "0x80040220":
                    return ("You don't have the privilege this operation needs.",
                            "Ask an administrator for the privilege named in the message, or use an account that has it.");
                case "0x80040217":
                    return ("The record no longer exists, or you can't see it.",
                            "Find the record again; it may have been deleted or moved out of your access.");
                case "0x8004431a":
                    return ("The record is already in a status that doesn't allow this change.",
                            "Refresh the record's status and try the matching action.");
                default:
                    return ("Dataverse rejected the request. You may lack a privilege, or the record or table doesn't support this operation.",
                            "Check the target record, your privileges and the action's limitations.");
            }
        }


        private static string Describe(Exception ex)
        {
            var text = ex.GetType().Name + ": " + ex.Message;
            if (ex is DataverseOperationException d && !string.IsNullOrEmpty(d.ErrorCode)) text += "\r\nError code: " + d.ErrorCode;
            for (var inner = ex.InnerException; inner != null; inner = inner.InnerException)
                text += "\r\n  → " + inner.GetType().Name + ": " + inner.Message;
            return text;
        }
    }
}
