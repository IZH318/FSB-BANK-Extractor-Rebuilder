/**
 * @file NativeFmod.cs
 * @brief Selects and preloads the FMOD native build that matches the process bitness.
 *
 * @details
 * The x86 and x64 FMOD builds share the same file names (`fmod.dll`, `fmodstudio.dll`), so both cannot sit next to
 * the executable at once. Each build is kept in its own folder under `native\<arch>\` and the folder that matches
 * the running process is added to the DLL search path before the first FMOD call. This keeps a single output folder
 * for both builds and leaves room for a second (legacy) engine in its own folder later.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core/Studio native libraries (fmod.dll, fmodstudio.dll)
 *  - Last Update: 2026-11-09
 */

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Loads the FMOD native libraries that belong to the bitness of the running process.
    /// </summary>
    internal static class NativeFmod
    {
        /// <summary>
        /// Folder, next to the executable, that holds the per-architecture FMOD builds.
        /// </summary>
        private const string NATIVE_FOLDER_NAME = "native";

        /// <summary>
        /// Sub-folder of <see cref="NATIVE_FOLDER_NAME"/> that holds the 32-bit FMOD build.
        /// </summary>
        private const string X86_FOLDER_NAME = "x86";

        /// <summary>
        /// Sub-folder of <see cref="NATIVE_FOLDER_NAME"/> that holds the 64-bit FMOD build.
        /// </summary>
        private const string X64_FOLDER_NAME = "x64";

        /// <summary>
        /// Native modules of the FMOD Studio API that are preloaded by their full path.
        /// </summary>
        private static readonly string[] NativeModules = { "fmod.dll", "fmodstudio.dll" };

        private static readonly object LoadLock = new object();
        private static bool _loaded;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpFileName);

        /// <summary>
        /// Folder name of the architecture this process runs as, either <c>x86</c> or <c>x64</c>.
        /// </summary>
        /// <remarks>
        /// The FMOD runtime builds and the libcelt DLL use this folder name so a single output directory can
        /// carry both. The FSBank tool is architecture-neutral and lives in the sibling <c>fsbank</c> folder.
        /// </remarks>
        public static string ArchFolderName
        {
            get { return Environment.Is64BitProcess ? X64_FOLDER_NAME : X86_FOLDER_NAME; }
        }

        /// <summary>
        /// Adds the bitness-matching FMOD folder to the DLL search path and preloads its modules.
        /// </summary>
        /// <remarks>
        /// Must run before the first FMOD entry point is called: the platform invoke stubs resolve `fmod.dll` and
        /// `fmodstudio.dll` by name, and only the folder selected here contains a build the process can load.
        /// Calling it more than once is safe.
        /// </remarks>
        public static void EnsureLoaded()
        {
            lock (LoadLock)
            {
                if (_loaded)
                {
                    return;
                }

                _loaded = true;

                string folder = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    NATIVE_FOLDER_NAME,
                    ArchFolderName);

                if (!Directory.Exists(folder))
                {
                    // No per-architecture layout: fall back to the plain search order next to the executable.
                    return;
                }

                SetDllDirectory(folder);

                foreach (string module in NativeModules)
                {
                    string path = Path.Combine(folder, module);
                    if (File.Exists(path))
                    {
                        LoadLibraryW(path);
                    }
                }
            }
        }
    }
}
