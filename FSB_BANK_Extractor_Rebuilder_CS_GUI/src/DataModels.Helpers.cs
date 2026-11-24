/**
 * @file DataModels.Helpers.cs
 * @brief Helper classes and structs (progress reporting, thread-safe logging, search results).
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the DataModels split: the <c>ProgressReport</c> struct, the thread-safe
 * <c>LogWriter</c> and the UI-independent <c>SearchResultItem</c>.
 * The code is a verbatim move from the former single-file DataModels.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-25
 */

using System;
using System.IO;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    #region 5. Helper Classes & Structs

    /// <summary>
    /// Encapsulates a progress update containing a message and a percentage value.
    /// </summary>
    public struct ProgressReport
    {
        /// <summary>
        /// Gets the current status message.
        /// </summary>
        public string Status { get; }

        /// <summary>
        /// Gets the progress percentage (0-100), or a negative value when the report carries only a status message
        /// and the progress bar must be left untouched.
        /// </summary>
        public int Percentage { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ProgressReport"/> struct.
        /// </summary>
        /// <param name="status">The message describing the current step.</param>
        /// <param name="percentage">
        /// The completion percentage, clamped between 0 and 100. A negative value is preserved and means "status
        /// only": the consumer updates its message without advancing the progress bar.
        /// </param>
        public ProgressReport(string status, int percentage)
        {
            Status = status;

            // A negative value is a status-only report, so it must survive; clamping it to zero made the sentinel
            // indistinguishable from "0 percent complete" and silently distorted the progress bar.
            Percentage = percentage < 0 ? -1 : Math.Min(100, percentage);
        }
    }

    /// <summary>
    /// Provides thread-safe logging functionality to a text file.
    /// </summary>
    public class LogWriter : IDisposable
    {
        /// <summary>
        /// Defines the severity levels for log entries.
        /// </summary>
        public enum LogLevel
        {
            /// <summary>
            /// Represents an informational message.
            /// </summary>
            INFO,

            /// <summary>
            /// Represents a warning message.
            /// </summary>
            WARNING,

            /// <summary>
            /// Represents an error message.
            /// </summary>
            ERROR
        }

        /// <summary>
        /// The underlying stream writer for the log file.
        /// </summary>
        private StreamWriter _writer;

        /// <summary>
        /// A lock object to ensure thread-safe access to the stream writer.
        /// </summary>
        private readonly object _lock = new object();

        /// <summary>
        /// Initializes a new instance of the <see cref="LogWriter"/> class and opens the file stream.
        /// </summary>
        /// <param name="path">The full path to the log file to be created or overwritten.</param>
        public LogWriter(string path)
        {
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                _writer = new StreamWriter(path, false, System.Text.Encoding.UTF8)
                {
                    AutoFlush = true
                };
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FATAL: Failed to initialize LogWriter for path '{path}'. Reason: {ex.Message}");
                _writer = null;
            }
        }

        /// <summary>
        /// Writes a message to the log, prefixed with the current timestamp.
        /// </summary>
        /// <param name="message">The message to record.</param>
        public void WriteTimestamped(string message)
        {
            if (_writer == null)
            {
                return;
            }

            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                lock (_lock)
                {
                    _writer.WriteLine($"{timestamp} | {message}");
                }
            }
            catch
            {
                // Silently ignore logging failures to prevent application crashes.
            }
        }

        /// <summary>
        /// Writes a message to the log file verbatim, without adding a timestamp.
        /// </summary>
        /// <remarks>
        /// This is used when the message is already fully formatted, such as when relaying output from an external tool.
        /// </remarks>
        /// <param name="formattedMessage">The pre-formatted message to write directly to the log.</param>
        public void WriteVerbatim(string formattedMessage)
        {
            if (_writer == null)
            {
                return;
            }

            try
            {
                lock (_lock)
                {
                    _writer.WriteLine(formattedMessage);
                }
            }
            catch
            {
                // Silently ignore logging failures.
            }
        }

        /// <summary>
        /// Writes a structured tab-separated entry to the log, primarily for extraction reports.
        /// </summary>
        /// <param name="level">The severity level of the log entry.</param>
        /// <param name="values">The values to be recorded in separate columns.</param>
        public void LogTSV(LogLevel level, params string[] values)
        {
            if (_writer == null)
            {
                return;
            }

            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");

                // Timestamp and level are separate columns, so the row keeps the same fifteen tab-separated
                // columns as ExtractionService.LOG_TSV_HEADER.
                string line = $"{timestamp}\t{level}\t{string.Join("\t", values)}";

                lock (_lock)
                {
                    _writer.WriteLine(line);
                }
            }
            catch
            {
                // Silently ignore logging failures.
            }
        }

        /// <summary>
        /// Closes and disposes of the underlying stream writer.
        /// </summary>
        public void Dispose()
        {
            if (_writer != null)
            {
                try
                {
                    lock (_lock)
                    {
                        _writer.Close();
                        _writer.Dispose();
                        _writer = null;
                    }
                }
                catch
                {
                    // Ignore errors during disposal.
                    _writer = null;
                }
            }
        }
    }

    /// <summary>
    /// Represents a single search result item, decoupled from UI controls for better testability and data management.
    /// </summary>
    public class SearchResultItem
    {
        /// <summary>
        /// Gets or sets the display name of the item.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the type description of the item (e.g., "Event", "SubSound").
        /// </summary>
        public string Type { get; set; }

        /// <summary>
        /// Gets or sets the full hierarchical path of the item.
        /// </summary>
        public string FullPath { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the item is checked.
        /// </summary>
        public bool Checked { get; set; }

        /// <summary>
        /// Gets or sets the underlying data object (typically a <see cref="System.Windows.Forms.TreeNode"/>)
        /// that this search result represents.
        /// </summary>
        public object Tag { get; set; }
    }

    #endregion

}