using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SaveManager
{
    // Closing the manager should not leave a hidden game waiting for a branch response.
    // The ordinary cancel/timeout path remains available if the host disallows nested jobs.
    internal static class RouteJob
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Limits
        {
            public long ProcessTime,JobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet,MaxWorkingSet;
            public uint ProcessLimit;
            public UIntPtr Affinity;
            public uint Priority,Scheduling;
            public ulong Reads,Writes,Other,ReadBytes,WriteBytes,OtherBytes;
            public UIntPtr ProcessMemory,JobMemory,PeakProcess,PeakJob;
        }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll")]
        static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref Limits limits,int length);
        [DllImport("kernel32.dll")]
        static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);

        internal static SafeFileHandle Track(Process child)
        {
            var job = CreateJobObject(IntPtr.Zero,null);
            if (!job.IsInvalid)
            {
                var settings=new Limits{ Flags=0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (SetInformationJobObject(job,9,ref settings,Marshal.SizeOf(typeof(Limits))))
                    AssignProcessToJobObject(job,child.Handle);
            }
            return job;
        }
    }
}
