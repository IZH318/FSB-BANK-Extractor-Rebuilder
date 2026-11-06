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
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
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
        /// Sanitizes a string to be used as a valid file name by replacing illegal characters.
        /// </summary>
        /// <param name="name">The proposed file name. Can be <c>null</c> or empty.</param>
        /// <returns>A sanitized string that is safe to use as a file name.</returns>
        public static string SanitizeFileName(string name)
        {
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

            // Check against reserved OS file names (e.g., CON, PRN, LPT1).
            // If matched, prepend an underscore to make it valid.
            string nameWithoutExtension = Path.GetFileNameWithoutExtension(sanitized);
            if (FileSystemDefs.ReservedFileNames.Contains(nameWithoutExtension))
            {
                sanitized = SANITIZATION_REPLACEMENT_CHAR + sanitized;
            }
            return sanitized;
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