/**
 * @file FolderPicker.cs
 * @brief Windows Explorer-style folder picker for the Open Folder command.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * The WinForms FolderBrowserDialog on .NET Framework 4.8 uses the legacy shell tree, which has no address bar
 * or editable path field. This wrapper uses the Vista+ IFileOpenDialog shell interface with FOS_PICKFOLDERS so
 * the user gets the same navigation pane and path bar as Windows Explorer.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Runtime.InteropServices;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Shows the modern Windows folder picker and returns the selected file-system path.
    /// </summary>
    internal static class FolderPicker
    {
        private const int ErrorCancelled = unchecked((int)0x800704C7);

        /// <summary>
        /// Shows the Vista+ folder picker.
        /// </summary>
        /// <param name="owner">Window that owns the modal dialog, or <see cref="IntPtr.Zero"/> for no owner.</param>
        /// <param name="title">Title shown in the dialog.</param>
        /// <returns>The selected folder path, or <c>null</c> when the user cancels.</returns>
        public static string ShowDialog(IntPtr owner, string title)
        {
            IFileOpenDialog dialog = (IFileOpenDialog)new FileOpenDialog();
            try
            {
                dialog.GetOptions(out FOS options);
                dialog.SetOptions(options | FOS.PICKFOLDERS | FOS.FORCEFILESYSTEM | FOS.PATHMUSTEXIST | FOS.NOCHANGEDIR);
                dialog.SetTitle(title);

                int result = dialog.Show(owner);
                if (result == ErrorCancelled)
                {
                    return null;
                }

                if (result != 0)
                {
                    Marshal.ThrowExceptionForHR(result);
                }

                IShellItem item = null;
                try
                {
                    dialog.GetResult(out item);
                    item.GetDisplayName(SIGDN.FILESYSPATH, out IntPtr pathPointer);
                    try
                    {
                        return Marshal.PtrToStringUni(pathPointer);
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(pathPointer);
                    }
                }
                finally
                {
                    if (item != null)
                    {
                        Marshal.ReleaseComObject(item);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(dialog);
            }
        }

        [Flags]
        private enum FOS : uint
        {
            /// <summary>Restores the process working directory after the dialog closes.</summary>
            NOCHANGEDIR = 0x00000008,
            PICKFOLDERS = 0x00000020,
            FORCEFILESYSTEM = 0x00000040,
            PATHMUSTEXIST = 0x00000800
        }

        private enum SIGDN : uint
        {
            FILESYSPATH = 0x80058000
        }

        [ComImport]
        [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialog
        {
        }

        [ComImport]
        [Guid("42F85136-DB7E-439C-85F1-E4075D135FC8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig]
            int Show(IntPtr parent);

            void SetFileTypes(uint fileTypeCount, IntPtr filterSpec);

            void SetFileTypeIndex(uint fileTypeIndex);

            void GetFileTypeIndex(out uint fileTypeIndex);

            void Advise(IntPtr events, out uint cookie);

            void Unadvise(uint cookie);

            void SetOptions(FOS options);

            void GetOptions(out FOS options);

            void SetDefaultFolder(IShellItem folder);

            void SetFolder(IShellItem folder);

            void GetFolder(out IShellItem folder);

            void GetCurrentSelection(out IShellItem selection);

            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);

            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);

            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);

            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);

            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);

            void GetResult(out IShellItem item);

            void AddPlace(IShellItem place, int fdap);

            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);

            void Close(int hresult);

            void SetClientGuid(ref Guid guid);

            void ClearClientData();

            void SetFilter(IntPtr filter);
        }

        [ComImport]
        [Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog : IFileDialog
        {
            void GetResults(out IntPtr results);

            void GetSelectedItems(out IntPtr items);
        }

        [ComImport]
        [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid interfaceId, out IntPtr result);

            void GetParent(out IShellItem parent);

            void GetDisplayName(SIGDN displayName, out IntPtr name);

            void GetAttributes(uint mask, out uint attributes);

            void Compare(IShellItem item, uint hint, out int order);
        }
    }
}
