using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Defines sets of characters and names that are invalid for file systems.
    /// </summary>
    public static class FileSystemDefs
    {
        /// <summary>
        /// Contains device names reserved by Windows that cannot be used as file names.
        /// </summary>
        public static readonly HashSet<string> ReservedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };
    }

    /// <summary>
    /// Provides helper methods for file and path operations.
    /// </summary>
    public static class FileHelper
    {
        /// <summary>
        /// Sanitizes a string to create a valid and readable file name.
        /// </summary>
        /// <param name="name">The input string to sanitize.</param>
        /// <returns>A file-system-safe string.</returns>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "_";

            // Replace common invalid characters with visually similar Unicode counterparts.
            string sanitized = name
                .Replace(':', '：')
                .Replace('*', '＊')
                .Replace('?', '？')
                .Replace('"', '＂')
                .Replace('<', '〈')
                .Replace('>', '〉')
                .Replace('|', '｜')
                .Replace('/', '／')
                .Replace('\\', '＼');

            // Replace any remaining invalid characters with an underscore.
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(sanitized.Length);

            foreach (char c in sanitized)
            {
                sb.Append(invalidChars.Contains(c) ? '_' : c);
            }

            sanitized = sb.ToString();

            // Handle reserved system file names like "CON" or "PRN".
            string nameWithoutExtension = Path.GetFileNameWithoutExtension(sanitized);
            if (FileSystemDefs.ReservedFileNames.Contains(nameWithoutExtension))
            {
                sanitized = "_" + sanitized;
            }

            return sanitized;
        }
    }
}
