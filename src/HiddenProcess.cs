using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TriQuotaWidget
{
    /// <summary>
    /// Creates and tracks child processes with all console-window creation paths
    /// suppressed. Every background process in the app must go through this helper.
    /// </summary>
    internal static class HiddenProcess
    {
        public static ProcessStartInfo CreateStartInfo(
            string fileName,
            string arguments,
            IDictionary<string, string> environmentOverrides,
            bool redirectInput,
            bool redirectOutput,
            bool redirectError)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = fileName;
            startInfo.Arguments = arguments;
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            startInfo.RedirectStandardInput = redirectInput;
            startInfo.RedirectStandardOutput = redirectOutput;
            startInfo.RedirectStandardError = redirectError;
            if (redirectOutput)
            {
                startInfo.StandardOutputEncoding = Encoding.UTF8;
            }
            if (redirectError)
            {
                startInfo.StandardErrorEncoding = Encoding.UTF8;
            }
            if (environmentOverrides != null)
            {
                foreach (KeyValuePair<string, string> pair in environmentOverrides)
                {
                    if (string.IsNullOrEmpty(pair.Key))
                    {
                        continue;
                    }
                    startInfo.EnvironmentVariables[pair.Key] = pair.Value != null ? pair.Value : "";
                }
            }
            return startInfo;
        }
    }

    /// <summary>
    /// Child process wrapper that attaches the process to a kill-on-close Job
    /// Object and falls back to native Toolhelp tree termination when a job
    /// assignment is unavailable (for example inside another restricted job).
    /// No helper process such as taskkill.exe is ever spawned.
    /// </summary>
    internal sealed class ChildProcess : IDisposable
    {
        public Process Process { get; private set; }
        public int ProcessId { get; private set; }

        private ProcessJob _job;
        private bool _jobAssigned;
        private bool _jobClosed;
        private bool _disposed;

        private ChildProcess(Process process, ProcessJob job, bool jobAssigned)
        {
            Process = process;
            ProcessId = process.Id;
            _job = job;
            _jobAssigned = jobAssigned;
        }

        public static ChildProcess Start(
            string fileName,
            string arguments,
            IDictionary<string, string> environmentOverrides,
            bool redirectInput,
            bool redirectOutput,
            bool redirectError)
        {
            ProcessStartInfo startInfo = HiddenProcess.CreateStartInfo(
                fileName,
                arguments,
                environmentOverrides,
                redirectInput,
                redirectOutput,
                redirectError);
            Process process = new Process();
            process.StartInfo = startInfo;
            ProcessJob job = null;
            bool assigned = false;
            try
            {
                if (!process.Start())
                {
                    try { process.Dispose(); } catch (Exception) { }
                    return null;
                }
                job = new ProcessJob();
                assigned = job.Assign(process);
                return new ChildProcess(process, job, assigned);
            }
            catch (Exception)
            {
                if (job != null)
                {
                    try { job.Dispose(); } catch (Exception) { }
                }
                try { process.Dispose(); } catch (Exception) { }
                throw;
            }
        }

        public void KillTree()
        {
            if (_jobClosed)
            {
                return;
            }
            if (_jobAssigned)
            {
                _job.Terminate();
            }
            else
            {
                CloseJob();
            }
        }

        public void CloseJob()
        {
            if (_jobClosed)
            {
                return;
            }
            _jobClosed = true;
            if (_job != null)
            {
                _job.Dispose();
                _job = null;
            }
            if (!_jobAssigned)
            {
                ProcessJob.KillProcessTree(Process);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try { CloseJob(); } catch (Exception) { }
            if (Process != null)
            {
                try { Process.Dispose(); } catch (Exception) { }
                Process = null;
            }
        }
    }

    internal sealed class ProcessJob : IDisposable
    {
        private const uint JobObjectExtendedLimitInformation = 9;
        private const uint JobObjectLimitKillOnJobClose = 0x00002000;

        private const uint ProcessTerminate = 0x0001;
        private const uint ProcessSetQuota = 0x0100;
        private const uint ToolhelpSnapshotProcess = 0x00000002;
        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

        private IntPtr _handle;

        public ProcessJob()
        {
            try
            {
                IntPtr handle = CreateJobObject(IntPtr.Zero, null);
                if (handle == IntPtr.Zero)
                {
                    _handle = IntPtr.Zero;
                    return;
                }
                JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
                uint length = (uint)Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, ref info, length))
                {
                    CloseHandle(handle);
                    _handle = IntPtr.Zero;
                    return;
                }
                _handle = handle;
            }
            catch (Exception)
            {
                _handle = IntPtr.Zero;
            }
        }

        public bool Assign(Process process)
        {
            if (_handle == IntPtr.Zero || process == null)
            {
                return false;
            }
            IntPtr processHandle = IntPtr.Zero;
            try
            {
                processHandle = OpenProcess(ProcessSetQuota | ProcessTerminate, false, process.Id);
                if (processHandle == IntPtr.Zero)
                {
                    return false;
                }
                return AssignProcessToJobObject(_handle, processHandle);
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (processHandle != IntPtr.Zero)
                {
                    try { CloseHandle(processHandle); } catch (Exception) { }
                }
            }
        }

        public void Terminate()
        {
            try
            {
                if (_handle != IntPtr.Zero)
                {
                    TerminateJobObject(_handle, 1);
                }
            }
            catch (Exception)
            {
                // Best effort.
            }
        }

        public void Dispose()
        {
            try
            {
                if (_handle != IntPtr.Zero)
                {
                    CloseHandle(_handle);
                    _handle = IntPtr.Zero;
                }
            }
            catch (Exception)
            {
                _handle = IntPtr.Zero;
            }
        }

        public static void KillProcessTree(Process root)
        {
            int rootPid = root.Id;
            if (rootPid <= 4)
            {
                return;
            }
            HashSet<int> parents = new HashSet<int> { rootPid };
            List<int> beforeRootExit = FindDescendants(parents);
            parents.UnionWith(beforeRootExit);
            try
            {
                if (!root.HasExited)
                {
                    root.Kill();
                    root.WaitForExit(250);
                }
            }
            catch (Exception)
            {
                // Continue cleanup if the root exited or could not be terminated.
            }

            List<IntPtr> handles = new List<IntPtr>();
            List<int> retry = beforeRootExit;
            try
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    List<int> descendants = FindDescendants(parents);
                    descendants.InsertRange(0, retry);
                    retry.Clear();
                    foreach (int pid in descendants)
                    {
                        if (!TerminateProcessId(pid, handles))
                        {
                            retry.Add(pid);
                        }
                    }
                    if (pass == 0)
                    {
                        // Keep the first snapshot's parent IDs for the second sweep.
                        // Windows retains the original parent ID after that parent exits.
                        parents.UnionWith(descendants);
                        Thread.Sleep(20);
                    }
                }
            }
            catch (Exception)
            {
                // Best effort process-tree cleanup.
            }
            finally
            {
                foreach (IntPtr handle in handles)
                {
                    CloseHandle(handle);
                }
            }
        }

        internal static List<int> FindDescendants(IEnumerable<int> rootPids)
        {
            List<int> result = new List<int>();
            Dictionary<int, List<int>> children = new Dictionary<int, List<int>>();
            IntPtr snapshot = IntPtr.Zero;
            try
            {
                snapshot = CreateToolhelp32Snapshot(ToolhelpSnapshotProcess, 0);
                if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue)
                {
                    return result;
                }
                PROCESSENTRY32 entry = new PROCESSENTRY32();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                if (Process32First(snapshot, ref entry))
                {
                    do
                    {
                        int pid = (int)entry.th32ProcessID;
                        int parentPid = (int)entry.th32ParentProcessID;
                        if (pid <= 0 || pid == parentPid)
                        {
                            continue;
                        }
                        List<int> list;
                        if (!children.TryGetValue(parentPid, out list))
                        {
                            list = new List<int>();
                            children[parentPid] = list;
                        }
                        list.Add(pid);
                    }
                    while (Process32Next(snapshot, ref entry));
                }
            }
            catch (Exception)
            {
                // Treat an incomplete snapshot as no descendants.
            }
            finally
            {
                if (snapshot != IntPtr.Zero && snapshot != InvalidHandleValue)
                {
                    try { CloseHandle(snapshot); } catch (Exception) { }
                }
            }

            HashSet<int> seen = new HashSet<int>(rootPids);
            Queue<int> queue = new Queue<int>(seen);
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                List<int> directChildren;
                if (!children.TryGetValue(current, out directChildren))
                {
                    continue;
                }
                for (int i = 0; i < directChildren.Count; i++)
                {
                    int child = directChildren[i];
                    if (seen.Add(child))
                    {
                        result.Add(child);
                        queue.Enqueue(child);
                    }
                }
            }
            return result;
        }

        private static bool TerminateProcessId(int pid, List<IntPtr> handles)
        {
            if (pid <= 4)
            {
                return false;
            }
            try
            {
                IntPtr handle = OpenProcess(ProcessTerminate, false, pid);
                if (handle != IntPtr.Zero)
                {
                    // Retain the handle until both passes finish to prevent PID reuse.
                    handles.Add(handle);
                    return TerminateProcess(handle, 1);
                }
            }
            catch (Exception)
            {
                // Access denied or process already exited.
            }
            return false;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(
            IntPtr hJob,
            uint infoClass,
            ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info,
            uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, int processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32First(IntPtr snapshot, ref PROCESSENTRY32 entry);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32Next(IntPtr snapshot, ref PROCESSENTRY32 entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
