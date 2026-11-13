/**
 * @file Program.cs
 * @brief The main entry point for the application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This file configures the application environment, installs the global unhandled-exception handlers
 * and launches the main GUI form.
 * High DPI awareness is declared once in app.manifest (PerMonitorV2) and opted into by
 * App.config, so no runtime DPI call is made here.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-13
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    internal static class Program
    {
        /// <summary>
        /// A separator line used in the crash report header for visual distinction.
        /// </summary>
        /// <remarks>
        /// Mirrors <c>ExtractionService.LOG_HEADER_SEPARATOR</c> so every log this application writes reads the same way.
        /// </remarks>
        private const string LOG_HEADER_SEPARATOR = "================================================================";

        /// <summary>
        /// The application folder created inside the user profile to hold output that must not live in the installation directory.
        /// </summary>
        private const string LOG_FOLDER_NAME = "FSB_BANK_Extractor";

        /// <summary>
        /// The sub-folder that receives the crash log files.
        /// </summary>
        private const string LOG_SUBFOLDER_NAME = "logs";

        /// <summary>
        /// 해당 애플리케이션의 주 진입점입니다.
        /// </summary>
        [STAThread]
        static void Main()
        {
            // Point the DLL search path at this build's FMOD before anything else can touch it: the modules are
            // resolved by name on the first FMOD call, and each architecture keeps its own copy.
            NativeFmod.EnsureLoaded();

            // Install both global handlers before any window exists. A failure that escapes the message loop
            // (Application.ThreadException) or any other thread (AppDomain.UnhandledException) is then written
            // to a log file instead of ending the process without a trace.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnUiThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new FSB_BANK_Extractor_Rebuilder_CS_GUI());
        }

        /// <summary>
        /// Handles an exception that escaped the Windows message loop.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="ThreadExceptionEventArgs"/> carrying the exception.</param>
        /// <remarks>
        /// This is the only handler that shows a dialog, and it shows exactly one: a summary that names the
        /// log file. The exception is swallowed here (never rethrown), so a single failure cannot produce a
        /// cascade of dialogs on top of each other. The message deliberately does not promise a shutdown: a
        /// ThreadException does not terminate the message loop, so the application keeps running.
        /// </remarks>
        private static void OnUiThreadException(object sender, ThreadExceptionEventArgs e)
        {
            string logPath = WriteCrashLog("UI thread", e?.Exception);
            string logLocation = string.IsNullOrEmpty(logPath) ? "(no log file could be written)" : logPath;

            MessageBox.Show(
                $"An unexpected error occurred.\n\nDetails were written to:\n{logLocation}",
                "FSB BANK Extractor - Unexpected Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        /// <summary>
        /// Handles an exception that no thread caught and that is terminating the process.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="UnhandledExceptionEventArgs"/> carrying the exception object.</param>
        /// <remarks>
        /// No dialog is shown here on purpose: the process is already terminating and its UI thread may be
        /// unusable. The object is normally an <see cref="Exception"/>, but a corrupted-state termination can
        /// pass anything, so its string form is recorded when it is not an exception.
        /// </remarks>
        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception exception = e?.ExceptionObject as Exception;
            string details = exception != null
                ? exception.ToString()
                : $"ExceptionObject was not an Exception: {e?.ExceptionObject}";

            WriteCrashLog($"AppDomain (terminating: {e?.IsTerminating})", details);
        }

        /// <summary>
        /// Writes an exception and its stack trace to a timestamped crash log file.
        /// </summary>
        /// <param name="source">A short description of what raised the exception. Must not be <c>null</c>.</param>
        /// <param name="exception">The exception to record. Can be <c>null</c>.</param>
        /// <returns>The path of the log file that was written, or an empty string when no location was writable.</returns>
        private static string WriteCrashLog(string source, Exception exception)
        {
            string details = exception != null
                ? exception.ToString()
                : "No exception information was available.";

            return WriteCrashLog(source, details);
        }

        /// <summary>
        /// Writes a crash report to the first writable log location.
        /// </summary>
        /// <param name="source">A short description of what raised the exception. Must not be <c>null</c>.</param>
        /// <param name="details">The text to record, message and stack trace included.</param>
        /// <returns>The path of the log file that was written, or an empty string when no location was writable.</returns>
        /// <remarks>
        /// The log goes under %LOCALAPPDATA%\FSB_BANK_Extractor\logs rather than next to the executable: the
        /// installation folder is often read-only (Program Files) or protected by UAC, and a crash log that
        /// cannot be written is worthless. The temp directory is used as the fallback, and failures to write
        /// are swallowed because this code runs while the process is already dying.
        /// </remarks>
        private static string WriteCrashLog(string source, string details)
        {
            string fileName = $"crash_{DateTime.Now:yyyyMMdd_HHmmss}.log";
            string text = BuildCrashLogText(source, details);

            string[] candidateDirectories =
            {
                GetLocalAppDataLogDirectory(),
                Path.Combine(Path.GetTempPath(), LOG_FOLDER_NAME, LOG_SUBFOLDER_NAME)
            };

            foreach (string directory in candidateDirectories)
            {
                if (string.IsNullOrEmpty(directory))
                {
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(directory);
                    string logPath = Path.Combine(directory, fileName);
                    File.AppendAllText(logPath, text, new UTF8Encoding(false));
                    return logPath;
                }
                catch (Exception)
                {
                    // A missing, read-only or otherwise unusable location is skipped so the next candidate can be tried.
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Builds the log directory under the user profile.
        /// </summary>
        /// <returns>The log directory, or an empty string when the profile path is unavailable.</returns>
        private static string GetLocalAppDataLogDirectory()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(localAppData)
                ? string.Empty
                : Path.Combine(localAppData, LOG_FOLDER_NAME, LOG_SUBFOLDER_NAME);
        }

        /// <summary>
        /// Builds the crash report text: a fixed header block followed by the exception detail.
        /// </summary>
        /// <param name="source">A short description of what raised the exception. Must not be <c>null</c>.</param>
        /// <param name="details">The text to record, message and stack trace included.</param>
        /// <returns>The complete report text.</returns>
        private static string BuildCrashLogText(string source, string details)
        {
            var sb = new StringBuilder();
            sb.AppendLine(LOG_HEADER_SEPARATOR);
            sb.AppendLine("FSB_BANK_Extractor_Rebuilder_CS_GUI - unhandled exception report");
            sb.AppendLine($"Timestamp (local): {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
            sb.AppendLine($"Source           : {source}");
            sb.AppendLine($"Runtime          : {Environment.Version} (64-bit process: {Environment.Is64BitProcess}, OS: {Environment.OSVersion})");
            sb.AppendLine(LOG_HEADER_SEPARATOR);
            sb.AppendLine(details);
            sb.AppendLine();
            return sb.ToString();
        }
    }
}
