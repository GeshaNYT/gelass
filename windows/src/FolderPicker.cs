using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GlassFolders
{
    /// современное окно Windows для выбора папок (можно несколько сразу)
    static class FolderPicker
    {
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);
            void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
            void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
            void GetAttributes(int attribFlags, uint sfgaoMask, out uint psfgaoAttribs);
            void GetCount(out uint pdwNumItems);
            void GetItemAt(uint dwIndex, out IShellItem ppsi);
            void EnumItems(out IntPtr ppenumShellItems);
        }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName(out IntPtr pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
            void GetResults(out IShellItemArray ppenum);
            void GetSelectedItems(out IShellItemArray ppsai);
        }

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialogClass { }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_ALLOWMULTISELECT = 0x200, FOS_PATHMUSTEXIST = 0x800;
        const uint SIGDN_FILESYSPATH = 0x80058000;

        /// пути выбранных папок; пустой список — пользователь передумал
        public static List<string> Pick(string title, string startDir)
        {
            var result = new List<string>();
            try
            {
                var dlg = (IFileOpenDialog)new FileOpenDialogClass();
                try
                {
                    uint opts;
                    dlg.GetOptions(out opts);
                    dlg.SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_ALLOWMULTISELECT | FOS_PATHMUSTEXIST);
                    dlg.SetTitle(title);
                    dlg.SetOkButtonLabel(L.S("Добавить", "Add"));
                    if (!string.IsNullOrEmpty(startDir) && System.IO.Directory.Exists(startDir))
                    {
                        try
                        {
                            var iid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                            IShellItem folder;
                            SHCreateItemFromParsingName(startDir, IntPtr.Zero, ref iid, out folder);
                            if (folder != null) dlg.SetFolder(folder);
                        }
                        catch { }
                    }
                    IntPtr owner = Form.ActiveForm != null ? Form.ActiveForm.Handle : IntPtr.Zero;
                    if (dlg.Show(owner) != 0) return result;           // отмена
                    IShellItemArray arr;
                    dlg.GetResults(out arr);
                    uint n;
                    arr.GetCount(out n);
                    for (uint i = 0; i < n; i++)
                    {
                        IShellItem it;
                        arr.GetItemAt(i, out it);
                        IntPtr p;
                        it.GetDisplayName(SIGDN_FILESYSPATH, out p);
                        if (p != IntPtr.Zero)
                        {
                            result.Add(Marshal.PtrToStringUni(p));
                            Marshal.FreeCoTaskMem(p);
                        }
                    }
                }
                finally { Marshal.ReleaseComObject(dlg); }
            }
            catch (Exception ex)
            {
                // запасной вариант — старое окно выбора папки
                Log.Error("FolderPicker", ex);
                using (var fb = new FolderBrowserDialog { Description = title, SelectedPath = startDir ?? "" })
                    if (fb.ShowDialog() == DialogResult.OK) result.Add(fb.SelectedPath);
            }
            return result;
        }
    }
}
