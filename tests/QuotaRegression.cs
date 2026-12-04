using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AIUsageWidget
{
    internal static class QuotaRegression
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        private static int passed;

        private static void Verify(string test, bool result)
        {
            if (!result)
                throw new InvalidOperationException("FAIL: " + test);
            passed++;
            Console.WriteLine("PASS: " + test);
        }

        private static QuotaWindow Live(string report)
        {
            return QuotaSources.ParseClaudeUsageText(report, Now).SelectMany(pool => pool.Windows).Single();
        }

        private static void Main()
        {
            const string session = "Current session: 23% used";
            const string week = "Current week (all models): 42% used";
            Verify("Claude inline UTC format", Live(session + " (resets 12:20pm (UTC))").Reset == Now.AddMinutes(140));
            Verify("Claude next line with CRLF and bullet", Live(session + "\r\n  \u00b7 Resets 12:20 PM (UTC)").Reset == Now.AddMinutes(140));
            Verify("Claude numeric offset", Live(session + " resets 2:20pm (UTC+02:00)").Reset == Now.AddMinutes(140));
            Verify("Claude Cairo local time", Live(session + " resets 2:20pm (Africa/Cairo)").Reset == Now.AddMinutes(140));
            Verify("Claude ISO offset", Live(week + " resets 2026-12-07T11:20:00+01:00").Reset == Now.AddDays(3).AddMinutes(20));
            Verify("Claude weekly date without year", Live(week + " resets Dec 7 at 11:20am (UTC)").Reset == Now.AddDays(3).AddMinutes(80));
            Verify("Claude weekly time without date is not guessed", !Live(week + " resets 12:20pm (UTC)").Reset.HasValue);
            Verify("Claude unknown zone is not treated as UTC", !Live(session + " resets 12:20pm (Unknown/Zone)").Reset.HasValue);
            Verify("Claude missing reset keeps percentage", !Live(session).Reset.HasValue && Live(session).Remaining == 77 &&
                Live(session).ResetDescription == "Reset time unavailable");
            var separate = QuotaSources.ParseClaudeUsageText(session + "\n" + week + "\n  Resets Dec 7 at 11am (UTC)", Now);
            Verify("Claude reset does not leak into neighboring row", !separate[0].Windows[0].Reset.HasValue &&
                separate[0].Windows[1].Reset == Now.AddDays(3).AddHours(1));
            Verify("Claude rejects implausible session time", !Live(session + " resets 8:20am (UTC)").Reset.HasValue);

            var json = new JavaScriptSerializer();
            var cached = QuotaSources.ParseClaude(json.DeserializeObject(
                "{\"five_hour\":{\"utilization\":23,\"resets_at\":\"2026-12-04T12:20:00Z\"}," +
                "\"seven_day\":{\"utilization\":42,\"resets_at\":1796637600}," +
                "\"seven_day_sonnet\":{\"utilization\":30,\"resets_at\":null}}"));
            Verify("Claude structured ISO timestamp", cached[0].Windows[0].Reset == Now.AddMinutes(140));
            Verify("Claude structured epoch seconds", cached[0].Windows[1].Reset ==
                new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(1796637600));
            Verify("Claude scoped quota remains visible without reset", cached[1].Label == "Sonnet" &&
                cached[1].Windows[0].Remaining == 70 && !cached[1].Windows[0].Reset.HasValue);

            var live = QuotaSources.ParseClaudeUsageText(session, Now);
            QuotaSources.FillClaudeMissingResets(live, new QuotaReading { Pools = null }, Now);
            QuotaSources.FillClaudeMissingResets(live, new QuotaReading { Pools = cached, Updated = Now.AddMinutes(-16) }, Now);
            Verify("Claude stale cache does not fill missing time", !live[0].Windows[0].Reset.HasValue);
            QuotaSources.FillClaudeMissingResets(live, new QuotaReading { Pools = cached, Updated = Now.AddMinutes(-4) }, Now);
            Verify("Claude fresh matching cache fills time only", live[0].Windows[0].Reset == Now.AddMinutes(140) &&
                live[0].Windows[0].Remaining == 77 && live[0].Windows[0].ResetDescription == "From recent Claude cache");
            var mismatching = QuotaSources.ParseClaudeUsageText("Current session: 25% used", Now);
            QuotaSources.FillClaudeMissingResets(mismatching, new QuotaReading { Pools = cached, Updated = Now }, Now);
            Verify("Claude mismatched cache is not applied", !mismatching[0].Windows[0].Reset.HasValue);
            var existing = QuotaSources.ParseClaudeUsageText(session + " resets 11am (UTC)", Now);
            QuotaSources.FillClaudeMissingResets(existing, new QuotaReading { Pools = cached, Updated = Now }, Now);
            Verify("Claude live reset wins over cache", existing[0].Windows[0].Reset == Now.AddHours(1));

            var codex = QuotaSources.ParseCodex(json.DeserializeObject(
                "{\"rateLimitsByLimitId\":{\"codex\":{\"primary\":{\"usedPercent\":25,\"windowDurationMins\":300,\"resetsAt\":1796637600}," +
                "\"secondary\":{\"usedPercent\":100,\"windowDurationMins\":10080}}," +
                "\"model\":{\"limitName\":\"Model limit\",\"primary\":{\"usedPercent\":0}}}}"));
            Verify("Codex primary, weekly and model buckets", codex.Count == 2 && codex[0].Windows.Count == 2 &&
                codex[0].Windows[0].Label == "5h" && codex[0].Windows[0].Remaining == 75 &&
                codex[0].Windows[0].Reset.HasValue && codex[0].Windows[1].Label == "Weekly" &&
                codex[0].Windows[1].Remaining == 0 && !codex[0].Windows[1].Reset.HasValue &&
                codex[1].Label == "Model limit" && codex[1].Windows[0].Remaining == 100);
            var antigravity = QuotaSources.ParseAntigravity(json.DeserializeObject(
                "{\"response\":{\"groups\":[{\"displayName\":\"Model pool\",\"buckets\":[" +
                "{\"window\":\"weekly\",\"remainingFraction\":0.5},{\"window\":\"5h\",\"resetTime\":\"2026-12-04T12:20:00Z\"},{}]}]}}"));
            Verify("Antigravity omitted zero and missing bucket", antigravity.Count == 1 && antigravity[0].Windows.Count == 2 &&
                antigravity[0].Windows[0].Label == "5h" && antigravity[0].Windows[0].Remaining == 0 &&
                antigravity[0].Windows[0].Reset == Now.AddMinutes(140) && antigravity[0].Windows[1].Remaining == 50);
            Verify("Empty provider payload is safe", QuotaSources.ParseCodex(null).Count == 0 &&
                QuotaSources.ParseAntigravity(null).Count == 0 && QuotaSources.ParseClaude(null).Count == 0);

            int fetches = 0, shown = 0;
            var pending = new TaskCompletionSource<QuotaReading>();
            using (var updates = new QuotaUpdates(() => { fetches++; return pending.Task; }, reading => shown++))
            {
                updates.Poll();
                updates.Refresh();
                updates.Poll();
                Verify("Refresh enforces one request in flight", fetches == 1 && shown == 0);
                updates.Dispose();
                pending.SetResult(new QuotaReading());
                Verify("Disposal suppresses pending results", shown == 0);
            }
            using (var updates = new QuotaUpdates(
                () => { fetches++; return Task.FromResult(new QuotaReading { Problem = "offline" }); },
                reading => shown++))
            {
                updates.Poll();
                updates.Poll();
                Verify("Provider failure backs off automatically", fetches == 2 && shown == 1);
                updates.Refresh();
                Verify("Manual refresh bypasses backoff", fetches == 3 && shown == 2);
            }
            using (var updates = new QuotaUpdates(
                () =>
                {
                    fetches++;
                    return Task.FromResult(new QuotaReading { Pools = live });
                },
                reading => shown++))
            {
                updates.Poll();
                updates.Poll();
                Verify("Successful provider polls are spaced from the UI clock", fetches == 4 && shown == 3);
                updates.Refresh();
                Verify("Manual refresh bypasses normal poll interval", fetches == 5 && shown == 4);
            }
            QuotaReading unexpected = null;
            using (var updates = new QuotaUpdates(
                () => { throw new InvalidOperationException("private detail"); },
                reading => unexpected = reading))
            {
                updates.Poll();
                Verify("Unexpected provider errors show a sanitized state",
                    unexpected != null && unexpected.Problem == "Quota check failed unexpectedly. Try refreshing.");
            }
            Console.WriteLine(passed + " regression checks passed.");
        }
    }
}
