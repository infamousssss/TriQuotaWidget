using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace TriQuotaWidget
{
    public static class SettingsStore
    {
        private const string AppFolderName = "TriQuotaWidget";
        private const string AutoStartValueName = "TriQuotaWidget";
        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static readonly object ProbeLock = new object();
        private static volatile string _lastSaveError;

        private const string EmbeddedProbeMjs =
@"export const name = 'tri-quota-balance-probe';
export const inject = ['deepseekAccount'];

export function apply(ctx) {
  (async () => {
    try {
      const client = {
        version: '1.0.0',
        locale: 'zh-CN',
        timezoneOffsetSeconds: -new Date().getTimezoneOffset() * 60,
      };
      const result = await ctx.deepseekAccount.getBalance(client);
      const details = result?.value;
      const normal = Array.isArray(details) ? details : result?.normal_wallets ?? details?.normal_wallets;
      const bonus = [result?.bonusWallets, result?.bonus_wallets, details?.bonus_wallets]
        .find((items) => items !== undefined);
      const wallets = (items) => items.map(({ currency, balance }) => {
        const numeric = typeof balance === 'number' || (typeof balance === 'string'
          && /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(balance.trim()));
        if (typeof currency !== 'string' || !currency.trim() || !numeric || !Number.isFinite(Number(balance))) {
          throw new Error('Invalid wallet');
        }
        return { currency, balance };
      });
      const payload = result?.status === 'ready'
        ? { status: 'ready', value: wallets(normal), bonusWallets: wallets(bonus === undefined ? [] : bonus) }
        : { status: 'error' };
      process.stdout.write(`__DSH_BALANCE_JSON__${JSON.stringify(payload)}\n`);
      process.exit(0);
    } catch {
      process.stdout.write(`__DSH_BALANCE_JSON__${JSON.stringify({ status: 'error' })}\n`);
      process.exit(1);
    }
  })();
}
";

        private const string EmbeddedPatchYml =
@"- id: credentials
  disabled: false
- id: authorization
  disabled: false
- id: deepseek-account
  disabled: false
- id: deepseek-auth
  disabled: false
- id: headless-startup
  disabled: false
- id: timer
  disabled: false
- id: storage
  disabled: false
- id: storage-json
  disabled: false
- id: storage-domain
  disabled: false
- id: tool-plugin-manager
  disabled: true
- id: plugin-manager
  disabled: true
- id: mcp-manager
  disabled: true
- id: hmr
  disabled: true
- id: llm
  disabled: true
- id: deepseek-llm-api-extensions
  disabled: true
- id: session
  disabled: true
- id: session-log-deepseek
  disabled: true
- id: typert
  disabled: true
- id: typert-loader
  disabled: true
- id: typert-gateway
  disabled: true
- id: remote-access
  disabled: true
- id: session-title
  disabled: true
- id: session-title-llm
  disabled: true
- id: user-questions
  disabled: true
- id: agent
  disabled: true
- id: plugin-package-inventory-deepseek
  disabled: true
- id: agent-default-model
  disabled: true
- id: jobs
  disabled: true
- id: llm-retry
  disabled: true
- id: config-editor
  disabled: true
- id: settings
  disabled: true
- id: llm-pi-ai
  disabled: true
- id: session-persistence-jsonl
  disabled: true
- id: session-data-persisted
  disabled: true
- id: attachment-local
  disabled: true
- id: session-query-sqlite
  disabled: true
- id: working-directory
  disabled: true
- id: working-directory-context
  disabled: true
- id: session-projection
  disabled: true
- id: agent-preset-registry
  disabled: true
- id: session-projection-cache
  disabled: true
- id: otel
  disabled: true
- id: session-telemetry-otel
  disabled: true
- id: subprocess
  disabled: true
- id: cli-account
  disabled: true
- id: sandbox
  disabled: true
- id: sandbox-policy
  disabled: true
- id: bash-sandbox
  disabled: true
- id: pwsh-sandbox
  disabled: true
- id: approval
  disabled: true
- id: permission
  disabled: true
- id: shell-env
  disabled: true
- id: tool-bash
  disabled: true
- id: tool-pwsh
  disabled: true
- id: tool-jobs
  disabled: true
- id: fs-observation-policy
  disabled: true
- id: tool-fs
  disabled: true
- id: tool-fs-search
  disabled: true
- id: agent-instructions
  disabled: true
- id: skill
  disabled: true
- id: skill-filesystem
  disabled: true
- id: tool-skill
  disabled: true
- id: upstream-skills
  disabled: true
- id: commands
  disabled: true
- id: command-feedback
  disabled: true
- id: goal
  disabled: true
- id: goal-round-driver
  disabled: true
- id: command-goal
  disabled: true
- id: plan-mode
  disabled: true
- id: token-meter
  disabled: true
- id: compaction-basic
  disabled: true
- id: command-compact
  disabled: true
- id: subagent
  disabled: true
- id: agent-team
  disabled: true
- id: tool-agent-team
  disabled: true
- id: subagent-spawn-in-process
  disabled: true
- id: subagent-fork-in-process
  disabled: true
- id: tool-subagent-control
  disabled: true
- id: tool-subagent
  disabled: true
- id: tool-subagent-fork
  disabled: true
- id: ptc-runtime
  disabled: true
- id: workflow-ptc
  disabled: true
- id: tool-workflow
  disabled: true
- id: timeout-policy
  disabled: true
- id: spill-local
  disabled: true
- id: spill-policy
  disabled: true
- id: session-checkpoint-policy
  disabled: true
- id: tool-result-pruner
  disabled: true
- id: image-offload
  disabled: true
- id: tool-todo
  disabled: true
- id: tool-goal
  disabled: true
- id: repeat-tool-reminder
  disabled: true
- id: web
  disabled: true
- id: web-search-deepseek
  disabled: true
- id: web-deepseek-api
  disabled: true
- id: web-fetch-http
  disabled: true
- id: tool-web
  disabled: true
- id: mcp-resources
  disabled: true
- id: tools
  disabled: true
- id: tool-registry-native
  disabled: true
- id: tool-registry-ptc
  disabled: true
- id: system-prompt
  disabled: true
- id: agent-loop
  disabled: true
- id: fs-sandbox
  disabled: true
- id: llm-deepseek
  disabled: true
- id: llm-deepseek-account
  disabled: true
- id: headless-runner
  disabled: true
- insert:
    - id: tri-quota-balance-probe
      name: ./dsh-balance-probe.mjs
";

        public static string DataDirectory
        {
            get
            {
                string overrideDir = Environment.GetEnvironmentVariable("TRIQUOTA_DATA_DIR");
                if (!string.IsNullOrWhiteSpace(overrideDir))
                {
                    try
                    {
                        return Path.GetFullPath(overrideDir.Trim());
                    }
                    catch (Exception)
                    {
                    }
                }
                string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(local))
                {
                    local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                }
                return Path.Combine(local, AppFolderName);
            }
        }

        public static string LastSaveError
        {
            get { return _lastSaveError; }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(DataDirectory, "settings.json"); }
        }

        public static string ProbesDirectory
        {
            get { return Path.Combine(DataDirectory, "probes"); }
        }

        public static AppSettings Load()
        {
            try
            {
                string path = SettingsPath;
                if (!File.Exists(path))
                {
                    return new AppSettings();
                }
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
                {
                    return new AppSettings();
                }
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                AppSettings loaded = serializer.Deserialize<AppSettings>(json);
                if (loaded == null)
                {
                    return new AppSettings();
                }
                Normalize(loaded);
                return loaded;
            }
            catch (Exception)
            {
                return new AppSettings();
            }
        }

        public static bool Save(AppSettings settings)
        {
            try
            {
                if (settings == null)
                {
                    settings = new AppSettings();
                }
                string dir = DataDirectory;
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                string json = serializer.Serialize(settings);
                string path = SettingsPath;
                string tempPath = path + ".tmp";
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tempPath, path, null);
                    }
                    catch (Exception)
                    {
                        File.Copy(tempPath, path, true);
                        try { File.Delete(tempPath); } catch (Exception) { }
                    }
                }
                else
                {
                    File.Move(tempPath, path);
                }
                _lastSaveError = null;
                return true;
            }
            catch (Exception ex)
            {
                _lastSaveError = ex.GetType().Name + ": " + ex.Message;
                try
                {
                    string tempPath = SettingsPath + ".tmp";
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception)
                {
                    // Temporary cleanup is best effort.
                }
                return false;
            }
        }

        private static void Normalize(AppSettings settings)
        {
            if (settings.Language != "zh" && settings.Language != "en")
            {
                settings.Language = "zh";
            }
            if (settings.Width < 120)
            {
                settings.Width = 370;
            }
            if (settings.Height < 58)
            {
                settings.Height = 500;
            }
            if (settings.Opacity < 0.1 || settings.Opacity > 1.0)
            {
                settings.Opacity = 0.95;
            }
            if (settings.RefreshIntervalSeconds < 5 || settings.RefreshIntervalSeconds > 3600)
            {
                settings.RefreshIntervalSeconds = 60;
            }
        }

        public static string BuildAutoStartCommand(string exePath)
        {
            if (string.IsNullOrEmpty(exePath))
            {
                return null;
            }
            return "\"" + exePath.Trim() + "\"";
        }

        public static string GetAutoStartCommand()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false))
                {
                    if (key == null)
                    {
                        return null;
                    }
                    object value = key.GetValue(AutoStartValueName);
                    return value != null ? Convert.ToString(value) : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static bool IsAutoStartEnabled()
        {
            string currentExe = Program.ResolveCurrentExecutablePath();
            if (!string.IsNullOrEmpty(currentExe))
            {
                return IsAutoStartConfiguredForExe(currentExe);
            }
            return !string.IsNullOrEmpty(GetAutoStartCommand());
        }

        public static bool IsAutoStartConfiguredForExe(string exePath)
        {
            string expected = BuildAutoStartCommand(exePath);
            if (string.IsNullOrEmpty(expected))
            {
                return false;
            }
            string actual = GetAutoStartCommand();
            if (string.IsNullOrEmpty(actual))
            {
                return false;
            }
            return string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static bool SetAutoStart(bool enabled, string exePath)
        {
            try
            {
                if (enabled)
                {
                    string command = BuildAutoStartCommand(exePath);
                    if (string.IsNullOrEmpty(command))
                    {
                        return false;
                    }
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunRegistryKey))
                    {
                        if (key == null)
                        {
                            return false;
                        }
                        key.SetValue(AutoStartValueName, command, RegistryValueKind.String);
                        return true;
                    }
                }
                else
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true))
                    {
                        if (key != null)
                        {
                            key.DeleteValue(AutoStartValueName, false);
                        }
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static string EnsureProbesReady()
        {
            try
            {
                lock (ProbeLock)
                {
                    return ResolveProbesReadyCore(AppDomain.CurrentDomain.BaseDirectory, Path.Combine(ProbesDirectory, "v2"));
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static string ResolveProbesReadyCore(string baseDir, string fallbackDir)
        {
            if (string.IsNullOrEmpty(baseDir))
            {
                baseDir = Path.GetDirectoryName(typeof(SettingsStore).Assembly.Location);
            }
            if (!string.IsNullOrEmpty(baseDir))
            {
                DirectoryInfo dir = new DirectoryInfo(baseDir);
                for (int i = 0; i < 10 && dir != null; i++)
                {
                    string probes = Path.Combine(dir.FullName, "probes");
                    string candidate = Path.Combine(probes, "dsh-balance-patch.yml");
                    if (ProbeMatches(candidate, EmbeddedPatchYml)
                        && ProbeMatches(Path.Combine(probes, "dsh-balance-probe.mjs"), EmbeddedProbeMjs))
                    {
                        return candidate;
                    }
                    dir = dir.Parent;
                }
            }

            Directory.CreateDirectory(fallbackDir);
            string patchPath = Path.Combine(fallbackDir, "dsh-balance-patch.yml");
            string scriptPath = Path.Combine(fallbackDir, "dsh-balance-probe.mjs");
            WriteIfChanged(scriptPath, EmbeddedProbeMjs);
            WriteIfChanged(patchPath, EmbeddedPatchYml);
            return patchPath;
        }

        private static bool ProbeMatches(string path, string content)
        {
            try
            {
                return File.Exists(path) && File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n")
                    == content.Replace("\r\n", "\n");
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void WriteIfChanged(string path, string content)
        {
            if (ProbeMatches(path, content))
            {
                return;
            }

            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, content, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            catch (IOException)
            {
                if (!ProbeMatches(path, content))
                {
                    throw;
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }
}
