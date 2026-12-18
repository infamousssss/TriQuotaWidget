using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TriQuotaWidget
{
    public partial class QuotaCollector
    {
        private readonly object _codexLock = new object();
        private readonly object _codexQueryLock = new object();
        private CodexAppServer _codexServer;
        private bool _disposed;

        private ICollection<int> GetCodexAppServerProcessIds()
        {
            lock (_codexLock)
            {
                return _codexServer != null ? _codexServer.GetProcessIds() : null;
            }
        }

        private string ReadCodexRateLimits(CancellationToken cancellation)
        {
            lock (_codexQueryLock)
            {
                CodexAppServer server = null;
                try
                {
                    lock (_codexLock)
                    {
                        if (_disposed || cancellation.IsCancellationRequested)
                        {
                            return null;
                        }
                        server = _codexServer;
                    }
                    if (server == null)
                    {
                        string executable = FindCodexCli();
                        if (executable == null)
                        {
                            return null;
                        }
                        PreparedInvocation invocation = PrepareCliInvocation(executable, "app-server --stdio");
                        lock (_codexLock)
                        {
                            if (_disposed || cancellation.IsCancellationRequested)
                            {
                                return null;
                            }
                            server = new CodexAppServer(invocation.FileName, invocation.Arguments,
                                invocation.EnvironmentOverrides);
                            _codexServer = server;
                        }
                        server.Initialize(cancellation);
                    }
                    string response = server.ReadRateLimits(cancellation);
                    if (response != null)
                    {
                        return response;
                    }
                }
                catch (Exception)
                {
                    // Shell output and exception text may contain credentials.
                }
                if (server != null)
                {
                    lock (_codexLock)
                    {
                        if (ReferenceEquals(server, _codexServer))
                        {
                            CloseCodexServer();
                        }
                    }
                }
                return null;
            }
        }

        public void StopCodex()
        {
            lock (_codexLock)
            {
                CloseCodexServer();
            }
        }

        public void Dispose()
        {
            lock (_codexLock)
            {
                _disposed = true;
                CloseCodexServer();
            }
        }

        private void CloseCodexServer()
        {
            if (_codexServer != null)
            {
                _codexServer.Dispose();
                _codexServer = null;
            }
        }
    }

    internal sealed class CodexAppServer : IDisposable
    {
        private readonly ChildProcess _child;
        private readonly Process _process;
        private readonly bool _usesLauncher;
        private readonly object _replyLock = new object();
        private TaskCompletionSource<string> _pendingReply;
        private int _requestId;
        private bool _closed;

        public CodexAppServer(string executable, string arguments, IDictionary<string, string> environmentOverrides)
        {
            _usesLauncher = !string.Equals(System.IO.Path.GetFileName(executable), "codex.exe", StringComparison.OrdinalIgnoreCase);
            _child = ChildProcess.Start(executable, arguments, environmentOverrides, true, true, true);
            if (_child == null)
            {
                throw new InvalidOperationException("Codex app-server could not start");
            }
            _process = _child.Process;
            try
            {
                _process.OutputDataReceived += OnOutput;
                _process.BeginErrorReadLine();
                _process.BeginOutputReadLine();
            }
            catch (Exception)
            {
                _child.Dispose();
                throw;
            }
        }

        public ICollection<int> GetProcessIds()
        {
            int root = _child.ProcessId;
            if (!_usesLauncher)
            {
                return new[] { root };
            }
            List<int> processes = ProcessJob.FindDescendants(new[] { root });
            processes.Add(root);
            return processes;
        }

        public void Initialize(CancellationToken cancellation)
        {
            string response = Request("initialize",
                "{\"clientInfo\":{\"name\":\"tri-quota-widget\",\"version\":\"1.0.0\"}}", cancellation);
            if (response == null || !ReadObject(response).ContainsKey("result"))
            {
                throw new InvalidOperationException("Codex app-server did not initialize");
            }
            _process.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}");
            _process.StandardInput.Flush();
        }

        public string ReadRateLimits(CancellationToken cancellation)
        {
            return Request("account/rateLimits/read", "{}", cancellation);
        }

        private string Request(string method, string parameters, CancellationToken cancellation)
        {
            TaskCompletionSource<string> reply = new TaskCompletionSource<string>();
            int id;
            lock (_replyLock)
            {
                if (_closed)
                {
                    return null;
                }
                cancellation.ThrowIfCancellationRequested();
                id = ++_requestId;
                _pendingReply = reply;
            }
            try
            {
                _process.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
                    + ",\"method\":\"" + method + "\",\"params\":" + parameters + "}");
                _process.StandardInput.Flush();
                return reply.Task.Wait(6000, cancellation) ? reply.Task.Result : null;
            }
            finally
            {
                lock (_replyLock)
                {
                    _pendingReply = null;
                }
            }
        }

        private void OnOutput(object sender, DataReceivedEventArgs e)
        {
            lock (_replyLock)
            {
                if (e.Data == null)
                {
                    _closed = true;
                    if (_pendingReply != null)
                    {
                        _pendingReply.TrySetResult(null);
                    }
                    return;
                }
                if (_pendingReply == null)
                {
                    return;
                }
                try
                {
                    Dictionary<string, object> root = ReadObject(e.Data);
                    object id;
                    if (root != null && root.TryGetValue("id", out id)
                        && Convert.ToString(id, CultureInfo.InvariantCulture) == _requestId.ToString(CultureInfo.InvariantCulture)
                        && (root.ContainsKey("result") || root.ContainsKey("error")))
                    {
                        _pendingReply.TrySetResult(e.Data);
                    }
                }
                catch (Exception)
                {
                    // Ignore non-JSON lines.
                }
            }
        }

        private static Dictionary<string, object> ReadObject(string json)
        {
            return new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
        }

        public void Dispose()
        {
            lock (_replyLock)
            {
                _closed = true;
                if (_pendingReply != null)
                {
                    _pendingReply.TrySetResult(null);
                }
            }
            _child.Dispose();
        }
    }
}
