using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace TriQuotaWidget
{
    public partial class QuotaCollector
    {
        private static readonly HttpClient HubHttp = CreateProviderHttpClient(1500, false);
        private static readonly HttpClient PlatformHttp = CreateProviderHttpClient(8000);
        private static readonly Uri PlatformWalletUri = new Uri("https://platform.deepseek.com/api/v0/users/get_user_summary");

        private static HttpClient CreateProviderHttpClient(int timeoutMs, bool useProxy = true)
        {
            HttpClientHandler handler = new HttpClientHandler();
            handler.AllowAutoRedirect = false;
            handler.UseCookies = false;
            handler.UseProxy = useProxy;
            HttpClient client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromMilliseconds(timeoutMs);
            client.MaxResponseContentBufferSize = 1024 * 1024;
            return client;
        }

        private static AntigravityQuota QueryAntigravityHub(CancellationToken cancellation)
        {
            try
            {
                string path = Path.Combine(GetUserProfile(), ".gemini", "antigravity", "daemon");
                FileInfo[] hubs = new DirectoryInfo(path).GetFiles("hub_*.json");
                Array.Sort(hubs, (left, right) => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc));
                using (CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(4));
                    foreach (FileInfo hub in hubs)
                    {
                        if (deadline.IsCancellationRequested)
                        {
                            break;
                        }
                        try
                        {
                            Dictionary<string, object> record = new JavaScriptSerializer()
                                .DeserializeObject(File.ReadAllText(hub.FullName)) as Dictionary<string, object>;
                            int port;
                            string csrf = GetStringValue(record, new string[] { "csrfToken" });
                            if (!TryGetIntValue(record, new string[] { "httpPort" }, out port)
                                || port < 1 || port > 65535 || string.IsNullOrEmpty(csrf))
                            {
                                continue;
                            }
                            string url = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture)
                                + "/exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary";
                            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url))
                            {
                                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                                request.Content.Headers.ContentType.CharSet = null;
                                request.Headers.Add("connect-protocol-version", "1");
                                request.Headers.Add("x-codeium-csrf-token", csrf);
                                using (HttpResponseMessage response = HubHttp.SendAsync(request, deadline.Token).GetAwaiter().GetResult())
                                {
                                    if (response.IsSuccessStatusCode)
                                    {
                                        string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                                        AntigravityQuota quota = ParseAntigravityHubJson(body, DateTime.UtcNow);
                                        if (quota.Ok)
                                        {
                                            return quota;
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception)
                        {
                            // A stale hub or a file rewritten during startup can be skipped.
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Hub discovery is best effort.
            }
            return MakeAntigravityError("Antigravity quota hub unavailable", "hub_unavailable", "none");
        }

        private static DeepSeekQuota QueryDeepSeekAccount(CancellationToken cancellation)
        {
            try
            {
                string path = Path.Combine(GetUserProfile(), ".dsh", ".credentials.yaml");
                string token = File.Exists(path) ? ReadDeepSeekToken(File.ReadLines(path)) : null;
                if (string.IsNullOrEmpty(token))
                {
                    return MakeDeepSeekError("DeepSeek account is not authenticated", "not_authenticated", false, "none");
                }
                using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, PlatformWalletUri))
                {
                    request.Headers.Add("x-dsh-auth-token", token);
                    request.Headers.Add("Accept", "application/json");
                    request.Headers.Add("x-client-platform", "desktop-win");
                    request.Headers.Add("x-client-version", "1.0.0");
                    request.Headers.TryAddWithoutValidation("x-client-bundle-id", "");
                    request.Headers.Add("x-client-locale", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh_CN" : "en_US");
                    request.Headers.Add("x-client-timezone-offset",
                        ((int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds).ToString(CultureInfo.InvariantCulture));
                    using (HttpResponseMessage response = PlatformHttp.SendAsync(request, cancellation).GetAwaiter().GetResult())
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            return MakeDeepSeekError("DeepSeek Platform HTTP " + (int)response.StatusCode, "account_http_error", false, "none");
                        }
                        return ParseDeepSeekAccountJson(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    }
                }
            }
            catch (Exception)
            {
                return MakeDeepSeekError("DeepSeek Platform request failed", "account_request_failed", false, "none");
            }
        }

        internal static string ReadDeepSeekToken(IEnumerable<string> lines)
        {
            string[] path = { "records", "deepseek-account-platform/default", "payload" };
            int[] indents = new int[path.Length];
            int[] childIndents = new int[path.Length + 1];
            int depth = 0;
            string token = null;
            string issuer = null;
            foreach (string line in lines)
            {
                string entry = line.TrimStart(' ');
                if (string.IsNullOrWhiteSpace(entry) || entry.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                int indent = line.Length - entry.Length;
                while (depth > 0 && indent <= indents[depth - 1])
                {
                    if (depth == path.Length)
                    {
                        return IsPlatformIssuer(issuer) ? token : null;
                    }
                    depth--;
                }
                int separator = entry.IndexOf(':');
                if (separator <= 0 || (depth == 0 && indent != 0))
                {
                    continue;
                }
                if (depth > 0 && childIndents[depth] == 0)
                {
                    childIndents[depth] = indent;
                }
                if (indent != childIndents[depth])
                {
                    continue;
                }
                string key = entry.Substring(0, separator).Trim().Trim('"', '\'');
                string value = entry.Substring(separator + 1).Trim();
                if (depth == path.Length)
                {
                    if (key != "token" && key != "issuer")
                    {
                        continue;
                    }
                    Match scalar = Regex.Match(value, @"^(?:""([^""\s]+)""|'([^'\s]+)'|([^\s""'#]+))(?:\s+#.*)?$");
                    if (!scalar.Success)
                    {
                        return null;
                    }
                    string field = scalar.Groups[1].Success ? scalar.Groups[1].Value
                        : scalar.Groups[2].Success ? scalar.Groups[2].Value : scalar.Groups[3].Value;
                    if (field == "null" || field == "~")
                    {
                        return null;
                    }
                    if (key == "token" && token == null)
                    {
                        token = field;
                    }
                    else if (key == "issuer" && issuer == null)
                    {
                        issuer = field;
                    }
                    else
                    {
                        return null;
                    }
                }
                else if (string.Equals(key, path[depth], StringComparison.Ordinal)
                    && (value.Length == 0 || value.StartsWith("#", StringComparison.Ordinal)))
                {
                    indents[depth++] = indent;
                    childIndents[depth] = 0;
                }
            }
            return IsPlatformIssuer(issuer) ? token : null;
        }

        private static bool IsPlatformIssuer(string value)
        {
            Uri issuer;
            return Uri.TryCreate(value, UriKind.Absolute, out issuer)
                && issuer.Scheme == Uri.UriSchemeHttps
                && issuer.UserInfo.Length == 0
                && issuer.AbsolutePath == "/"
                && issuer.Query.Length == 0
                && issuer.Fragment.Length == 0
                && issuer.Port == PlatformWalletUri.Port
                && string.Equals(issuer.IdnHost, PlatformWalletUri.IdnHost, StringComparison.OrdinalIgnoreCase);
        }

        internal static DeepSeekQuota ParseDeepSeekAccountJson(string json)
        {
            try
            {
                Dictionary<string, object> root = new JavaScriptSerializer().DeserializeObject(json)
                    as Dictionary<string, object>;
                Dictionary<string, object> data = GetChildDict(root, new string[] { "data" });
                Dictionary<string, object> wallets = GetChildDict(data, new string[] { "biz_data" });
                int code;
                int businessCode;
                if (TryGetIntValue(root, new string[] { "code" }, out code) && code == 0
                    && TryGetIntValue(data, new string[] { "biz_code" }, out businessCode) && businessCode == 0)
                {
                    List<WalletItem> normal = ParseWalletItems(wallets, new string[] { "normal_wallets" });
                    List<WalletItem> bonus = ParseWalletItems(wallets, new string[] { "bonus_wallets" });
                    if (normal != null && bonus != null)
                    {
                        return BuildDeepSeekWalletQuota(normal, bonus);
                    }
                }
            }
            catch (Exception)
            {
                // Never include response bodies in diagnostics.
            }
            return MakeDeepSeekError("Invalid DeepSeek Platform wallet response", "parse_failed", false, "none");
        }
    }
}
