using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MascotLauncher;

/// <summary>自身が生成したプロセスだけを専用 Job に入れる。ランチャーの異常終了時にも OS が回収する。</summary>
internal sealed class ChildGroup : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong Reads, Writes, Other, ReadBytes, WrittenBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, nint name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    private readonly SafeFileHandle job = CreateJobObjectW(0, 0);
    private readonly List<Process> owned = [];

    internal ChildGroup()
    {
        const uint killOnClose = 0x2000;
        const int extendedLimits = 9;
        var limits = new JobLimits { Flags = killOnClose };
        if (job.IsInvalid || !SetInformationJobObject(job, extendedLimits, ref limits, Marshal.SizeOf<JobLimits>()))
        {
            int error = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(error);
        }
    }

    internal Process Start(string root, string path, string[] arguments, string? ready = null, string? vendor = null)
    {
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = root
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (ready != null) start.Environment["MASCOT_READY_FILE"] = ready;
        if (Directory.Exists(vendor)) start.Environment["PATH"] = vendor + ";" + start.Environment["PATH"];
        var process = Process.Start(start) ?? throw new InvalidOperationException("プロセスを開始できません。");
        if (!AssignProcessToJobObject(job, process.SafeHandle))
        {
            int error = Marshal.GetLastWin32Error();
            using (process)
                if (!process.HasExited) process.Kill();
            throw new Win32Exception(error);
        }
        owned.Add(process);
        Program.Log($"所有開始 {Path.GetFileName(path)} pid={process.Id}");
        return process;
    }

    public void Dispose()
    {
        job.Dispose();
        foreach (var process in owned)
        {
            process.WaitForExit(1200);
            process.Dispose();
        }
        owned.Clear();
    }
}
