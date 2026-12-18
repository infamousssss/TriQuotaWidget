using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace TriQuotaWidget
{
    public partial class QuotaCollector : IDisposable
    {
        private static readonly object MsixLock = new object();
        private static bool _msixChecked = false;
        private static string _msixCodexPath = null;

        static QuotaCollector()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch (Exception)
            {
                // Keep whatever TLS defaults the OS provides.
            }
        }


        public Task<AntigravityQuota> CollectAntigravityAsync(CancellationToken cancellation)
        {
            return Task.Run(() => CollectAntigravityInternal(cancellation), cancellation);
        }

        public Task<CodexQuota> CollectCodexAsync(bool force, bool onlyRunning, CancellationToken cancellation)
        {
            return Task.Run(() => CollectCodexInternal(force, onlyRunning, cancellation), cancellation);
        }

        public Task<DeepSeekQuota> CollectDeepSeekAsync(bool force, bool onlyRunning, CancellationToken cancellation)
        {
            return Task.Run(() => CollectDeepSeekInternal(force, onlyRunning, cancellation), cancellation);
        }

        public async Task<TriQuotaSnapshot> CollectAsync(
            AppSettings settings, bool forceCodex, bool forceDeepSeek,
            CancellationToken antigravityCancellation = default(CancellationToken),
            CancellationToken codexCancellation = default(CancellationToken),
            CancellationToken deepSeekCancellation = default(CancellationToken),
            CancellationToken commandCodeCancellation = default(CancellationToken))
        {
            Task<AntigravityQuota> antigravity = settings.AntigravityEnabled
                ? CollectAntigravityAsync(antigravityCancellation) : Task.FromResult<AntigravityQuota>(null);
            Task<CodexQuota> codex = settings.CodexEnabled
                ? CollectCodexAsync(forceCodex, settings.QueryOnlyWhenRunning, codexCancellation) : Task.FromResult<CodexQuota>(null);
            Task<DeepSeekQuota> deepSeek = settings.DeepSeekEnabled
                ? CollectDeepSeekAsync(forceDeepSeek, settings.QueryOnlyWhenRunning, deepSeekCancellation) : Task.FromResult<DeepSeekQuota>(null);
            Task<CommandCodeQuota> commandCode = settings.CommandCodeEnabled
                ? CollectCommandCodeAsync(commandCodeCancellation) : Task.FromResult<CommandCodeQuota>(null);
            try
            {
                await Task.WhenAll(antigravity, codex, deepSeek, commandCode).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Preserve results from providers that completed.
            }
            return new TriQuotaSnapshot
            {
                FetchedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Antigravity = antigravity.Status == TaskStatus.RanToCompletion ? antigravity.Result : null,
                Codex = codex.Status == TaskStatus.RanToCompletion ? codex.Result : null,
                DeepSeek = deepSeek.Status == TaskStatus.RanToCompletion ? deepSeek.Result : null,
                CommandCode = commandCode.Status == TaskStatus.RanToCompletion ? commandCode.Result : null
            };
        }

        // ---------------------------------------------------------------------
        // Process detection
        // ---------------------------------------------------------------------

        private bool IsCodexRunning()
        {
            return IsAnyProcessRunning("ChatGPT", false)
                || IsAnyProcessRunning("codex", false, GetCodexAppServerProcessIds());
        }

        public static bool IsDeepSeekRunning()
        {
            if (IsAnyProcessRunning("DeepSeek Harness", false))
            {
                return true;
            }
            return IsAnyProcessRunning("dsh", false);
        }

        public static bool IsAntigravityWindowOpen()
        {
            return IsAnyProcessRunning("Antigravity", true);
        }

        private static bool IsAnyProcessRunning(string processName, bool requireMainWindow, ICollection<int> excludedProcessIds = null)
        {
            Process[] processes = null;
            try
            {
                processes = Process.GetProcessesByName(processName);
            }
            catch (Exception)
            {
                return false;
            }
            bool found = false;
            if (processes == null)
            {
                return false;
            }
            for (int i = 0; i < processes.Length; i++)
            {
                Process process = processes[i];
                try
                {
                    if (!found && (excludedProcessIds == null || !excludedProcessIds.Contains(process.Id)))
                    {
                        string name = NormalizeProcessName(process.ProcessName);
                        if (string.Equals(name, processName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!requireMainWindow || process.MainWindowHandle != IntPtr.Zero)
                            {
                                found = true;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // Access denied or process already exited.
                }
                finally
                {
                    if (process != null)
                    {
                        try { process.Dispose(); } catch (Exception) { }
                    }
                }
            }
            return found;
        }

        private static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "";
            }
            string value = name.Trim();
            if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(0, value.Length - 4);
            }
            return value;
        }

        // ---------------------------------------------------------------------
        // Provider collection
        // ---------------------------------------------------------------------

        private DateTime _nextAgyFallbackUtc;
        private int _agyFallbackFailures;

        private AntigravityQuota CollectAntigravityInternal(CancellationToken cancellation)
        {
            AntigravityQuota hub = QueryAntigravityHub(cancellation);
            if (hub.Ok)
            {
                _agyFallbackFailures = 0;
                _nextAgyFallbackUtc = DateTime.MinValue;
                return hub;
            }
            // Avoid invoking the CLI while the desktop owns the language server.
            if (cancellation.IsCancellationRequested || DateTime.UtcNow < _nextAgyFallbackUtc
                || IsAnyProcessRunning("Antigravity", false))
            {
                return hub;
            }

            try
            {
                string cli = FindAntigravityCli();
                if (cli != null)
                {
                    ProcessResult result = RunProcess(PrepareCliInvocation(cli, "usage --json"), 8000, cancellation);
                    if (result.ExitCode == 0 && !result.TimedOut)
                    {
                        AntigravityQuota quota = ParseAntigravityUsageJson(result.StdOut);
                        if (quota.Ok)
                        {
                            _agyFallbackFailures = 0;
                            _nextAgyFallbackUtc = DateTime.MinValue;
                            return quota;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // The direct request already supplies a safe diagnostic.
            }
            _nextAgyFallbackUtc = DateTime.UtcNow.AddMinutes(1 << _agyFallbackFailures);
            _agyFallbackFailures = Math.Min(4, _agyFallbackFailures + 1);
            return hub;
        }

        private CodexQuota CollectCodexInternal(bool force, bool queryOnlyWhenRunning, CancellationToken cancellation)
        {
            bool running = IsCodexRunning();
            try
            {
                if (!force && queryOnlyWhenRunning && !running)
                {
                    CodexQuota notRunning = new CodexQuota();
                    notRunning.Ok = false;
                    notRunning.State = "not_running";
                    notRunning.Source = "none";
                    notRunning.ProcessRunning = false;
                    notRunning.Error = null;
                    notRunning.ErrorCode = null;
                    return notRunning;
                }

                cancellation.ThrowIfCancellationRequested();
                string liveError = null;
                string liveErrorCode = null;
                string response = ReadCodexRateLimits(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (response != null)
                {
                    CodexQuota liveQuota = ParseCodexLiveResponse(response, running);
                    if (liveQuota.Ok)
                    {
                        return liveQuota;
                    }
                    liveError = liveQuota.Error;
                    liveErrorCode = liveQuota.ErrorCode;
                }
                else
                {
                    liveError = "Codex app-server unavailable";
                    liveErrorCode = "live_failed";
                }

                CodexQuota cached = LoadLatestCodexSession(running);
                if (cached != null && cached.Ok)
                {
                    cached.ProcessRunning = running;
                    cached.Source = "session_cache";
                    cached.Error = null;
                    cached.ErrorCode = null;
                    return cached;
                }

                string finalError = liveError;
                if (string.IsNullOrEmpty(finalError))
                {
                    finalError = "No Codex quota data available";
                }
                if (cached != null && !string.IsNullOrEmpty(cached.Error))
                {
                    finalError = finalError + "; session cache: " + cached.Error;
                }
                CodexQuota errorQuota = new CodexQuota();
                errorQuota.Ok = false;
                errorQuota.State = "error";
                errorQuota.Source = "none";
                errorQuota.ProcessRunning = running;
                errorQuota.Error = Shorten(finalError, 900);
                errorQuota.ErrorCode = liveErrorCode != null ? liveErrorCode : "no_data";
                return errorQuota;
            }
            catch (Exception)
            {
                return MakeCodexError("Codex query or response could not be processed", "exception", running, "none");
            }
        }

        private static DeepSeekQuota CollectDeepSeekInternal(bool force, bool queryOnlyWhenRunning, CancellationToken cancellation)
        {
            bool running = IsDeepSeekRunning();
            try
            {
                if (!force && queryOnlyWhenRunning && !running)
                {
                    DeepSeekQuota notRunning = new DeepSeekQuota();
                    notRunning.Ok = false;
                    notRunning.State = "not_running";
                    notRunning.Source = "none";
                    notRunning.ProcessRunning = false;
                    notRunning.Error = null;
                    notRunning.ErrorCode = null;
                    return notRunning;
                }

                cancellation.ThrowIfCancellationRequested();
                DeepSeekQuota account = QueryDeepSeekAccount(cancellation);
                account.ProcessRunning = running;
                if (account.Ok)
                {
                    return account;
                }

                cancellation.ThrowIfCancellationRequested();
                string dshError = account.Error;
                string dshErrorCode = account.ErrorCode;
                string dsh = FindDeepSeekCli();
                if (dsh != null)
                {
                    string patchPath = SettingsStore.EnsureProbesReady();
                    if (!string.IsNullOrEmpty(patchPath) && File.Exists(patchPath))
                    {
                        PreparedInvocation invocation = PrepareCliInvocation(dsh, "headless --patch \"" + patchPath + "\" ping");
                        ProcessResult result = RunProcess(invocation, 15000, cancellation);
                        if (result.TimedOut)
                        {
                            dshError = "DeepSeek probe timed out";
                            dshErrorCode = "timeout";
                        }
                        else
                        {
                            DeepSeekQuota probeQuota = ParseDshBalanceOutput(result.StdOut);
                            if (probeQuota.Ok)
                            {
                                probeQuota.ProcessRunning = running;
                                return probeQuota;
                            }
                            dshError = probeQuota.Error;
                            dshErrorCode = probeQuota.ErrorCode;
                        }
                    }
                }

                cancellation.ThrowIfCancellationRequested();
                string apiKey = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
                if (!string.IsNullOrEmpty(apiKey) && apiKey.Trim().Length > 0)
                {
                    DeepSeekQuota apiQuota = QueryDeepSeekApi(apiKey.Trim(), cancellation);
                    apiQuota.ProcessRunning = running;
                    if (apiQuota.Ok)
                    {
                        return apiQuota;
                    }
                    DeepSeekQuota combinedError = new DeepSeekQuota();
                    combinedError.Ok = false;
                    combinedError.State = "error";
                    combinedError.Source = "none";
                    combinedError.ProcessRunning = running;
                    combinedError.Error = Shorten("dsh: " + (dshError != null ? dshError : "failed") + "; api_key: " + (apiQuota.Error != null ? apiQuota.Error : "failed"), 900);
                    combinedError.ErrorCode = apiQuota.ErrorCode != null ? apiQuota.ErrorCode : (dshErrorCode != null ? dshErrorCode : "error");
                    return combinedError;
                }

                DeepSeekQuota errorQuota = new DeepSeekQuota();
                errorQuota.Ok = false;
                errorQuota.State = "error";
                errorQuota.Source = "none";
                errorQuota.ProcessRunning = running;
                errorQuota.Error = Shorten(string.IsNullOrEmpty(dshError) ? "DeepSeek query failed" : dshError, 900);
                errorQuota.ErrorCode = string.IsNullOrEmpty(dshErrorCode) ? "error" : dshErrorCode;
                return errorQuota;
            }
            catch (Exception)
            {
                return MakeDeepSeekError("DeepSeek query or response could not be processed", "exception", running, "none");
            }
        }

        private static DeepSeekQuota QueryDeepSeekApi(string apiKey, CancellationToken cancellation)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (HttpClient client = CreateProviderHttpClient(8000))
                {
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                    using (HttpResponseMessage response = client.GetAsync("https://api.deepseek.com/user/balance", cancellation).GetAwaiter().GetResult())
                    {
                        string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        if (!response.IsSuccessStatusCode)
                        {
                            return MakeDeepSeekError("DeepSeek API HTTP " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), "api_http_error", false, "none");
                        }
                        return ParseDeepSeekApiBalanceJson(body);
                    }
                }
            }
            catch (Exception)
            {
                return MakeDeepSeekError("DeepSeek query or response could not be processed", "api_request_failed", false, "none");
            }
        }

        // ---------------------------------------------------------------------
        // Antigravity parsing
        // ---------------------------------------------------------------------

        public static AntigravityQuota ParseAntigravityUsageJson(string stdout)
        {
            return ParseAntigravityUsageJson(stdout, DateTime.UtcNow);
        }

        public static AntigravityQuota ParseAntigravityUsageJson(string stdout, DateTime utcNow)
        {
            return ParseAntigravityQuotaJson(stdout, utcNow, false);
        }

        internal static AntigravityQuota ParseAntigravityHubJson(string json, DateTime utcNow)
        {
            return ParseAntigravityQuotaJson(json, utcNow, true);
        }

        private static AntigravityQuota ParseAntigravityQuotaJson(string stdout, DateTime utcNow, bool hubResponse)
        {
            if (string.IsNullOrEmpty(stdout))
            {
                AntigravityQuota empty = new AntigravityQuota();
                empty.Ok = false;
                empty.State = "error";
                empty.Source = "none";
                empty.Error = "Empty Antigravity usage output";
                empty.ErrorCode = "parse_failed";
                return empty;
            }
            try
            {
                Dictionary<string, object> root;
                if (!TryParseJsonFromOutput(stdout, out root))
                {
                    AntigravityQuota parseError = new AntigravityQuota();
                    parseError.Ok = false;
                    parseError.State = "error";
                    parseError.Source = "none";
                    parseError.Error = "Invalid Antigravity JSON output";
                    parseError.ErrorCode = "parse_failed";
                    return parseError;
                }

                Dictionary<string, object> command = GetChildDict(root, new string[] { "command" });
                Dictionary<string, object> data = null;
                if (command != null)
                {
                    data = GetChildDict(command, new string[] { "data" });
                }
                if (data == null)
                {
                    data = GetChildDict(root, new string[] { "data" });
                }
                object[] groups = null;
                if (data != null)
                {
                    groups = GetChildArray(data, new string[] { "groups" });
                }
                if (groups == null)
                {
                    groups = GetChildArray(root, new string[] { "groups" });
                }
                if (hubResponse)
                {
                    groups = GetChildArray(GetChildDict(root, new string[] { "response" }), new string[] { "groups" });
                }
                if (groups == null)
                {
                    AntigravityQuota noGroups = new AntigravityQuota();
                    noGroups.Ok = false;
                    noGroups.State = "error";
                    noGroups.Source = "none";
                    noGroups.Error = "Antigravity response has no quota groups";
                    noGroups.ErrorCode = "parse_failed";
                    return noGroups;
                }

                QuotaGroup geminiGroup = null;
                QuotaGroup thirdPartyGroup = null;
                for (int i = 0; i < groups.Length; i++)
                {
                    Dictionary<string, object> groupDict = groups[i] as Dictionary<string, object>;
                    if (groupDict == null)
                    {
                        continue;
                    }
                    string groupName = GetStringValue(groupDict, new string[] { "displayName", "name" });
                    object[] buckets = GetChildArray(groupDict, new string[] { "buckets" });
                    bool isGemini = ContainsIgnoreCase(groupName, "gemini");
                    bool isThirdParty = ContainsIgnoreCase(groupName, "claude")
                        || ContainsIgnoreCase(groupName, "gpt")
                        || ContainsIgnoreCase(groupName, "3p")
                        || ContainsIgnoreCase(groupName, "third");
                    if (!isGemini && !isThirdParty && buckets != null)
                    {
                        for (int j = 0; j < buckets.Length; j++)
                        {
                            Dictionary<string, object> bd = buckets[j] as Dictionary<string, object>;
                            if (bd == null)
                            {
                                continue;
                            }
                            string bid = GetStringValue(bd, new string[] { "id" });
                            string bwin = GetStringValue(bd, new string[] { "window" });
                            if (ContainsIgnoreCase(bid, "gemini") || ContainsIgnoreCase(bwin, "gemini"))
                            {
                                isGemini = true;
                            }
                            if (ContainsIgnoreCase(bid, "3p") || ContainsIgnoreCase(bid, "claude") || ContainsIgnoreCase(bid, "gpt"))
                            {
                                isThirdParty = true;
                            }
                        }
                    }
                    if (!isGemini && !isThirdParty)
                    {
                        continue;
                    }

                    QuotaGroup group = new QuotaGroup();
                    if (!string.IsNullOrEmpty(groupName))
                    {
                        group.GroupName = groupName;
                    }
                    else
                    {
                        group.GroupName = isGemini ? "Gemini" : "Third-Party";
                    }

                    if (buckets != null)
                    {
                        for (int j = 0; j < buckets.Length; j++)
                        {
                            Dictionary<string, object> bucketDict = buckets[j] as Dictionary<string, object>;
                            if (bucketDict == null)
                            {
                                continue;
                            }
                            string window = GetStringValue(bucketDict, new string[] { "window" });
                            string bucketId = GetStringValue(bucketDict, new string[] { "id" });
                            string bucketName = GetStringValue(bucketDict, new string[] { "displayName", "name" });
                            bool isWeekly = IsWeeklyWindow(window, bucketId, bucketName);
                            bool isFiveHour = IsFiveHourWindow(window, bucketId, bucketName);
                            double fraction = 0;
                            double parsedFraction;
                            if (TryGetDoubleValue(bucketDict, new string[] { "remaining_fraction", "remainingFraction" }, out parsedFraction))
                            {
                                fraction = parsedFraction;
                            }
                            string resetTime = GetStringValue(bucketDict, new string[] { "reset_time", "resetTime" });
                            QuotaBucket bucket = MakeBucket(fraction * 100.0, resetTime, utcNow);
                            if (isWeekly)
                            {
                                group.Weekly = bucket;
                            }
                            else if (isFiveHour)
                            {
                                group.FiveHour = bucket;
                            }
                            else
                            {
                                group.FiveHour = bucket;
                            }
                        }
                    }

                    if (group.FiveHour == null && group.Weekly == null)
                    {
                        continue;
                    }
                    if (isGemini)
                    {
                        geminiGroup = group;
                    }
                    if (isThirdParty)
                    {
                        thirdPartyGroup = group;
                    }
                }

                if (geminiGroup == null && thirdPartyGroup == null)
                {
                    AntigravityQuota unknown = new AntigravityQuota();
                    unknown.Ok = false;
                    unknown.State = "error";
                    unknown.Source = "none";
                    unknown.Error = "No Gemini or third-party quota group found";
                    unknown.ErrorCode = "parse_failed";
                    return unknown;
                }

                AntigravityQuota quota = new AntigravityQuota();
                quota.Ok = true;
                quota.State = "ready";
                quota.Source = hubResponse ? "agy_hub" : "agy_cli";
                quota.Error = null;
                quota.ErrorCode = null;
                quota.Gemini = geminiGroup;
                quota.ThirdParty = thirdPartyGroup;
                return quota;
            }
            catch (Exception)
            {
                return MakeAntigravityError("Antigravity query or response could not be processed", "parse_failed", "none");
            }
        }

        // ---------------------------------------------------------------------
        // Codex parsing
        // ---------------------------------------------------------------------

        public static CodexQuota ParseCodexLiveResponse(string responseJson, bool processRunning)
        {
            return ParseCodexLiveResponse(responseJson, processRunning, DateTime.UtcNow);
        }

        public static CodexQuota ParseCodexLiveResponse(string responseJson, bool processRunning, DateTime utcNow)
        {
            if (string.IsNullOrEmpty(responseJson))
            {
                return MakeCodexError("Empty Codex live response", "parse_failed", processRunning, "none");
            }
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(responseJson) as Dictionary<string, object>;
                if (root == null)
                {
                    return MakeCodexError("Invalid Codex live response", "parse_failed", processRunning, "none");
                }
                object rawError;
                if (TryGetFirst(root, out rawError, new string[] { "error" }) && rawError != null)
                {
                    return MakeCodexError("Codex app-server rejected the rate limits request", "rpc_error", processRunning, "none");
                }
                object rawResult;
                if (!TryGetFirst(root, out rawResult, new string[] { "result" }))
                {
                    rawResult = root;
                }
                Dictionary<string, object> resultDict = rawResult as Dictionary<string, object>;
                if (resultDict == null)
                {
                    return MakeCodexError("Codex live response has no result object", "parse_failed", processRunning, "none");
                }
                Dictionary<string, object> rateLimits = FindRateLimitsObject(resultDict, 3);
                if (rateLimits == null)
                {
                    return MakeCodexError("Codex live response has no rate limits", "parse_failed", processRunning, "none");
                }
                return BuildCodexQuotaFromRateLimits(rateLimits, processRunning, "live", null, utcNow, resultDict);
            }
            catch (Exception)
            {
                return MakeCodexError("Codex query or response could not be processed", "parse_failed", processRunning, "none");
            }
        }

        public static CodexQuota ParseCodexSessionJsonlLine(string line, bool processRunning)
        {
            return ParseCodexSessionJsonlLine(line, processRunning, DateTime.UtcNow);
        }

        public static CodexQuota ParseCodexSessionJsonlLine(string line, bool processRunning, DateTime utcNow)
        {
            if (string.IsNullOrEmpty(line))
            {
                return MakeCodexError("Empty Codex session line", "parse_failed", processRunning, "none");
            }
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(line) as Dictionary<string, object>;
                if (root == null)
                {
                    return MakeCodexError("Invalid Codex session JSONL line", "parse_failed", processRunning, "none");
                }
                Dictionary<string, object> rateLimits = FindRateLimitsObject(root, 4);
                if (rateLimits == null)
                {
                    return MakeCodexError("Codex session record has no rate_limits", "parse_failed", processRunning, "none");
                }
                string timestamp = GetStringValue(root, new string[] { "timestamp" });
                return BuildCodexQuotaFromRateLimits(rateLimits, processRunning, "session_cache", timestamp, utcNow, root);
            }
            catch (Exception)
            {
                return MakeCodexError("Codex query or response could not be processed", "parse_failed", processRunning, "none");
            }
        }

        private static CodexQuota BuildCodexQuotaFromRateLimits(
            Dictionary<string, object> rateLimits,
            bool processRunning,
            string source,
            string sessionTimestamp,
            DateTime utcNow,
            Dictionary<string, object> context)
        {
            CodexQuota quota = new CodexQuota();
            quota.ProcessRunning = processRunning;
            quota.Source = source;
            quota.SessionTimestamp = sessionTimestamp;
            string planType = GetStringValue(rateLimits, new string[] { "plan_type", "planType" });
            if (string.IsNullOrEmpty(planType) && context != null)
            {
                planType = GetStringValue(context, new string[] { "plan_type", "planType" });
            }
            quota.PlanType = planType;
            int resetCredits;
            if (TryGetIntValue(rateLimits, new string[] { "reset_credits_available", "resetCreditsAvailable", "rate_limit_reset_credits" }, out resetCredits))
            {
                quota.ResetCreditsAvailable = resetCredits;
            }

            Dictionary<string, object> primary = GetChildDict(rateLimits, new string[] { "primary" });
            Dictionary<string, object> secondary = GetChildDict(rateLimits, new string[] { "secondary" });
            QuotaBucket primaryBucket = BuildCodexBucket(primary, utcNow);
            QuotaBucket secondaryBucket = BuildCodexBucket(secondary, utcNow);
            long primaryMinutes = GetWindowMinutes(primary);
            long secondaryMinutes = GetWindowMinutes(secondary);

            bool primaryAssigned = false;
            bool secondaryAssigned = false;

            if (primaryBucket != null && primaryMinutes > 0)
            {
                if (primaryMinutes >= 1440)
                {
                    if (quota.Weekly == null)
                    {
                        quota.Weekly = primaryBucket;
                        primaryAssigned = true;
                    }
                }
                else
                {
                    if (quota.FiveHour == null)
                    {
                        quota.FiveHour = primaryBucket;
                        primaryAssigned = true;
                    }
                }
            }
            if (secondaryBucket != null && secondaryMinutes > 0)
            {
                if (secondaryMinutes >= 1440)
                {
                    if (quota.Weekly == null)
                    {
                        quota.Weekly = secondaryBucket;
                        secondaryAssigned = true;
                    }
                }
                else
                {
                    if (quota.FiveHour == null)
                    {
                        quota.FiveHour = secondaryBucket;
                        secondaryAssigned = true;
                    }
                }
            }
            if (primaryBucket != null && !primaryAssigned)
            {
                if (quota.FiveHour == null)
                {
                    quota.FiveHour = primaryBucket;
                    primaryAssigned = true;
                }
                else if (quota.Weekly == null)
                {
                    quota.Weekly = primaryBucket;
                    primaryAssigned = true;
                }
            }
            if (secondaryBucket != null && !secondaryAssigned)
            {
                if (quota.FiveHour == null)
                {
                    quota.FiveHour = secondaryBucket;
                    secondaryAssigned = true;
                }
                else if (quota.Weekly == null)
                {
                    quota.Weekly = secondaryBucket;
                    secondaryAssigned = true;
                }
            }

            if (quota.FiveHour == null && quota.Weekly == null)
            {
                return MakeCodexError("Codex rate limits have no usable windows", "parse_failed", processRunning, source);
            }
            quota.Ok = true;
            quota.State = "ready";
            quota.Error = null;
            quota.ErrorCode = null;
            return quota;
        }

        private static QuotaBucket BuildCodexBucket(Dictionary<string, object> source, DateTime utcNow)
        {
            if (source == null)
            {
                return null;
            }
            double usedPercent;
            bool hasUsed = TryGetDoubleValue(source, new string[] { "used_percent", "usedPercent" }, out usedPercent);
            if (!hasUsed)
            {
                return null;
            }
            string resetIso = null;
            long resetsAt;
            if (TryGetLongValue(source, new string[] { "resets_at", "resetsAt", "reset_at", "resetAt" }, out resetsAt) && resetsAt > 0)
            {
                try
                {
                    DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    DateTime resetTime = epoch.AddSeconds((double)resetsAt);
                    resetIso = resetTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                }
                catch (Exception)
                {
                    resetIso = null;
                }
            }
            return MakeBucket(100.0 - usedPercent, resetIso, utcNow);
        }

        private static long GetWindowMinutes(Dictionary<string, object> window)
        {
            if (window == null)
            {
                return 0;
            }
            long minutes;
            if (TryGetLongValue(window, new string[] { "window_minutes", "windowMinutes", "window_duration_mins", "windowDurationMins" }, out minutes))
            {
                return minutes;
            }
            double doubleMinutes;
            if (TryGetDoubleValue(window, new string[] { "window_minutes", "windowMinutes", "window_duration_mins", "windowDurationMins" }, out doubleMinutes))
            {
                return (long)Math.Round(doubleMinutes);
            }
            return 0;
        }

        private static Dictionary<string, object> FindRateLimitsObject(Dictionary<string, object> container, int depth)
        {
            if (container == null || depth < 0)
            {
                return null;
            }
            if (container.ContainsKey("primary") || container.ContainsKey("secondary"))
            {
                return container;
            }
            object rawRateLimits;
            if (TryGetFirst(container, out rawRateLimits, new string[] { "rateLimits", "rate_limits" }))
            {
                Dictionary<string, object> rateLimitsDict = rawRateLimits as Dictionary<string, object>;
                if (rateLimitsDict != null)
                {
                    if (rateLimitsDict.ContainsKey("primary") || rateLimitsDict.ContainsKey("secondary"))
                    {
                        return rateLimitsDict;
                    }
                    Dictionary<string, object> deeper = FindRateLimitsObject(rateLimitsDict, depth - 1);
                    if (deeper != null)
                    {
                        return deeper;
                    }
                }
            }
            if (depth > 0)
            {
                foreach (KeyValuePair<string, object> pair in container)
                {
                    Dictionary<string, object> child = pair.Value as Dictionary<string, object>;
                    if (child != null && child != container)
                    {
                        Dictionary<string, object> found = FindRateLimitsObject(child, depth - 1);
                        if (found != null)
                        {
                            return found;
                        }
                    }
                }
            }
            return null;
        }

        // ---------------------------------------------------------------------
        // DeepSeek parsing
        // ---------------------------------------------------------------------

        public static DeepSeekQuota ParseDshBalanceOutput(string stdout)
        {
            if (string.IsNullOrEmpty(stdout))
            {
                return MakeDeepSeekError("Empty DeepSeek probe output", "parse_failed", false, "none");
            }
            string marker = "__DSH_BALANCE_JSON__";
            int markerIndex = stdout.LastIndexOf(marker, StringComparison.Ordinal);
            if (markerIndex < 0)
            {
                return MakeDeepSeekError("DeepSeek probe output marker not found", "parse_failed", false, "none");
            }
            string payload = stdout.Substring(markerIndex + marker.Length).Trim();
            int newlineIndex = payload.IndexOf('\n');
            if (newlineIndex >= 0)
            {
                payload = payload.Substring(0, newlineIndex).Trim();
            }
            payload = payload.TrimEnd('\r');
            int lastBrace = payload.LastIndexOf('}');
            if (lastBrace >= 0 && lastBrace < payload.Length - 1)
            {
                payload = payload.Substring(0, lastBrace + 1);
            }
            return ParseDshBalancePayload(payload);
        }

        public static DeepSeekQuota ParseDshBalancePayload(string payloadJson)
        {
            if (string.IsNullOrEmpty(payloadJson) || payloadJson.Trim() == "null")
            {
                return MakeDeepSeekError("DeepSeek account is not authenticated", "not_authenticated", false, "none");
            }
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                object parsed = serializer.DeserializeObject(payloadJson);
                Dictionary<string, object> root = parsed as Dictionary<string, object>;
                if (root == null)
                {
                    return MakeDeepSeekError("DeepSeek account is not authenticated", "not_authenticated", false, "none");
                }
                string status = GetStringValue(root, new string[] { "status" });
                if (status == null || !string.Equals(status, "ready", StringComparison.OrdinalIgnoreCase))
                {
                    return MakeDeepSeekError("DeepSeek account is not authenticated", "not_authenticated", false, "none");
                }

                Dictionary<string, object> wallets = GetChildDict(root, new string[] { "value" }) ?? root;
                List<WalletItem> normal = ParseWalletItems(wallets, new string[] { "normal_wallets", "normalWallets", "wallets", "value" });
                List<WalletItem> bonus = ParseWalletItems(wallets, new string[] { "bonus_wallets", "bonusWallets", "bonus" }, true);
                if (normal != null && bonus != null)
                {
                    return BuildDeepSeekWalletQuota(normal, bonus);
                }
            }
            catch (Exception)
            {
                // Never include captured probe output in diagnostics.
            }
            return MakeDeepSeekError("Invalid DeepSeek probe response", "parse_failed", false, "none");
        }

        private static DeepSeekQuota BuildDeepSeekWalletQuota(List<WalletItem> normalWallets, List<WalletItem> bonusWallets)
        {
            List<string> currencies = new List<string>();
            Dictionary<string, double> combined = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            AddWalletWeights(normalWallets, currencies, combined);
            AddWalletWeights(bonusWallets, currencies, combined);
            string primary = PickPrimaryCurrency(currencies, combined);
            double toppedUp = SumWallets(normalWallets, primary);
            double bonus = SumWallets(bonusWallets, primary);

            return new DeepSeekQuota
            {
                Ok = true,
                State = "ready",
                Source = "dsh_account",
                PrimaryCurrency = primary,
                NormalWallets = normalWallets,
                BonusWallets = bonusWallets,
                ToppedUpBalance = toppedUp,
                BonusBalance = bonus,
                TotalBalance = toppedUp + bonus
            };
        }

        public static DeepSeekQuota ParseDeepSeekApiBalanceJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return MakeDeepSeekError("Empty DeepSeek API balance response", "parse_failed", false, "none");
            }
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                {
                    return MakeDeepSeekError("Invalid DeepSeek API balance response", "parse_failed", false, "none");
                }
                object[] infos = GetChildArray(root, new string[] { "balance_infos", "balanceInfos" });
                if (infos == null || infos.Length == 0)
                {
                    DeepSeekQuota noInfo = new DeepSeekQuota();
                    noInfo.Ok = false;
                    noInfo.State = "error";
                    noInfo.Source = "none";
                    noInfo.Error = "No balance information returned";
                    noInfo.ErrorCode = "not_authenticated";
                    return noInfo;
                }

                List<WalletItem> normalWallets = new List<WalletItem>();
                List<WalletItem> bonusWallets = new List<WalletItem>();
                List<string> currencies = new List<string>();
                Dictionary<string, double> totals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < infos.Length; i++)
                {
                    Dictionary<string, object> info = infos[i] as Dictionary<string, object>;
                    if (info == null)
                    {
                        continue;
                    }
                    string currency = GetStringValue(info, new string[] { "currency" });
                    if (string.IsNullOrEmpty(currency))
                    {
                        continue;
                    }
                    currency = currency.Trim().ToUpperInvariant();
                    double total;
                    double granted;
                    double toppedUp;
                    bool hasTotal = TryGetDoubleValue(info, new string[] { "total_balance", "totalBalance" }, out total);
                    bool hasGranted = TryGetDoubleValue(info, new string[] { "granted_balance", "grantedBalance" }, out granted);
                    bool hasToppedUp = TryGetDoubleValue(info, new string[] { "topped_up_balance", "toppedUpBalance" }, out toppedUp);
                    if (!hasTotal)
                    {
                        total = (hasToppedUp ? toppedUp : 0) + (hasGranted ? granted : 0);
                    }
                    if (!hasToppedUp)
                    {
                        toppedUp = total - (hasGranted ? granted : 0);
                        if (toppedUp < 0)
                        {
                            toppedUp = 0;
                        }
                    }
                    if (!hasGranted)
                    {
                        granted = total - toppedUp;
                        if (granted < 0)
                        {
                            granted = 0;
                        }
                    }
                    total = NormalizeBalance(total);
                    granted = NormalizeBalance(granted);
                    toppedUp = NormalizeBalance(toppedUp);

                    normalWallets.Add(MakeWalletItem(currency, toppedUp));
                    bonusWallets.Add(MakeWalletItem(currency, granted));
                    if (!ContainsCurrency(currencies, currency))
                    {
                        currencies.Add(currency);
                    }
                    double existing;
                    if (totals.TryGetValue(currency, out existing))
                    {
                        totals[currency] = existing + total;
                    }
                    else
                    {
                        totals[currency] = total;
                    }
                }

                if (normalWallets.Count == 0)
                {
                    DeepSeekQuota emptyInfo = new DeepSeekQuota();
                    emptyInfo.Ok = false;
                    emptyInfo.State = "error";
                    emptyInfo.Source = "none";
                    emptyInfo.Error = "No usable balance entries returned";
                    emptyInfo.ErrorCode = "parse_failed";
                    return emptyInfo;
                }

                string primary = PickPrimaryCurrency(currencies, totals);
                DeepSeekQuota quota = new DeepSeekQuota();
                quota.Ok = true;
                quota.State = "ready";
                quota.Source = "api_key";
                quota.PrimaryCurrency = primary;
                quota.NormalWallets = normalWallets;
                quota.BonusWallets = bonusWallets;
                quota.ToppedUpBalance = SumWallets(normalWallets, primary);
                quota.BonusBalance = SumWallets(bonusWallets, primary);
                double primaryTotal;
                if (totals.TryGetValue(primary, out primaryTotal))
                {
                    quota.TotalBalance = primaryTotal;
                }
                else
                {
                    quota.TotalBalance = quota.ToppedUpBalance + quota.BonusBalance;
                }
                quota.Error = null;
                quota.ErrorCode = null;
                return quota;
            }
            catch (Exception)
            {
                return MakeDeepSeekError("DeepSeek query or response could not be processed", "parse_failed", false, "none");
            }
        }

        private static List<WalletItem> ParseWalletItems(Dictionary<string, object> root, string[] keys, bool optional = false)
        {
            List<WalletItem> items = new List<WalletItem>();
            object raw;
            if (!TryGetFirst(root, out raw, keys))
            {
                return optional ? items : null;
            }
            object[] rawItems = raw as object[];
            if (rawItems == null)
            {
                return null;
            }
            for (int i = 0; i < rawItems.Length; i++)
            {
                Dictionary<string, object> rawDict = rawItems[i] as Dictionary<string, object>;
                object rawCurrency;
                double balance;
                if (!TryGetFirst(rawDict, out rawCurrency, new string[] { "currency" })
                    || string.IsNullOrWhiteSpace(rawCurrency as string)
                    || !TryGetDoubleValue(rawDict, new string[] { "balance" }, out balance)
                    || double.IsNaN(balance) || double.IsInfinity(balance))
                {
                    return null;
                }
                items.Add(MakeWalletItem(((string)rawCurrency).Trim().ToUpperInvariant(), NormalizeBalance(balance)));
            }
            return items;
        }

        private static WalletItem MakeWalletItem(string currency, double balance)
        {
            WalletItem item = new WalletItem();
            item.Currency = currency;
            item.Balance = balance;
            return item;
        }

        private static double NormalizeBalance(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0.0;
            }
            if (Math.Abs(value) < 1e-9)
            {
                return 0.0;
            }
            return value;
        }

        private static void AddWalletWeights(List<WalletItem> wallets, List<string> currencies, Dictionary<string, double> weights)
        {
            if (wallets == null)
            {
                return;
            }
            for (int i = 0; i < wallets.Count; i++)
            {
                WalletItem wallet = wallets[i];
                if (wallet == null || string.IsNullOrEmpty(wallet.Currency))
                {
                    continue;
                }
                string currency = wallet.Currency.Trim().ToUpperInvariant();
                if (!ContainsCurrency(currencies, currency))
                {
                    currencies.Add(currency);
                }
                double existing;
                if (weights.TryGetValue(currency, out existing))
                {
                    weights[currency] = existing + wallet.Balance;
                }
                else
                {
                    weights[currency] = wallet.Balance;
                }
            }
        }

        private static bool ContainsCurrency(List<string> currencies, string currency)
        {
            for (int i = 0; i < currencies.Count; i++)
            {
                if (string.Equals(currencies[i], currency, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string PickPrimaryCurrency(List<string> currencies, Dictionary<string, double> weights)
        {
            string best = null;
            double bestValue = 0;
            for (int i = 0; i < currencies.Count; i++)
            {
                string currency = currencies[i];
                double value;
                if (!weights.TryGetValue(currency, out value))
                {
                    value = 0;
                }
                if (value > bestValue)
                {
                    bestValue = value;
                    best = currency;
                }
            }
            if (best != null && bestValue > 0)
            {
                return best;
            }
            for (int i = 0; i < currencies.Count; i++)
            {
                if (string.Equals(currencies[i], "CNY", StringComparison.OrdinalIgnoreCase))
                {
                    return "CNY";
                }
            }
            if (currencies.Count > 0)
            {
                return currencies[0];
            }
            return "CNY";
        }

        private static double SumWallets(List<WalletItem> wallets, string currency)
        {
            double sum = 0;
            if (wallets == null || string.IsNullOrEmpty(currency))
            {
                return sum;
            }
            for (int i = 0; i < wallets.Count; i++)
            {
                WalletItem wallet = wallets[i];
                if (wallet != null && string.Equals(wallet.Currency, currency, StringComparison.OrdinalIgnoreCase))
                {
                    sum += wallet.Balance;
                }
            }
            return NormalizeBalance(sum);
        }

        // ---------------------------------------------------------------------
        // Shared bucket / countdown helpers
        // ---------------------------------------------------------------------

        public static string FormatCountdownZh(long totalSeconds)
        {
            if (totalSeconds < 60)
            {
                return "即将刷新";
            }
            long days = totalSeconds / 86400;
            long hours = (totalSeconds % 86400) / 3600;
            long minutes = (totalSeconds % 3600) / 60;
            if (days > 0)
            {
                if (hours > 0)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0}天{1}小时", days, hours);
                }
                return string.Format(CultureInfo.InvariantCulture, "{0}天", days);
            }
            if (hours > 0)
            {
                if (minutes > 0)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0}小时{1}分钟", hours, minutes);
                }
                return string.Format(CultureInfo.InvariantCulture, "{0}小时", hours);
            }
            if (minutes > 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}分钟", minutes);
            }
            return "即将刷新";
        }

        public static string FormatCountdownEn(long totalSeconds)
        {
            if (totalSeconds < 60)
            {
                return "Refreshing";
            }
            long days = totalSeconds / 86400;
            long hours = (totalSeconds % 86400) / 3600;
            long minutes = (totalSeconds % 3600) / 60;
            if (days > 0)
            {
                if (hours > 0)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0}d {1}h", days, hours);
                }
                return string.Format(CultureInfo.InvariantCulture, "{0}d", days);
            }
            if (hours > 0)
            {
                if (minutes > 0)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0}h {1}m", hours, minutes);
                }
                return string.Format(CultureInfo.InvariantCulture, "{0}h", hours);
            }
            if (minutes > 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}m", minutes);
            }
            return "Refreshing";
        }

        public static QuotaBucket MakeBucket(double remainingPercent, string resetAtIso, DateTime utcNow)
        {
            QuotaBucket bucket = new QuotaBucket();
            double remaining = Clamp(remainingPercent, 0.0, 100.0);
            double used = Clamp(100.0 - remaining, 0.0, 100.0);
            bucket.RemainingPercent = RoundOneDecimal(remaining);
            bucket.UsedPercent = RoundOneDecimal(used);
            string normalizedReset = NormalizeResetTime(resetAtIso);
            bucket.ResetAt = normalizedReset;
            if (!string.IsNullOrEmpty(normalizedReset))
            {
                DateTime resetUtc;
                if (DateTime.TryParse(
                    normalizedReset,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out resetUtc))
                {
                    double seconds = (resetUtc.ToUniversalTime() - utcNow.ToUniversalTime()).TotalSeconds;
                    long resetSeconds;
                    if (seconds <= 0)
                    {
                        resetSeconds = 0;
                    }
                    else
                    {
                        resetSeconds = (long)Math.Floor(seconds);
                    }
                    bucket.ResetInSeconds = resetSeconds;
                    bucket.ResetInTextZh = FormatCountdownZh(resetSeconds);
                    bucket.ResetInTextEn = FormatCountdownEn(resetSeconds);
                }
            }
            return bucket;
        }

        public static string NormalizeResetTime(string isoTime)
        {
            if (string.IsNullOrEmpty(isoTime))
            {
                return null;
            }
            string trimmed = isoTime.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }
            DateTimeOffset offset;
            if (DateTimeOffset.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out offset))
            {
                return offset.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            }
            long unixSeconds;
            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out unixSeconds) && unixSeconds > 0)
            {
                try
                {
                    DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    return epoch.AddSeconds((double)unixSeconds).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                }
                catch (Exception)
                {
                    return null;
                }
            }
            return null;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value))
            {
                return min;
            }
            if (value < min)
            {
                return min;
            }
            if (value > max)
            {
                return max;
            }
            return value;
        }

        private static double RoundOneDecimal(double value)
        {
            return Math.Round(value, 1, MidpointRounding.AwayFromZero);
        }

        // ---------------------------------------------------------------------
        // Codex session cache and CLI discovery
        // ---------------------------------------------------------------------

        private const int CodexSessionTailBytes = 128 * 1024;

        private static CodexQuota LoadLatestCodexSession(bool running)
        {
            try
            {
                string codexHome = GetEnv("CODEX_HOME");
                if (string.IsNullOrEmpty(codexHome))
                {
                    string userProfile = GetUserProfile();
                    if (string.IsNullOrEmpty(userProfile))
                    {
                        return MakeCodexError("Cannot resolve Codex home directory", "no_home", running, "none");
                    }
                    codexHome = Path.Combine(userProfile, ".codex");
                }
                string sessionsDir = Path.Combine(codexHome, "sessions");
                if (!Directory.Exists(sessionsDir))
                {
                    return MakeCodexError("Codex sessions directory not found", "session_cache_missing", running, "none");
                }
                string[] files = Directory.GetFiles(sessionsDir, "*.jsonl", SearchOption.AllDirectories);
                if (files == null || files.Length == 0)
                {
                    return MakeCodexError("No Codex session files found", "session_cache_missing", running, "none");
                }
                List<FileInfo> infos = new List<FileInfo>();
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        FileInfo info = new FileInfo(files[i]);
                        if (info.Exists)
                        {
                            infos.Add(info);
                        }
                    }
                    catch (Exception)
                    {
                        // Skip inaccessible file.
                    }
                }
                infos.Sort(delegate(FileInfo left, FileInfo right)
                {
                    return right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc);
                });
                int limit = Math.Min(3, infos.Count);
                CodexQuota lastError = null;
                for (int i = 0; i < limit; i++)
                {
                    FileInfo info = infos[i];
                    string rateLine = FindLastRateLimitsLine(info.FullName);
                    if (string.IsNullOrEmpty(rateLine))
                    {
                        continue;
                    }
                    CodexQuota parsed = ParseCodexSessionJsonlLine(rateLine, running);
                    if (parsed.Ok)
                    {
                        if (string.IsNullOrEmpty(parsed.SessionTimestamp))
                        {
                            try
                            {
                                parsed.SessionTimestamp = info.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                            }
                            catch (Exception)
                            {
                                // Timestamp is optional.
                            }
                        }
                        return parsed;
                    }
                    lastError = parsed;
                }
                if (lastError != null)
                {
                    return lastError;
                }
                return MakeCodexError("No rate_limits found in recent Codex session files", "session_cache_missing", running, "none");
            }
            catch (Exception)
            {
                return MakeCodexError("Codex query or response could not be processed", "session_cache_error", running, "none");
            }
        }

        private static string FindLastRateLimitsLine(string filePath)
        {
            try
            {
                using (FileStream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long length = stream.Length;
                    if (length <= 0)
                    {
                        return null;
                    }
                    long start = length > CodexSessionTailBytes ? length - CodexSessionTailBytes : 0;
                    int available = (int)(length - start);
                    byte[] buffer = new byte[available];
                    stream.Seek(start, SeekOrigin.Begin);
                    int total = 0;
                    while (total < available)
                    {
                        int read = stream.Read(buffer, total, available - total);
                        if (read <= 0)
                        {
                            break;
                        }
                        total += read;
                    }
                    int offset = 0;
                    if (start > 0 && total > 0)
                    {
                        int newlineIndex = -1;
                        for (int i = 0; i < total; i++)
                        {
                            if (buffer[i] == (byte)'\n')
                            {
                                newlineIndex = i;
                                break;
                            }
                        }
                        if (newlineIndex >= 0)
                        {
                            offset = newlineIndex + 1;
                        }
                    }
                    if (total <= offset)
                    {
                        return null;
                    }
                    string text = Encoding.UTF8.GetString(buffer, offset, total - offset);
                    int end = text.Length;
                    while (end > 0)
                    {
                        int lineStart = text.LastIndexOf('\n', end - 1);
                        int currentStart = lineStart + 1;
                        int trimEnd = end;
                        while (trimEnd > currentStart && (text[trimEnd - 1] == '\r' || text[trimEnd - 1] == '\n'))
                        {
                            trimEnd--;
                        }
                        if (trimEnd > currentStart)
                        {
                            string line = text.Substring(currentStart, trimEnd - currentStart);
                            if (line.IndexOf("\"rate_limits\"", StringComparison.Ordinal) >= 0
                                || line.IndexOf("\"rateLimits\"", StringComparison.Ordinal) >= 0)
                            {
                                return line;
                            }
                        }
                        if (lineStart < 0)
                        {
                            break;
                        }
                        end = lineStart;
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
            return null;
        }

        private static bool IsExecutable(string path, string name)
        {
            return !string.IsNullOrEmpty(path)
                && string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase)
                && File.Exists(path);
        }

        private static string FindAntigravityCli()
        {
            string envPath = GetEnv("AGY_CLI_PATH");
            if (IsExecutable(envPath, "agy.exe"))
            {
                return envPath;
            }
            string local = GetLocalAppData();
            if (!string.IsNullOrEmpty(local))
            {
                string candidate = Path.Combine(local, "agy", "bin", "agy.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            string onPath = FindOnPath(new string[] { "agy.exe" });
            if (onPath != null)
            {
                return onPath;
            }
            string userProfile = GetUserProfile();
            if (!string.IsNullOrEmpty(userProfile))
            {
                string candidate = Path.Combine(userProfile, ".local", "bin", "agy.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static string FindCodexCli()
        {
            string envPath = GetEnv("CODEX_CLI_PATH");
            if (IsExecutable(envPath, "codex.exe") || (IsBatchFile(envPath) && File.Exists(envPath)))
            {
                return envPath;
            }
            string onPath = FindOnPath(new string[] { "codex.exe", "codex.cmd", "codex.bat" });
            if (onPath != null)
            {
                return onPath;
            }
            string local = GetLocalAppData();
            if (!string.IsNullOrEmpty(local))
            {
                string binDir = Path.Combine(local, "OpenAI", "Codex", "bin");
                try
                {
                    if (Directory.Exists(binDir))
                    {
                        string[] found = Directory.GetFiles(binDir, "codex.exe", SearchOption.AllDirectories);
                        if (found != null && found.Length > 0)
                        {
                            Array.Sort(found, delegate(string left, string right)
                            {
                                DateTime leftTime = DateTime.MinValue;
                                DateTime rightTime = DateTime.MinValue;
                                try { leftTime = File.GetLastWriteTimeUtc(left); } catch (Exception) { }
                                try { rightTime = File.GetLastWriteTimeUtc(right); } catch (Exception) { }
                                return rightTime.CompareTo(leftTime);
                            });
                            return found[0];
                        }
                    }
                }
                catch (Exception)
                {
                    // Fall through to the remaining discovery paths.
                }
            }
            string msix = FindMsixCodex();
            if (!string.IsNullOrEmpty(msix) && File.Exists(msix))
            {
                return msix;
            }
            string userProfile = GetUserProfile();
            if (!string.IsNullOrEmpty(userProfile))
            {
                string candidate = Path.Combine(userProfile, ".bun", "bin", "codex.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                candidate = Path.Combine(userProfile, ".local", "bin", "codex.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            if (!string.IsNullOrEmpty(local))
            {
                string candidate = Path.Combine(local, "Programs", "ChatGPT", "codex.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            string pnpmHome = GetEnv("PNPM_HOME");
            string roaming = GetEnv("APPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (string directory in new[] {
                string.IsNullOrEmpty(roaming) ? null : Path.Combine(roaming, "npm"),
                pnpmHome,
                string.IsNullOrEmpty(local) ? null : Path.Combine(local, "pnpm") })
            {
                if (!string.IsNullOrEmpty(directory))
                {
                    string candidate = Path.Combine(directory, "codex.cmd");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            return null;
        }

        private static string FindMsixCodex()
        {
            lock (MsixLock)
            {
                if (_msixChecked)
                {
                    return _msixCodexPath;
                }
                _msixChecked = true;
                _msixCodexPath = null;
                try
                {
                    // Read the per-user AppX package repository directly instead of
                    // spawning powershell.exe (which is a console child process).
                    string repositoryPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
                    using (RegistryKey repository = Registry.CurrentUser.OpenSubKey(repositoryPath, false))
                    {
                        if (repository != null)
                        {
                            string[] packageNames = repository.GetSubKeyNames();
                            for (int i = 0; i < packageNames.Length; i++)
                            {
                                string packageName = packageNames[i];
                                if (string.IsNullOrEmpty(packageName)
                                    || !packageName.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }
                                try
                                {
                                    using (RegistryKey packageKey = repository.OpenSubKey(packageName, false))
                                    {
                                        if (packageKey == null)
                                        {
                                            continue;
                                        }
                                        string location = packageKey.GetValue("PackageRootFolder") as string;
                                        if (string.IsNullOrEmpty(location))
                                        {
                                            location = packageKey.GetValue("InstallLocation") as string;
                                        }
                                        if (string.IsNullOrEmpty(location))
                                        {
                                            continue;
                                        }
                                        string candidate = Path.Combine(location.Trim(), "app", "resources", "codex.exe");
                                        if (File.Exists(candidate))
                                        {
                                            _msixCodexPath = candidate;
                                            break;
                                        }
                                    }
                                }
                                catch (Exception)
                                {
                                    // Skip inaccessible package entries.
                                }
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    _msixCodexPath = null;
                }
                return _msixCodexPath;
            }
        }

        private static string FindDeepSeekCli()
        {
            string envPath = GetEnv("DSH_CLI_PATH");
            if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath))
            {
                return envPath;
            }
            string local = GetLocalAppData();
            if (!string.IsNullOrEmpty(local))
            {
                string candidate = Path.Combine(local, "Programs", "DeepSeek Harness", "resources", "runtime", "cli", "bin", "dsh.cmd");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            string programFiles = GetProgramFiles();
            if (!string.IsNullOrEmpty(programFiles))
            {
                string candidate = Path.Combine(programFiles, "DeepSeek Harness", "resources", "runtime", "cli", "bin", "dsh.cmd");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            string programFilesX86 = GetProgramFilesX86();
            if (!string.IsNullOrEmpty(programFilesX86))
            {
                string candidate = Path.Combine(programFilesX86, "DeepSeek Harness", "resources", "runtime", "cli", "bin", "dsh.cmd");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            return FindOnPath(new string[] { "dsh.cmd", "dsh.exe" });
        }

        private static string FindOnPath(string[] fileNames)
        {
            string path = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            string[] directories = path.Split(Path.PathSeparator);
            for (int i = 0; i < directories.Length; i++)
            {
                string directory = directories[i];
                if (string.IsNullOrEmpty(directory))
                {
                    continue;
                }
                directory = directory.Trim().Trim('"');
                if (directory.Length == 0)
                {
                    continue;
                }
                for (int j = 0; j < fileNames.Length; j++)
                {
                    try
                    {
                        string candidate = Path.Combine(directory, fileNames[j]);
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore malformed PATH entries.
                    }
                }
            }
            return null;
        }

        // ---------------------------------------------------------------------
        // Process execution helpers
        // ---------------------------------------------------------------------

        private sealed class PreparedInvocation
        {
            public string FileName;
            public string Arguments;
            public Dictionary<string, string> EnvironmentOverrides;
        }

        private static PreparedInvocation PrepareCliInvocation(string cliPath, string arguments)
        {
            PreparedInvocation direct;
            if (IsBatchFile(cliPath)
                && TryResolveSimpleBatchWrapper(cliPath, arguments, out direct))
            {
                return direct;
            }

            PreparedInvocation invocation = new PreparedInvocation();
            if (IsBatchFile(cliPath))
            {
                // Fallback for complex batch shims: cmd.exe itself is still
                // launched with CREATE_NO_WINDOW + SW_HIDE by HiddenProcess.
                invocation.FileName = GetCommandProcessorPath();
                invocation.Arguments = "/d /v:off /s /c \"\"" + cliPath + "\" " + arguments + "\"";
            }
            else
            {
                invocation.FileName = cliPath;
                invocation.Arguments = arguments;
            }
            invocation.EnvironmentOverrides = null;
            return invocation;
        }

        private static string GetCommandProcessorPath()
        {
            try
            {
                string systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
                if (!string.IsNullOrEmpty(systemDir))
                {
                    string candidate = Path.Combine(systemDir, "cmd.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch (Exception)
            {
                // Fall through to PATH lookup.
            }
            return "cmd.exe";
        }

        // Resolves simple batch shims (such as the DeepSeek Harness dsh.cmd
        // wrapper) into a direct executable launch, removing cmd.exe and its
        // hidden conhost from the process tree entirely. Anything unexpected
        // falls back to the hidden cmd.exe path above.
        private static bool TryResolveSimpleBatchWrapper(
            string batchPath,
            string arguments,
            out PreparedInvocation invocation)
        {
            invocation = null;
            try
            {
                if (string.IsNullOrEmpty(batchPath) || !File.Exists(batchPath))
                {
                    return false;
                }
                FileInfo info = new FileInfo(batchPath);
                if (!info.Exists || info.Length <= 0 || info.Length > 64 * 1024)
                {
                    return false;
                }
                string fullBatchPath = Path.GetFullPath(batchPath);
                string batchDir = Path.GetDirectoryName(fullBatchPath);
                if (string.IsNullOrEmpty(batchDir))
                {
                    return false;
                }
                string batchDirWithSlash = batchDir.EndsWith("\\", StringComparison.Ordinal)
                    ? batchDir
                    : batchDir + "\\";

                Dictionary<string, string> env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string commandLine = null;
                using (StreamReader reader = new StreamReader(fullBatchPath, Encoding.Default, true))
                {
                    string rawLine;
                    while ((rawLine = reader.ReadLine()) != null)
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0)
                        {
                            continue;
                        }
                        while (line.StartsWith("@", StringComparison.Ordinal))
                        {
                            line = line.Substring(1).Trim();
                        }
                        if (line.Length == 0)
                        {
                            continue;
                        }
                        string lower = line.ToLowerInvariant();
                        if (lower == "echo off"
                            || lower == "echo on"
                            || lower.StartsWith("rem ", StringComparison.Ordinal)
                            || lower.StartsWith("::", StringComparison.Ordinal)
                            || lower.StartsWith("setlocal", StringComparison.Ordinal)
                            || lower.StartsWith("endlocal", StringComparison.Ordinal)
                            || lower.StartsWith("exit", StringComparison.Ordinal)
                            || lower.StartsWith("goto ", StringComparison.Ordinal)
                            || lower.StartsWith(":", StringComparison.Ordinal))
                        {
                            continue;
                        }
                        if (lower.StartsWith("set ", StringComparison.Ordinal))
                        {
                            string payload = line.Substring(4).Trim();
                            if (payload.Length >= 2
                                && payload.StartsWith("\"", StringComparison.Ordinal)
                                && payload.EndsWith("\"", StringComparison.Ordinal))
                            {
                                payload = payload.Substring(1, payload.Length - 2);
                            }
                            int equalsIndex = payload.IndexOf('=');
                            if (equalsIndex <= 0)
                            {
                                return false;
                            }
                            string name = payload.Substring(0, equalsIndex).Trim();
                            string value = payload.Substring(equalsIndex + 1).Trim();
                            if (name.Length == 0 || name.IndexOf('%') >= 0 || name.IndexOf(' ') >= 0)
                            {
                                return false;
                            }
                            value = ReplaceIgnoreCase(value, "%~dp0", batchDirWithSlash);
                            env[name] = value;
                            continue;
                        }
                        if (line.IndexOf("%*", StringComparison.Ordinal) < 0
                            || ContainsUnquotedShellMeta(line)
                            || commandLine != null)
                        {
                            return false;
                        }
                        commandLine = line;
                    }
                }

                if (commandLine == null)
                {
                    return false;
                }
                string expanded = ReplaceIgnoreCase(commandLine, "%~dp0", batchDirWithSlash);
                if (HasUnresolvedPercentToken(expanded.Replace("%*", "")))
                {
                    return false;
                }
                expanded = ReplaceIgnoreCase(expanded, "%*", arguments);

                int index = 0;
                while (index < expanded.Length && char.IsWhiteSpace(expanded[index]))
                {
                    index++;
                }
                if (index >= expanded.Length)
                {
                    return false;
                }
                string executableToken;
                if (expanded[index] == '"')
                {
                    int closingQuote = expanded.IndexOf('"', index + 1);
                    if (closingQuote <= index + 1)
                    {
                        return false;
                    }
                    executableToken = expanded.Substring(index + 1, closingQuote - index - 1);
                    index = closingQuote + 1;
                }
                else
                {
                    int start = index;
                    while (index < expanded.Length && !char.IsWhiteSpace(expanded[index]))
                    {
                        index++;
                    }
                    executableToken = expanded.Substring(start, index - start);
                }
                if (executableToken.Length == 0 || !Path.IsPathRooted(executableToken))
                {
                    return false;
                }
                string resolvedExecutable = Path.GetFullPath(executableToken);
                if (!File.Exists(resolvedExecutable) || IsBatchFile(resolvedExecutable))
                {
                    return false;
                }
                string finalArguments = expanded.Substring(index).TrimStart();
                PreparedInvocation resolved = new PreparedInvocation();
                resolved.FileName = resolvedExecutable;
                resolved.Arguments = finalArguments;
                resolved.EnvironmentOverrides = env.Count > 0 ? env : null;
                invocation = resolved;
                return true;
            }
            catch (Exception)
            {
                invocation = null;
                return false;
            }
        }

        private static bool ContainsUnquotedShellMeta(string line)
        {
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    continue;
                }
                if (inQuotes)
                {
                    continue;
                }
                if (c == '&' || c == '|' || c == '<' || c == '>' || c == '(' || c == ')')
                {
                    return true;
                }
            }
            return inQuotes;
        }

        private static bool HasUnresolvedPercentToken(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '%')
                {
                    continue;
                }
                int closing = text.IndexOf('%', i + 1);
                if (closing > i + 1)
                {
                    return true;
                }
            }
            return false;
        }

        private static string ReplaceIgnoreCase(string text, string oldValue, string newValue)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(oldValue))
            {
                return text;
            }
            StringBuilder builder = new StringBuilder();
            int index = 0;
            while (index < text.Length)
            {
                int found = text.IndexOf(oldValue, index, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    builder.Append(text, index, text.Length - index);
                    break;
                }
                if (found > index)
                {
                    builder.Append(text, index, found - index);
                }
                builder.Append(newValue);
                index = found + oldValue.Length;
            }
            return builder.ToString();
        }

        private static bool IsBatchFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string extension = Path.GetExtension(path);
            if (string.Equals(extension, ".cmd", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return string.Equals(extension, ".bat", StringComparison.OrdinalIgnoreCase);
        }

        private class ProcessResult
        {
            public int ExitCode;
            public string StdOut;
            public bool TimedOut;
        }

        private static ProcessResult RunProcess(PreparedInvocation invocation, int timeoutMs, CancellationToken cancellation = default(CancellationToken))
        {
            ProcessResult result = new ProcessResult();
            result.ExitCode = -1;
            result.StdOut = "";
            result.TimedOut = false;
            ChildProcess child = null;
            try
            {
                if (invocation == null || string.IsNullOrEmpty(invocation.FileName))
                {
                    return result;
                }
                cancellation.ThrowIfCancellationRequested();
                child = ChildProcess.Start(
                    invocation.FileName,
                    invocation.Arguments,
                    invocation.EnvironmentOverrides,
                    false,
                    true,
                    true);
                if (child == null)
                {
                    return result;
                }
                Process process = child.Process;
                Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
                process.BeginErrorReadLine();
                Stopwatch elapsed = Stopwatch.StartNew();
                bool exited = process.WaitForExit(Math.Min(timeoutMs, 100));
                while (!exited && !cancellation.IsCancellationRequested && elapsed.ElapsedMilliseconds < timeoutMs)
                {
                    exited = process.WaitForExit(100);
                }
                if (!exited)
                {
                    result.TimedOut = !cancellation.IsCancellationRequested;
                    child.KillTree();
                    try
                    {
                        if (!process.WaitForExit(2000))
                        {
                            process.Kill();
                        }
                    }
                    catch (Exception)
                    {
                        // Process may already be gone.
                    }
                }
                else
                {
                    result.ExitCode = process.ExitCode;
                }
                // Close the job before draining stdout/stderr so any orphaned
                // grandchild cannot keep the pipes open.
                try { child.CloseJob(); } catch (Exception) { }

                try
                {
                    if (stdoutTask.Wait(3000))
                    {
                        result.StdOut = stdoutTask.Result != null ? stdoutTask.Result : "";
                    }
                    else
                    {
                        ObserveTask(stdoutTask);
                    }
                }
                catch (Exception)
                {
                    ObserveTask(stdoutTask);
                }
            }
            catch (Exception)
            {
                // Preserve the failed exit code without exposing process diagnostics.
            }
            finally
            {
                if (child != null)
                {
                    try { child.Dispose(); } catch (Exception) { }
                }
            }
            return result;
        }

        private static void ObserveTask(Task task)
        {
            if (task == null)
            {
                return;
            }
            task.ContinueWith(delegate(Task completed)
            {
                if (completed.IsFaulted)
                {
                    GC.KeepAlive(completed.Exception);
                }
            }, TaskContinuationOptions.OnlyOnFaulted);
        }

        // ---------------------------------------------------------------------
        // JSON / value helpers
        // ---------------------------------------------------------------------

        private static bool TryParseJsonFromOutput(string stdout, out Dictionary<string, object> root)
        {
            root = null;
            if (string.IsNullOrEmpty(stdout))
            {
                return false;
            }
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            string trimmed = stdout.Trim();
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    Dictionary<string, object> parsed = serializer.DeserializeObject(trimmed) as Dictionary<string, object>;
                    if (parsed != null)
                    {
                        root = parsed;
                        return true;
                    }
                }
                catch (Exception)
                {
                    // Try line-by-line below.
                }
            }
            string[] lines = stdout.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (line.Length < 2 || line[0] != '{')
                {
                    continue;
                }
                try
                {
                    Dictionary<string, object> parsed = serializer.DeserializeObject(line) as Dictionary<string, object>;
                    if (parsed != null)
                    {
                        root = parsed;
                        return true;
                    }
                }
                catch (Exception)
                {
                    // Try next line.
                }
            }
            int start = trimmed.IndexOf('{');
            int end = trimmed.LastIndexOf('}');
            if (start >= 0 && end > start)
            {
                try
                {
                    string candidate = trimmed.Substring(start, end - start + 1);
                    Dictionary<string, object> parsed = serializer.DeserializeObject(candidate) as Dictionary<string, object>;
                    if (parsed != null)
                    {
                        root = parsed;
                        return true;
                    }
                }
                catch (Exception)
                {
                    // Nothing parseable.
                }
            }
            return false;
        }

        private static Dictionary<string, object> GetChildDict(Dictionary<string, object> parent, string[] keys)
        {
            object raw;
            if (!TryGetFirst(parent, out raw, keys))
            {
                return null;
            }
            return raw as Dictionary<string, object>;
        }

        private static object[] GetChildArray(Dictionary<string, object> parent, string[] keys)
        {
            object raw;
            if (!TryGetFirst(parent, out raw, keys))
            {
                return null;
            }
            return raw as object[];
        }

        private static bool TryGetFirst(Dictionary<string, object> dict, out object value, string[] keys)
        {
            value = null;
            if (dict == null || keys == null)
            {
                return false;
            }
            for (int i = 0; i < keys.Length; i++)
            {
                if (dict.TryGetValue(keys[i], out value))
                {
                    return true;
                }
            }
            return false;
        }

        private static string GetStringValue(Dictionary<string, object> dict, string[] keys)
        {
            object raw;
            if (!TryGetFirst(dict, out raw, keys) || raw == null)
            {
                return null;
            }
            string text = raw as string;
            if (text != null)
            {
                return text;
            }
            return Convert.ToString(raw, CultureInfo.InvariantCulture);
        }

        private static bool TryGetDoubleValue(Dictionary<string, object> dict, string[] keys, out double value)
        {
            value = 0;
            object raw;
            if (!TryGetFirst(dict, out raw, keys) || raw == null)
            {
                return false;
            }
            if (raw is double)
            {
                value = (double)raw;
                return true;
            }
            if (raw is decimal)
            {
                value = (double)(decimal)raw;
                return true;
            }
            if (raw is int)
            {
                value = (double)(int)raw;
                return true;
            }
            if (raw is long)
            {
                value = (double)(long)raw;
                return true;
            }
            if (raw is float)
            {
                value = (double)(float)raw;
                return true;
            }
            string text = raw as string;
            if (text != null)
            {
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }
            return false;
        }

        private static bool TryGetLongValue(Dictionary<string, object> dict, string[] keys, out long value)
        {
            value = 0;
            object raw;
            if (!TryGetFirst(dict, out raw, keys) || raw == null)
            {
                return false;
            }
            if (raw is int)
            {
                value = (long)(int)raw;
                return true;
            }
            if (raw is long)
            {
                value = (long)raw;
                return true;
            }
            if (raw is double)
            {
                value = (long)(double)raw;
                return true;
            }
            if (raw is decimal)
            {
                value = (long)(decimal)raw;
                return true;
            }
            string text = raw as string;
            if (text != null)
            {
                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    return true;
                }
                double parsedDouble;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedDouble))
                {
                    value = (long)parsedDouble;
                    return true;
                }
            }
            return false;
        }

        private static bool TryGetIntValue(Dictionary<string, object> dict, string[] keys, out int value)
        {
            value = 0;
            long longValue;
            if (!TryGetLongValue(dict, keys, out longValue))
            {
                return false;
            }
            if (longValue > int.MaxValue)
            {
                value = int.MaxValue;
            }
            else if (longValue < int.MinValue)
            {
                value = int.MinValue;
            }
            else
            {
                value = (int)longValue;
            }
            return true;
        }

        private static bool ContainsIgnoreCase(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle))
            {
                return false;
            }
            return text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsWeeklyWindow(string window, string id, string name)
        {
            if (ContainsIgnoreCase(window, "week"))
            {
                return true;
            }
            if (ContainsIgnoreCase(id, "week"))
            {
                return true;
            }
            if (ContainsIgnoreCase(name, "week"))
            {
                return true;
            }
            return false;
        }

        private static bool IsFiveHourWindow(string window, string id, string name)
        {
            if (string.Equals(window, "5h", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (ContainsIgnoreCase(window, "5h") || ContainsIgnoreCase(window, "five"))
            {
                return true;
            }
            if (ContainsIgnoreCase(id, "5h") || ContainsIgnoreCase(id, "five"))
            {
                return true;
            }
            if (ContainsIgnoreCase(name, "five") || ContainsIgnoreCase(name, "5-hour") || ContainsIgnoreCase(name, "5 hour"))
            {
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // Error constructors / environment helpers
        // ---------------------------------------------------------------------

        private static AntigravityQuota MakeAntigravityError(string error, string errorCode, string source)
        {
            AntigravityQuota quota = new AntigravityQuota();
            quota.Ok = false;
            quota.State = "error";
            quota.Source = source;
            quota.Error = error;
            quota.ErrorCode = errorCode;
            return quota;
        }

        private static CodexQuota MakeCodexError(string error, string errorCode, bool processRunning, string source)
        {
            CodexQuota quota = new CodexQuota();
            quota.Ok = false;
            quota.State = "error";
            quota.Source = source;
            quota.ProcessRunning = processRunning;
            quota.Error = error;
            quota.ErrorCode = errorCode;
            return quota;
        }

        private static DeepSeekQuota MakeDeepSeekError(string error, string errorCode, bool processRunning, string source)
        {
            DeepSeekQuota quota = new DeepSeekQuota();
            quota.Ok = false;
            quota.State = "error";
            quota.Source = source;
            quota.ProcessRunning = processRunning;
            quota.Error = error;
            quota.ErrorCode = errorCode;
            return quota;
        }

        private static string Shorten(string text, int maxLength)
        {
            if (text == null)
            {
                return null;
            }
            if (text.Length <= maxLength)
            {
                return text;
            }
            return "..." + text.Substring(text.Length - maxLength);
        }

        private static string GetEnv(string name)
        {
            string value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }
            value = value.Trim();
            if (value.Length == 0)
            {
                return null;
            }
            return value;
        }

        private static string GetLocalAppData()
        {
            string value = GetEnv("LOCALAPPDATA");
            if (value == null)
            {
                value = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }
            return value;
        }

        private static string GetUserProfile()
        {
            string value = GetEnv("USERPROFILE");
            if (value == null)
            {
                value = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
            return value;
        }

        private static string GetProgramFiles()
        {
            string value = GetEnv("ProgramFiles");
            if (value == null)
            {
                value = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            }
            return value;
        }

        private static string GetProgramFilesX86()
        {
            string value = GetEnv("ProgramFiles(x86)");
            if (value == null)
            {
                value = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            }
            return value;
        }
    }
}
