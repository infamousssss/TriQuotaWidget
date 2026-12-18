using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TriQuotaWidget
{
    // Command Code quota source.
    //
    // Wire format follows the official CLI's /usage command (command-code
    // package, src/billing + projectUsageView):
    //   GET https://api.commandcode.ai/v1/whoami
    //   GET https://api.commandcode.ai/v1/billing/credits?orgId=...
    //   GET https://api.commandcode.ai/v1/billing/subscriptions?orgId=...
    // and the mapping documented by @mars-sea/dsh-commandcode-provider
    // (account-usage.ts / parseCreditLimits):
    //   credits   : monthlyCredits, purchasedCredits, freeCredits, planId
    //   windowLimits.fiveHour / .weekly : used, cap, exceeded, resetAt (epoch ms)
    //   subscription.data : planId, status, currentPeriodStart, currentPeriodEnd
    //
    // The API key is resolved from the same places the official CLI and the
    // DSH Command Code provider use, in this order:
    //   1. COMMANDCODE_API_KEY environment variable
    //   2. ~/.dsh/.credentials.yaml  (DSH credential store "refs")
    //   3. ~/.commandcode/auth.json  (official `cmd login` / `cmdc login`)
    public partial class QuotaCollector
    {
        private const string CommandCodeApiBase = "https://api.commandcode.ai";
        private const string CommandCodeKeyEnvironmentVariable = "COMMANDCODE_API_KEY";
        private const string CommandCodeKeyEnvironmentVariable2 = "COMMAND_CODE_API_KEY";
        private const int CommandCodeHttpTimeoutMs = 8000;

        private static readonly string[] CommandCodePlanIds =
        {
            "individual-goat-v1", "individual-goat",
            "individual-provider",
            "individual-go-v1", "individual-go",
            "individual-pro-v1", "individual-pro",
            "individual-max", "individual-ultra",
            "teams-goat", "teams-go", "teams-pro"
        };

        private static readonly string[] CommandCodePlanNames =
        {
            "GOAT", "GOAT",
            "Provider",
            "Go", "Go",
            "Pro", "Pro",
            "Max", "Ultra",
            "GOAT", "Go", "Teams Pro"
        };

        public Task<CommandCodeQuota> CollectCommandCodeAsync(CancellationToken cancellation)
        {
            return Task.Run(() => CollectCommandCodeInternal(cancellation), cancellation);
        }

        private CommandCodeQuota CollectCommandCodeInternal(CancellationToken cancellation)
        {
            string source;
            string apiKey = null;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                apiKey = ResolveCommandCodeKey(out source);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return MakeCommandCodeError("Command Code credential lookup failed", "credential_failed", "none");
            }

            if (string.IsNullOrEmpty(apiKey))
            {
                return MakeCommandCodeNotConfigured();
            }

            try
            {
                cancellation.ThrowIfCancellationRequested();
                return QueryCommandCodeApi(apiKey, source, cancellation);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return MakeCommandCodeError("Command Code query could not be processed", "exception", source);
            }
        }

        private static CommandCodeQuota QueryCommandCodeApi(string apiKey, string source, CancellationToken cancellation)
        {
            using (HttpClient client = CreateProviderHttpClient(CommandCodeHttpTimeoutMs))
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                try
                {
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("TriQuotaWidget/1.0");
                }
                catch (Exception)
                {
                    // A malformed default user agent is not fatal for the request.
                }

                int status;
                Dictionary<string, object> whoami;
                string failure;
                if (!TryCommandCodeGet(client, CommandCodeApiBase + "/v1/whoami", cancellation,
                    out status, out whoami, out failure))
                {
                    return MakeCommandCodeError(failure, status == 401 ? "invalid_key" : "http_error", source);
                }

                string orgId = null;
                Dictionary<string, object> org = GetChildDict(whoami, new string[] { "org" });
                if (org != null)
                {
                    orgId = GetStringValue(org, new string[] { "id" });
                }
                string query = string.IsNullOrEmpty(orgId) ? "" : "?orgId=" + Uri.EscapeDataString(orgId);

                Dictionary<string, object> credits;
                string creditsFailure;
                if (!TryCommandCodeGet(client, CommandCodeApiBase + "/v1/billing/credits" + query, cancellation,
                    out status, out credits, out creditsFailure))
                {
                    return MakeCommandCodeError(creditsFailure, status == 401 ? "invalid_key" : "http_error", source);
                }

                // Subscriptions only add the plan and renewal date; a failure here
                // still leaves the credit and rolling-window data usable.
                Dictionary<string, object> subscription = TryCommandCodeGetOptional(
                    client, CommandCodeApiBase + "/v1/billing/subscriptions" + query, cancellation);

                CommandCodeQuota quota = ParseCommandCodeBillingObjects(credits, subscription, DateTime.UtcNow);
                quota.Source = source;
                return quota;
            }
        }

        private static Dictionary<string, object> TryCommandCodeGetOptional(
            HttpClient client, string url, CancellationToken cancellation)
        {
            int status;
            Dictionary<string, object> payload;
            string error;
            try
            {
                if (TryCommandCodeGet(client, url, cancellation, out status, out payload, out error))
                {
                    return payload;
                }
            }
            catch (OperationCanceledException)
            {
                if (cancellation.IsCancellationRequested)
                {
                    throw;
                }
            }
            return null;
        }

        private static bool TryCommandCodeGet(
            HttpClient client, string url, CancellationToken cancellation,
            out int status, out Dictionary<string, object> payload, out string error)
        {
            status = 0;
            payload = null;
            error = null;
            try
            {
                using (HttpResponseMessage response = client.GetAsync(url, cancellation).GetAwaiter().GetResult())
                {
                    status = (int)response.StatusCode;
                    string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    if (!response.IsSuccessStatusCode)
                    {
                        if (status == 401)
                        {
                            error = "Command Code API key was rejected";
                        }
                        else
                        {
                            error = "Command Code API HTTP " + status.ToString(CultureInfo.InvariantCulture);
                        }
                        return false;
                    }
                    payload = new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
                    if (payload == null)
                    {
                        error = "Invalid Command Code API response";
                        return false;
                    }
                    return true;
                }
            }
            catch (OperationCanceledException)
            {
                if (cancellation.IsCancellationRequested)
                {
                    throw;
                }
                error = "Command Code request timed out";
                return false;
            }
            catch (Exception)
            {
                error = "Command Code request failed";
                return false;
            }
        }

        // ------------------------------------------------------------------
        // Credential resolution
        // ------------------------------------------------------------------

        internal static string ResolveCommandCodeKey(out string source)
        {
            source = "none";
            string key = NormalizeCommandCodeKey(GetEnv(CommandCodeKeyEnvironmentVariable));
            if (key == null)
            {
                key = NormalizeCommandCodeKey(GetEnv(CommandCodeKeyEnvironmentVariable2));
            }
            if (key != null)
            {
                source = "env";
                return key;
            }

            try
            {
                string credentials = Path.Combine(GetUserProfile(), ".dsh", ".credentials.yaml");
                if (File.Exists(credentials))
                {
                    key = ReadCommandCodeKeyFromDshCredentials(File.ReadLines(credentials));
                    if (key != null)
                    {
                        source = "dsh_credential";
                        return key;
                    }
                }
            }
            catch (Exception)
            {
                // Fall through to the official CLI login file.
            }

            try
            {
                string authFile = Path.Combine(GetUserProfile(), ".commandcode", "auth.json");
                if (File.Exists(authFile))
                {
                    key = ReadCommandCodeKeyFromCliAuth(File.ReadAllText(authFile));
                    if (key != null)
                    {
                        source = "cli_auth";
                        return key;
                    }
                }
            }
            catch (Exception)
            {
                // No usable credential.
            }
            return null;
        }

        internal static string ReadCommandCodeKeyFromCliAuth(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }
            try
            {
                Dictionary<string, object> root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                return NormalizeCommandCodeKey(GetStringValue(root, new string[] { "apiKey" }));
            }
            catch (Exception)
            {
                return null;
            }
        }

        // Reads the DSH credential store. The Command Code key is normally stored
        // as an inline scalar under refs.COMMANDCODE_API_KEY; a deployment that
        // stores it as a record reference is also supported.
        internal static string ReadCommandCodeKeyFromDshCredentials(IEnumerable<string> lines)
        {
            if (lines == null)
            {
                return null;
            }
            List<string> source = new List<string>();
            foreach (string line in lines)
            {
                source.Add(line == null ? "" : line);
            }

            string reference = null;
            int referenceIndent = -1;
            for (int i = 0; i < source.Count; i++)
            {
                string entry = source[i].TrimStart(' ');
                if (entry.Length == 0 || entry.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                int separator = entry.IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }
                string key = UnquoteYamlKey(entry.Substring(0, separator));
                if (!string.Equals(key, CommandCodeKeyEnvironmentVariable, StringComparison.Ordinal))
                {
                    continue;
                }
                string value = ParseYamlScalar(entry.Substring(separator + 1));
                if (value == null)
                {
                    return null;
                }
                if (IsUsableCommandCodeKey(value))
                {
                    return value;
                }
                reference = value;
                referenceIndent = source[i].Length - entry.Length;
                break;
            }

            if (reference == null)
            {
                return null;
            }

            string secret = ReadYamlRecordSecret(source, reference, referenceIndent);
            return IsUsableCommandCodeKey(secret) ? secret : null;
        }

        private static string ReadYamlRecordSecret(List<string> lines, string recordId, int referenceIndent)
        {
            int recordIndex = -1;
            int recordIndent = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                string entry = lines[i].TrimStart(' ');
                if (entry.Length == 0 || entry.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                int separator = entry.IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }
                string key = UnquoteYamlKey(entry.Substring(0, separator));
                if (!string.Equals(key, recordId, StringComparison.Ordinal))
                {
                    continue;
                }
                int indent = lines[i].Length - entry.Length;
                // A record id below the refs block belongs to the records map.
                if (referenceIndent >= 0 && indent > referenceIndent)
                {
                    continue;
                }
                recordIndex = i;
                recordIndent = indent;
                break;
            }
            if (recordIndex < 0)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    string entry = lines[i].TrimStart(' ');
                    if (entry.Length == 0 || entry.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    int separator = entry.IndexOf(':');
                    if (separator <= 0)
                    {
                        continue;
                    }
                    if (string.Equals(UnquoteYamlKey(entry.Substring(0, separator)), recordId, StringComparison.Ordinal))
                    {
                        recordIndex = i;
                        recordIndent = lines[i].Length - entry.Length;
                        break;
                    }
                }
            }
            if (recordIndex < 0 || recordIndent < 0)
            {
                return null;
            }

            int payloadIndent = -1;
            for (int i = recordIndex + 1; i < lines.Count; i++)
            {
                string entry = lines[i].TrimStart(' ');
                if (entry.Length == 0 || entry.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                int indent = lines[i].Length - entry.Length;
                if (indent <= recordIndent)
                {
                    break;
                }
                int separator = entry.IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }
                string key = UnquoteYamlKey(entry.Substring(0, separator));
                if (payloadIndent < 0 && string.Equals(key, "payload", StringComparison.Ordinal))
                {
                    payloadIndent = indent;
                    continue;
                }
                if (payloadIndent >= 0 && indent > payloadIndent
                    && string.Equals(key, "secret", StringComparison.Ordinal))
                {
                    return ParseYamlScalar(entry.Substring(separator + 1));
                }
            }
            return null;
        }

        private static string UnquoteYamlKey(string key)
        {
            if (key == null)
            {
                return null;
            }
            return key.Trim().Trim('"').Trim('\'');
        }

        private static string ParseYamlScalar(string raw)
        {
            if (raw == null)
            {
                return null;
            }
            raw = raw.Trim();
            if (raw.Length == 0)
            {
                return null;
            }
            Match match = Regex.Match(raw, "^(?:\"([^\"]*)\"|'([^']*)'|([^\\s#]+))");
            if (!match.Success)
            {
                return null;
            }
            string value = match.Groups[1].Success ? match.Groups[1].Value
                : match.Groups[2].Success ? match.Groups[2].Value
                : match.Groups[3].Value;
            value = value.Trim();
            if (value.Length == 0 || value == "null" || value == "~")
            {
                return null;
            }
            return value;
        }

        internal static string NormalizeCommandCodeKey(string value)
        {
            if (value == null)
            {
                return null;
            }
            string key = value.Trim();
            if (key.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                key = key.Substring(7).Trim();
            }
            return IsUsableCommandCodeKey(key) ? key : null;
        }

        internal static bool IsUsableCommandCodeKey(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < 16 || value.Length > 512)
            {
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c <= ' ' || c == '\u007f')
                {
                    return false;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------
        // Response parsing
        // ------------------------------------------------------------------

        internal static CommandCodeQuota ParseCommandCodeBilling(string creditsJson, string subscriptionJson, DateTime utcNow)
        {
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> credits = string.IsNullOrEmpty(creditsJson)
                    ? null : serializer.DeserializeObject(creditsJson) as Dictionary<string, object>;
                Dictionary<string, object> subscription = string.IsNullOrEmpty(subscriptionJson)
                    ? null : serializer.DeserializeObject(subscriptionJson) as Dictionary<string, object>;
                return ParseCommandCodeBillingObjects(credits, subscription, utcNow);
            }
            catch (Exception)
            {
                return MakeCommandCodeError("Invalid Command Code billing response", "parse_failed", "none");
            }
        }

        private static CommandCodeQuota ParseCommandCodeBillingObjects(
            Dictionary<string, object> credits, Dictionary<string, object> subscription, DateTime utcNow)
        {
            Dictionary<string, object> creditsData = GetChildDict(credits, new string[] { "credits" });
            Dictionary<string, object> windowLimits = GetChildDict(credits, new string[] { "windowLimits" });
            Dictionary<string, object> subData = GetChildDict(subscription, new string[] { "data" });

            CommandCodeQuota quota = new CommandCodeQuota();
            quota.State = "ready";

            double value;
            if (creditsData != null)
            {
                if (TryGetDoubleValue(creditsData, new string[] { "monthlyCredits" }, out value))
                {
                    quota.MonthlyCredits = Math.Max(0.0, value);
                    quota.HasCreditsInfo = true;
                }
                if (TryGetDoubleValue(creditsData, new string[] { "purchasedCredits" }, out value))
                {
                    quota.PurchasedCredits = Math.Max(0.0, value);
                    quota.HasCreditsInfo = true;
                }
                if (TryGetDoubleValue(creditsData, new string[] { "freeCredits" }, out value))
                {
                    quota.FreeCredits = Math.Max(0.0, value);
                    quota.HasCreditsInfo = true;
                }
            }

            if (windowLimits != null)
            {
                quota.FiveHour = ParseCommandCodeWindow(GetChildDict(windowLimits, new string[] { "fiveHour" }), utcNow);
                quota.Weekly = ParseCommandCodeWindow(GetChildDict(windowLimits, new string[] { "weekly" }), utcNow);
            }

            string planId = subData != null ? GetStringValue(subData, new string[] { "planId" }) : null;
            if (string.IsNullOrEmpty(planId) && creditsData != null)
            {
                planId = GetStringValue(creditsData, new string[] { "planId" });
            }
            if (!string.IsNullOrEmpty(planId))
            {
                quota.PlanId = planId.Trim();
                quota.PlanName = ResolveCommandCodePlanName(planId);
            }

            if (subData != null)
            {
                quota.PlanStatus = GetStringValue(subData, new string[] { "status" });
                string periodEnd;
                int daysLeft;
                if (TryGetCommandCodePeriod(subData, new string[] { "currentPeriodEnd" }, utcNow, out periodEnd, out daysLeft))
                {
                    quota.CurrentPeriodEnd = periodEnd;
                    quota.DaysLeft = daysLeft;
                }
            }

            if (!quota.HasCreditsInfo && quota.FiveHour == null && quota.Weekly == null
                && quota.PlanName == null && subData == null)
            {
                return MakeCommandCodeError("Command Code billing data was not usable", "invalid_response", "none");
            }

            quota.Ok = true;
            return quota;
        }

        private static QuotaBucket ParseCommandCodeWindow(Dictionary<string, object> window, DateTime utcNow)
        {
            if (window == null)
            {
                return null;
            }
            double cap;
            if (!TryGetDoubleValue(window, new string[] { "cap" }, out cap) || cap <= 0.0)
            {
                return null;
            }
            double used = 0.0;
            TryGetDoubleValue(window, new string[] { "used" }, out used);
            if (used < 0.0)
            {
                used = 0.0;
            }
            if (used > cap)
            {
                used = cap;
            }

            bool exceeded = false;
            object rawExceeded;
            if (window.TryGetValue("exceeded", out rawExceeded) && rawExceeded is bool)
            {
                exceeded = (bool)rawExceeded;
            }

            double remaining = (cap - used) / cap * 100.0;
            if (exceeded && remaining > 0.0)
            {
                remaining = 0.0;
            }

            string resetAt = null;
            long resetAtMs;
            if (TryGetLongValue(window, new string[] { "resetAt" }, out resetAtMs) && resetAtMs > 0)
            {
                resetAt = EpochMillisecondsToIso(resetAtMs);
            }
            return MakeBucket(remaining, resetAt, utcNow);
        }

        private static bool TryGetCommandCodePeriod(
            Dictionary<string, object> subscription, string[] keys, DateTime utcNow, out string periodEnd, out int daysLeft)
        {
            periodEnd = null;
            daysLeft = 0;
            object raw;
            if (!TryGetFirst(subscription, out raw, keys) || raw == null)
            {
                return false;
            }
            long milliseconds = 0;
            string text = raw as string;
            if (text != null)
            {
                DateTimeOffset parsed;
                if (!DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed))
                {
                    return false;
                }
                long epochTicks = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
                milliseconds = (parsed.UtcDateTime.Ticks - epochTicks) / TimeSpan.TicksPerMillisecond;
            }
            else if (!TryGetLongValue(subscription, keys, out milliseconds))
            {
                return false;
            }
            if (milliseconds <= 0)
            {
                return false;
            }
            if (milliseconds < 100000000000L)
            {
                milliseconds *= 1000L;
            }
            string iso = EpochMillisecondsToIso(milliseconds);
            if (iso == null)
            {
                return false;
            }
            periodEnd = iso;
            DateTime endUtc;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out endUtc))
            {
                double days = (endUtc.ToUniversalTime() - utcNow.ToUniversalTime()).TotalDays;
                if (days < 0.0)
                {
                    days = 0.0;
                }
                daysLeft = (int)Math.Ceiling(days);
            }
            return true;
        }

        private static string EpochMillisecondsToIso(long milliseconds)
        {
            if (milliseconds <= 0)
            {
                return null;
            }
            if (milliseconds < 100000000000L)
            {
                milliseconds *= 1000L;
            }
            try
            {
                DateTime utc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                    .AddMilliseconds((double)milliseconds);
                return utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static string ResolveCommandCodePlanName(string planId)
        {
            if (string.IsNullOrEmpty(planId))
            {
                return null;
            }
            string normalized = planId.Trim().ToLowerInvariant().Replace('_', '-');
            for (int i = 0; i < CommandCodePlanIds.Length; i++)
            {
                if (normalized.StartsWith(CommandCodePlanIds[i], StringComparison.Ordinal))
                {
                    return CommandCodePlanNames[i];
                }
            }
            return normalized;
        }

        private static CommandCodeQuota MakeCommandCodeNotConfigured()
        {
            CommandCodeQuota quota = new CommandCodeQuota();
            quota.Ok = false;
            quota.State = "not_configured";
            quota.Source = "none";
            quota.Error = "Command Code API key is not configured";
            quota.ErrorCode = "not_configured";
            return quota;
        }

        private static CommandCodeQuota MakeCommandCodeError(string error, string errorCode, string source)
        {
            CommandCodeQuota quota = new CommandCodeQuota();
            quota.Ok = false;
            quota.State = "error";
            quota.Source = string.IsNullOrEmpty(source) ? "none" : source;
            quota.Error = error;
            quota.ErrorCode = errorCode;
            return quota;
        }
    }
}
