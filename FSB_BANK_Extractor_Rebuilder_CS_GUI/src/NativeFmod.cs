/**
 * @file NativeFmod.cs
 * @brief Selects and preloads the FMOD native build that matches the process bitness.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * The x86 and x64 FMOD builds share the same file names (`fmod.dll`, `fmodstudio.dll`), so both cannot sit next to
 * the executable at once. Each build is kept in its own folder under `runtime\fmod\native\<arch>\` and the folder
 * that matches the running process is added to the DLL search path before the first FMOD call. This keeps a single
 * output folder for both builds and leaves room for a second (legacy) engine in its own folder later.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core/Studio native libraries (fmod.dll, fmodstudio.dll)
 *  - Last Update: 2026-12-15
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
        /// Root folder, next to the executable, that holds the bundled runtime dependencies.
        /// </summary>
        private const string RUNTIME_FOLDER_NAME = "runtime";

        /// <summary>
        /// Sub-folder of <see cref="RUNTIME_FOLDER_NAME"/> that holds all FMOD-provided files.
        /// </summary>
        private const string FMOD_FOLDER_NAME = "fmod";

        /// <summary>
        /// Folder under <see cref="FMOD_FOLDER_NAME"/> that holds the per-architecture FMOD builds.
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
        /// Win32 error returned when a module or one of its dependencies cannot be found.
        /// </summary>
        private const int ERROR_MOD_NOT_FOUND = 126;

        /// <summary>
        /// Win32 error returned when a procedure the loader needs is missing from a module.
        /// </summary>
        private const int ERROR_PROC_NOT_FOUND = 127;

        /// <summary>
        /// Win32 error returned when the module's bitness does not match the process.
        /// </summary>
        private const int ERROR_BAD_EXE_FORMAT = 193;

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
        /// The FMOD runtime builds and the bundled native encoders (MP3, MP2, Vorbis, CELT) use this name.
        /// The FSBank tool is architecture-neutral and lives in the sibling <c>fmod\fsbank</c> folder.
        /// </remarks>
        public static string ArchFolderName
        {
            get { return Environment.Is64BitProcess ? X64_FOLDER_NAME : X86_FOLDER_NAME; }
        }

        /// <summary>
        /// Path and Win32 error of the last native module that failed to load, and the reason behind that error,
        /// or <c>null</c> when every module loaded.
        /// </summary>
        public static string LastLoadError { get; private set; }

        /// <summary>
        /// Adds the bitness-matching FMOD folder to the DLL search path and preloads its modules.
        /// </summary>
        /// <remarks>
        /// Must run before the first FMOD entry point is called: the platform invoke stubs resolve `fmod.dll` and
        /// `fmodstudio.dll` by name, and only the folder selected here contains a build the process can load.
        /// The state is only recorded as loaded once every required module really loaded, so a failed attempt - a
        /// DLL dropped in later, or a wrong-bitness build replaced - is retried by the next call instead of being
        /// cached for the rest of the process lifetime. Only the "no module folder at all" case was retryable
        /// before, which meant a missing or mismatched DLL never recovered.
        /// The search-path change itself is process-global: <c>SetDllDirectory</c> stays in effect for every later
        /// P/Invoke of the process, not just for the FMOD stubs. It is the narrowest mechanism that works on every
        /// supported OS (Vista and later, including the pre-`SetDefaultDllDirectories` ones), and the folder it adds
        /// only ever contains FMOD files, so it cannot shadow an unrelated dependency. Scoping it per module through
        /// <c>LoadLibraryEx</c> with <c>LOAD_LIBRARY_SEARCH_*</c> is not an option here: those flags are not honoured
        /// unless the process opted in with <c>SetDefaultDllDirectories</c>, which would change the resolution of
        /// every other native import in the application.
        /// </remarks>
        public static void EnsureLoaded()
        {
            lock (LoadLock)
            {
                if (_loaded)
                {
                    return;
                }

                // Reset at the start of every attempt, so a stale reason from a previous run cannot be reported for
                // this one, and a successful run never leaks the error of an earlier one.
                LastLoadError = null;

                string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
                string folder = Path.Combine(
                    baseDirectory,
                    RUNTIME_FOLDER_NAME,
                    FMOD_FOLDER_NAME,
                    NATIVE_FOLDER_NAME,
                    ArchFolderName);

                if (!Directory.Exists(folder))
                {
                    // Older layouts kept native\<arch> directly next to the executable.
                    string legacyFolder = Path.Combine(baseDirectory, NATIVE_FOLDER_NAME, ArchFolderName);
                    if (!Directory.Exists(legacyFolder))
                    {
                        // No per-architecture layout: fall back to the plain search order next to the executable.
                        return;
                    }

                    folder = legacyFolder;
                }

                SetDllDirectory(folder);

                bool allLoaded = true;

                foreach (string module in NativeModules)
                {
                    string path = Path.Combine(folder, module);
                    if (!File.Exists(path))
                    {
                        // A missing module used to be skipped silently, which is why a present fmod.dll with an
                        // absent fmodstudio.dll produced a null reason and a generic message.
                        allLoaded = false;
                        LastLoadError = $"module not found: {path}";
                        System.Diagnostics.Debug.WriteLine($"NativeFmod: {LastLoadError}.");
                        continue;
                    }

                    // A module built for the other architecture can never load here; naming that is the difference
                    // between "the user deleted fmod.dll" and "the wrong batch of DLLs was copied".
                    if (!NativeLibraryBitness.IsCompatible(path))
                    {
                        allLoaded = false;
                        LastLoadError = NativeLibraryBitness.Describe(path);
                        System.Diagnostics.Debug.WriteLine($"NativeFmod: {LastLoadError}.");
                        continue;
                    }

                    // A module that fails to load leaves the entry points missing, and the failure used to be
                    // silent: the first API call then failed with an unrelated error. The reason is kept, and the
                    // raw Win32 code is translated to what it actually means in this context, so the caller can
                    // report something actionable.
                    if (LoadLibraryW(path) == IntPtr.Zero)
                    {
                        int error = Marshal.GetLastWin32Error();
                        allLoaded = false;
                        LastLoadError = $"{path} (Win32 error {error}{DescribeLoadError(error)})";
                        System.Diagnostics.Debug.WriteLine($"NativeFmod: failed to load '{LastLoadError}'.");
                    }
                }

                // Only a fully loaded module set is cached. Anything less stays retryable, so replacing or adding the
                // missing file is picked up without restarting the process.
                _loaded = allLoaded;
            }
        }

        /// <summary>
        /// Translates the Win32 errors that the loader commonly returns for these modules into a readable reason.
        /// </summary>
        /// <param name="error">The error code reported by <see cref="Marshal.GetLastWin32Error"/>.</param>
        /// <returns>A reason prefixed with a separator, or an empty string when the code has no specific meaning here.</returns>
        /// <remarks>
        /// The three codes below cover everything a mis-deployed build produces: 126 when a module the DLL needs is
        /// absent, 127 when it needs a procedure the installed version does not export, and 193 when the DLL is the
        /// wrong bitness for the process. Keeping the raw code in the text matters - it is what a support report
        /// contains - so the translation is appended to it rather than replacing it.
        /// </remarks>
        private static string DescribeLoadError(int error)
        {
            switch (error)
            {
                case ERROR_MOD_NOT_FOUND:
                    return " - a module required by this DLL was not found (check that the whole FMOD build was copied, "
                        + "not just fmod.dll)";
                case ERROR_PROC_NOT_FOUND:
                    return " - this DLL requires an export the installed version does not provide (mismatched FMOD "
                        + "versions between fmod.dll and fmodstudio.dll)";
                case ERROR_BAD_EXE_FORMAT:
                    return $" - wrong bitness: the process is {ArchFolderName}, but this DLL is not";
                default:
                    return string.Empty;
            }
        }
    }
}
