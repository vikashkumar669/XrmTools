using System;
using System.Collections.Generic;
using System.Linq;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Flow
{
    public enum WizardStep
    {
        Catalogue,
        Configure,
        Review,
        Result
    }

    /// <summary>
    /// State of the guided flow: catalogue → configure → review → result (spec §6). The UI renders whatever step this says;
    /// the rules live here so they can be tested:
    /// - only launchable actions can be opened;
    /// - review is reachable only with a passing validation of the current inputs (stale validations are ignored);
    /// - inputs are kept when going back from review, but cleared when the connection changes, and changing a table clears
    ///   the records that belonged to it (spec §6.1).
    /// </summary>
    public sealed class OperationWizard
    {
        public const int TotalSteps = 3;

        private readonly ActionRegistry _registry;

        public OperationWizard(ActionRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public event EventHandler StepChanged;

        public WizardStep Step { get; private set; } = WizardStep.Catalogue;
        public IDataverseAction Action { get; private set; }
        public ActionInputs Inputs { get; private set; }
        /// <summary>The latest validation of the current inputs, or null when inputs changed since.</summary>
        public ValidationResult Validation { get; private set; }
        public ExecutionRecord LastExecution { get; private set; }
        /// <summary>Bumped on every input change, so a validation started for older inputs is discarded.</summary>
        public int InputsVersion { get; private set; }

        /// <summary>1, 2 or 3 in the wizard; 0 in the catalogue.</summary>
        public int StepNumber => Step == WizardStep.Catalogue ? 0 : (int)Step;

        public void Open(string actionId)
        {
            var action = _registry.Find(actionId) ?? throw new ArgumentException($"Unknown action '{actionId}'.", nameof(actionId));
            if (!ActionRegistry.IsLaunchable(action)) throw new InvalidOperationException(ActionRegistry.WhyNotLaunchable(action));
            Action = action;
            Inputs = ActionInputs.WithDefaults(action.Inputs);
            Validation = null;
            LastExecution = null;
            InputsVersion++;
            Go(WizardStep.Configure);
        }

        public void SetInput(string key, object value, string label = null)
        {
            RequireStep(WizardStep.Configure);
            var field = Action.Inputs.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"'{Action.Id}' has no input '{key}'.", nameof(key));
            var before = Inputs[field.Key];
            if (label != null && value is string s) Inputs.SetChoice(field.Key, s, label);
            else Inputs.Set(field.Key, value);
            if (Same(before, Inputs[field.Key])) return;
            ClearDependents(field.Key);
            InputsChanged();
        }

        /// <summary>
        /// The target changed, so values derived from it no longer apply: records of another table, and inputs that declare
        /// <see cref="InputField.DependsOn"/> on it (cleared transitively).
        /// </summary>
        private void ClearDependents(string changedKey)
        {
            var pending = new Queue<string>();
            pending.Enqueue(changedKey);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { changedKey };
            while (pending.Count > 0)
            {
                var key = pending.Dequeue();
                foreach (var f in Action.Inputs)
                {
                    if (seen.Contains(f.Key)) continue;
                    var clear = (f.DependsOn ?? new string[0]).Any(d => string.Equals(d, key, StringComparison.OrdinalIgnoreCase));
                    if (!clear && f.Kind == InputKind.Record && string.Equals(f.TableInputKey, key, StringComparison.OrdinalIgnoreCase))
                    {
                        var record = Inputs.GetRecord(f.Key);
                        clear = record != null && !string.Equals(record.TableLogicalName, f.TableFor(Inputs), StringComparison.OrdinalIgnoreCase);
                    }
                    if (!clear || !Inputs.HasValue(f.Key)) continue;
                    Inputs.Remove(f.Key);
                    seen.Add(f.Key);
                    pending.Enqueue(f.Key);
                }
            }
        }

        private static bool Same(object a, object b) =>
            a is string[] x && b is string[] y ? x.SequenceEqual(y) : Equals(a, b);

        /// <summary>Records the validation the UI ran for <paramref name="inputsVersion"/>. Moves to review when it passed.</summary>
        /// <returns>True when the wizard moved to the review step.</returns>
        public bool CompleteValidation(int inputsVersion, ValidationResult validation)
        {
            if (validation == null) throw new ArgumentNullException(nameof(validation));
            if (Step != WizardStep.Configure || inputsVersion != InputsVersion) return false; // stale: inputs or step changed meanwhile
            Validation = validation;
            if (validation.HasErrors)
            {
                StepChanged?.Invoke(this, EventArgs.Empty); // stay on Configure, but let the UI show the errors
                return false;
            }
            Go(WizardStep.Review);
            return true;
        }

        /// <summary>From review back to configure, keeping every input.</summary>
        public void BackToEdit()
        {
            if (Step != WizardStep.Review && Step != WizardStep.Result) throw new InvalidOperationException("Not on the review or result step.");
            Validation = null;
            InputsVersion++;
            Go(WizardStep.Configure);
        }

        public void CompleteExecution(ExecutionRecord record)
        {
            RequireStep(WizardStep.Review);
            LastExecution = record ?? throw new ArgumentNullException(nameof(record));
            Go(WizardStep.Result);
        }

        /// <summary>Shows a past operation from the history on the result step (read-only).</summary>
        public void ShowResult(ExecutionRecord record)
        {
            LastExecution = record ?? throw new ArgumentNullException(nameof(record));
            var action = _registry.Find(record.ActionId);
            if (!ReferenceEquals(action, Action))
            {
                Action = action;
                Inputs = null;
            }
            Validation = null;
            Go(WizardStep.Result);
        }

        public void BackToCatalogue()
        {
            Action = null;
            Inputs = null;
            Validation = null;
            LastExecution = null;
            InputsVersion++;
            Go(WizardStep.Catalogue);
        }

        /// <summary>The connection changed: inputs refer to the old environment, so they are cleared (the open action stays).</summary>
        public void ConnectionChanged()
        {
            InputsVersion++;
            Validation = null;
            if (Action == null || Inputs == null || !ActionRegistry.IsLaunchable(Action))
            {
                if (Step != WizardStep.Catalogue) BackToCatalogue();
                return;
            }
            Inputs = ActionInputs.WithDefaults(Action.Inputs);
            LastExecution = null;
            Go(WizardStep.Configure);
        }

        public bool CanEditAndRunAgain => Step == WizardStep.Result && Action != null && Inputs != null && ActionRegistry.IsLaunchable(Action);

        public IReadOnlyList<string> StepTitles => new[] { "Configure", "Review and confirm", "Result" };

        private void InputsChanged()
        {
            InputsVersion++;
            Validation = null;
        }

        private void RequireStep(WizardStep step)
        {
            if (Step != step) throw new InvalidOperationException($"Not on the {step} step (current: {Step}).");
        }

        private void Go(WizardStep step)
        {
            Step = step;
            StepChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
