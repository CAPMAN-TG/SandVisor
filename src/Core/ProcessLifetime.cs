using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SandVisor;

/// <summary>Bind only the engine process created by this manager to its owner's lifetime.</summary>
internal static class ProcessLifetime {
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits {
        public long ProcessTime,JobTime;
        public uint Flags;
        public nuint MinWorkingSet,MaxWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint Priority,SchedulingClass;
        public ulong Reads,Writes,Other,ReadBytes,WriteBytes,OtherBytes;
        public nuint ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern SafeFileHandle CreateJobObjectW(nint security,string? name);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref Limits limits,uint size);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job,SafeProcessHandle process);

    public static SafeFileHandle Track(Process process) {
        var job=CreateJobObjectW(0,null);
        try {
            if(job.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
            var limits=new Limits{Flags=0x2000}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if(!SetInformationJobObject(job,9,ref limits,(uint)Marshal.SizeOf<Limits>()) ||
               !AssignProcessToJobObject(job,process.SafeHandle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return job;
        }catch{job.Dispose();throw;}
    }
}
