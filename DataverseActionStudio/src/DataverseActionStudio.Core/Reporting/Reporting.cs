using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DataverseActionStudio.Execution;

namespace DataverseActionStudio.Reporting
{
    /// <summary>Operations run in this session, newest first. Session-scoped: nothing is persisted (spec §6.2, §10).</summary>
    public sealed class ExecutionHistory
    {
        private readonly List<ExecutionRecord> _items = new List<ExecutionRecord>();
        private readonly object _lock = new object();

        public event EventHandler Changed;

        public IReadOnlyList<ExecutionRecord> Items
        {
            get { lock (_lock) return _items.AsEnumerable().Reverse().ToList(); }
        }

        public int Count
        {
            get { lock (_lock) return _items.Count; }
        }

        public void Add(ExecutionRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            lock (_lock) _items.Add(record);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Clear()
        {
            lock (_lock) _items.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Masks secrets in diagnostic text: passwords, client secrets, tokens, bearer headers and JWTs (spec §10, §11.2).</summary>
    public static class Redactor
    {
        public const string Mask = "***";

        private static readonly Regex KeyValue = new Regex(
            @"(?<key>\b(?:password|pwd|clientsecret|client_secret|secret|token|access_token|refresh_token|id_token|apikey|api_key|sharedaccesskey|sig)\b\s*[=:]\s*)(?<q>[""']?)(?<value>[^;&,\s""']+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex Bearer = new Regex(@"\b(Bearer)\s+[A-Za-z0-9\-\._~\+/]+=*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Jwt = new Regex(@"\beyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+", RegexOptions.Compiled);

        public static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            text = Bearer.Replace(text, "$1 " + Mask);
            text = Jwt.Replace(text, Mask);
            text = KeyValue.Replace(text, m => m.Groups["key"].Value + m.Groups["q"].Value + Mask);
            return text;
        }
    }

    /// <summary>Writes operation reports (text) and the session history (CSV) with the fields of spec §11.3.</summary>
    public static class ReportWriter
    {
        public static string ToText(ExecutionRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            var r = record.Result;
            var sb = new StringBuilder();
            sb.AppendLine("Dataverse Action Studio: operation report");
            sb.AppendLine(new string('=', 42));
            sb.AppendLine($"Action:       {record.ActionName} ({record.ActionId})");
            sb.AppendLine($"Environment:  {record.Environment}");
            sb.AppendLine($"Target:       {record.Target}");
            sb.AppendLine($"Outcome:      {ActionResult.Label(r.Status)}");
            sb.AppendLine($"Started:      {record.StartedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
            sb.AppendLine($"Completed:    {record.CompletedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
            sb.AppendLine($"Duration:     {FormatDuration(record.Duration)}");
            sb.AppendLine();
            sb.AppendLine("Summary: " + r.Summary);
            if (!string.IsNullOrEmpty(r.LikelyCause)) sb.AppendLine("Likely cause: " + r.LikelyCause);
            if (!string.IsNullOrEmpty(r.SuggestedAction)) sb.AppendLine("Suggested action: " + r.SuggestedAction);
            if (!string.IsNullOrEmpty(r.ErrorCode)) sb.AppendLine("Error code: " + r.ErrorCode);
            if (r.Steps.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Steps");
                foreach (var s in r.Steps) sb.AppendLine($"  {s.Icon} {s.Message}");
            }
            if (r.Details.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Details");
                var width = Math.Min(40, r.Details.Max(d => d.Key?.Length ?? 0));
                foreach (var d in r.Details) sb.AppendLine($"  {(d.Key ?? "").PadRight(width)}  {d.Value}");
            }
            if (!string.IsNullOrEmpty(r.TechnicalDetails))
            {
                sb.AppendLine();
                sb.AppendLine("Technical details");
                sb.AppendLine(Redactor.Redact(r.TechnicalDetails));
            }
            return sb.ToString();
        }

        public static string ToCsv(IEnumerable<ExecutionRecord> records)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Started,Completed,DurationSeconds,ActionId,Action,Environment,Target,Outcome,Summary,ErrorCode");
            foreach (var r in records ?? Enumerable.Empty<ExecutionRecord>())
            {
                sb.AppendLine(string.Join(",", new[]
                {
                    Csv(r.StartedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                    Csv(r.CompletedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                    Csv(r.Duration.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture)),
                    Csv(r.ActionId), Csv(r.ActionName), Csv(r.Environment), Csv(r.Target),
                    Csv(ActionResult.Label(r.Status)), Csv(Redactor.Redact(r.Result.Summary)), Csv(r.Result.ErrorCode)
                }));
            }
            return sb.ToString();
        }

        public static string FormatDuration(TimeSpan d) =>
            d.TotalSeconds < 1 ? $"{Math.Max(0, (int)d.TotalMilliseconds)} ms" : d.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " sec";

        /// <summary>Quotes a CSV field, and neutralises spreadsheet formulas (=, +, -, @) so opening the file can't run anything.</summary>
        public static string Csv(string value)
        {
            value = value ?? "";
            if (value.Length > 0 && "=+-@\t\r".IndexOf(value[0]) >= 0) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
