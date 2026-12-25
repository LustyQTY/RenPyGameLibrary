using System;
using System.Runtime.InteropServices;

namespace SaveManager
{
    // Vista-style folder chooser, including the address bar for pasted paths.
    static class FolderPicker
    {
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes();
            void SetFileTypeIndex();
            void GetFileTypeIndex();
            void Advise();
            void Unadvise();
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder();
            void SetFolder();
            void GetFolder();
            void GetCurrentSelection();
            void SetFileName();
            void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel();
            void GetResult(out IShellItem result);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler();
            void GetParent();
            void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        public static string Open(IntPtr owner)
        {
            var dialog = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7")));
            IShellItem shell = null;
            try
            {
                dialog.GetOptions(out uint flags);
                dialog.SetOptions(flags | 0x20 | 0x40 | 0x800 | 0x02000000);
                dialog.SetTitle("选择游戏、游戏库或存档文件夹");
                dialog.SetOkButtonLabel("添加文件夹");
                int result = dialog.Show(owner);
                if (result == unchecked((int)0x800704C7)) return null;
                Marshal.ThrowExceptionForHR(result);
                dialog.GetResult(out shell);
                shell.GetDisplayName(0x80058000, out string path);
                return path;
            }
            finally
            {
                if (shell != null) Marshal.ReleaseComObject(shell);
                Marshal.ReleaseComObject(dialog);
            }
        }
    }
}
