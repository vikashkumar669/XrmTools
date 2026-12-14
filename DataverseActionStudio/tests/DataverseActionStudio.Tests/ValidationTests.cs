using System;
using System.Linq;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Tests
{
    public static class ValidationTests
    {
        private static readonly ViewRecordAction View = new ViewRecordAction();

        [Test]
        public static void MissingRequiredInputs_AreErrors_AndActionChecksDoNotRun()
        {
            var metadata = new FakeMetadata { Throw = new Exception("must not be called") };
            var result = Samples.Run(ValidationPipeline.RunAsync(View, Samples.Context(new ActionInputs(), metadata: metadata), default));
            Assert.True(result.HasErrors);
            Assert.Equal(2, result.Errors.Count());
            Assert.True(result.Errors.Any(e => e.InputKey == ViewRecordAction.TableKey));
            Assert.True(result.Errors.Any(e => e.InputKey == ViewRecordAction.RecordKey));
        }

        [Test]
        public static void NotConnected_IsAnError()
        {
            var result = Samples.Run(ValidationPipeline.RunAsync(View, Samples.Context(Samples.ViewInputs(), connected: false), default));
            Assert.True(result.Errors.Any(e => e.Message.Contains("Not connected")));
        }

        [Test]
        public static void ValidInputs_Pass()
        {
            var result = Samples.Run(ValidationPipeline.RunAsync(View, Samples.Context(Samples.ViewInputs()), default));
            Assert.False(result.HasErrors, string.Join("; ", result.Items));
            Assert.True(result.Items.Any(i => i.Message == "Required inputs supplied"));
            Assert.True(result.Items.Any(i => i.Message.StartsWith("Table Account (account) found")));
        }

        [Test]
        public static void RecordFromAnotherTable_IsAnError()
        {
            var inputs = Samples.ViewInputs();
            inputs.Set(ViewRecordAction.TableKey, "contact");
            var result = Samples.Run(ValidationPipeline.RunAsync(View, Samples.Context(inputs), default));
            Assert.True(result.Errors.Any(e => e.InputKey == ViewRecordAction.RecordKey && e.Message.Contains("account record")));
        }

        [Test]
        public static void UnknownTable_IsAnError()
        {
            var inputs = new ActionInputs();
            inputs.Set(ViewRecordAction.TableKey, "new_missing");
            inputs.Set(ViewRecordAction.RecordKey, new RecordReference("new_missing", Samples.ContosoId));
            var result = Samples.Run(ValidationPipeline.RunAsync(View, Samples.Context(inputs), default));
            Assert.True(result.Errors.Any(e => e.Message.Contains("wasn't found")));
        }

        [Test]
        public static void CheckThatThrows_IsReportedAsError_WithSecretsRedacted()
        {
            var metadata = new FakeMetadata { Throw = new Exception("timeout talking to server; password=hunter2") };
            var result = Samples.Run(ValidationPipeline.RunAsync(View, Samples.Context(Samples.ViewInputs(), metadata: metadata), default));
            var error = result.Errors.Single();
            Assert.Contains("could not be completed", error.Message);
            Assert.DoesNotContain("hunter2", error.Message);
        }

        [Test]
        public static void PlannedAction_FailsValidation()
        {
            var planned = Samples.Planned();
            var result = Samples.Run(ValidationPipeline.RunAsync(planned, Samples.Context(new ActionInputs()), default));
            Assert.True(result.HasErrors);
        }

        [Test]
        public static void TableResolve_AcceptsLogicalNameLabelDisplayNameAndParenthesised()
        {
            var tables = new FakeMetadata().Tables;
            Assert.Equal("Account (account)", tables[0].Label);
            foreach (var text in new[] { "account", "ACCOUNT", "Account (account)", "Account", "Accounts table (account)", " account " })
                Assert.Equal("account", TableInfo.Resolve(tables, text)?.LogicalName, text);
            Assert.Equal(null, TableInfo.Resolve(tables, "nosuch"));
            Assert.Equal(null, TableInfo.Resolve(tables, ""));
        }

        [Test]
        public static void Ordered_PutsErrorsFirst()
        {
            var r = new ValidationResult().Passed("a").Warning("b").Error("c").Info("d");
            Assert.Equal("c", r.Ordered().First().Message);
            Assert.Equal("a", r.Ordered().Last().Message);
        }
    }
}
