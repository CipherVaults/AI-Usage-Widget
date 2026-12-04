using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AIUsageWidget
{
    internal static partial class QuotaSources
    {
        private static readonly string ClaudeConfigDirectory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        private static readonly string ClaudeHome = string.IsNullOrWhiteSpace(ClaudeConfigDirectory)
            ? Path.Combine(Profile, ".claude") : ClaudeConfigDirectory;
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);
        private static readonly Regex ClaudeUsageLine = new Regex(
            @"^\s*(?<window>Current session|Current week)(?:[ \t]+\((?<model>[^)\r\n]+)\))?[ \t]*:[ \t]*(?<used>\d+(?:[.,]\d+)?)[ \t]*%[ \t]+used\b[^\r\n]*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline, RegexTimeout);
        private static readonly Regex ClaudeResets = new Regex(@"\bresets[ \t]+(?<when>[^\r\n]{1,120})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        private static readonly Regex ClaudeResetNextLine = new Regex(
            @"\A\r?\n[ \t]*(?:[-\u2022\u00b7][ \t]*)?resets[ \t]+(?<when>[^\r\n]{1,120})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        private static readonly Regex ClaudeNamedZone = new Regex(
            @"[ \t]+\((?<zone>[A-Za-z][A-Za-z0-9_+\-/ ]{0,49})\)\)?[ \t.]*$",
            RegexOptions.CultureInvariant, RegexTimeout);
        private static readonly Regex ClaudeOffsetZone = new Regex(
            @"[ \t]+(?:\()?(?:UTC|GMT)?(?<sign>[-+])(?<hour>\d{2}):?(?<minute>\d{2})(?:\))?\)?[ \t.]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        private static readonly Regex ClaudeIsoReset = new Regex(
            @"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?(?:Z|[-+]\d{2}:\d{2})\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        private static readonly Dictionary<string, string> ClaudeWindowsZones =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Africa/Cairo", "Egypt Standard Time" },
                { "America/New_York", "Eastern Standard Time" },
                { "America/Chicago", "Central Standard Time" },
                { "America/Denver", "Mountain Standard Time" },
                { "America/Los_Angeles", "Pacific Standard Time" },
                { "Europe/London", "GMT Standard Time" },
                { "Europe/Paris", "Romance Standard Time" },
                { "Europe/Berlin", "W. Europe Standard Time" },
                { "Asia/Kolkata", "India Standard Time" },
                { "Asia/Tokyo", "Tokyo Standard Time" },
                { "Australia/Sydney", "AUS Eastern Standard Time" }
            };
        private static readonly string[] ClaudeResetTimeOnlyFormats =
        {
            "h:mmtt", "h:mm tt", "htt", "h tt", "H:mm"
        };
        private static readonly string[] ClaudeResetFormats =
        {
            "MMM d 'at' h:mmtt", "MMM d 'at' htt", "MMM d 'at' H:mm",
            "MMM d, h:mmtt", "MMM d, htt", "MMM d, H:mm",
            "MMM d h:mmtt", "MMM d htt", "MMM d H:mm"
        };
        private static readonly string[] ClaudeResetWithYearFormats =
        {
            "MMM d, yyyy 'at' h:mmtt", "MMM d, yyyy 'at' htt", "MMM d, yyyy 'at' H:mm",
            "MMM d, yyyy, h:mmtt", "MMM d, yyyy, htt", "MMM d, yyyy, H:mm"
        };

        private static readonly string[] ClaudeResetWithInferredYearFormats =
            ClaudeResetFormats.Select(format => format + " yyyy").ToArray();

        private const string ClaudeResetUnavailable = "Reset time unavailable";

        public static Task<QuotaReading> Claude()
        {
            return Task.Run(() =>
            {
                const string unavailable = "Claude Code didn’t return plan limits. Check /usage in Claude Code.";
                var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                string problem = unavailable;
                try
                {
                    var cli = FindClaude();
                    if (cli == null)
                        problem = "Install Claude Code for Windows to read your Claude plan limits.";
                    else
                    {
                        var output = ReadClaudeCommand(cli, json);
                        var now = DateTimeOffset.UtcNow;
                        var pools = ParseClaudeUsageText(output, now);
                        if (pools.Count > 0)
                        {
                            if (pools.Any(pool => pool.Windows.Any(window => !window.Reset.HasValue)))
                                FillClaudeMissingResets(pools, ReadClaudeCache(json, problem), now);
                            return new QuotaReading { Pools = pools, Updated = now };
                        }
                        if (output != null && (output.IndexOf("/login", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            output.IndexOf("not logged in", StringComparison.OrdinalIgnoreCase) >= 0))
                            problem = "Claude Code reports that it’s signed out. Run /login in Claude Code.";
                    }
                }
                catch (QuotaSourceException error) { problem = error.Message; }
                catch (TimeoutException) { problem = "The Claude Code quota check timed out. Try refreshing."; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                catch (AggregateException) { }
                return ReadClaudeCache(json, problem);
            });
        }

        private static ProcessStartInfo FindClaude()
        {
            const string options = "--safe-mode --strict-mcp-config --no-session-persistence --input-format stream-json " +
                "--output-format stream-json --verbose --print";
            var directories = new[]
            {
                Path.Combine(Profile, ".local", "bin"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs")
            }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(entry => entry.Trim().Trim('"')).Where(entry => entry.Length > 0 && Path.IsPathRooted(entry)));

            string binary = directories.Select(directory => Path.Combine(directory, "claude.exe")).FirstOrDefault(File.Exists);
            string arguments = options;
            if (binary == null)
            {
                var script = directories.Select(directory =>
                    Path.Combine(directory, "node_modules", "@anthropic-ai", "claude-code", "cli.js")).FirstOrDefault(File.Exists);
                if (script == null || script.IndexOf('"') >= 0 || script.IndexOf('\0') >= 0)
                    return null;
                binary = directories.Select(directory => Path.Combine(directory, "node.exe")).FirstOrDefault(File.Exists);
                if (binary == null)
                    return null;
                arguments = "\"" + script + "\" " + options;
            }
            var settings = new ProcessStartInfo(binary, arguments)
            {
                WorkingDirectory = GetSafeWorkingDirectory(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            settings.EnvironmentVariables["TZ"] = "UTC";
            return settings;
        }

        private static string ReadClaudeCommand(ProcessStartInfo settings, JavaScriptSerializer json)
        {
            const string id = "ai-usage-widget";
            using (var process = Process.Start(settings))
            {
                try
                {
                    process.ErrorDataReceived += (sender, args) => { };
                    process.BeginErrorReadLine();
                    var stdout = new BoundedLineReader(process.StandardOutput);
                    var timer = Stopwatch.StartNew();
                    process.StandardInput.WriteLine("{\"type\":\"control_request\",\"request_id\":\"" + id +
                        "\",\"request\":{\"subtype\":\"initialize\"}}");

                    bool usageRequested = false;
                    for (var message = ReadProcessMessage(stdout, json, timer); message != null;
                        message = ReadProcessMessage(stdout, json, timer))
                    {
                        var response = Get(message, "response");
                        var type = Text(Get(message, "type"));
                        if (type == "control_response" && Text(Get(response, "request_id")) == id && !usageRequested)
                        {
                            var commandList = Get(Get(response, "response"), "commands");
                            // Submit only when the installed CLI advertises the local usage command.
                            if (!Items(commandList).Any(command =>
                                Text(command) == "usage" || Text(Get(command, "name")) == "usage"))
                                break;
                            usageRequested = true;
                            process.StandardInput.WriteLine("{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"/usage\"},\"session_id\":\"\"}");
                            process.StandardInput.Close();
                        }
                        else if (type == "result" && usageRequested)
                        {
                            if (Number(Get(message, "num_turns")) != 0)
                                return null;
                            return Text(Get(message, "result"));
                        }
                    }
                    if (!usageRequested)
                        throw new QuotaSourceException("Claude Code didn’t offer /usage. Update Claude Code, then refresh.");
                    return null;
                }
                finally { FinishChildProcess(process, 2500); }
            }
        }

        internal static List<QuotaPool> ParseClaudeUsageText(string output, DateTimeOffset now)
        {
            output = output ?? "";
            var pools = new List<QuotaPool>();
            var main = new QuotaPool();
            foreach (Match match in ClaudeUsageLine.Matches(output))
            {
                var used = Number(match.Groups["used"].Value.Replace(',', '.'));
                if (!used.HasValue)
                    continue;
                bool weekly = match.Groups["window"].Value.Equals("Current week", StringComparison.OrdinalIgnoreCase);
                var when = ClaudeResets.Match(match.Value);
                if (!when.Success)
                {
                    int end = match.Index + match.Length;
                    when = ClaudeResetNextLine.Match(output.Substring(end, Math.Min(256, output.Length - end)));
                }
                string resetText = when.Success ? when.Groups["when"].Value.Trim() : null;
                var reset = ParseClaudeReset(resetText, weekly, now);
                var window = new QuotaWindow
                {
                    Label = weekly ? "Weekly" : "5h",
                    Remaining = Percent(100 - used.Value),
                    Reset = reset,
                    ResetDescription = reset.HasValue ? null : resetText == null
                        ? ClaudeResetUnavailable : ClaudeResetUnavailable + ". Claude reports: Resets " + resetText
                };
                var model = match.Groups["model"].Value.Trim();
                if (!weekly || model.Length == 0 || model.Equals("all models", StringComparison.OrdinalIgnoreCase))
                    main.Windows.Add(window);
                else
                {
                    var pool = new QuotaPool { Label = model };
                    pool.Windows.Add(window);
                    pools.Add(pool);
                }
            }
            if (main.Windows.Count > 0)
                pools.Insert(0, main);
            return pools;
        }

        private static DateTimeOffset? ParseClaudeReset(string value, bool weekly, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            value = value.Trim();
            var iso = value.TrimEnd(')', '.');
            DateTimeOffset parsed;
            if (ClaudeIsoReset.IsMatch(iso) &&
                DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                return parsed;

            TimeZoneInfo zone;
            string timestamp;
            var numeric = ClaudeOffsetZone.Match(value);
            if (numeric.Success)
            {
                int hours = int.Parse(numeric.Groups["hour"].Value, CultureInfo.InvariantCulture);
                int minutes = int.Parse(numeric.Groups["minute"].Value, CultureInfo.InvariantCulture);
                if (minutes >= 60 || hours > 14 || (hours == 14 && minutes != 0))
                    return null;
                var offset = TimeSpan.FromMinutes((numeric.Groups["sign"].Value == "-" ? -1 : 1) * (hours * 60 + minutes));
                zone = TimeZoneInfo.CreateCustomTimeZone("Claude fixed offset", offset, "Claude fixed offset", "Claude fixed offset");
                timestamp = value.Substring(0, numeric.Index);
            }
            else
            {
                var named = ClaudeNamedZone.Match(value);
                if (!named.Success)
                    return null;
                string id = named.Groups["zone"].Value;
                if (id.Equals("UTC", StringComparison.OrdinalIgnoreCase) ||
                    id.Equals("Etc/UTC", StringComparison.OrdinalIgnoreCase) ||
                    id.Equals("GMT", StringComparison.OrdinalIgnoreCase))
                    zone = TimeZoneInfo.Utc;
                else
                {
                    string windowsId;
                    zone = FindClaudeZone(id);
                    if (zone == null && ClaudeWindowsZones.TryGetValue(id, out windowsId))
                        zone = FindClaudeZone(windowsId);
                    if (zone == null)
                        return null;
                }
                timestamp = value.Substring(0, named.Index);
            }

            var localNow = TimeZoneInfo.ConvertTime(now, zone).DateTime;
            DateTime wallTime;
            const DateTimeStyles styles = DateTimeStyles.AllowWhiteSpaces;
            if (DateTime.TryParseExact(timestamp, ClaudeResetWithYearFormats, CultureInfo.InvariantCulture, styles, out wallTime))
                return InClaudeZone(wallTime, zone);

            string currentYear = localNow.Year.ToString(CultureInfo.InvariantCulture);
            if (DateTime.TryParseExact(timestamp + " " + currentYear, ClaudeResetWithInferredYearFormats, CultureInfo.InvariantCulture, styles, out wallTime))
            {
                if (wallTime < localNow.AddMonths(-6)) wallTime = wallTime.AddYears(1);
                else if (wallTime > localNow.AddMonths(6)) wallTime = wallTime.AddYears(-1);
                return InClaudeZone(wallTime, zone);
            }

            // A weekday-less time cannot identify a weekly reset.
            var sessionHorizon = now.AddHours(5).AddMinutes(1);
            if (!weekly && DateTime.TryParseExact(timestamp, ClaudeResetTimeOnlyFormats, CultureInfo.InvariantCulture, styles, out wallTime))
            {
                var localCandidate = localNow.Date.Add(wallTime.TimeOfDay);
                var candidate = InClaudeZone(localCandidate, zone);
                if (candidate.HasValue && candidate.Value < now.AddMinutes(-1))
                    candidate = InClaudeZone(localCandidate.AddDays(1), zone);
                if (candidate.HasValue && candidate.Value <= sessionHorizon)
                    return candidate;
            }
            return null;
        }

        private static TimeZoneInfo FindClaudeZone(string id)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { return null; }
            catch (InvalidTimeZoneException) { return null; }
        }

        private static DateTimeOffset? InClaudeZone(DateTime value, TimeZoneInfo zone)
        {
            if (zone.IsInvalidTime(value) || zone.IsAmbiguousTime(value))
                return null;
            return new DateTimeOffset(value, zone.GetUtcOffset(value));
        }

        internal static void FillClaudeMissingResets(List<QuotaPool> live, QuotaReading cached, DateTimeOffset now)
        {
            if (cached == null || cached.Pools == null || cached.Updated < now.AddMinutes(-15) || cached.Updated > now)
                return;
            foreach (var pool in live)
            {
                var cachePool = cached.Pools.FirstOrDefault(candidate =>
                    string.Equals(candidate.Label, pool.Label, StringComparison.OrdinalIgnoreCase));
                if (cachePool == null)
                    continue;
                foreach (var window in pool.Windows.Where(item => !item.Reset.HasValue))
                {
                    var matching = cachePool.Windows.FirstOrDefault(item =>
                        item.Label == window.Label && item.Remaining == window.Remaining &&
                        item.Reset.HasValue && item.Reset.Value > now);
                    if (matching != null)
                    {
                        window.Reset = matching.Reset;
                        window.ResetDescription = "From recent Claude cache";
                    }
                }
            }
        }

        private static QuotaReading ReadClaudeCache(JavaScriptSerializer json, string problem)
        {
            const int maxCacheBytes = 16 * 1024 * 1024;
            var files = string.IsNullOrWhiteSpace(ClaudeConfigDirectory)
                ? new[] { Path.Combine(Profile, ".claude.json"), Path.Combine(ClaudeHome, ".claude.json") }
                : new[] { Path.Combine(ClaudeHome, ".claude.json") };
            foreach (var file in files)
            {
                try
                {
                    if (!File.Exists(file))
                        continue;
                    var config = json.DeserializeObject(ReadBoundedFile(file, maxCacheBytes, false));
                    var account = Text(Get(Get(config, "oauthAccount"), "accountUuid"));
                    var cache = Get(config, "cachedUsageUtilization");
                    var fetched = Number(Get(cache, "fetchedAtMs"));
                    if (account != null && account == Text(Get(cache, "accountUuid")) &&
                        fetched > 0 && fetched <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                    {
                        var pools = ParseClaude(Get(cache, "utilization"));
                        if (pools.Count > 0)
                            return new QuotaReading { Pools = pools, Updated = UnixEpoch.AddMilliseconds(fetched.Value), Problem = problem };
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return new QuotaReading { Problem = problem };
        }

        internal static List<QuotaPool> ParseClaude(object result)
        {
            QuotaWindow session = null;
            QuotaWindow weekly = null;
            var scoped = new Dictionary<string, QuotaWindow>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Items(Get(result, "limits")))
            {
                var kind = Text(Get(entry, "kind"));
                if (kind == "session")
                    session = ClaudeWindow("5h", entry, "percent");
                else if (kind == "weekly_all")
                    weekly = ClaudeWindow("Weekly", entry, "percent");
                else if (kind == "weekly_scoped")
                {
                    var model = Text(Get(Get(Get(entry, "scope"), "model"), "display_name"));
                    var window = ClaudeWindow("Weekly", entry, "percent");
                    if (model != null && window != null)
                        scoped[model] = window;
                }
            }
            session = session ?? ClaudeWindow("5h", Get(result, "five_hour"), "utilization");
            weekly = weekly ?? ClaudeWindow("Weekly", Get(result, "seven_day"), "utilization");
            foreach (var name in new[] { "Sonnet", "Opus", "Fable", "Cowork" })
            {
                var window = ClaudeWindow("Weekly", Get(result, "seven_day_" + name.ToLowerInvariant()), "utilization");
                if (window != null && !scoped.ContainsKey(name))
                    scoped.Add(name, window);
            }

            var pools = new List<QuotaPool>();
            var basePool = new QuotaPool();
            if (session != null) basePool.Windows.Add(session);
            if (weekly != null) basePool.Windows.Add(weekly);
            if (basePool.Windows.Count > 0) pools.Add(basePool);
            foreach (var model in scoped)
            {
                var pool = new QuotaPool { Label = model.Key };
                pool.Windows.Add(model.Value);
                pools.Add(pool);
            }
            return pools;
        }

        private static QuotaWindow ClaudeWindow(string label, object data, string usageKey)
        {
            var used = Number(Get(data, usageKey));
            if (!used.HasValue)
                return null;
            var raw = Get(data, "resets_at");
            var text = Text(raw);
            DateTimeOffset parsed;
            long seconds;
            DateTimeOffset? reset = null;
            if (text != null && ClaudeIsoReset.IsMatch(text) &&
                DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                reset = parsed;
            else if (raw != null && !(raw is string) && !(raw is bool) &&
                long.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.None,
                    CultureInfo.InvariantCulture, out seconds) && seconds >= 946684800 && seconds <= 4102444800)
                reset = UnixEpoch.AddSeconds(seconds);
            return new QuotaWindow
            {
                Label = label,
                Remaining = Percent(100 - used.Value),
                Reset = reset,
                ResetDescription = reset.HasValue ? null : ClaudeResetUnavailable
            };
        }
    }
}
