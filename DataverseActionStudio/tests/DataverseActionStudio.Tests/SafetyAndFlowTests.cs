using System;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Flow;
using DataverseActionStudio.Models;
using DataverseActionStudio.Validation;

namespace DataverseActionStudio.Tests
{
    public static class SafetyTests
    {
        [Test]
        public static void ConfirmationLevels_FollowRisk()
        {
            var dev = Samples.Dev();
            Assert.Equal(ConfirmationLevel.None, SafetyPolicy.For(new StubAction { Risk = RiskLevel.Low }, dev));
            Assert.Equal(ConfirmationLevel.Review, SafetyPolicy.For(new StubAction { Risk = RiskLevel.Medium }, dev));
            Assert.Equal(ConfirmationLevel.Explicit, SafetyPolicy.For(new StubAction { Risk = RiskLevel.High }, dev));
            Assert.Equal(ConfirmationLevel.TypeToConfirm, SafetyPolicy.For(new StubAction { Risk = RiskLevel.High, Destructive = true }, dev));
        }

        [Test]
        public static void Production_RaisesConfirmation_ButNotForReadOnly()
        {
            var prod = Samples.Dev(production: true);
            Assert.Equal(ConfirmationLevel.None, SafetyPolicy.For(new StubAction { Risk = RiskLevel.Low }, prod));
            Assert.Equal(ConfirmationLevel.Explicit, SafetyPolicy.For(new StubAction { Risk = RiskLevel.Medium }, prod));
            Assert.Equal(ConfirmationLevel.TypeToConfirm, SafetyPolicy.For(new StubAction { Risk = RiskLevel.High }, prod));
        }

        [Test]
        public static void RequiredPhrase_IsEnvironmentInProduction_ElseDelete()
        {
            var action = new StubAction { Risk = RiskLevel.High, Destructive = true };
            Assert.Equal("VNETIX DEV", SafetyPolicy.RequiredPhrase(action, Samples.Dev(production: true)));
            Assert.Equal(SafetyPolicy.DeletePhrase, SafetyPolicy.RequiredPhrase(action, Samples.Dev()));
        }

        [Test]
        public static void IsConfirmed_RequiresTickAndExactPhrase()
        {
            Assert.True(SafetyPolicy.IsConfirmed(ConfirmationLevel.Review, false, null, null));
            Assert.False(SafetyPolicy.IsConfirmed(ConfirmationLevel.Explicit, false, null, null));
            Assert.True(SafetyPolicy.IsConfirmed(ConfirmationLevel.Explicit, true, null, null));
            Assert.False(SafetyPolicy.IsConfirmed(ConfirmationLevel.TypeToConfirm, true, "delete", "DELETE"));
            Assert.False(SafetyPolicy.IsConfirmed(ConfirmationLevel.TypeToConfirm, false, "DELETE", "DELETE"));
            Assert.True(SafetyPolicy.IsConfirmed(ConfirmationLevel.TypeToConfirm, true, " DELETE ", "DELETE"));
        }
    }

    public static class FlowTests
    {
        private static OperationWizard Wizard() => new OperationWizard(BuiltInActions.CreateRegistry());

        [Test]
        public static void Open_PlannedAction_IsRefused()
        {
            var w = new OperationWizard(new ActionRegistry().Register(Samples.Planned()));
            Assert.Throws<InvalidOperationException>(() => w.Open("test.planned"));
            Assert.Equal(WizardStep.Catalogue, w.Step);
        }

        [Test]
        public static void HappyPath_ConfigureReviewResult()
        {
            var w = Wizard();
            w.Open(ViewRecordAction.ActionId);
            Assert.Equal(WizardStep.Configure, w.Step);
            Assert.Equal(1, w.StepNumber);
            w.SetInput("table", "account");
            w.SetInput("record", new RecordReference("account", Samples.ContosoId, "Contoso"));
            Assert.True(w.CompleteValidation(w.InputsVersion, Samples.Passing()));
            Assert.Equal(WizardStep.Review, w.Step);
            var rec = new ExecutionRecord(w.Action.Id, w.Action.Name, "DEV", "Contoso", DateTime.Now, DateTime.Now, ActionResult.Succeeded("ok"));
            w.CompleteExecution(rec);
            Assert.Equal(WizardStep.Result, w.Step);
            Assert.Equal(3, w.StepNumber);
            Assert.True(w.CanEditAndRunAgain);
        }

        [Test]
        public static void FailedValidation_StaysOnConfigure()
        {
            var w = Wizard();
            w.Open(ViewRecordAction.ActionId);
            Assert.False(w.CompleteValidation(w.InputsVersion, new ValidationResult().Error("Table is required.")));
            Assert.Equal(WizardStep.Configure, w.Step);
            Assert.True(w.Validation.HasErrors);
        }

        [Test]
        public static void StaleValidation_IsIgnored()
        {
            var w = Wizard();
            w.Open(ViewRecordAction.ActionId);
            var version = w.InputsVersion;
            w.SetInput("table", "account"); // input changed while validation was running
            Assert.False(w.CompleteValidation(version, Samples.Passing()));
            Assert.Equal(WizardStep.Configure, w.Step);
            Assert.Equal(null, w.Validation);
        }

        [Test]
        public static void BackToEdit_KeepsInputs()
        {
            var w = Wizard();
            w.Open(ViewRecordAction.ActionId);
            w.SetInput("table", "account");
            w.CompleteValidation(w.InputsVersion, Samples.Passing());
            w.BackToEdit();
            Assert.Equal(WizardStep.Configure, w.Step);
            Assert.Equal("account", w.Inputs.GetText("table"));
            Assert.Equal(null, w.Validation);
        }

        [Test]
        public static void ChangingTable_ClearsRecordOfOldTable()
        {
            var w = Wizard();
            w.Open(ViewRecordAction.ActionId);
            w.SetInput("table", "account");
            w.SetInput("record", new RecordReference("account", Samples.ContosoId, "Contoso"));
            w.SetInput("table", "contact");
            Assert.False(w.Inputs.HasValue("record"));
        }

        [Test]
        public static void ConnectionChange_ClearsInputsButKeepsAction()
        {
            var w = Wizard();
            w.Open(ViewRecordAction.ActionId);
            w.SetInput("table", "account");
            w.CompleteValidation(w.InputsVersion, Samples.Passing());
            w.ConnectionChanged();
            Assert.Equal(WizardStep.Configure, w.Step);
            Assert.Equal(ViewRecordAction.ActionId, w.Action.Id);
            Assert.False(w.Inputs.HasValue("table"));
        }

        [Test]
        public static void SetInput_OutsideConfigure_Throws()
        {
            var w = Wizard();
            Assert.Throws<InvalidOperationException>(() => w.SetInput("table", "account"));
        }

        [Test]
        public static void BackToCatalogue_Resets()
        {
            var w = Wizard();
            w.Open(ViewRecordAction.ActionId);
            w.BackToCatalogue();
            Assert.Equal(WizardStep.Catalogue, w.Step);
            Assert.Equal(null, w.Action);
            Assert.Equal(0, w.StepNumber);
        }
    }
}
