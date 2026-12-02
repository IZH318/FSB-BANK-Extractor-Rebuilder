/**
 * @file Utilities.cs
 * @brief Provides a collection of static helper methods used throughout the application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This static class centralizes common functionalities to avoid code duplication and improve maintainability.
 * It includes methods for FMOD API interaction, specialized file I/O operations, data parsing,
 * and string manipulation, ensuring consistent behavior across different parts of the application.
 *
 * Key Features:
 *  - FMOD Helpers: Simplifies common FMOD tasks such as result checking, safe resource release, and data extraction.
 *  - Legacy FSB Parsing: Contains logic to parse headers and sample information from older FSB file formats.
 *  - Audio Decoding: Provides methods for decoding various FMOD formats into standard WAV byte arrays.
 *  - Asynchronous File I/O: Implements async wrappers for file operations to maintain UI responsiveness.
 *  - Path Sanitization: Offers robust methods for cleaning file and path names to prevent filesystem errors.
 *  - Struct Marshaling: Provides a generic helper to read binary data into structs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-03
 */

using System;
using System.IO;
using System.Runtime.InteropServices;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Provides a collection of static utility methods for FMOD, file I/O, and string manipulation.
    /// </summary>
    /// <remarks>
    /// This class is static because its helpers do not need an instance: they operate on the parameters they are given.
    /// Centralizing these helpers here prevents code duplication and ensures consistent implementation of complex logic
    /// like FMOD interaction and binary parsing across the application.
    /// </remarks>
    public static partial class Utilities
    {
        #region Log Storage

        /// <summary>
        /// The sub-folder of the installation directory that receives every log this application writes.
        /// </summary>
        internal const string LogFolderName = "logs";

        /// <summary>
        /// Returns the folder every log file is written to: <c>logs</c> beside the executable.
        /// </summary>
        /// <returns>The log folder path, or <c>null</c> when it cannot be determined.</returns>
        /// <remarks>
        /// Logs used to be split three ways - crash reports under <c>%LOCALAPPDATA%</c>, extraction and rebuild logs
        /// next to the output the user chose, and operation error logs loose in the installation folder - so nothing
        /// could be collected from one place when a user reported a problem. Everything now lives in a single
        /// <c>logs</c> folder beside the executable, which is also the folder a portable copy travels with.
        ///
        /// A read-only installation (Program Files installed with asInvoker) cannot be written, so this helper only
        /// reports the folder; each writer falls back to <c>%LOCALAPPDATA%</c> when creating or writing the file
        /// fails, which keeps the log reachable instead of losing it.
        /// </remarks>
        internal static string GetLogDirectory()
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            if (string.IsNullOrEmpty(baseDirectory))
            {
                return null;
            }

            try
            {
                return Path.Combine(baseDirectory, LogFolderName);
            }
            catch (ArgumentException)
            {
                // A base directory that cannot form a path cannot receive a log either.
                return null;
            }
        }

        /// <summary>
        /// Returns the <c>%LOCALAPPDATA%</c> log folder used when the installation directory cannot be written.
        /// </summary>
        /// <returns>The fallback folder path, or <c>null</c> when the profile path is unavailable.</returns>
        internal static string GetFallbackLogDirectory()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData))
            {
                return null;
            }

            try
            {
                return Path.Combine(localAppData, ApplicationFolderName, LogFolderName);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// The application folder created inside the user profile, used only for the read-only-install fallback.
        /// </summary>
        internal const string ApplicationFolderName = "FSB_BANK_Extractor";

        /// <summary>
        /// Opens a log file in the shared <c>logs</c> folder beside the executable.
        /// </summary>
        /// <param name="fileName">The log file name. Must not be null or empty.</param>
        /// <param name="logPath">The path that was actually opened, or <c>null</c> when none could be.</param>
        /// <returns>A writer; it records nothing when no folder could be opened.</returns>
        /// <remarks>
        /// A read-only installation folder (Program Files with asInvoker) cannot receive the file, so the fallback
        /// folder is tried before giving up. The three verbose logs (batch extraction, single-file extraction and
        /// rebuild) all open their file here, so none of them can point at the output directory again. The two error
        /// reports (the crash log in <c>Program.cs</c> and the operation error log) resolve their location through
        /// <see cref="GetLogDirectory"/> and <see cref="GetFallbackLogDirectory"/> but write through their own code,
        /// because they must keep working while the rest of the application may already be unusable.
        ///
        /// The writer never throws. When both folders fail, the returned writer is closed and <paramref name="logPath"/>
        /// is <c>null</c>, so a caller can report the failure instead of claiming the log exists.
        /// </remarks>
        internal static LogWriter CreateLogWriter(string fileName, out string logPath)
        {
            logPath = null;

            if (string.IsNullOrEmpty(fileName))
            {
                return new LogWriter(null);
            }

            string[] candidateDirectories =
            {
                GetLogDirectory(),
                GetFallbackLogDirectory()
            };

            foreach (string directory in candidateDirectories)
            {
                if (string.IsNullOrEmpty(directory))
                {
                    continue;
                }

                string candidatePath;
                try
                {
                    Directory.CreateDirectory(directory);
                    candidatePath = Path.Combine(directory, fileName);
                }
                catch (Exception)
                {
                    // A missing, read-only or otherwise unusable location is skipped so the next one can be tried.
                    continue;
                }

                var writer = new LogWriter(candidatePath);
                if (writer.IsOpen)
                {
                    logPath = candidatePath;
                    return writer;
                }

                writer.Dispose();
            }

            // Nothing could be opened: every write is discarded, which is what an empty folder list would produce.
            return new LogWriter(null);
        }

        #endregion

        #region Constants & Magic Numbers

        /// <summary>
        /// Receives a diagnostic message that explains a fallback or a skipped capability.
        /// </summary>
        /// <remarks>
        /// Most helper paths report a recoverable failure with <c>Debug.WriteLine</c> only, which is a no-op in a
        /// release build. A caller that owns a log can subscribe here so the reason reaches the user instead of the
        /// extraction or rebuild failing with no explanation.
        /// </remarks>
        public static event Action<string> DiagnosticReported;

        /// <summary>
        /// Records a diagnostic message for the current operation.
        /// </summary>
        /// <param name="message">The message to record. An empty or null message is ignored.</param>
        public static void RecordDiagnostic(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            Action<string> handler = DiagnosticReported;
            if (handler == null)
            {
                return;
            }

            try
            {
                handler(message);
            }
            catch (Exception)
            {
                // A subscriber that throws must not turn a recoverable fallback into a failed operation.
                System.Diagnostics.Debug.WriteLine($"Diagnostic subscriber failed for: {message}");
            }
        }

        /// <summary>
        /// Returns the "this encoder is unavailable" reason, preferring the wrong-bitness detail when one was seen.
        /// </summary>
        /// <param name="notFoundReason">Message used when no candidate file was present at all.</param>
        /// <param name="label">Encoder name used in the wrong-bitness message.</param>
        /// <param name="foreignPath">Candidate skipped for its bitness, or <c>null</c>.</param>
        /// <returns>The reason to hand back to the caller.</returns>
        /// <remarks>
        /// A file built for the other architecture is present but unloadable, and reporting it as "not found" sent
        /// users looking for a missing file that was there all along.
        /// </remarks>
        internal static string DescribeUnavailableEncoder(string notFoundReason, string label, string foreignPath)
        {
            return foreignPath == null
                ? notFoundReason
                : label + " is the wrong bitness: " + NativeLibraryBitness.Describe(foreignPath) + ".";
        }

        // Standard RIFF/WAVE header signatures.
        private const string RIFF_SIGNATURE = "RIFF";
        private const string WAVE_SIGNATURE = "WAVE";
        private const string FMT_SIGNATURE = "fmt ";
        private const string DATA_SIGNATURE = "data";

        // WAV format codes and sizes.
        private const ushort WAV_FORMAT_PCM = 0x0001;
        private const ushort WAV_FORMAT_FLOAT = 0x0003;
        private const ushort WAV_FORMAT_IMA_ADPCM = 0x0011;
        private const int PCM_CHUNK_SIZE = 16;
        private const int IMA_ADPCM_CHUNK_SIZE = 20;

        // Root folder that holds the bundled runtime dependencies.
        private const string RUNTIME_FOLDER_NAME = "runtime";

        // FMOD specific constants.
        private const int MAX_NAME_LENGTH = 256;
        private const int MIN_VALID_SAMPLE_RATE = 100;
        private const int FSB_HEADER_SIGNATURE_SIZE = 4;
        /// <summary>
        /// The version character <see cref="GetFsbVersion"/> returns when a header cannot be read, either because
        /// the file is too small, unreadable, or does not start with the FSB signature.
        /// </summary>
        internal const char INVALID_FSB_VERSION_CHAR = '0';
        private const char SANITIZATION_REPLACEMENT_CHAR = '_';

        // Long FMOD names and localized paths used to overflow the Windows component and legacy total-path limits.
        // The limits are counted in UTF-16 code units, which is what the filesystem measures.
        internal const int FILESYSTEM_MAX_COMPONENT_UNITS = 255;
        internal const int PATH_LENGTH_BUDGET = 240;
        internal const int STABLE_HASH_HEX_LENGTH = 8;
        internal const string STABLE_HASH_TAG = "_h";
        internal const int STABLE_HASH_UNITS = 10;
        /// <summary>
        /// Default length cap, in code units, of a file name produced by <c>SanitizeFileName</c>.
        /// </summary>
        /// <remarks>
        /// This is the one-argument overload's budget. A caller that already knows its budget from
        /// <c>AvailableStemUnits</c> passes it to <c>SanitizeFileName(name, maxUnits)</c> instead, so the name is
        /// clamped once, with that budget, rather than at 120 units here and again by the caller.
        /// </remarks>
        internal const int SANITIZED_NAME_MAX_UNITS = 120;
        internal const int OUTPUT_NAME_RESERVED_TAIL_UNITS = 12;
        internal const int MAX_PRESERVED_EXTENSION_UNITS = 12;

        // GUID formatting constants.
        private const int GUID_DATA4_BYTE_SIZE = 8;
        private const int GUID_PART4_BYTE_SIZE = 2;
        private const int GUID_PART5_BYTE_SIZE = 6;
        private const string GUID_SEPARATOR = "-";

        // IMA ADPCM specific constants for header generation.
        private const int IMA_ADPCM_SAMPLES_PER_BLOCK = 64;
        private const int IMA_ADPCM_BLOCK_HEADER_SIZE = 4;
        private const int IMA_ADPCM_BLOCK_SIZE_MONO = 36;
        private const int IMA_ADPCM_EXTRA_FMT_BYTES = 2;
        private const ushort IMA_ADPCM_BITS_PER_SAMPLE = 4;
        private const ushort IMA_ADPCM_SAMPLES_PER_BLOCK_HINT = 0x0040;

        // Size of the "WAVE" tag that follows the RIFF size field.
        private const int WAVE_TAG_SIZE = 4;

        // FSB5 variable-length sample header table layout.
        private const int FSB5_SAMPLE_MODE_FIELD_SIZE = 8;
        private const ulong FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT = 0x00000001UL;
        private const int FSB5_SAMPLE_MODE_DATA_OFFSET_SHIFT = 7;
        private const ulong FSB5_SAMPLE_MODE_DATA_OFFSET_MASK = 0x07FFFFFFUL;
        private const int FSB5_EXTRA_FLAG_WORD_SIZE = 4;
        private const int FSB5_EXTRA_FLAG_SIZE_SHIFT = 1;
        private const uint FSB5_EXTRA_FLAG_SIZE_MASK = 0x00FFFFFF;
        private const uint FSB5_EXTRA_FLAG_CONTINUE_BIT = 0x00000001;

        // Granularity of the sample data offset stored in an FSB5 sample header: the 27-bit field counts
        // 32-byte units, so the byte offset is the raw value shifted left by 5.
        private const int FSB5_SAMPLE_DATA_OFFSET_UNIT = 32;

        // FSB5 sample-header extra flag word layout: type=(w>>25)&0x7F, size=(w>>1)&0xFFFFFF, cont=w&1.
        private const int FSB5_EXTRA_FLAG_TYPE_SHIFT = 25;
        private const uint FSB5_EXTRA_FLAG_TYPE_MASK = 0x0000007F;
        private const uint FSB5_EXTRA_FLAG_TYPE_LOOP = 3;
        private const int FSB5_LOOP_PAYLOAD_SIZE = 8;

        // RIFF 'smpl' chunk used to carry loop points into fsbankcl, which reads them from the source WAV and
        // re-emits them as an FSB5 type-3 (LOOP) sample-header flag. The tool exposes no loop option of its own.
        private const string SMPL_SIGNATURE = "smpl";
        private const int SMPL_FIXED_DATA_SIZE = 36;
        private const int SMPL_LOOP_SIZE = 24;
        private const int SMPL_CHUNK_DATA_SIZE = SMPL_FIXED_DATA_SIZE + SMPL_LOOP_SIZE; // 60
        internal const int SMPL_CHUNK_TOTAL_SIZE = 8 + SMPL_CHUNK_DATA_SIZE;             // 68 (tag + size + data)
        private const int SMPL_NANOSECONDS_PER_SECOND = 1000000000;
        private const uint SMPL_MIDI_UNITY_NOTE = 60;
        private const uint SMPL_FORWARD_LOOP_TYPE = 0;
        private const uint SMPL_LOOP_COUNT = 1;

        // Bytes preceding the data section of a canonical 44-byte PCM WAV header (RIFF + fmt + data).
        private const int CANONICAL_WAV_HEADER_SIZE = 44;

        // Suffix of the scratch file used while patching loop flags into a built FSB5 container.
        private const string INJECT_TEMP_SUFFIX = ".loopinject.tmp";

        #endregion

        #region Struct Marshaling Helper

        /// <summary>
        /// Reads bytes from a BinaryReader and marshals them into a struct of type T.
        /// </summary>
        /// <typeparam name="T">The struct type to read from the stream.</typeparam>
        /// <param name="br">The binary reader to read bytes from. Must not be <c>null</c> and must have enough remaining data to fill the struct.</param>
        /// <returns>The marshaled struct read from the underlying stream.</returns>
        /// <exception cref="EndOfStreamException">Thrown if the stream does not contain enough bytes to populate the struct.</exception>
        public static T ReadStruct<T>(BinaryReader br) where T : struct
        {
            int size = Marshal.SizeOf(typeof(T));
            byte[] bytes = br.ReadBytes(size);

            // Check if we read enough bytes to populate the struct.
            if (bytes.Length < size)
            {
                throw new EndOfStreamException($"Could not read enough bytes for struct {typeof(T).Name}.");
            }

            GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                return (T)Marshal.PtrToStructure(handle.AddrOfPinnedObject(), typeof(T));
            }
            finally
            {
                handle.Free();
            }
        }

        #endregion

        #region FMOD General Helpers

        /// <summary>
        /// Checks an FMOD RESULT code and throws a detailed exception if it indicates an error.
        /// </summary>
        /// <param name="result">The FMOD RESULT code to check.</param>
        /// <exception cref="Exception">Thrown when the result is not RESULT.OK.</exception>
        public static void CheckFmodResult(RESULT result)
        {
            if (result != RESULT.OK)
            {
                throw new Exception($"FMOD Error [{result}]: {Error.String(result)}");
            }
        }

        /// <summary>
        /// Safely releases an FMOD <see cref="Sound"/> object if its handle is valid.
        /// </summary>
        /// <param name="sound">The Sound object to release. Passed by reference to allow clearing the handle on the caller's side.</param>
        public static void SafeRelease(ref Sound sound)
        {
            // FMOD structs are not nullable, so check for a valid handle instead of null.
            if (sound.hasHandle())
            {
                sound.release();
                sound.clearHandle();
            }
        }

        /// <summary>
        /// Clears a borrowed FMOD <see cref="Sound"/> wrapper handle without releasing the underlying object.
        /// </summary>
        /// <param name="sound">The borrowed Sound handle to clear. Passed by reference to allow clearing the handle on the caller's side.</param>
        /// <remarks>
        /// A handle obtained from <c>Sound.getSubSound</c> is a child of its parent sound; FMOD's <c>Sound.release</c>
        /// frees the sound "and its children if it is a multi-sound object", so a borrowed handle must never be
        /// released on its own. Only the wrapper handle is cleared to drop this caller's reference while the parent
        /// remains the owner.
        /// </remarks>
        public static void SafeClearHandle(ref Sound sound)
        {
            // FMOD structs are not nullable, so check for a valid handle instead of null.
            if (sound.hasHandle())
            {
                sound.clearHandle();
            }
        }

        /// <summary>
        /// Converts an FMOD <see cref="FMOD.GUID"/> structure to its standard string representation.
        /// </summary>
        /// <param name="g">The FMOD GUID to convert.</param>
        /// <returns>A string in the format "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx".</returns>
        /// <remarks>
        /// <see cref="FMOD.GUID"/> mirrors the C layout (<c>uint Data1; ushort Data2; ushort Data3; byte Data4[8]</c>),
        /// so the first three groups are formatted straight from their own fields and only the last group is split
        /// into its two parts. A default-initialised structure has a null <c>Data4</c>, which is read as zero bytes.
        /// </remarks>
        public static string GuidToString(FMOD.GUID g)
        {
            // A structure built without the marshaller carries no array at all, which is the zero GUID.
            byte[] data4Bytes = g.Data4 ?? new byte[GUID_DATA4_BYTE_SIZE];
            if (data4Bytes.Length < GUID_DATA4_BYTE_SIZE)
            {
                // A short array is padded so the two fixed-size slices below always stay in range.
                byte[] padded = new byte[GUID_DATA4_BYTE_SIZE];
                Array.Copy(data4Bytes, padded, data4Bytes.Length);
                data4Bytes = padded;
            }

            // Extract the two parts of the final GUID section from the 8-byte array.
            string part4 = BitConverter.ToString(data4Bytes, 0, GUID_PART4_BYTE_SIZE).Replace(GUID_SEPARATOR, "");
            string part5 = BitConverter.ToString(data4Bytes, GUID_PART4_BYTE_SIZE, GUID_PART5_BYTE_SIZE).Replace(GUID_SEPARATOR, "");

            return $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{part4}-{part5}";
        }

        /// <summary>
        /// Reads the FSB version character ('3', '4', '5', etc.) from a file at a specific offset.
        /// </summary>
        /// <param name="path">The full path to the file. Must be a valid and accessible path.</param>
        /// <param name="offset">The starting offset of the FSB header within the file. Must be non-negative.</param>
        /// <returns>The FSB version character if the 'FSB' signature is valid; otherwise, returns '0' to indicate an error or invalid header.</returns>
        public static char GetFsbVersion(string path, long offset)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // Verify that the file is large enough to contain the FSB header signature.
                    if (fs.Length < offset + FSB_HEADER_SIGNATURE_SIZE)
                    {
                        return INVALID_FSB_VERSION_CHAR;
                    }

                    fs.Seek(offset, SeekOrigin.Begin);
                    byte[] buffer = new byte[FSB_HEADER_SIGNATURE_SIZE];
                    if (fs.Read(buffer, 0, FSB_HEADER_SIGNATURE_SIZE) != FSB_HEADER_SIGNATURE_SIZE)
                    {
                        return INVALID_FSB_VERSION_CHAR;
                    }

                    // Validate the 'FSB' signature before returning the version character.
                    if (buffer[0] == 'F' && buffer[1] == 'S' && buffer[2] == 'B')
                    {
                        return (char)buffer[3];
                    }
                }
            }
            // Silently ignore I/O exceptions (e.g., file locked) and return a default value.
            // This prevents the application from crashing during scanning operations.
            catch (Exception)
            {
                return INVALID_FSB_VERSION_CHAR;
            }
            return INVALID_FSB_VERSION_CHAR;
        }

        #endregion
    }
}