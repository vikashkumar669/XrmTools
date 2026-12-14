using System;
using System.Threading;
using System.Threading.Tasks;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Models;
using DataverseActionStudio.Reporting;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Tests
{
    public static class ExecutionTests
    {
        private static ExecutionRecord Run(StubAction action, CancellationToken ct = default, ExecutionHistory history = null)
        {
            var inputs = new ActionInputs();
            inputs.Set("name", "x");
            var coordinator = new ExecutionCoordinator(history ?? new ExecutionHistory());
            return Samples.Run(coordinator.ExecuteAsync(action, Samples.Context(inputs), Samples.Passing(), ct));
        }

        [Test]
        public static void Success_IsReportedAndAddedToHistory()
        {
            var history = new ExecutionHistory();
            var record = Run(new StubAction(), history: history);
            Assert.Equal(OutcomeStatus.Succeeded, record.Status);
            Assert.Equal(1, history.Count);
            Assert.Equal("VNETIX DEV", record.Environment);
            Assert.Equal(null, record.Result.SuggestedAction);
        }

        [Test]
        public static void DataverseError_IsFailed_WithGuidanceAndErrorCode()
        {
            var record = Run(new StubAction { Run = (c, t) => throw new DataverseOperationException("Principal user is missing prvShareAccount", "0x80040220") });
            Assert.Equal(OutcomeStatus.Failed, record.Status);
            Assert.Equal("0x80040220", record.Result.ErrorCode);
            Assert.Contains("privilege", record.Result.LikelyCause);
            Assert.Contains("Check the target record", record.Result.SuggestedAction);
        }

        [Test]
        public static void Timeout_IsOutcomeUnknown_NotFailed()
        {
            var record = Run(new StubAction { Run = (c, t) => throw new TimeoutException("The request channel timed out") });
            Assert.Equal(OutcomeStatus.OutcomeUnknown, record.Status);
            Assert.Contains("may already have been made", record.Result.SuggestedAction);

            var unknown = Run(new StubAction { Run = (c, t) => throw new OutcomeUnknownException("connection dropped") });
            Assert.Equal(OutcomeStatus.OutcomeUnknown, unknown.Status);
        }

        [Test]
        public static void Cancellation_IsCancelled()
        {
            using (var cts = new CancellationTokenSource())
            {
                var action = new StubAction
                {
                    Run = (c, t) => { cts.Cancel(); t.ThrowIfCancellationRequested(); return Task.FromResult(ActionResult.Succeeded("no")); }
                };
                var record = Run(action, cts.Token);
                Assert.Equal(OutcomeStatus.Cancelled, record.Status);
            }
        }

        [Test]
        public static void AlreadyCancelled_SendsNothing()
        {
            var called = false;
            var action = new StubAction { Run = (c, t) => { called = true; return Task.FromResult(ActionResult.Succeeded("no")); } };
            var record = Run(action, new CancellationToken(true));
            Assert.Equal(OutcomeStatus.Cancelled, record.Status);
            Assert.False(called);
        }

        [Test]
        public static void NullResult_IsFailure_NotSuccess()
        {
            var record = Run(new StubAction { Run = (c, t) => Task.FromResult<ActionResult>(null) });
            Assert.Equal(OutcomeStatus.Failed, record.Status);
        }

        [Test]
        public static void UnexpectedException_IsFailed_AndDiagnosticsRedacted()
        {
            var record = Run(new StubAction { Run = (c, t) => throw new InvalidOperationException("boom Authorization: Bearer abc.def-123") });
            Assert.Equal(OutcomeStatus.Failed, record.Status);
            Assert.DoesNotContain("abc.def-123", record.Result.TechnicalDetails);
        }

        [Test]
        public static void SafeRetryPolicy_SaysRunAgainIsFine()
        {
            var record = Run(new StubAction { Retry = RetryPolicy.Safe, Run = (c, t) => throw new DataverseOperationException("nope") });
            Assert.Contains("can run it again", record.Result.SuggestedAction);
        }

        [Test]
        public static void Refuses_WithoutPassingValidation_OrWhenNotLaunchable()
        {
            var coordinator = new ExecutionCoordinator(new ExecutionHistory());
            var ctx = Samples.Context(new ActionInputs());
            Assert.Throws<InvalidOperationException>(() => Samples.Run(coordinator.ExecuteAsync(new StubAction(), ctx, null, default)));
            Assert.Throws<InvalidOperationException>(() => Samples.Run(coordinator.ExecuteAsync(new StubAction(), ctx, new ValidationResult().Error("x"), default)));
            Assert.Throws<InvalidOperationException>(() => Samples.Run(coordinator.ExecuteAsync(new StubAction { Status = SupportStatus.NotSupported }, ctx, Samples.Passing(), default)));
        }

        [Test]
        public static void ViewRecord_ReturnsColumnsAsDetails()
        {
            var coordinator = new ExecutionCoordinator(new ExecutionHistory());
            var record = Samples.Run(coordinator.ExecuteAsync(new ViewRecordAction(), Samples.Context(Samples.ViewInputs()), Samples.Passing(), default));
            Assert.Equal(OutcomeStatus.Succeeded, record.Status);
            Assert.Equal(2, record.Result.Details.Count);
            Assert.Contains("Contoso Ltd.", record.Target);
        }

        [Test]
        public static void ViewRecord_DataverseFailure_IsFailed()
        {
            var records = new FakeRecords { Throw = new DataverseOperationException("account With Id = ... Does Not Exist", "0x80040217") };
            var coordinator = new ExecutionCoordinator(new ExecutionHistory());
            var record = Samples.Run(coordinator.ExecuteAsync(new ViewRecordAction(), Samples.Context(Samples.ViewInputs(), records: records), Samples.Passing(), default));
            Assert.Equal(OutcomeStatus.Failed, record.Status);
            Assert.Contains("can run it again", record.Result.SuggestedAction); // read-only: retry is safe
        }

        [Test]
        public static void Duration_UsesClock()
        {
            var t = new DateTime(2026, 12, 10, 14, 32, 0);
            var calls = 0;
            var coordinator = new ExecutionCoordinator(new ExecutionHistory(), () => t.AddSeconds(calls++ * 1.2));
            var inputs = new ActionInputs();
            inputs.Set("name", "x");
            var record = Samples.Run(coordinator.ExecuteAsync(new StubAction(), Samples.Context(inputs), Samples.Passing(), default));
            Assert.Equal(1.2, Math.Round(record.Duration.TotalSeconds, 1));
        }
    }
}
