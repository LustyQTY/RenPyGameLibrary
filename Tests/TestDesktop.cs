using System;
using System.Runtime.InteropServices;
using System.Text;
namespace SaveManager
{
    internal static class TestDesktop
    {
        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
        internal static void VerifyGame(IntPtr window)
        {
            string expected=Environment.GetEnvironmentVariable("RENPY_QA_DESKTOP");
            var name=new StringBuilder(256);
            var thread=GetWindowThreadProcessId(window,out int process);
            if (string.IsNullOrEmpty(expected) || !expected.StartsWith("LibraryQA") || thread==0 ||
                !GetUserObjectInformation(GetThreadDesktop(thread),2,name,512,out _) || name.ToString()!=expected)
                throw new InvalidOperationException("Game outside QA desktop");
            Console.WriteLine("Verified game desktop "+name+" pid "+process);
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern bool GetUserObjectInformation(IntPtr h,int index,StringBuilder output,int length,out int needed);
        internal static void Check()
        {
            string expected=Environment.GetEnvironmentVariable("RENPY_QA_DESKTOP");
            if (string.IsNullOrWhiteSpace(expected)) return;
            var name = new StringBuilder(256);
            if (!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,512,out _) ||
                name.ToString()!=expected || name.ToString().Equals("Default",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Incorrect test desktop.");
            Console.WriteLine("Confirmed desktop "+name);
        }
    }
}
