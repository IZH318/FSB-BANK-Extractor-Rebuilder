/**
 * @file Utilities.IO.cs
 * @brief Partial of the Utilities helper class: File I/O and String & Path Helpers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. It holds the asynchronous file I/O wrappers
 * and the string/path sanitisation helpers (including the nested <c>FileSystemDefs</c> type).
 * The code is a verbatim move from the former single-file Utilities.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Text Encoding Helpers

        /// <summary>
        /// Decodes the fixed-width text fields of an FSB container (sample names and name tables) without losing
        /// bytes that are not ASCII.
        /// </summary>
        /// <param name="buffer">The buffer that holds the field. Must not be <c>null</c>.</param>
        /// <param name="offset">First byte of the field. Must be inside <paramref name="buffer"/>.</param>
        /// <param name="count">Length of the field in bytes.</param>
        /// <returns>The decoded text.</returns>
        /// <remarks>
        /// FSB stores these fields as raw bytes. Well-formed banks use UTF-8, but older titles wrote the system ANSI
        /// code page (for example CP949 or CP932). Decoding as ASCII turned every byte above 0x7F into '?', which
        /// collapsed distinct names into the same output file name, so valid UTF-8 is tried first and the system
        /// ANSI code page is used as the fallback.
        /// </remarks>
        private static string DecodeFsbText(byte[] buffer, int offset, int count)
        {
            if (buffer == null || count <= 0 || offset < 0 || offset + count > buffer.Length)
            {
                return string.Empty;
            }

            try
            {
                return new UTF8Encoding(false, true).GetString(buffer, offset, count);
            }
            catch (DecoderFallbackException)
            {
                // Not valid UTF-8, so the field was written in the system ANSI code page.
                return Encoding.Default.GetString(buffer, offset, count);
            }
        }

        #endregion

        /// <summary>
        /// Decodes a fixed-width FSB name field, dropping the NUL padding that fills the remainder of the field.
        /// </summary>
        /// <param name="field">The raw field bytes. Can be <c>null</c>.</param>
        /// <returns>The decoded name, or an empty string when the field is empty.</returns>
        public static string DecodeFixedNameField(byte[] field)
        {
            if (field == null || field.Length == 0)
            {
                return string.Empty;
            }

            // The name is NUL-terminated; bytes after the terminator are padding.
            int length = Array.IndexOf(field, (byte)0);
            if (length < 0)
            {
                length = field.Length;
            }

            return DecodeFsbText(field, 0, length);
        }

        #region File I/O Helpers

        /// <summary>
        /// Asynchronously reads the entire contents of a file into a byte array.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <returns>A task that represents the asynchronous read operation. The task result contains the file's contents as a byte array.</returns>
        /// <remarks>
        /// This wrapper ensures that <see cref="FileOptions.Asynchronous"/> is used, which is critical for
        /// achieving true non-blocking I/O in .NET Framework and maintaining UI responsiveness.
        /// </remarks>
        public static async Task<byte[]> ReadAllBytesAsync(string path)
        {
            // Use FileOptions.Asynchronous for true non-blocking I/O in .NET Framework 4.8.
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, FileOptions.Asynchronous))
            using (MemoryStream ms = new MemoryStream())
            {
                await fs.CopyToAsync(ms);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Asynchronously reads the entire contents of a file into a string using UTF-8 encoding.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <returns>A task that represents the asynchronous read operation. The task result contains the file's contents as a string.</returns>
        public static async Task<string> ReadAllTextAsync(string path)
        {
            // Use FileOptions.Asynchronous to maintain UI responsiveness during large file reads.
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, FileOptions.Asynchronous))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                return await sr.ReadToEndAsync();
            }
        }

        /// <summary>
        /// Replaces <paramref name="destinationPath"/> with a completed file, without ever exposing a truncated
        /// destination.
        /// </summary>
        /// <param name="sourcePath">The complete file to move into place. Must exist.</param>
        /// <param name="destinationPath">The file to replace or create. Must not be <c>null</c>.</param>
        /// <remarks>
        /// <c>File.Copy(source, destination, true)</c> truncates the destination before it copies, so a failure in
        /// the middle leaves a partial file behind. An overwrite here never deletes the previous file first: on the
        /// same volume the destination is replaced in one step, either by
        /// <see cref="File.Replace(string, string, string)"/> or by <c>MoveFileEx</c> with
        /// <c>MOVEFILE_REPLACE_EXISTING</c>; a different volume, or one that refuses both, gets a complete staged
        /// copy moved into place. Every path therefore leaves the old file intact when the replacement fails.
        /// </remarks>
        public static void ReplaceFileAtomic(string sourcePath, string destinationPath)
        {
            if (string.IsNullOrEmpty(sourcePath) || string.IsNullOrEmpty(destinationPath))
            {
                throw new ArgumentException("ReplaceFileAtomic requires a source and a destination path.");
            }

            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException("The replacement source was not found.", sourcePath);
            }

            if (!File.Exists(destinationPath))
            {
                File.Move(sourcePath, destinationPath);
                return;
            }

            bool sameVolume = string.Equals(
                Path.GetPathRoot(Path.GetFullPath(sourcePath)),
                Path.GetPathRoot(Path.GetFullPath(destinationPath)),
                StringComparison.OrdinalIgnoreCase);

            if (sameVolume)
            {
                try
                {
                    File.Replace(sourcePath, destinationPath, null, true);
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is PlatformNotSupportedException || ex is UnauthorizedAccessException)
                {
                }

                // Unlike Delete+Move, MoveFileEx replaces in one step: a failure leaves the old destination intact.
                if (MoveFileEx(sourcePath, destinationPath, MoveFileReplaceExisting | MoveFileWriteThrough))
                {
                    return;
                }
            }

            // Different volume or the volume refused the replace: stage a complete copy beside the destination and
            // move that into place. The previous file is never deleted first.
            string directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
            if (string.IsNullOrEmpty(directory))
            {
                directory = Directory.GetCurrentDirectory();
            }

            string stagedPath = Path.Combine(directory, "~rf" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            try
            {
                File.Copy(sourcePath, stagedPath, true);
                if (!MoveFileEx(stagedPath, destinationPath, MoveFileReplaceExisting | MoveFileWriteThrough))
                {
                    throw new IOException(
                        "The replacement could not be moved into place (Win32 error " + Marshal.GetLastWin32Error() +
                        "). The previous file was left unchanged.");
                }
            }
            finally
            {
                TryDeleteFile(stagedPath);
            }

            // Only the staged path branches leave the source behind; File.Replace and MoveFileEx consume it.
            TryDeleteFile(sourcePath);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existingFileName, string newFileName, uint flags);

        private const uint MoveFileReplaceExisting = 0x00000001;
        private const uint MoveFileWriteThrough = 0x00000008;

        /// <summary>
        /// Finds the value of one detail row produced by <c>NodeData.GetDetails</c>.
        /// </summary>
        /// <param name="details">The detail rows to search. Can be <c>null</c>.</param>
        /// <param name="group">The category to match (for example "Format").</param>
        /// <param name="propertyName">The property name prefix to match (for example "Encoding").</param>
        /// <returns>The text after the first colon, trimmed, or an empty string when the row is absent.</returns>
        /// <remarks>
        /// This existed as three near-identical local functions in the extraction and context-menu code, two of which
        /// returned an empty string and one "N/A". The tri-state is expressed by returning the raw value here and
        /// letting each caller apply its own empty fallback.
        /// </remarks>
        public static string GetDetailValue(IEnumerable<KeyValuePair<string, string>> details, string group, string propertyName)
        {
            if (details == null || string.IsNullOrEmpty(group) || string.IsNullOrEmpty(propertyName))
            {
                return string.Empty;
            }

            foreach (KeyValuePair<string, string> detail in details)
            {
                if (detail.Key != null
                    && detail.Key.Equals(group, StringComparison.OrdinalIgnoreCase)
                    && detail.Value != null
                    && detail.Value.StartsWith(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    int separator = detail.Value.IndexOf(':');
                    return separator >= 0 ? detail.Value.Substring(separator + 1).Trim() : string.Empty;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Deletes a file if it exists, ignoring any I/O error.
        /// </summary>
        /// <param name="path">The file to delete. Can be null or empty.</param>
        /// <returns><c>true</c> when the file no longer exists afterwards.</returns>
        /// <remarks>
        /// Shared by every cleanup path in the application. It replaces four near-identical private helpers that had
        /// drifted apart (two of them silently swallowed the failure with no diagnostic), and it is deliberately
        /// best effort: a locked temporary file is not an error for the caller, it is retried on the next run.
        /// </remarks>
        public static bool TryDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDeleteFile failed for '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Deletes a directory tree if it exists, ignoring any I/O error.
        /// </summary>
        /// <param name="path">The directory to delete. Can be null or empty.</param>
        /// <returns><c>true</c> when the directory no longer exists afterwards.</returns>
        public static bool TryDeleteDirectory(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }

            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }

                return true;
            }
            catch (Exception ex)
            {
                // A leftover folder in the temp directory is harmless; the next run retries it.
                System.Diagnostics.Debug.WriteLine($"TryDeleteDirectory failed for '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Asynchronously writes a string to a file using UTF-8 encoding, overwriting the file if it already exists.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <param name="contents">The string to write to the file. Can be <c>null</c> or empty.</param>
        /// <returns>A task that represents the asynchronous write operation.</returns>
        /// <remarks>
        /// The output carries no byte order mark, which is what <c>manifest.json</c> and every other
        /// machine-readable writer in this application expect. Human-facing output that a spreadsheet
        /// opens, such as the CSV export, uses the encoding overload below instead.
        /// </remarks>
        public static Task WriteAllTextAsync(string path, string contents)
        {
            byte[] encodedText = Encoding.UTF8.GetBytes(contents ?? string.Empty);
            return WriteAllBytesAsync(path, encodedText);
        }

        /// <summary>
        /// Asynchronously writes a string to a file using the supplied encoding, overwriting the file if it already exists.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <param name="contents">The string to write to the file. Can be <c>null</c> or empty.</param>
        /// <param name="encoding">
        /// The encoding used to write the file. When it is <c>null</c>, UTF-8 without a byte order mark is used.
        /// </param>
        /// <returns>A task that represents the asynchronous write operation.</returns>
        /// <remarks>
        /// The encoding's preamble (byte order mark) is written ahead of the text whenever the encoding
        /// defines one, so passing <see cref="Encoding.UTF8"/> produces the BOM-prefixed UTF-8 file that
        /// Excel needs to recognise Korean or Japanese names; the two-argument overload stays BOM-less.
        /// </remarks>
        public static Task WriteAllTextAsync(string path, string contents, Encoding encoding)
        {
            if (encoding == null)
            {
                return WriteAllTextAsync(path, contents);
            }

            byte[] preamble = encoding.GetPreamble();
            byte[] body = encoding.GetBytes(contents ?? string.Empty);

            if (preamble.Length == 0)
            {
                return WriteAllBytesAsync(path, body);
            }

            byte[] encodedText = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, encodedText, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, encodedText, preamble.Length, body.Length);
            return WriteAllBytesAsync(path, encodedText);
        }

        /// <summary>
        /// Asynchronously writes a byte array to a file, overwriting the file if it already exists.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <param name="data">The byte array to write to the file. Must not be <c>null</c>.</param>
        /// <returns>A task that represents the asynchronous write operation.</returns>
        public static async Task WriteAllBytesAsync(string path, byte[] data)
        {
            // Use FileOptions.Asynchronous to ensure the UI thread is not blocked during write operations.
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeSmall, FileOptions.Asynchronous))
            {
                await fs.WriteAsync(data, 0, data.Length);
            }
        }

        /// <summary>
        /// Reports whether an exception is a file-system or resource failure rather than malformed data.
        /// </summary>
        /// <param name="ex">The exception to classify.</param>
        /// <returns><c>true</c> when retrying later or reporting a storage problem is appropriate.</returns>
        /// <remarks>
        /// Used by the decryption validation layer to keep "the file could not be read" separate from "the keyword
        /// is wrong". A malformed ciphertext is rejected by the validators with a result, never by one of these
        /// exceptions, so this predicate cannot reclassify a wrong key.
        /// </remarks>
        internal static bool IsStorageFailureException(Exception ex)
        {
            return ex is IOException
                || ex is UnauthorizedAccessException
                || ex is OutOfMemoryException
                || ex is NotSupportedException;
        }

        #endregion

        #region String & Path Helpers

        /// <summary>
        /// Sanitizes a string field for CSV output by enclosing it in quotes if it contains special characters.
        /// </summary>
        /// <param name="s">The input string. Can be <c>null</c>.</param>
        /// <returns>The sanitized string, suitable for a CSV field.</returns>
        public static string SanitizeCsvField(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }

            // A leading =, +, -, @ (or a leading tab/CR) makes Excel and LibreOffice treat the cell as a formula.
            // Names and tags come from container bytes and from filenames, so they are attacker-controlled; a leading
            // apostrophe is the spreadsheet convention that forces the value to stay text, and it is invisible in the
            // cell. This has to run before the quoting test below because a neutralised value still needs quoting for
            // any delimiter it contains.
            char first = s[0];
            if (first == '=' || first == '+' || first == '-' || first == '@' || first == '\t' || first == '\r')
            {
                s = "'" + s;
            }

            // Check for commas, double quotes, or newlines which require the field to be quoted according to CSV standards.
            if (s.Contains(",") || s.Contains("\"") || s.Contains("\n") || s.Contains("\r"))
            {
                // Escape existing double quotes by replacing them with two double quotes ("").
                string escaped = s.Replace("\"", "\"\"");
                return $"\"{escaped}\"";
            }

            return s;
        }

        /// <summary>
        /// Returns a stable eight-digit hexadecimal tag for a name.
        /// </summary>
        /// <param name="value">Original name.</param>
        /// <returns>The tag, identical for the same input across processes and runs.</returns>
        internal static string ComputeStableNameHash(string value)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty));
                return BitConverter.ToString(digest, 0, 4).Replace("-", string.Empty);
            }
        }

        /// <summary>
        /// Limits a file name while keeping its extension, for example <c>long…_hA1B2C3D4.ogg</c>.
        /// </summary>
        /// <param name="value">File name to limit.</param>
        /// <param name="maxUnits">Maximum length in Unicode code units.</param>
        /// <returns>The limited name, or <paramref name="value"/> when it already fits.</returns>
        internal static string TruncateFileName(string value, int maxUnits)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxUnits)
            {
                return value;
            }

            int extensionStart = value.LastIndexOf('.');
            if (extensionStart <= 0)
            {
                return TruncateComponent(value, maxUnits);
            }

            string extension = value.Substring(extensionStart);
            if (extension.Length < 2 || extension.Length > MAX_PRESERVED_EXTENSION_UNITS)
            {
                return TruncateComponent(value, maxUnits);
            }

            int stemBudget = maxUnits - extension.Length;
            if (stemBudget < STABLE_HASH_UNITS + 1)
            {
                // The budget is so small that a tag and the extension cannot both fit. Keep the extension and a short
                // readable prefix; losing the extension would make the file unusable to its consumer.
                if (maxUnits <= extension.Length)
                {
                    return extension.Substring(0, Math.Max(0, maxUnits));
                }

                int keep = Math.Max(0, maxUnits - extension.Length);
                return value.Substring(0, Math.Min(keep, extensionStart)).TrimEnd('.', ' ') + extension;
            }

            return TruncateComponent(value.Substring(0, extensionStart), stemBudget) + extension;
        }

        /// <summary>
        /// Limits a path component to a number of UTF-16 code units, adding a stable hash when it is cut.
        /// </summary>
        /// <param name="value">Component to limit.</param>
        /// <param name="maxUnits">Maximum length in Unicode code units.</param>
        /// <returns>The original value when it fits, otherwise a readable prefix plus a stable tag.</returns>
        /// <remarks>
        /// The hash is taken from the value this call was handed. Callers already pass their final budget
        /// (<see cref="AvailableStemUnits"/> or <see cref="SanitizeFileName(string,int)"/>), so one pass is enough and a
        /// tag is never reused from an earlier pass: reusing it made the result depend on how many times the value had
        /// been clamped, and a second pass over an already clamped name now simply hashes that name. A surrogate pair is
        /// never split, because half of one is not a valid string and Windows rejects it.
        /// </remarks>
        internal static string TruncateComponent(string value, int maxUnits)
        {
            if (string.IsNullOrEmpty(value))
            {
                return SANITIZATION_REPLACEMENT_CHAR.ToString();
            }

            if (maxUnits < STABLE_HASH_UNITS)
            {
                maxUnits = STABLE_HASH_UNITS;
            }

            if (value.Length <= maxUnits)
            {
                return value;
            }

            string tag = STABLE_HASH_TAG + ComputeStableNameHash(value);

            int keep = maxUnits - tag.Length;
            if (keep <= 0)
            {
                return tag;
            }

            if (char.IsHighSurrogate(value[keep - 1]))
            {
                keep--;
            }

            return value.Substring(0, keep).TrimEnd('.', ' ') + tag;
        }

        /// <summary>
        /// Returns how many code units a file stem may use inside a directory without overflowing the path budget.
        /// </summary>
        /// <param name="directory">Target directory.</param>
        /// <param name="extension">Extension that will be appended.</param>
        /// <param name="reservedTailUnits">Units reserved for suffixes such as <c>.partial</c> or <c>_999</c>.</param>
        /// <returns>The stem budget, clamped by the component limit and the total-path budget.</returns>
        internal static int AvailableStemUnits(string directory, string extension, int reservedTailUnits)
        {
            string ext = extension ?? string.Empty;
            int used = (directory ?? string.Empty).Length + 1 + ext.Length + reservedTailUnits;
            return Math.Max(STABLE_HASH_UNITS,
                Math.Min(PATH_LENGTH_BUDGET - used, FILESYSTEM_MAX_COMPONENT_UNITS - ext.Length - reservedTailUnits));
        }

        /// <summary>
        /// Sanitizes a string to be used as a valid file name by replacing illegal characters.
        /// </summary>
        /// <param name="name">The proposed file name. Can be <c>null</c> or empty.</param>
        /// <returns>A sanitized string that is safe to use as a file name, at most 120 code units long.</returns>
        /// <remarks>
        /// Shorthand for <see cref="SanitizeFileName(string,int)"/> with <c>SANITIZED_NAME_MAX_UNITS</c>. A caller that
        /// already knows its budget from <see cref="AvailableStemUnits"/> should pass it to the two-argument overload
        /// instead of clamping the result again: the length pass then happens once, with the budget that matters, and
        /// the name is not hashed twice.
        /// </remarks>
        public static string SanitizeFileName(string name)
        {
            return SanitizeFileName(name, SANITIZED_NAME_MAX_UNITS);
        }

        /// <summary>
        /// Sanitizes a string to be used as a valid file name, limiting it to a caller-supplied length.
        /// </summary>
        /// <param name="name">The proposed file name. Can be <c>null</c> or empty.</param>
        /// <param name="maxUnits">
        /// Maximum length in Unicode code units. A value outside the usable range is clamped to it, and a non-positive
        /// value means <c>SANITIZED_NAME_MAX_UNITS</c>.
        /// </param>
        /// <returns>A sanitized string that is safe to use as a file name and fits <paramref name="maxUnits"/>.</returns>
        /// <remarks>
        /// The length limit is applied exactly once, at the end, and through <see cref="TruncateFileName"/> so a real
        /// extension survives the cut. Applying it twice (here and again in the caller) is what made a long name grow a
        /// second tag, so callers must pass their final budget here and use the result as it comes back. A name that
        /// already fits the limit is returned untruncated; invalid characters are still sanitized above.
        /// </remarks>
        public static string SanitizeFileName(string name, int maxUnits)
        {
            if (maxUnits <= 0)
            {
                maxUnits = SANITIZED_NAME_MAX_UNITS;
            }

            // The stable tag is the shortest result this produces, and the component limit is the hard ceiling.
            maxUnits = Math.Max(STABLE_HASH_UNITS, Math.Min(maxUnits, FILESYSTEM_MAX_COMPONENT_UNITS));

            if (string.IsNullOrWhiteSpace(name))
            {
                return SANITIZATION_REPLACEMENT_CHAR.ToString();
            }

            // Replace common but invalid characters with their full-width equivalents for readability.
            string sanitized = name
                .Replace(':', '：').Replace('*', '＊').Replace('?', '？')
                .Replace('"', '＂').Replace('<', '〈').Replace('>', '〉')
                .Replace('|', '｜').Replace('/', '／').Replace('\\', '＼');

            // Remove any remaining invalid characters as defined by the OS.
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(sanitized.Length);
            foreach (char c in sanitized)
            {
                sb.Append(Array.IndexOf(invalidChars, c) != -1 ? SANITIZATION_REPLACEMENT_CHAR : c);
            }
            sanitized = sb.ToString();

            // Strip trailing dots and spaces first. Windows drops trailing dots and spaces from a name,
            // and a name that consists of nothing else collapses to empty, "." or "..", which makes
            // the caller resolve a path outside the folder it was given.
            sanitized = sanitized.TrimEnd('.', ' ');
            if (sanitized.Length == 0 || sanitized == "." || sanitized == "..")
            {
                return SANITIZATION_REPLACEMENT_CHAR.ToString();
            }

            // Separate extension (stem before first '.') and check stem against reserved OS file names (e.g., CON, PRN, LPT1).
            // If matched, wrap stem in underscores to make it valid. The wrapping happens before the single length pass
            // below, so its two extra units are already accounted for when the name is clamped.
            int dotIndex = sanitized.IndexOf('.');
            string stem = dotIndex >= 0 ? sanitized.Substring(0, dotIndex) : sanitized;
            string extension = dotIndex >= 0 ? sanitized.Substring(dotIndex) : string.Empty;

            string stemToCheck = stem.TrimEnd('.', ' ');
            if (FileSystemDefs.ReservedFileNames.Contains(stemToCheck))
            {
                sanitized = SANITIZATION_REPLACEMENT_CHAR + stemToCheck + SANITIZATION_REPLACEMENT_CHAR + extension;
            }

            // FMOD can return up to MAX_NAME_LENGTH characters, so appending ".wav" to an uncut stem already exceeds
            // the 255-unit component limit. The cap is applied once here, keeping a real extension; the caller must not
            // clamp the result again.
            return TruncateFileName(sanitized, maxUnits);
        }

        /// <summary>
        /// Contains definitions related to filesystem constraints.
        /// </summary>
        public static class FileSystemDefs
        {
            /// <summary>
            /// A set of reserved Windows file names that cannot be used as file or directory names.
            /// </summary>
            public static readonly HashSet<string> ReservedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
            };
        }

        #endregion
    }
}