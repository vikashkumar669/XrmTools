using System;
using DataverseActionStudio.Execution;
using DataverseActionStudio.Reporting;

namespace DataverseActionStudio.Tests
{
    public static class ReportingTests
    {
        [Test]
        public static void Redactor_MasksSecrets()
        {
            var text = "AuthType=ClientSecret;ClientSecret=abc123;Password='p@ss';token: xyz Authorization: Bearer eyJhbGciOi.eyJzdWIi.sig_part";
            var redacted = Redactor.Redact(text);
            Assert.DoesNotContain("abc123", redacted);
            Assert.DoesNotContain("p@ss", redacted);
            Assert.DoesNotContain("xyz", redacted);
            Assert.DoesNotContain("eyJhbGciOi", redacted);
            Assert.Contains("AuthType=ClientSecret", redacted); // the auth type itself is not a secret
        }

        [Test]
        public static void Redactor_LeavesOrdinaryTextAlone()
        {
            Assert.Equal("Record 1234 not found", Redactor.Redact("Record 1234 not found"));
            Assert.Equal(null, Redactor.Redact(null));
        }

        [Test]
        public static void History_IsNewestFirst()
        {
            var h = new ExecutionHistory();
            var changed = 0;
            h.Changed += (s, e) => changed++;
            h.Add(Record("first"));
            h.Add(Record("second"));
            Assert.Equal("second", h.Items[0].Target);
            Assert.Equal(2, changed);
        }

        [Test]
        public static void Csv_QuotesAndNeutralisesFormulas()
        {
            Assert.Equal("\"a \"\"b\"\"\"", ReportWriter.Csv("a \"b\""));
            Assert.Equal("\"'=HYPERLINK(1)\"", ReportWriter.Csv("=HYPERLINK(1)"));
            var csv = ReportWriter.ToCsv(new[] { Record("Contoso, Ltd.") });
            Assert.Contains("\"Contoso, Ltd.\"", csv);
            Assert.Contains("\"Succeeded\"", csv);
        }

        [Test]
        public static void TextReport_HasSpecFields_AndRedacts()
        {
            var rec = Record("Account — Contoso");
            rec.Result.TechnicalDetails = "password=secret1";
            rec.Result.Detail("name", "Contoso");
            var text = ReportWriter.ToText(rec);
            foreach (var field in new[] { "Action:", "Environment:", "Target:", "Outcome:", "Duration:", "Summary:" })
                Assert.Contains(field, text);
            Assert.DoesNotContain("secret1", text);
        }

        private static ExecutionRecord Record(string target)
        {
            var t = new DateTime(2026, 12, 10, 14, 32, 0);
            return new ExecutionRecord("records.view", "View Record", "VNETIX DEV", target, t, t.AddMilliseconds(1200), ActionResult.Succeeded("ok"));
        }
    }
}
