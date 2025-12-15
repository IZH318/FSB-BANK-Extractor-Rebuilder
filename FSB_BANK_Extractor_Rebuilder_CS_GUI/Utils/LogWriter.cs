using System;
using System.IO;
using System.Text;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Provides functionality for logging messages to a file.
    /// </summary>
    public class LogWriter : IDisposable
    {
        public enum LogLevel { INFO, WARNING, ERROR }

        private StreamWriter _writer;
        private readonly object _lock = new object();

        /// <summary>
        /// Initializes a new instance of the <see cref="LogWriter"/> class.
        /// </summary>
        /// <param name="path">The file path where the log will be written.</param>
        public LogWriter(string path)
        {
            try
            {
                _writer = new StreamWriter(path, false, Encoding.UTF8) { AutoFlush = true };
            }
            catch { } // Logging initialization failed, subsequent write calls will do nothing.
        }

        /// <summary>
        /// Writes a raw string message to the log, prepended with a timestamp.
        /// </summary>
        /// <param name="message">The message to write.</param>
        public void WriteRaw(string message)
        {
            if (_writer == null) return;
            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                lock (_lock) { _writer.WriteLine($"{timestamp} | {message}"); }
            }
            catch { }
        }

        /// <summary>
        /// Writes a structured, tab-separated log entry.
        /// </summary>
        /// <param name="level">The severity level of the log.</param>
        /// <param name="values">An array of string values to be joined by tabs.</param>
        public void LogTSV(LogLevel level, params string[] values)
        {
            if (_writer == null) return;
            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string line = $"{timestamp}\t{level}\t{string.Join("\t", values)}";
                lock (_lock) { _writer.WriteLine(line); }
            }
            catch { }
        }

        /// <summary>
        /// Releases all resources used by the <see cref="LogWriter"/>.
        /// </summary>
        public void Dispose()
        {
            if (_writer != null)
            {
                try { _writer.Close(); _writer.Dispose(); } catch { }
                _writer = null;
            }
        }
    }
}
