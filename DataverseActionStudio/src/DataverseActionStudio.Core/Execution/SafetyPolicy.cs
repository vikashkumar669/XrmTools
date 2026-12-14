using System;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Execution
{
    /// <summary>How the user must confirm before an action runs (spec §10.1).</summary>
    public enum ConfirmationLevel
    {
        /// <summary>Runs straight from the review (low risk).</summary>
        None,
        /// <summary>The review summary is the confirmation: one deliberate click.</summary>
        Review,
        /// <summary>A "I understand" tick box is required as well.</summary>
        Explicit,
        /// <summary>The user must type a phrase (environment name, or DELETE) before the button is enabled.</summary>
        TypeToConfirm
    }

    public static class SafetyPolicy
    {
        public const string DeletePhrase = "DELETE";

        /// <summary>
        /// Low → none; Medium → review; High → explicit tick. A production-marked environment raises each level by one, and a
        /// destructive action always needs a typed confirmation.
        /// </summary>
        public static ConfirmationLevel For(IDataverseAction action, EnvironmentInfo environment)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (action.IsDestructive) return ConfirmationLevel.TypeToConfirm;

            ConfirmationLevel level;
            switch (action.RiskLevel)
            {
                case RiskLevel.Low: level = ConfirmationLevel.None; break;
                case RiskLevel.Medium: level = ConfirmationLevel.Review; break;
                default: level = ConfirmationLevel.Explicit; break;
            }

            if (environment?.IsProduction == true && action.RiskLevel != RiskLevel.Low)
                level = level == ConfirmationLevel.Review ? ConfirmationLevel.Explicit : ConfirmationLevel.TypeToConfirm;
            return level;
        }

        /// <summary>The phrase to type for <see cref="ConfirmationLevel.TypeToConfirm"/>: the environment name in production, else DELETE.</summary>
        public static string RequiredPhrase(IDataverseAction action, EnvironmentInfo environment)
        {
            if (environment?.IsProduction == true && !string.IsNullOrWhiteSpace(environment.Label)) return environment.Label;
            return DeletePhrase;
        }

        /// <summary>True when what the user did satisfies the level. Typed phrases compare trimmed and case-sensitively.</summary>
        public static bool IsConfirmed(ConfirmationLevel level, bool acknowledged, string typed, string requiredPhrase)
        {
            switch (level)
            {
                case ConfirmationLevel.None:
                case ConfirmationLevel.Review:
                    return true;
                case ConfirmationLevel.Explicit:
                    return acknowledged;
                default:
                    return acknowledged && !string.IsNullOrEmpty(requiredPhrase) &&
                           string.Equals((typed ?? "").Trim(), requiredPhrase.Trim(), StringComparison.Ordinal);
            }
        }

        public static string RetryGuidance(RetryPolicy policy, OutcomeStatus status)
        {
            if (status == OutcomeStatus.Succeeded) return null;
            switch (policy)
            {
                case RetryPolicy.Safe:
                    return "This action doesn't change data, so you can run it again.";
                case RetryPolicy.Never:
                    return "Don't run this again automatically: it has effects outside Dataverse. Check what happened first.";
                default:
                    return status == OutcomeStatus.Failed
                        ? "Check the target record in Dataverse before you run this again."
                        : "The change may already have been made. Check the target record in Dataverse before you run this again.";
            }
        }
    }
}
