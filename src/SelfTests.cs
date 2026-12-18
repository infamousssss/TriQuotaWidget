using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace TriQuotaWidget
{
    public static class SelfTests
    {
        private static int _passed;
        private static int _failed;

        public static int RunAll()
        {
            _passed = 0;
            _failed = 0;

            RunTest("Antigravity JSON parsing (Gemini + 3P, 5h + weekly)", TestAntigravityParsing);
            RunTest("Codex live JSON-RPC parsing", TestCodexLiveParsing);
            RunTest("Codex session JSONL parsing", TestCodexSessionParsing);
            RunTest("DeepSeek probe parsing (scientific notation, bonus, null)", TestDeepSeekProbeParsing);
            RunTest("DeepSeek API /user/balance fallback parsing", TestDeepSeekApiParsing);
            RunTest("Antigravity hub response parsing", TestAntigravityHubParsing);
            RunTest("DeepSeek credentials path and Platform wallet parsing", TestDeepSeekAccountParsing);
            RunTest("DeepSeek Platform rejects malformed wallet amounts", TestInvalidDeepSeekWalletAmounts);
            RunTest("DeepSeek stale probe pair upgrade", TestDeepSeekProbeUpgrade);
            RunTest("Command Code billing and rolling-window parsing", TestCommandCodeBillingParsing);
            RunTest("Command Code key resolution (DSH credentials, CLI auth)", TestCommandCodeKeyParsing);
            RunTest("Command Code rejects unusable billing payloads", TestCommandCodeBillingRejectsUnusable);
            RunTest("Monitoring settings defaults and disabled providers", TestMonitoringSettings);
            RunTest("Countdown formatting (zh/en days, hours, minutes, soon)", TestCountdownFormatting);
            RunTest("Settings normalization and auto-start command formatting", TestSettingsAndAutoStartHelpers);

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Self-test summary: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action action)
        {
            try
            {
                action();
                _passed++;
                Console.WriteLine("PASS: " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("FAIL: " + name + " -> " + ex.Message);
            }
        }

        private static void TestAntigravityParsing()
        {
            string sample = "INFO some log line\n"
                + "{\"conversation_id\":\"\",\"status\":\"SUCCESS\",\"command\":{\"name\":\"usage\",\"data\":{\"groups\":["
                + "{\"name\":\"Gemini Models\",\"buckets\":["
                + "{\"id\":\"gemini-weekly\",\"name\":\"Weekly Limit Remaining\",\"window\":\"weekly\",\"remaining_fraction\":0.3786790668964386,\"reset_time\":\"2026-12-21T20:28:28Z\"},"
                + "{\"id\":\"gemini-5h\",\"name\":\"Five Hour Limit Remaining\",\"window\":\"5h\",\"remaining_fraction\":0.4939245283603668,\"reset_time\":\"2026-12-16T17:12:02Z\"}"
                + "]},"
                + "{\"name\":\"Claude and GPT models\",\"buckets\":["
                + "{\"id\":\"3p-weekly\",\"name\":\"Weekly Limit Remaining\",\"window\":\"weekly\",\"remaining_fraction\":0.5,\"reset_time\":\"2026-12-20T16:43:12Z\"},"
                + "{\"id\":\"3p-5h\",\"name\":\"Five Hour Limit Remaining\",\"window\":\"5h\",\"remaining_fraction\":1}"
                + "]}]}}}";
            DateTime now = new DateTime(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);
            AntigravityQuota quota = QuotaCollector.ParseAntigravityUsageJson(sample, now);
            AssertTrue(quota.Ok, "Antigravity should be Ok");
            AssertEqualString("ready", quota.State, "Antigravity state");
            AssertEqualString("agy_cli", quota.Source, "Antigravity source");
            AssertTrue(quota.Gemini != null, "Gemini group should exist");
            AssertTrue(quota.ThirdParty != null, "ThirdParty group should exist");
            AssertTrue(quota.Gemini.FiveHour != null, "Gemini FiveHour should exist");
            AssertTrue(quota.Gemini.Weekly != null, "Gemini Weekly should exist");
            AssertTrue(quota.ThirdParty.FiveHour != null, "3P FiveHour should exist");
            AssertTrue(quota.ThirdParty.Weekly != null, "3P Weekly should exist");

            AssertEqualDouble(49.4, quota.Gemini.FiveHour.RemainingPercent, 0.05, "Gemini 5h remaining");
            AssertEqualDouble(50.6, quota.Gemini.FiveHour.UsedPercent, 0.05, "Gemini 5h used");
            AssertEqualDouble(37.9, quota.Gemini.Weekly.RemainingPercent, 0.05, "Gemini weekly remaining");
            AssertEqualDouble(62.1, quota.Gemini.Weekly.UsedPercent, 0.05, "Gemini weekly used");
            AssertEqualString("2026-12-21T20:28:28Z", quota.Gemini.Weekly.ResetAt, "Gemini weekly reset ISO");
            AssertTrue(quota.Gemini.FiveHour.ResetInSeconds.HasValue, "Gemini 5h countdown should exist");
            AssertEqualString("2小时12分钟", quota.Gemini.FiveHour.ResetInTextZh, "Gemini 5h zh countdown");
            AssertEqualString("2h 12m", quota.Gemini.FiveHour.ResetInTextEn, "Gemini 5h en countdown");
            AssertEqualString("5天5小时", quota.Gemini.Weekly.ResetInTextZh, "Gemini weekly zh countdown");
            AssertEqualString("5d 5h", quota.Gemini.Weekly.ResetInTextEn, "Gemini weekly en countdown");

            AssertEqualDouble(50.0, quota.ThirdParty.Weekly.RemainingPercent, 0.05, "3P weekly remaining");
            AssertEqualDouble(50.0, quota.ThirdParty.Weekly.UsedPercent, 0.05, "3P weekly used");
            AssertEqualString("2026-12-20T16:43:12Z", quota.ThirdParty.Weekly.ResetAt, "3P weekly reset ISO");
            AssertEqualDouble(100.0, quota.ThirdParty.FiveHour.RemainingPercent, 0.05, "3P 5h remaining");
            AssertEqualDouble(0.0, quota.ThirdParty.FiveHour.UsedPercent, 0.05, "3P 5h used");
            AssertTrue(quota.ThirdParty.FiveHour.ResetAt == null, "3P 5h reset should be null when absent");
            AssertTrue(!quota.ThirdParty.FiveHour.ResetInSeconds.HasValue, "3P 5h countdown should be null when absent");
        }

        private static void TestCodexLiveParsing()
        {
            string response = "{\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{\"rateLimits\":{\"limitId\":\"codex\",\"primary\":{\"usedPercent\":99.0,\"windowDurationMins\":300,\"resetsAt\":1797441816},\"secondary\":{\"usedPercent\":27.0,\"windowDurationMins\":10080,\"resetsAt\":1797969530},\"planType\":\"plus\"}}}";
            DateTime now = new DateTime(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);
            CodexQuota quota = QuotaCollector.ParseCodexLiveResponse(response, true, now);
            AssertTrue(quota.Ok, "Codex live should be Ok");
            AssertEqualString("ready", quota.State, "Codex live state");
            AssertEqualString("live", quota.Source, "Codex live source");
            AssertTrue(quota.ProcessRunning, "Codex live ProcessRunning");
            AssertEqualString("plus", quota.PlanType, "Codex plan type");
            AssertTrue(quota.FiveHour != null, "Codex FiveHour should exist");
            AssertTrue(quota.Weekly != null, "Codex Weekly should exist");
            AssertEqualDouble(1.0, quota.FiveHour.RemainingPercent, 0.05, "Codex 5h remaining");
            AssertEqualDouble(99.0, quota.FiveHour.UsedPercent, 0.05, "Codex 5h used");
            AssertEqualDouble(73.0, quota.Weekly.RemainingPercent, 0.05, "Codex weekly remaining");
            AssertEqualDouble(27.0, quota.Weekly.UsedPercent, 0.05, "Codex weekly used");
            AssertTrue(!string.IsNullOrEmpty(quota.FiveHour.ResetAt), "Codex 5h reset ISO should exist");
            AssertTrue(quota.FiveHour.ResetInSeconds.HasValue, "Codex 5h countdown should exist");
            AssertTrue(quota.Weekly.ResetInSeconds.HasValue, "Codex weekly countdown should exist");

            string snakeCaseResponse = "{\"id\":2,\"result\":{\"rate_limits\":{\"primary\":{\"used_percent\":40.0,\"window_minutes\":300,\"resets_at\":1797441816},\"secondary\":{\"used_percent\":10.0,\"window_minutes\":10080,\"resets_at\":1797969530},\"plan_type\":\"pro\"}}}";
            CodexQuota snakeQuota = QuotaCollector.ParseCodexLiveResponse(snakeCaseResponse, false, now);
            AssertTrue(snakeQuota.Ok, "Codex snake_case live should be Ok");
            AssertEqualString("pro", snakeQuota.PlanType, "Codex snake_case plan");
            AssertEqualDouble(60.0, snakeQuota.FiveHour.RemainingPercent, 0.05, "Codex snake_case 5h remaining");
            AssertEqualDouble(90.0, snakeQuota.Weekly.RemainingPercent, 0.05, "Codex snake_case weekly remaining");

            string errorResponse = "{\"jsonrpc\":\"2.0\",\"id\":2,\"error\":{\"code\":-32603,\"message\":\"boom\"}}";
            CodexQuota errorQuota = QuotaCollector.ParseCodexLiveResponse(errorResponse, true, now);
            AssertTrue(!errorQuota.Ok, "Codex RPC error should fail");
            AssertEqualString("rpc_error", errorQuota.ErrorCode, "Codex RPC error code");
            AssertEqualString("Codex app-server rejected the rate limits request", errorQuota.Error,
                "Codex RPC diagnostics omit remote text");
        }

        private static void TestCodexSessionParsing()
        {
            string line = "{\"timestamp\":\"2026-12-16T15:22:45.020Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"info\":{\"total_tokens\":1215167},\"rate_limits\":{\"limit_id\":\"codex\",\"primary\":{\"used_percent\":99.0,\"window_minutes\":300,\"resets_at\":1797441816},\"secondary\":{\"used_percent\":27.0,\"window_minutes\":10080,\"resets_at\":1797969530},\"credits\":{\"has_credits\":false,\"unlimited\":false,\"balance\":\"0\"},\"plan_type\":\"plus\"}}}";
            DateTime now = new DateTime(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);
            CodexQuota quota = QuotaCollector.ParseCodexSessionJsonlLine(line, true, now);
            AssertTrue(quota.Ok, "Codex session should be Ok");
            AssertEqualString("ready", quota.State, "Codex session state");
            AssertEqualString("session_cache", quota.Source, "Codex session source");
            AssertEqualString("plus", quota.PlanType, "Codex session plan");
            AssertEqualString("2026-12-16T15:22:45.020Z", quota.SessionTimestamp, "Codex session timestamp");
            AssertEqualDouble(1.0, quota.FiveHour.RemainingPercent, 0.05, "Codex session 5h remaining");
            AssertEqualDouble(99.0, quota.FiveHour.UsedPercent, 0.05, "Codex session 5h used");
            AssertEqualDouble(73.0, quota.Weekly.RemainingPercent, 0.05, "Codex session weekly remaining");
            AssertEqualDouble(27.0, quota.Weekly.UsedPercent, 0.05, "Codex session weekly used");
            AssertEqualString("2026-12-16T17:23:36Z", quota.FiveHour.ResetAt, "Codex session 5h reset UTC");
            AssertEqualString("2026-12-22T19:58:50Z", quota.Weekly.ResetAt, "Codex session weekly reset UTC");
        }

        private static void TestDeepSeekProbeParsing()
        {
            string stdout = "some noise\n__DSH_BALANCE_JSON__{\"status\":\"ready\",\"value\":[{\"currency\":\"USD\",\"balance\":\"0E-16\"},{\"currency\":\"CNY\",\"balance\":\"7.7906718800000000\"}],\"bonusWallets\":[{\"currency\":\"USD\",\"balance\":\"0\"}]}\n";
            DeepSeekQuota quota = QuotaCollector.ParseDshBalanceOutput(stdout);
            AssertTrue(quota.Ok, "DeepSeek probe should be Ok");
            AssertEqualString("ready", quota.State, "DeepSeek state");
            AssertEqualString("dsh_account", quota.Source, "DeepSeek source");
            AssertEqualString("CNY", quota.PrimaryCurrency, "DeepSeek primary currency");
            AssertEqualDouble(7.79067188, quota.ToppedUpBalance, 1e-9, "DeepSeek topped-up balance");
            AssertEqualDouble(0.0, quota.BonusBalance, 1e-9, "DeepSeek bonus balance");
            AssertEqualDouble(7.79067188, quota.TotalBalance, 1e-9, "DeepSeek total balance");
            AssertTrue(quota.NormalWallets != null && quota.NormalWallets.Count == 2, "DeepSeek normal wallets count");
            AssertTrue(quota.BonusWallets != null && quota.BonusWallets.Count == 1, "DeepSeek bonus wallets count");
            AssertEqualDouble(0.0, FindWallet(quota.NormalWallets, "USD"), 1e-12, "DeepSeek exponent zero normalized");
            AssertEqualDouble(0.0, FindWallet(quota.BonusWallets, "USD"), 1e-12, "DeepSeek bonus USD zero");

            string bonusPayload = "{\"status\":\"ready\",\"value\":[{\"currency\":\"CNY\",\"balance\":\"10.5\"},{\"currency\":\"CNY\",\"balance\":\"2.25\"},{\"currency\":\"USD\",\"balance\":\"1E-10\"}],\"bonusWallets\":[{\"currency\":\"CNY\",\"balance\":\"1.0\"},{\"currency\":\"CNY\",\"balance\":\"0.5\"},{\"currency\":\"USD\",\"balance\":\"0E-16\"}]}";
            DeepSeekQuota bonusQuota = QuotaCollector.ParseDshBalancePayload(bonusPayload);
            AssertTrue(bonusQuota.Ok, "DeepSeek bonus payload should be Ok");
            AssertEqualString("CNY", bonusQuota.PrimaryCurrency, "DeepSeek bonus primary currency");
            AssertEqualDouble(12.75, bonusQuota.ToppedUpBalance, 1e-9, "DeepSeek summed normal balance");
            AssertEqualDouble(1.5, bonusQuota.BonusBalance, 1e-9, "DeepSeek summed bonus balance");
            AssertEqualDouble(14.25, bonusQuota.TotalBalance, 1e-9, "DeepSeek combined total balance");
            AssertEqualDouble(0.0, FindWallet(bonusQuota.NormalWallets, "USD"), 1e-12, "DeepSeek tiny balance treated as zero");

            string snakeCase = bonusPayload.Replace("\"value\"", "\"normal_wallets\"").Replace("\"bonusWallets\"", "\"bonus_wallets\"");
            DeepSeekQuota snakeCaseQuota = QuotaCollector.ParseDshBalancePayload(snakeCase);
            AssertTrue(snakeCaseQuota.Ok, "DeepSeek snake-case probe wallets should be ready");
            AssertEqualDouble(14.25, snakeCaseQuota.TotalBalance, 1e-9, "DeepSeek snake-case total");
            foreach (string invalid in new[] { "\"bad\"", "null", "true", "\"NaN\"", "\"Infinity\"" })
            {
                AssertTrue(!QuotaCollector.ParseDshBalancePayload(snakeCase.Replace("\"10.5\"", invalid)).Ok,
                    "Malformed normal probe wallet must fail");
                AssertTrue(!QuotaCollector.ParseDshBalancePayload(snakeCase.Replace("\"1.0\"", invalid)).Ok,
                    "Malformed bonus probe wallet must fail");
            }

            DeepSeekQuota nullQuota = QuotaCollector.ParseDshBalancePayload("null");
            AssertTrue(!nullQuota.Ok, "DeepSeek null payload should fail");
            AssertEqualString("not_authenticated", nullQuota.ErrorCode, "DeepSeek null payload error code");

            DeepSeekQuota errorQuota = QuotaCollector.ParseDshBalancePayload("{\"status\":\"error\",\"message\":\"login required\"}");
            AssertTrue(!errorQuota.Ok, "DeepSeek error payload should fail");
            AssertEqualString("not_authenticated", errorQuota.ErrorCode, "DeepSeek error payload error code");
            AssertEqualString("DeepSeek account is not authenticated", errorQuota.Error, "DeepSeek error diagnostics omit remote text");
        }

        private static void TestDeepSeekApiParsing()
        {
            string json = "{\"is_available\":true,\"balance_infos\":[{\"currency\":\"CNY\",\"total_balance\":\"110.00\",\"granted_balance\":\"10.00\",\"topped_up_balance\":\"100.00\"},{\"currency\":\"USD\",\"total_balance\":\"0.00\",\"granted_balance\":\"0.00\",\"topped_up_balance\":\"0.00\"}]}";
            DeepSeekQuota quota = QuotaCollector.ParseDeepSeekApiBalanceJson(json);
            AssertTrue(quota.Ok, "DeepSeek API response should be Ok");
            AssertEqualString("ready", quota.State, "DeepSeek API state");
            AssertEqualString("api_key", quota.Source, "DeepSeek API source");
            AssertEqualString("CNY", quota.PrimaryCurrency, "DeepSeek API primary currency");
            AssertEqualDouble(110.0, quota.TotalBalance, 1e-9, "DeepSeek API total balance");
            AssertEqualDouble(100.0, quota.ToppedUpBalance, 1e-9, "DeepSeek API topped-up balance");
            AssertEqualDouble(10.0, quota.BonusBalance, 1e-9, "DeepSeek API bonus balance");
            AssertTrue(quota.NormalWallets != null && quota.NormalWallets.Count == 2, "DeepSeek API normal wallets");
            AssertTrue(quota.BonusWallets != null && quota.BonusWallets.Count == 2, "DeepSeek API bonus wallets");
            AssertEqualDouble(10.0, FindWallet(quota.BonusWallets, "CNY"), 1e-9, "DeepSeek API CNY bonus wallet");
            AssertEqualDouble(100.0, FindWallet(quota.NormalWallets, "CNY"), 1e-9, "DeepSeek API CNY normal wallet");

            DeepSeekQuota empty = QuotaCollector.ParseDeepSeekApiBalanceJson("{\"is_available\":false}");
            AssertTrue(!empty.Ok, "DeepSeek API empty response should fail");
            AssertEqualString("not_authenticated", empty.ErrorCode, "DeepSeek API empty error code");
        }

        private static void TestCountdownFormatting()
        {
            AssertEqualString("即将刷新", QuotaCollector.FormatCountdownZh(0), "zh zero");
            AssertEqualString("即将刷新", QuotaCollector.FormatCountdownZh(59), "zh 59s");
            AssertEqualString("Refreshing", QuotaCollector.FormatCountdownEn(0), "en zero");
            AssertEqualString("Refreshing", QuotaCollector.FormatCountdownEn(59), "en 59s");
            AssertEqualString("1分钟", QuotaCollector.FormatCountdownZh(60), "zh 1m");
            AssertEqualString("1m", QuotaCollector.FormatCountdownEn(60), "en 1m");
            AssertEqualString("59分钟", QuotaCollector.FormatCountdownZh(59 * 60), "zh 59m");
            AssertEqualString("59m", QuotaCollector.FormatCountdownEn(59 * 60), "en 59m");
            AssertEqualString("1小时", QuotaCollector.FormatCountdownZh(3600), "zh 1h");
            AssertEqualString("1h", QuotaCollector.FormatCountdownEn(3600), "en 1h");
            AssertEqualString("1小时59分钟", QuotaCollector.FormatCountdownZh(1 * 3600 + 59 * 60), "zh 1h59m");
            AssertEqualString("1h 59m", QuotaCollector.FormatCountdownEn(1 * 3600 + 59 * 60), "en 1h59m");
            AssertEqualString("1天", QuotaCollector.FormatCountdownZh(86400), "zh 1d");
            AssertEqualString("1d", QuotaCollector.FormatCountdownEn(86400), "en 1d");
            AssertEqualString("6天2小时", QuotaCollector.FormatCountdownZh(6 * 86400 + 2 * 3600), "zh 6d2h");
            AssertEqualString("6d 2h", QuotaCollector.FormatCountdownEn(6 * 86400 + 2 * 3600), "en 6d2h");

            DateTime now = new DateTime(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);
            QuotaBucket soon = QuotaCollector.MakeBucket(80.0, "2026-12-16T14:59:30Z", now);
            AssertTrue(soon.ResetInSeconds.HasValue && soon.ResetInSeconds.Value == 0, "past reset clamped to zero");
            AssertEqualString("即将刷新", soon.ResetInTextZh, "past reset zh");
            AssertEqualString("Refreshing", soon.ResetInTextEn, "past reset en");
            AssertEqualString("2026-12-16T14:59:30Z", soon.ResetAt, "past reset normalized ISO");
        }

        private static void TestAntigravityHubParsing()
        {
            string body = "{\"response\":{\"groups\":["
                + "{\"displayName\":\"Gemini Models\",\"buckets\":["
                + "{\"window\":\"weekly\",\"remainingFraction\":0.75,\"resetTime\":\"2026-12-21T20:28:28Z\"},"
                + "{\"window\":\"5h\",\"remainingFraction\":1}]},"
                + "{\"displayName\":\"Claude and GPT models\",\"buckets\":["
                + "{\"window\":\"weekly\",\"remainingFraction\":0.5},{\"window\":\"5h\"}]}]}}";
            AntigravityQuota quota = QuotaCollector.ParseAntigravityHubJson(body, DateTime.UtcNow);
            AssertTrue(quota.Ok, "Hub response should be ready");
            AssertEqualString("agy_hub", quota.Source, "Hub source");
            AssertEqualDouble(75.0, quota.Gemini.Weekly.RemainingPercent, 1e-9, "Hub weekly remaining");
            AssertEqualDouble(0.0, quota.ThirdParty.FiveHour.RemainingPercent, 1e-9, "Omitted fraction defaults to zero");
            AssertTrue(!QuotaCollector.ParseAntigravityHubJson("{\"response\":{}}", DateTime.UtcNow).Ok,
                "A response without groups should fall back");
        }

        private static void TestDeepSeekAccountParsing()
        {
            string sample = new string('x', 8);
            string[] yaml =
            {
                "records:",
                "  deepseek-account-platform/device:",
                "    payload:",
                "      token: unrelated",
                "  'deepseek-account-platform/default':",
                "    kind: grant",
                "    payload:",
                "      unrelated:",
                "        token: nested",
                "      issuer: 'https://platform.deepseek.com'",
                "      token: '" + sample + "' # comment",
                "    token: sibling"
            };
            AssertTrue(QuotaCollector.ReadDeepSeekToken(yaml) == sample, "DeepSeek credential lookup path");
            foreach (string invalidIssuer in new[] { "https://private.example", "http://platform.deepseek.com",
                "https://platform.deepseek.com:8443", "https://platform.deepseek.com/other",
                "https://private.example@platform.deepseek.com", "https://platform.deepseek.com.private.example" })
            {
                string[] wrongOrigin = Array.ConvertAll(yaml, line => line.Replace("https://platform.deepseek.com", invalidIssuer));
                AssertTrue(QuotaCollector.ReadDeepSeekToken(wrongOrigin) == null, "Mismatched issuer must withhold the grant");
            }
            string[] missingIssuer = Array.FindAll(yaml, line => !line.TrimStart().StartsWith("issuer:", StringComparison.Ordinal));
            AssertTrue(QuotaCollector.ReadDeepSeekToken(missingIssuer) == null, "Missing issuer must withhold the grant");
            AssertTrue(QuotaCollector.ReadDeepSeekToken(new string[] { "records:", "  token: unrelated" }) == null,
                "Unrelated credentials are ignored");
            string body = "{\"code\":0,\"data\":{\"biz_code\":0,\"biz_data\":{"
                + "\"normal_wallets\":[{\"currency\":\"USD\",\"balance\":\"0E-16\"},{\"currency\":\"CNY\",\"balance\":\"7.5\"}],"
                + "\"bonus_wallets\":[{\"currency\":\"CNY\",\"balance\":\"1.25\"}]}}}";
            DeepSeekQuota quota = QuotaCollector.ParseDeepSeekAccountJson(body);
            AssertTrue(quota.Ok, "Platform wallets should be ready");
            AssertEqualDouble(7.5, quota.ToppedUpBalance, 1e-9, "Platform normal wallet");
            AssertEqualDouble(1.25, quota.BonusBalance, 1e-9, "Platform bonus wallet");
            AssertEqualDouble(8.75, quota.TotalBalance, 1e-9, "Platform combined balance");
            AssertTrue(!QuotaCollector.ParseDeepSeekAccountJson(body.Replace("\"biz_code\":0", "\"biz_code\":1")).Ok,
                "Platform business rejection should fall back");
        }

        private static void TestInvalidDeepSeekWalletAmounts()
        {
            string body = "{\"code\":0,\"data\":{\"biz_code\":0,\"biz_data\":{"
                + "\"normal_wallets\":[{\"currency\":\"USD\",\"balance\":\"7.5\"},{\"currency\":\"CNY\",\"balance\":\"1.5\"}],"
                + "\"bonus_wallets\":[{\"currency\":\"CNY\",\"balance\":\"1.25\"}]}}}";
            foreach (string invalid in new[] { "\"bad\"", "null", "true", "{}", "\"NaN\"", "\"Infinity\"", "\"1e9999\"" })
            {
                DeepSeekQuota normal = QuotaCollector.ParseDeepSeekAccountJson(body.Replace("\"1.5\"", invalid));
                DeepSeekQuota bonus = QuotaCollector.ParseDeepSeekAccountJson(body.Replace("\"1.25\"", invalid));
                AssertTrue(!normal.Ok && normal.ErrorCode == "parse_failed", "Malformed normal wallet must fail");
                AssertTrue(!bonus.Ok && bonus.ErrorCode == "parse_failed", "Malformed bonus wallet must fail");
            }
            AssertTrue(!QuotaCollector.ParseDeepSeekAccountJson(body.Replace(",\"balance\":\"1.5\"", "")).Ok,
                "Missing wallet amount must fail");
        }

        private static void TestDeepSeekProbeUpgrade()
        {
            string root = CreateProbeTestDirectory();
            string installation = Path.Combine(root, "installation");
            string probes = Path.Combine(installation, "probes");
            string fallback = Path.Combine(root, "embedded");
            string patch = "dsh-balance-patch.yml";
            string script = "dsh-balance-probe.mjs";
            try
            {
                Directory.CreateDirectory(probes);
                Directory.CreateDirectory(fallback);
                foreach (string dir in new[] { probes, fallback })
                {
                    File.WriteAllText(Path.Combine(dir, patch), "- id: mcp-manager\n  disabled: false\n");
                    File.WriteAllText(Path.Combine(dir, script), "// old probe");
                }
                File.SetAttributes(Path.Combine(probes, patch), FileAttributes.ReadOnly);
                File.SetAttributes(Path.Combine(probes, script), FileAttributes.ReadOnly);

                string actual = SettingsStore.ResolveProbesReadyCore(installation, fallback);
                AssertTrue(!string.Equals(Path.Combine(probes, patch), actual, StringComparison.OrdinalIgnoreCase),
                    "Old side-by-side probes should be skipped");
                string actualScript = Path.Combine(Path.GetDirectoryName(actual), script);
                AssertTrue(File.ReadAllText(actual).Replace("\r\n", "\n").Contains("- id: mcp-manager\n  disabled: true"),
                    "Selected patch should disable mcp-manager");
                AssertTrue(File.ReadAllText(actualScript).Contains("normal_wallets"),
                    "Selected script should be current");

                ClearTestReadOnly(Path.Combine(probes, patch));
                File.Copy(actual, Path.Combine(probes, patch), true);
                AssertEqualString(actual, SettingsStore.ResolveProbesReadyCore(installation, fallback),
                    "An updated patch alone should not accept a stale script");
                ClearTestReadOnly(Path.Combine(probes, script));
                File.Copy(actualScript, Path.Combine(probes, script), true);
                AssertEqualString(Path.Combine(probes, patch), SettingsStore.ResolveProbesReadyCore(installation, fallback),
                    "Matching side-by-side templates should be accepted");
            }
            finally
            {
                foreach (string dir in new[] { probes, fallback })
                {
                    if (Directory.Exists(dir))
                    {
                        ClearTestReadOnly(Path.Combine(dir, patch));
                        ClearTestReadOnly(Path.Combine(dir, script));
                        File.Delete(Path.Combine(dir, patch));
                        File.Delete(Path.Combine(dir, script));
                        Directory.Delete(dir);
                    }
                }
                if (Directory.Exists(installation)) { Directory.Delete(installation); }
                if (Directory.Exists(root)) { Directory.Delete(root); }
            }
        }

        private static void TestCommandCodeBillingParsing()
        {
            DateTime now = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            long nowMs = (long)(now - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            string fiveReset = (nowMs + 3L * 3600L * 1000L).ToString(CultureInfo.InvariantCulture);
            string weekReset = (nowMs + 6L * 86400L * 1000L).ToString(CultureInfo.InvariantCulture);
            string periodEnd = (nowMs + 20L * 86400L * 1000L).ToString(CultureInfo.InvariantCulture);
            string credits = "{\"credits\":{\"monthlyCredits\":42.5,\"purchasedCredits\":10,\"freeCredits\":2.5,"
                + "\"planId\":\"individual-goat-v1\"},"
                + "\"windowLimits\":{\"limited\":true,"
                + "\"fiveHour\":{\"used\":76,\"cap\":90,\"exceeded\":false,\"resetAt\":" + fiveReset + "},"
                + "\"weekly\":{\"used\":170,\"cap\":180,\"exceeded\":false,\"resetAt\":" + weekReset + "}}}";
            string subscriptions = "{\"data\":{\"planId\":\"individual-goat-v1\",\"status\":\"active\","
                + "\"currentPeriodEnd\":" + periodEnd + "}}";

            CommandCodeQuota quota = QuotaCollector.ParseCommandCodeBilling(credits, subscriptions, now);
            AssertTrue(quota.Ok, "Command Code billing should be ready");
            AssertEqualString("ready", quota.State, "Command Code state");
            AssertEqualString("GOAT", quota.PlanName, "Command Code plan name");
            AssertEqualString("active", quota.PlanStatus, "Command Code plan status");
            AssertEqualDouble(42.5, quota.MonthlyCredits, 1e-9, "Command Code monthly credits");
            AssertEqualDouble(10.0, quota.PurchasedCredits, 1e-9, "Command Code purchased credits");
            AssertEqualDouble(2.5, quota.FreeCredits, 1e-9, "Command Code free credits");
            AssertTrue(quota.HasCreditsInfo, "Command Code credits should be reported");
            AssertTrue(quota.FiveHour != null && quota.Weekly != null, "Command Code both windows");
            AssertEqualDouble(15.6, quota.FiveHour.RemainingPercent, 0.05, "Command Code 5h remaining %");
            AssertEqualDouble(5.6, quota.Weekly.RemainingPercent, 0.05, "Command Code weekly remaining %");
            AssertTrue(quota.FiveHour.ResetInSeconds.HasValue && quota.FiveHour.ResetInSeconds.Value > 0,
                "Command Code 5h reset countdown");
            AssertTrue(quota.DaysLeft.HasValue && quota.DaysLeft.Value == 20, "Command Code renewal days");

            AssertEqualString("GOAT", QuotaCollector.ResolveCommandCodePlanName("individual_goat_v1"),
                "Underscores normalize to hyphens");
            AssertEqualString("Pro", QuotaCollector.ResolveCommandCodePlanName("individual-pro-v1"),
                "Longest plan prefix wins");
            AssertEqualString("enterprise-custom", QuotaCollector.ResolveCommandCodePlanName("enterprise_custom"),
                "Unknown plan id stays readable");

            CommandCodeQuota exhausted = QuotaCollector.ParseCommandCodeBilling(
                credits.Replace("\"exceeded\":false", "\"exceeded\":true"), "", now);
            AssertTrue(exhausted.Ok && exhausted.FiveHour != null, "Exhausted window should still parse");
            AssertEqualDouble(0.0, exhausted.FiveHour.RemainingPercent, 1e-9, "Exceeded window clamps to zero");
        }

        private static void TestCommandCodeKeyParsing()
        {
            string key = "user_abcdefghijklmnop123456";
            string[] inline = { "version: 2", "records:", "refs:", "  GEMLATCH_MCP_URL: http://127.0.0.1:1", "  COMMANDCODE_API_KEY: " + key };
            AssertEqualString(key, QuotaCollector.ReadCommandCodeKeyFromDshCredentials(inline),
                "Inline DSH credential");

            string[] quoted = { "refs:", "  COMMANDCODE_API_KEY: '" + key + "' # DSH" };
            AssertEqualString(key, QuotaCollector.ReadCommandCodeKeyFromDshCredentials(quoted),
                "Quoted DSH credential");

            string recordKey = "user_recordsecret12345678";
            string[] referenced =
            {
                "records:",
                "  abc-123:",
                "    kind: secret",
                "    payload:",
                "      secret: " + recordKey,
                "refs:",
                "  COMMANDCODE_API_KEY: abc-123"
            };
            AssertEqualString(recordKey, QuotaCollector.ReadCommandCodeKeyFromDshCredentials(referenced),
                "DSH credential record reference");

            AssertTrue(QuotaCollector.ReadCommandCodeKeyFromDshCredentials(
                new string[] { "refs:", "  COMMANDCODE_API_KEY: two words here" }) == null,
                "Whitespace in a credential must be rejected");
            AssertTrue(QuotaCollector.ReadCommandCodeKeyFromDshCredentials(
                new string[] { "refs:", "  OTHER_KEY: " + key }) == null,
                "Only COMMANDCODE_API_KEY is read");

            string auth = "{\"apiKey\":\"" + key + "\",\"userName\":\"user\",\"authenticatedAt\":\"2026-12-18T00:00:00Z\"}";
            AssertEqualString(key, QuotaCollector.ReadCommandCodeKeyFromCliAuth(auth), "CLI auth.json key");
            AssertTrue(QuotaCollector.ReadCommandCodeKeyFromCliAuth("{\"apiKey\":\"short\"}") == null,
                "Short CLI key must be rejected");
            AssertTrue(QuotaCollector.ReadCommandCodeKeyFromCliAuth("not-json") == null,
                "Malformed auth.json must be rejected");
            AssertEqualString(key, QuotaCollector.NormalizeCommandCodeKey("Bearer " + key), "Bearer prefix is stripped");
        }

        private static void TestCommandCodeBillingRejectsUnusable()
        {
            DateTime now = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            CommandCodeQuota empty = QuotaCollector.ParseCommandCodeBilling("{}", "", now);
            AssertTrue(!empty.Ok && empty.State == "error", "Empty billing payload must be an error");
            AssertEqualString("invalid_response", empty.ErrorCode, "Empty billing payload code");

            CommandCodeQuota malformed = QuotaCollector.ParseCommandCodeBilling("not json", "", now);
            AssertTrue(!malformed.Ok && malformed.ErrorCode == "parse_failed", "Malformed JSON must fail");

            CommandCodeQuota uncapped = QuotaCollector.ParseCommandCodeBilling(
                "{\"credits\":{\"monthlyCredits\":5},\"windowLimits\":{\"fiveHour\":{\"used\":0,\"cap\":0}}}", "", now);
            AssertTrue(uncapped.Ok && uncapped.FiveHour == null, "A zero-cap window must not render as 0%");
            CommandCodeQuota windows = QuotaCollector.ParseCommandCodeBilling(
                "{\"windowLimits\":{\"weekly\":{\"used\":50,\"cap\":100,\"resetAt\":0}}}", "", now);
            AssertTrue(windows.Ok && windows.Weekly != null && windows.Weekly.RemainingPercent == 50.0,
                "A window without a reset time still reports its percentage");
            AssertTrue(windows.Weekly.ResetInSeconds == null, "A missing reset time has no countdown");
        }

        private static string CreateProbeTestDirectory()
        {
            foreach (string parent in new[] { Path.GetTempPath(), Environment.CurrentDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
            {
                if (string.IsNullOrEmpty(parent))
                {
                    continue;
                }
                string root = Path.Combine(parent, "TriQuotaWidget-test-" + Guid.NewGuid().ToString("N"));
                bool writable = false;
                try
                {
                    Directory.CreateDirectory(root);
                    ClearTestReadOnly(root);
                    using (new FileStream(Path.Combine(root, "write-check"), FileMode.CreateNew, FileAccess.Write,
                        FileShare.None, 1, FileOptions.DeleteOnClose))
                    {
                    }
                    writable = true;
                    return root;
                }
                catch (UnauthorizedAccessException)
                {
                    // Retry under the next writable location.
                }
                catch (IOException)
                {
                    // The configured temporary path may be unavailable.
                }
                finally
                {
                    if (!writable)
                    {
                        try { Directory.Delete(root); } catch (Exception) { }
                    }
                }
            }
            throw new IOException("No writable directory for the DeepSeek probe fixture");
        }

        private static void ClearTestReadOnly(string path)
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }
            }
        }

        private static void TestMonitoringSettings()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            AppSettings settings = serializer.Deserialize<AppSettings>("{\"RefreshIntervalSeconds\":30}");
            AssertTrue(settings.AutoRefreshEnabled && settings.AntigravityEnabled
                && settings.CodexEnabled && settings.DeepSeekEnabled && settings.CommandCodeEnabled,
                "Existing settings default to enabled");
            settings.AutoRefreshEnabled = false;
            settings.AntigravityEnabled = false;
            settings.CodexEnabled = false;
            settings.DeepSeekEnabled = false;
            settings.CommandCodeEnabled = false;
            settings = serializer.Deserialize<AppSettings>(serializer.Serialize(settings));
            AssertTrue(!settings.AutoRefreshEnabled && !settings.AntigravityEnabled
                && !settings.CodexEnabled && !settings.DeepSeekEnabled && !settings.CommandCodeEnabled,
                "Switch settings round trip");
            using (QuotaCollector collector = new QuotaCollector())
            {
                TriQuotaSnapshot result = collector.CollectAsync(settings, true, true).GetAwaiter().GetResult();
                AssertTrue(result.Antigravity == null && result.Codex == null && result.DeepSeek == null,
                    "A forced manual refresh respects provider switches");
            }
        }

        private static void TestSettingsAndAutoStartHelpers()
        {
            string cmdVisible = SettingsStore.BuildAutoStartCommand(@"C:\Tools\TriQuotaWidget\TriQuotaWidget.exe");
            AssertEqualString("\"C:\\Tools\\TriQuotaWidget\\TriQuotaWidget.exe\"", cmdVisible,
                "Auto-start command should launch visible standalone exe without --tray");
            string cmdSpaces = SettingsStore.BuildAutoStartCommand(@"D:\My Apps\Tri Quota\TriQuotaWidget.exe");
            AssertEqualString("\"D:\\My Apps\\Tri Quota\\TriQuotaWidget.exe\"", cmdSpaces,
                "Auto-start command should quote paths containing spaces");
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            AppSettings legacy = serializer.Deserialize<AppSettings>(
                "{\"Left\":200,\"Top\":120,\"Width\":600,\"Height\":58,\"CompactMode\":true,\"Opacity\":0.96,\"Topmost\":true}");
            AssertTrue(legacy.Topmost && legacy.CompactMode, "Legacy settings preserved");
        }

        private static double FindWallet(List<WalletItem> wallets, string currency)
        {
            if (wallets == null)
            {
                throw new Exception("Wallet list is null");
            }
            for (int i = 0; i < wallets.Count; i++)
            {
                WalletItem item = wallets[i];
                if (item != null && string.Equals(item.Currency, currency, StringComparison.OrdinalIgnoreCase))
                {
                    return item.Balance;
                }
            }
            throw new Exception("Wallet not found: " + currency);
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception("Assertion failed: " + message);
            }
        }

        private static void AssertEqualString(string expected, string actual, string message)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new Exception("Assertion failed: " + message + " (expected '" + (expected != null ? expected : "<null>") + "', actual '" + (actual != null ? actual : "<null>") + "')");
            }
        }

        private static void AssertEqualDouble(double expected, double actual, double tolerance, string message)
        {
            if (double.IsNaN(actual) || double.IsInfinity(actual) || Math.Abs(expected - actual) > tolerance)
            {
                throw new Exception("Assertion failed: " + message + " (expected " + expected.ToString("R", CultureInfo.InvariantCulture) + ", actual " + actual.ToString("R", CultureInfo.InvariantCulture) + ")");
            }
        }
    }
}
