using System;
using System.Linq;
using DataverseActionStudio.Actions;
using DataverseActionStudio.Models;

namespace DataverseActionStudio.Tests
{
    public static class RegistryTests
    {
        [Test]
        public static void BuiltInCatalogue_HasUniqueIdsAndViewRecordIsLaunchable()
        {
            var registry = BuiltInActions.CreateRegistry();
            Assert.Equal(registry.All.Count, registry.All.Select(a => a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.True(ActionRegistry.IsLaunchable(registry.Find(ViewRecordAction.ActionId)));
            Assert.True(registry.All.Count >= 9, "MVP actions are listed");
        }

        [Test]
        public static void PlannedActions_AreListedButNotLaunchable()
        {
            var registry = new ActionRegistry().Register(Samples.Planned());
            var clone = registry.Find("test.planned");
            Assert.False(ActionRegistry.IsLaunchable(clone));
            Assert.Equal("Planned", ActionRegistry.CatalogueStatus(clone));
            Assert.Contains("Planned", ActionRegistry.WhyNotLaunchable(clone));
            Assert.Throws<NotSupportedException>(() => clone.ExecuteAsync(Samples.Context(new ActionInputs()), default).GetAwaiter().GetResult());
        }

        [Test]
        public static void NeedsVerification_IsNotLaunchableEvenWhenImplemented()
        {
            var action = new StubAction { Status = SupportStatus.NeedsVerification };
            Assert.False(ActionRegistry.IsLaunchable(action));
            Assert.Contains("verification", ActionRegistry.WhyNotLaunchable(action));
        }

        [Test]
        public static void Register_RejectsDuplicateIds()
        {
            var registry = new ActionRegistry().Register(new StubAction());
            Assert.Throws<InvalidOperationException>(() => registry.Register(new StubAction()));
        }

        [Test]
        public static void Register_RejectsRecordInputWithMissingTableInput()
        {
            var action = new StubAction();
            action.Fields.Add(new InputField("rec", "Record", InputKind.Record) { TableInputKey = "nope" });
            Assert.Throws<InvalidOperationException>(() => new ActionRegistry().Register(action));
        }

        [Test]
        public static void Search_MatchesNameDescriptionCategoryAndKeywords()
        {
            var registry = BuiltInActions.CreateRegistry();
            Assert.True(registry.Search("duplicate").Any(a => a.Id == "records.clone"));      // keyword
            Assert.True(registry.Search("security").All(a => a.Category == ActionCategories.Security || a.Description.IndexOf("security", StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.Equal(registry.All.Count, registry.Search("").Count);                     // empty query lists everything
            Assert.Equal(0, registry.Search("no-such-thing-xyz").Count);
        }

        [Test]
        public static void Search_AllWordsMustMatch_AndNameMatchesRankFirst()
        {
            var registry = BuiltInActions.CreateRegistry();
            var hits = registry.Search("record share");
            Assert.Equal("security.share", hits.First().Id);
            Assert.Equal("records.delete", registry.Search("delete").First().Id);
        }

        [Test]
        public static void Search_FiltersByCategory()
        {
            var registry = BuiltInActions.CreateRegistry();
            var hits = registry.Search(null, ActionCategories.Relationships);
            Assert.Equal(2, hits.Count);
            Assert.True(hits.All(a => a.Category == ActionCategories.Relationships));
        }

        [Test]
        public static void Categories_InRegistrationOrder()
        {
            var registry = BuiltInActions.CreateRegistry();
            Assert.Equal(ActionCategories.Records, registry.Categories[0]);
            Assert.Equal(registry.Categories.Count, registry.Categories.Distinct().Count());
        }
    }
}
