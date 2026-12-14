using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Validation
{
    /// <summary>
    /// Runs the checks every action shares (connection, launchability, required inputs, record/table consistency), then the
    /// action's own checks, only if the shared checks passed. A check that cannot be completed is reported as an error,
    /// never silently skipped (spec §9.2).
    /// </summary>
    public static class ValidationPipeline
    {
        public static async Task<ValidationResult> RunAsync(IDataverseAction action, ActionContext context, CancellationToken cancellationToken)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (context == null) throw new ArgumentNullException(nameof(context));

            var result = new ValidationResult();

            var why = ActionRegistry.WhyNotLaunchable(action);
            if (why != null) result.Error(why);

            if (!context.IsConnected) result.Error("Not connected. Connect to an environment in XrmToolBox first.");

            var missing = (action.Inputs ?? new InputField[0]).Where(f => f.Required && !context.Inputs.HasValue(f.Key)).ToList();
            foreach (var f in missing) result.Error($"{f.Label} is required.", f.Key);

            foreach (var f in (action.Inputs ?? new InputField[0]).Where(f => f.Kind == InputKind.Record))
            {
                var record = context.Inputs.GetRecord(f.Key);
                var table = f.TableFor(context.Inputs);
                if (context.Inputs.HasValue(f.Key) && record == null)
                    result.Error($"{f.Label} isn't a valid record. Pick it again.", f.Key);
                else if (record != null && !string.IsNullOrEmpty(table) &&
                         !string.Equals(record.TableLogicalName, table, StringComparison.OrdinalIgnoreCase))
                    result.Error($"{f.Label} is a {record.TableLogicalName} record, but the table is {table}. Pick the record again.", f.Key);
            }

            if (result.HasErrors) return result;
            if (missing.Count == 0 && (action.Inputs?.Count ?? 0) > 0) result.Passed("Required inputs supplied");

            try
            {
                var specific = await action.ValidateAsync(context, cancellationToken).ConfigureAwait(false);
                result.Merge(specific);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                context.Log.Error(ex, "Validation of {0} could not be completed", action.Id);
                result.Error("Validation could not be completed: " + Reporting.Redactor.Redact(ex.Message));
            }

            return result;
        }
    }
}
