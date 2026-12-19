/**
 * @file AppSettings.cs
 * @brief Persists the application's temporary-folder, extraction, analyzer and behavior settings.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One user-visible setting decides where every temporary artifact of this application is written:
 * rebuild workspaces, decrypted copies, vgmstream scratch folders and the fsbankcl cache. When the
 * setting is absent the historical default is used - the system temp folder, and no cache argument
 * so fsbankcl keeps using its own Documents-based cache.
 *
 * The same path is validated when the settings file is loaded at startup - on the UI thread, before any
 * window exists, creating a missing folder and writing a probe file - then before it is saved and again
 * before an operation starts. A configured folder that turned unusable (unplugged drive, offline share) is
 * reported with a modal message box when an operation starts, and the user chooses between continuing in the
 * default temp folder or stopping.
 *
 * The same settings file also stores the extraction target and duplicate-name policy, the analyzer
 * pane tools and display values, and the playback and detailed-log options.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: Newtonsoft.Json
 *  - Last Update: 2026-12-15
 */

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Newtonsoft.Json;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Holds the user settings and resolves every temporary path from the configured temporary folder.
    /// </summary>
    public static class AppSettings
    {
        #region Constants & Defaults
        /// <summary>Name of the settings file.</summary>
        private const string SettingsFileName = "settings.json";

        /// <summary>Default extraction target: write beside the source bank.</summary>
        private const string DefaultExtractMode = "sameAsSource";

        /// <summary>Default analysis tool for the upper analyzer pane.</summary>
        private const string DefaultAnalyzerPanel1 = "Spectrum";

        /// <summary>Default analysis tool for the lower analyzer pane.</summary>
        private const string DefaultAnalyzerPanel2 = "Spectrogram";

        /// <summary>Default loudness standard shown in the analyzer.</summary>
        private const string DefaultLoudnessStandard = "EBU R 128";

        /// <summary>Default meter response, as a fraction of the previous reading.</summary>
        private const float DefaultMeterResponse = 0.70f;

        /// <summary>Default peak hold time in milliseconds.</summary>
        private const int DefaultPeakHoldMs = 2000;

        /// <summary>Default split between the two analyzer panes.</summary>
        private const float DefaultSplitRatio = 0.50f;

        /// <summary>Default handling of an output name that already exists on disk.</summary>
        private const string DefaultDuplicatePolicy = "rename";

        /// <summary>Default for the Auto-Play on Select option.</summary>
        private const bool DefaultAutoPlayOnSelect = true;

        /// <summary>Default for the Loop Playback option.</summary>
        private const bool DefaultLoopPlayback = false;

        /// <summary>Default for the Save Detailed Logs option.</summary>
        private const bool DefaultSaveDetailedLogs = false;

        /// <summary>Name of the rebuild workspace folder under the temporary folder.</summary>
        internal const string RebuildRootFolderName = "FsbRebuildTool";

        /// <summary>Name of the fsbankcl cache folder under the temporary folder.</summary>
        internal const string FsBankCacheFolderName = "FsBankCache";

        /// <summary>The longest workspace name the rebuild service creates, in characters.</summary>
        private const int WorkspaceNameMaxUnits = 120;

        /// <summary>The maximum path length this application supports for a workspace file.</summary>
        private const int MaxPathLength = 260;

        #endregion
        #region Saved State Fields
        /// <summary>
        /// Override that wins over the configured folder in <see cref="EffectiveTempFolder"/>. Set when the
        /// configured folder is unavailable and the user chose to continue in the default temp folder; nothing
        /// ever clears it, so the default temp folder keeps being returned for the rest of the session in the
        /// calling execution context, even after the configured folder becomes usable again.
        /// </summary>
        private static readonly AsyncLocal<string> OperationRoot = new AsyncLocal<string>();

        /// <summary>
        /// The saved temporary folder, or <c>null</c> when the default temp folder is used. A saved path that
        /// failed startup validation is kept raw for the first operation's error message.
        /// </summary>
        private static string _tempFolder;

        /// <summary>Whether the saved folder failed validation when the settings file was loaded.</summary>
        private static bool _startupUnavailable;

        /// <summary>Saved extraction target: same as source, custom path or ask every time.</summary>
        private static string _extractMode = DefaultExtractMode;

        /// <summary>Saved custom extraction folder, or <c>null</c> when none was chosen.</summary>
        private static string _customExtractPath;

        /// <summary>Saved analysis tool for the upper analyzer pane.</summary>
        private static string _analyzerPanel1 = DefaultAnalyzerPanel1;

        /// <summary>Saved analysis tool for the lower analyzer pane.</summary>
        private static string _analyzerPanel2 = DefaultAnalyzerPanel2;

        /// <summary>Saved meter response, 0 to 0.99.</summary>
        private static float _meterResponse = DefaultMeterResponse;

        /// <summary>Saved peak hold time in milliseconds.</summary>
        private static int _peakHoldMs = DefaultPeakHoldMs;

        /// <summary>Saved split between the two analyzer panes, 0 to 1.</summary>
        private static float _splitRatio = DefaultSplitRatio;

        /// <summary>Saved loudness standard name.</summary>
        private static string _loudnessStandard = DefaultLoudnessStandard;

        /// <summary>Saved handling of an output name that already exists on disk.</summary>
        private static string _duplicatePolicy = DefaultDuplicatePolicy;

        /// <summary>Saved Auto-Play on Select option.</summary>
        private static bool _autoPlayOnSelect = DefaultAutoPlayOnSelect;

        /// <summary>Saved Loop Playback option.</summary>
        private static bool _loopPlayback = DefaultLoopPlayback;

        /// <summary>Saved detailed-log option.</summary>
        private static bool _saveDetailedLogs = DefaultSaveDetailedLogs;

        #endregion
        #region Temporary Folder Properties
        /// <summary>
        /// Gets the historical default temporary folder, the system temp folder.
        /// </summary>
        internal static string DefaultTempFolder
        {
            get
            {
                try
                {
                    return TrimSeparator(Path.GetFullPath(Path.GetTempPath()));
                }
                catch (Exception)
                {
                    return TrimSeparator(Path.GetTempPath());
                }
            }
        }

        /// <summary>
        /// Gets the saved temporary folder, or <c>null</c> when no custom folder is stored. A saved path that
        /// failed startup validation is returned raw while <see cref="EffectiveTempFolder"/> uses the default.
        /// </summary>
        internal static string TempFolder
        {
            get { return _tempFolder; }
        }

        /// <summary>
        /// Gets a value indicating whether a temporary folder was saved by the user.
        /// </summary>
        internal static bool HasCustomTempFolder
        {
            get { return !string.IsNullOrEmpty(_tempFolder); }
        }

        /// <summary>
        /// Gets the folder every temporary artifact is written under. A <see cref="OperationRoot"/> override set
        /// by <see cref="EnsureUsable"/> is checked before the configured folder and is never cleared, so once it
        /// is set this keeps returning the default temp folder for the rest of the session, not just one operation.
        /// </summary>
        internal static string EffectiveTempFolder
        {
            get
            {
                if (OperationRoot.Value != null)
                {
                    return OperationRoot.Value;
                }

                if (_startupUnavailable || string.IsNullOrEmpty(_tempFolder))
                {
                    return DefaultTempFolder;
                }

                return _tempFolder;
            }
        }

        /// <summary>
        /// Gets the rebuild workspace root, <c>&lt;temporary folder&gt;\FsbRebuildTool</c>.
        /// </summary>
        internal static string RebuildRoot
        {
            get { return Path.Combine(EffectiveTempFolder, RebuildRootFolderName); }
        }

        /// <summary>
        /// Gets the fsbankcl cache folder, <c>&lt;temporary folder&gt;\FsBankCache</c>.
        /// </summary>
        internal static string FsBankCacheDir
        {
            get { return Path.Combine(EffectiveTempFolder, FsBankCacheFolderName); }
        }

        #endregion
        #region Extract Settings Properties
        /// <summary>
        /// Gets the saved extraction target name.
        /// </summary>
        internal static string ExtractMode
        {
            get { return _extractMode; }
        }

        /// <summary>
        /// Gets the extraction target as the combo box index the main window uses.
        /// </summary>
        internal static int ExtractModeIndex
        {
            get
            {
                switch (_extractMode)
                {
                    case "customPath":
                        // A custom target without a folder would ask for one on every start, so it is not restored.
                        return string.IsNullOrEmpty(_customExtractPath) ? 0 : 1;
                    case "askEveryTime":
                        return 2;
                    default:
                        return 0;
                }
            }
        }

        /// <summary>
        /// Gets the saved custom extraction folder, or <c>null</c> when none was saved.
        /// </summary>
        internal static string CustomExtractPath
        {
            get { return _customExtractPath; }
        }

        #endregion
        #region Analyzer, Duplicate & Behavior Properties
        /// <summary>
        /// Gets the saved analysis tool for the upper analyzer pane.
        /// </summary>
        internal static string AnalyzerPanel1
        {
            get { return _analyzerPanel1; }
        }

        /// <summary>
        /// Gets the saved analysis tool for the lower analyzer pane.
        /// </summary>
        internal static string AnalyzerPanel2
        {
            get { return _analyzerPanel2; }
        }

        /// <summary>
        /// Gets the saved meter response, 0 to 0.99.
        /// </summary>
        internal static float MeterResponse
        {
            get { return _meterResponse; }
        }

        /// <summary>
        /// Gets the saved peak hold time in milliseconds.
        /// </summary>
        internal static int PeakHoldMs
        {
            get { return _peakHoldMs; }
        }

        /// <summary>
        /// Gets the saved split between the two analyzer panes, 0 to 1.
        /// </summary>
        internal static float SplitRatio
        {
            get { return _splitRatio; }
        }

        /// <summary>
        /// Gets the saved loudness standard name.
        /// </summary>
        internal static string LoudnessStandard
        {
            get { return _loudnessStandard; }
        }

        /// <summary>
        /// Gets the saved handling of an output name that already exists on disk:
        /// <c>rename</c>, <c>overwrite</c> or <c>skip</c>.
        /// </summary>
        internal static string DuplicatePolicy
        {
            get { return _duplicatePolicy; }
        }

        /// <summary>
        /// Gets the duplicate policy as the combo box index the settings dialog uses.
        /// </summary>
        internal static int DuplicatePolicyIndex
        {
            get
            {
                switch (_duplicatePolicy)
                {
                    case "overwrite":
                        return 1;
                    case "skip":
                        return 2;
                    default:
                        return 0;
                }
            }
        }

        /// <summary>
        /// Gets the saved Auto-Play on Select option.
        /// </summary>
        internal static bool AutoPlayOnSelect
        {
            get { return _autoPlayOnSelect; }
        }

        /// <summary>
        /// Gets the saved Loop Playback option.
        /// </summary>
        internal static bool LoopPlayback
        {
            get { return _loopPlayback; }
        }

        /// <summary>
        /// Gets the saved detailed-log option.
        /// </summary>
        internal static bool SaveDetailedLogs
        {
            get { return _saveDetailedLogs; }
        }

        #endregion
        #region Load, Apply, Save & Availability Check
        /// <summary>
        /// Loads the settings file. A missing or unreadable file leaves the default in effect.
        /// </summary>
        public static void Load()
        {
            ResetToDefaults();

            foreach (string path in GetSettingsPathCandidates())
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        continue;
                    }

                    SettingsData data = JsonConvert.DeserializeObject<SettingsData>(File.ReadAllText(path));
                    if (data == null)
                    {
                        return;
                    }

                    ApplySettings(data);

                    string stored = data.TempFolder;
                    if (string.IsNullOrWhiteSpace(stored))
                    {
                        return;
                    }

                    string normalized;
                    string reason;
                    if (Validate(stored, out normalized, out reason))
                    {
                        _tempFolder = string.Equals(normalized, DefaultTempFolder, StringComparison.OrdinalIgnoreCase)
                            ? null
                            : normalized;
                    }
                    else
                    {
                        // Keep the raw value so the first operation can explain why it is not usable.
                        _tempFolder = stored.Trim();
                        _startupUnavailable = true;
                    }

                    return;
                }
                catch (Exception)
                {
                    // An unreadable file is skipped so the next candidate can be tried.
                }
            }
        }

        /// <summary>
        /// Validates and saves a temporary folder.
        /// </summary>
        /// <param name="candidate">The folder typed by the user. Empty selects the default.</param>
        /// <param name="error">The reason the folder was rejected, or <c>null</c> on success.</param>
        /// <returns><c>true</c> when the folder was accepted and saved.</returns>
        internal static bool TryApply(string candidate, out string error)
        {
            string normalized;
            string reason;
            if (!Validate(candidate, out normalized, out reason))
            {
                error = reason;
                return false;
            }

            string toStore = string.Equals(normalized, DefaultTempFolder, StringComparison.OrdinalIgnoreCase)
                ? null
                : normalized;

            string previous = _tempFolder;
            _tempFolder = toStore;
            try
            {
                WriteSettings();
            }
            catch (Exception ex)
            {
                _tempFolder = previous;
                error = "The settings file could not be written: " + ex.Message;
                return false;
            }

            _startupUnavailable = false;
            error = null;
            return true;
        }

        /// <summary>
        /// Checks a folder before an operation starts and asks the user what to do when it is unusable.
        /// </summary>
        /// <param name="owner">The window that owns the message box.</param>
        /// <returns><c>false</c> when the user cancelled the operation.</returns>
        internal static bool EnsureUsable(IWin32Window owner)
        {
            if (!HasCustomTempFolder)
            {
                return true;
            }

            string reason;
            if (IsUsableNow(_tempFolder, out reason))
            {
                _startupUnavailable = false;
                return true;
            }

            DialogResult result = MessageBox.Show(
                owner,
                "The temporary folder set in Tools > Temporary Folder cannot be used.\n\n" +
                "Path: " + _tempFolder + "\n" +
                "Reason: " + reason + "\n\n" +
                "This operation will continue in the default temporary folder.\n\n" +
                "OK = continue with the default temporary folder\n" +
                "Cancel = stop this operation",
                "Temporary Folder Unavailable",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning);

            if (result != DialogResult.OK)
            {
                return false;
            }

            OperationRoot.Value = DefaultTempFolder;
            return true;
        }

        /// <summary>
        /// Saves the extraction target. A failed write leaves the previous values in place.
        /// </summary>
        /// <param name="mode">The selected target mode name.</param>
        /// <param name="customPath">The custom folder, or <c>null</c> when none applies.</param>
        internal static void SaveExtractSettings(string mode, string customPath)
        {
            string previousMode = _extractMode;
            string previousPath = _customExtractPath;

            _extractMode = NormalizeMode(mode);
            _customExtractPath = string.IsNullOrWhiteSpace(customPath) ? null : customPath.Trim();

            try
            {
                WriteSettings();
            }
            catch (Exception)
            {
                // A settings write that fails must not change what the session is using.
                _extractMode = previousMode;
                _customExtractPath = previousPath;
            }
        }

        /// <summary>
        /// Saves the analyzer display settings. Out-of-range values are clamped to the control limits.
        /// </summary>
        /// <param name="panel1">Upper pane analysis tool name.</param>
        /// <param name="panel2">Lower pane analysis tool name.</param>
        /// <param name="meterResponse">Meter response, 0 to 0.99.</param>
        /// <param name="peakHoldMs">Peak hold time in milliseconds, 0 to 3000.</param>
        /// <param name="splitRatio">Split between the panes, 0 to 1.</param>
        /// <param name="loudnessStandard">Loudness standard name.</param>
        internal static void SaveAnalyzerSettings(
            string panel1,
            string panel2,
            float meterResponse,
            int peakHoldMs,
            float splitRatio,
            string loudnessStandard)
        {
            string previousPanel1 = _analyzerPanel1;
            string previousPanel2 = _analyzerPanel2;
            float previousMeter = _meterResponse;
            int previousPeakHold = _peakHoldMs;
            float previousSplit = _splitRatio;
            string previousStandard = _loudnessStandard;

            _analyzerPanel1 = NormalizeTool(panel1, DefaultAnalyzerPanel1);
            _analyzerPanel2 = NormalizeTool(panel2, DefaultAnalyzerPanel2);
            _meterResponse = Clamp(meterResponse, 0f, 0.99f);
            _peakHoldMs = Math.Max(0, Math.Min(3000, peakHoldMs));
            _splitRatio = Clamp(splitRatio, 0f, 1f);
            _loudnessStandard = string.IsNullOrWhiteSpace(loudnessStandard)
                ? DefaultLoudnessStandard
                : loudnessStandard.Trim();

            try
            {
                WriteSettings();
            }
            catch (Exception)
            {
                _analyzerPanel1 = previousPanel1;
                _analyzerPanel2 = previousPanel2;
                _meterResponse = previousMeter;
                _peakHoldMs = previousPeakHold;
                _splitRatio = previousSplit;
                _loudnessStandard = previousStandard;
            }
        }

        /// <summary>
        /// Saves how an output name that already exists on disk is handled.
        /// </summary>
        /// <param name="policy">The policy name: <c>rename</c>, <c>overwrite</c> or <c>skip</c>.</param>
        internal static void SaveDuplicatePolicy(string policy)
        {
            string previous = _duplicatePolicy;
            _duplicatePolicy = NormalizeDuplicatePolicy(policy);

            try
            {
                WriteSettings();
            }
            catch (Exception)
            {
                _duplicatePolicy = previous;
            }
        }

        /// <summary>
        /// Saves the playback and logging options.
        /// </summary>
        /// <param name="autoPlayOnSelect">Whether selecting an item starts playback.</param>
        /// <param name="loopPlayback">Whether playback repeats the loop range or whole sound.</param>
        /// <param name="saveDetailedLogs">Whether extraction and rebuild write detailed logs.</param>
        internal static void SaveBehaviorSettings(bool autoPlayOnSelect, bool loopPlayback, bool saveDetailedLogs)
        {
            bool previousAutoPlay = _autoPlayOnSelect;
            bool previousLoopPlayback = _loopPlayback;
            bool previousSaveDetailedLogs = _saveDetailedLogs;

            _autoPlayOnSelect = autoPlayOnSelect;
            _loopPlayback = loopPlayback;
            _saveDetailedLogs = saveDetailedLogs;

            try
            {
                WriteSettings();
            }
            catch (Exception)
            {
                _autoPlayOnSelect = previousAutoPlay;
                _loopPlayback = previousLoopPlayback;
                _saveDetailedLogs = previousSaveDetailedLogs;
            }
        }

        #endregion
        #region Folder Validation & Probing
        /// <summary>
        /// Validates a candidate temporary folder without changing the saved setting.
        /// </summary>
        /// <param name="candidate">The folder to check. Empty selects the default.</param>
        /// <param name="normalized">The expanded, normalized folder path.</param>
        /// <param name="reason">The reason the folder is not usable, or <c>null</c> when it is.</param>
        /// <returns><c>true</c> when the folder can be used.</returns>
        internal static bool Validate(string candidate, out string normalized, out string reason)
        {
            normalized = null;
            reason = null;

            string trimmed = candidate == null ? string.Empty : candidate.Trim();
            if (trimmed.Length == 0)
            {
                normalized = DefaultTempFolder;
                return true;
            }

            try
            {
                normalized = TrimSeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(trimmed)));
            }
            catch (Exception)
            {
                reason = "The path is not a valid file-system path.";
                return false;
            }

            if (normalized.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                reason = "The path contains characters that Windows does not allow.";
                return false;
            }

            string pathRoot;
            try
            {
                pathRoot = TrimSeparator(Path.GetPathRoot(normalized));
            }
            catch (Exception)
            {
                pathRoot = null;
            }

            if (!string.IsNullOrEmpty(pathRoot) && string.Equals(normalized, pathRoot, StringComparison.OrdinalIgnoreCase))
            {
                reason = "A drive root cannot be used as the temporary folder.";
                return false;
            }

            if (IsSameOrInside(normalized, GetFolder(Environment.SpecialFolder.Windows)) ||
                IsSameOrInside(normalized, GetFolder(Environment.SpecialFolder.ProgramFiles)) ||
                IsSameOrInside(normalized, GetFolder(Environment.SpecialFolder.ProgramFilesX86)) ||
                IsSamePath(normalized, GetFolder(Environment.SpecialFolder.UserProfile)) ||
                IsSameOrInside(normalized, AppDomain.CurrentDomain.BaseDirectory))
            {
                reason = "This folder is reserved by Windows or by the application.";
                return false;
            }

            if (File.Exists(normalized))
            {
                reason = "The path points to a file, not a folder.";
                return false;
            }

            if (normalized.Length + 1 + RebuildRootFolderName.Length + 1 + WorkspaceNameMaxUnits >= MaxPathLength)
            {
                reason = "The path is too long for the rebuild workspace files it has to hold.";
                return false;
            }

            try
            {
                Directory.CreateDirectory(normalized);
                string probePath = Path.Combine(
                    normalized,
                    ".fsb_write_test_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    probe.WriteByte(0);
                }

                File.Delete(probePath);
            }
            catch (UnauthorizedAccessException)
            {
                reason = "The folder is not writable (access denied).";
                return false;
            }
            catch (IOException ex)
            {
                reason = "The folder cannot be written: " + ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                reason = "The folder cannot be used: " + ex.Message;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Checks whether a saved folder can be written to right now.
        /// </summary>
        /// <param name="path">The folder to check.</param>
        /// <param name="reason">The reason it cannot be used, or <c>null</c> when it can.</param>
        /// <returns><c>true</c> when the folder exists and is writable.</returns>
        private static bool IsUsableNow(string path, out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }

            try
            {
                if (!Directory.Exists(path))
                {
                    reason = "The folder does not exist.";
                    return false;
                }

                string probePath = Path.Combine(path, ".fsb_write_test_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    probe.WriteByte(0);
                }

                File.Delete(probePath);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                reason = "The folder is not writable (access denied).";
                return false;
            }
            catch (Exception ex)
            {
                reason = "The folder cannot be used: " + ex.Message;
                return false;
            }
        }

        #endregion
        #region Defaults, Deserialization & Value Normalization
        /// <summary>
        /// Restores every setting to its default.
        /// </summary>
        private static void ResetToDefaults()
        {
            _tempFolder = null;
            _startupUnavailable = false;
            _extractMode = DefaultExtractMode;
            _customExtractPath = null;
            _analyzerPanel1 = DefaultAnalyzerPanel1;
            _analyzerPanel2 = DefaultAnalyzerPanel2;
            _meterResponse = DefaultMeterResponse;
            _peakHoldMs = DefaultPeakHoldMs;
            _splitRatio = DefaultSplitRatio;
            _loudnessStandard = DefaultLoudnessStandard;
            _duplicatePolicy = DefaultDuplicatePolicy;
            _autoPlayOnSelect = DefaultAutoPlayOnSelect;
            _loopPlayback = DefaultLoopPlayback;
            _saveDetailedLogs = DefaultSaveDetailedLogs;
        }

        /// <summary>
        /// Applies the values read from the settings file. A missing section keeps its default.
        /// </summary>
        /// <param name="data">The deserialized settings.</param>
        private static void ApplySettings(SettingsData data)
        {
            if (data.Extract != null)
            {
                _extractMode = NormalizeMode(data.Extract.Mode);
                _customExtractPath = string.IsNullOrWhiteSpace(data.Extract.CustomPath)
                    ? null
                    : data.Extract.CustomPath.Trim();
                _duplicatePolicy = NormalizeDuplicatePolicy(data.Extract.Duplicates);
            }

            if (data.Behavior != null)
            {
                _autoPlayOnSelect = data.Behavior.AutoPlayOnSelect ?? DefaultAutoPlayOnSelect;
                _loopPlayback = data.Behavior.LoopPlayback ?? DefaultLoopPlayback;
                _saveDetailedLogs = data.Behavior.SaveDetailedLogs ?? DefaultSaveDetailedLogs;
            }

            if (data.Analyzer != null)
            {
                _analyzerPanel1 = NormalizeTool(data.Analyzer.Panel1, DefaultAnalyzerPanel1);
                _analyzerPanel2 = NormalizeTool(data.Analyzer.Panel2, DefaultAnalyzerPanel2);
                _meterResponse = data.Analyzer.MeterResponse.HasValue
                    ? Clamp(data.Analyzer.MeterResponse.Value, 0f, 0.99f)
                    : DefaultMeterResponse;
                _peakHoldMs = data.Analyzer.PeakHoldMs.HasValue
                    ? Math.Max(0, Math.Min(3000, data.Analyzer.PeakHoldMs.Value))
                    : DefaultPeakHoldMs;
                _splitRatio = data.Analyzer.SplitRatio.HasValue
                    ? Clamp(data.Analyzer.SplitRatio.Value, 0f, 1f)
                    : DefaultSplitRatio;
                _loudnessStandard = string.IsNullOrWhiteSpace(data.Analyzer.LoudnessStandard)
                    ? DefaultLoudnessStandard
                    : data.Analyzer.LoudnessStandard.Trim();
            }
        }

        /// <summary>
        /// Maps a stored extraction mode name to a known value.
        /// </summary>
        /// <param name="mode">The stored mode name.</param>
        /// <returns>The canonical mode name.</returns>
        private static string NormalizeMode(string mode)
        {
            switch ((mode ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "custompath":
                    return "customPath";
                case "askeverytime":
                    return "askEveryTime";
                default:
                    return DefaultExtractMode;
            }
        }

        /// <summary>
        /// Maps a stored duplicate policy name to a known value.
        /// </summary>
        /// <param name="policy">The stored policy name.</param>
        /// <returns>The canonical policy name.</returns>
        private static string NormalizeDuplicatePolicy(string policy)
        {
            switch ((policy ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "overwrite":
                    return "overwrite";
                case "skip":
                    return "skip";
                default:
                    return DefaultDuplicatePolicy;
            }
        }

        /// <summary>
        /// Maps a stored analysis tool name to its enum spelling.
        /// </summary>
        /// <param name="tool">The stored tool name.</param>
        /// <param name="fallback">The name to use when the stored value is unknown.</param>
        /// <returns>The canonical tool name.</returns>
        private static string NormalizeTool(string tool, string fallback)
        {
            switch ((tool ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "oscilloscope":
                    return "Oscilloscope";
                case "spectrum":
                    return "Spectrum";
                case "spectrogram":
                    return "Spectrogram";
                default:
                    return fallback;
            }
        }

        /// <summary>
        /// Clamps a value to an inclusive range.
        /// </summary>
        /// <param name="value">The value to clamp.</param>
        /// <param name="minimum">The lower bound.</param>
        /// <param name="maximum">The upper bound.</param>
        /// <returns>The clamped value.</returns>
        private static float Clamp(float value, float minimum, float maximum)
        {
            if (value < minimum)
            {
                return minimum;
            }

            if (value > maximum)
            {
                return maximum;
            }

            return value;
        }

        #endregion
        #region Serialization & File Locations
        /// <summary>
        /// Writes the settings file to the first writable location.
        /// </summary>
        private static void WriteSettings()
        {
            SettingsData data = new SettingsData
            {
                AppVersion = FSB_BANK_Extractor_Rebuilder_CS_GUI.AppVersion,
                TempFolder = _tempFolder,
                Extract = new ExtractSettings
                {
                    Mode = _extractMode,
                    CustomPath = _customExtractPath,
                    Duplicates = _duplicatePolicy
                },
                Analyzer = new AnalyzerSettings
                {
                    Panel1 = _analyzerPanel1,
                    Panel2 = _analyzerPanel2,
                    MeterResponse = _meterResponse,
                    PeakHoldMs = _peakHoldMs,
                    SplitRatio = _splitRatio,
                    LoudnessStandard = _loudnessStandard
                },
                Behavior = new BehaviorSettings
                {
                    AutoPlayOnSelect = _autoPlayOnSelect,
                    LoopPlayback = _loopPlayback,
                    SaveDetailedLogs = _saveDetailedLogs
                }
            };

            string json = JsonConvert.SerializeObject(data, Formatting.Indented);

            Exception lastError = null;
            foreach (string path in GetSettingsPathCandidates())
            {
                try
                {
                    string directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    File.WriteAllText(path, json, new UTF8Encoding(false));
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            throw lastError ?? new IOException("No writable settings location was found.");
        }

        /// <summary>
        /// Returns the settings file locations in resolution order: beside the executable, then the
        /// user profile fallback used when the installation folder is read-only.
        /// </summary>
        /// <returns>The candidate settings file paths.</returns>
        private static string[] GetSettingsPathCandidates()
        {
            string executableDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            string fallback = string.IsNullOrEmpty(localAppData)
                ? null
                : Path.Combine(localAppData, "FSB_BANK_Extractor", SettingsFileName);

            return fallback == null
                ? new[] { Path.Combine(executableDirectory, SettingsFileName) }
                : new[] { Path.Combine(executableDirectory, SettingsFileName), fallback };
        }

        #endregion
        #region Path Utilities
        /// <summary>
        /// Removes trailing directory separators while keeping a drive root intact.
        /// </summary>
        /// <param name="path">The path to trim.</param>
        /// <returns>The trimmed path.</returns>
        private static string TrimSeparator(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }

            string root = null;
            try
            {
                root = Path.GetPathRoot(path);
            }
            catch (Exception)
            {
                // A path without a recognizable root is trimmed as-is.
            }

            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrEmpty(root) && trimmed.Length < root.Length)
            {
                return root;
            }

            return trimmed;
        }

        /// <summary>
        /// Returns a special folder path, or <c>null</c> when it is unavailable.
        /// </summary>
        /// <param name="folder">The special folder to resolve.</param>
        /// <returns>The folder path, or <c>null</c>.</returns>
        private static string GetFolder(Environment.SpecialFolder folder)
        {
            try
            {
                string path = Environment.GetFolderPath(folder);
                return string.IsNullOrEmpty(path) ? null : TrimSeparator(Path.GetFullPath(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Tests whether a path is exactly the reserved folder. Only the profile root itself is reserved;
        /// folders below it, such as the system temp folder, stay usable.
        /// </summary>
        /// <param name="path">The normalized candidate path.</param>
        /// <param name="reserved">The reserved folder, or <c>null</c> to skip the test.</param>
        /// <returns><c>true</c> when both paths name the same folder.</returns>
        private static bool IsSamePath(string path, string reserved)
        {
            if (string.IsNullOrEmpty(reserved))
            {
                return false;
            }

            return string.Equals(path, TrimSeparator(reserved), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Tests whether a path is the reserved folder itself or lies inside it.
        /// </summary>
        /// <param name="path">The normalized candidate path.</param>
        /// <param name="reserved">The reserved folder, or <c>null</c> to skip the test.</param>
        /// <returns><c>true</c> when the path is inside the reserved folder.</returns>
        private static bool IsSameOrInside(string path, string reserved)
        {
            if (string.IsNullOrEmpty(reserved))
            {
                return false;
            }

            string normalizedReserved = TrimSeparator(reserved);
            if (string.Equals(path, normalizedReserved, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return path.StartsWith(
                normalizedReserved + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
        }

        #endregion
        #region Settings File Models
        /// <summary>
        /// Shape of the settings file.
        /// </summary>
        private sealed class SettingsData
        {
            /// <summary>
            /// Gets or sets the application version that wrote the file. It is recorded for diagnostics only;
            /// a mismatch does not stop the known values from being read.
            /// </summary>
            [JsonProperty("appVersion")]
            public string AppVersion { get; set; }

            /// <summary>
            /// Gets or sets the temporary folder. A missing or null value selects the default temp folder.
            /// </summary>
            [JsonProperty("tempFolder")]
            public string TempFolder { get; set; }

            /// <summary>
            /// Gets or sets the extraction target settings.
            /// </summary>
            [JsonProperty("extract")]
            public ExtractSettings Extract { get; set; }

            /// <summary>
            /// Gets or sets the analyzer display settings.
            /// </summary>
            [JsonProperty("analyzer")]
            public AnalyzerSettings Analyzer { get; set; }

            /// <summary>
            /// Gets or sets the playback and logging options.
            /// </summary>
            [JsonProperty("behavior")]
            public BehaviorSettings Behavior { get; set; }
        }

        /// <summary>
        /// Shape of the extraction settings section.
        /// </summary>
        private sealed class ExtractSettings
        {
            /// <summary>
            /// Gets or sets the target mode: <c>sameAsSource</c>, <c>customPath</c> or <c>askEveryTime</c>.
            /// </summary>
            [JsonProperty("mode")]
            public string Mode { get; set; }

            /// <summary>
            /// Gets or sets the custom target folder, or <c>null</c> when none was saved.
            /// </summary>
            [JsonProperty("customPath")]
            public string CustomPath { get; set; }

            /// <summary>
            /// Gets or sets how an output name that already exists on disk is handled:
            /// <c>rename</c>, <c>overwrite</c> or <c>skip</c>.
            /// </summary>
            [JsonProperty("duplicates")]
            public string Duplicates { get; set; }
        }

        /// <summary>
        /// Shape of the analyzer settings section. Nullable numbers keep a missing value distinguishable
        /// from a real zero.
        /// </summary>
        private sealed class AnalyzerSettings
        {
            /// <summary>Gets or sets the upper pane analysis tool name.</summary>
            [JsonProperty("panel1")]
            public string Panel1 { get; set; }

            /// <summary>Gets or sets the lower pane analysis tool name.</summary>
            [JsonProperty("panel2")]
            public string Panel2 { get; set; }

            /// <summary>Gets or sets the meter response, 0 to 0.99.</summary>
            [JsonProperty("meterResponse")]
            public float? MeterResponse { get; set; }

            /// <summary>Gets or sets the peak hold time in milliseconds.</summary>
            [JsonProperty("peakHoldMs")]
            public int? PeakHoldMs { get; set; }

            /// <summary>Gets or sets the split between the two panes, 0 to 1.</summary>
            [JsonProperty("splitRatio")]
            public float? SplitRatio { get; set; }

            /// <summary>Gets or sets the loudness standard name.</summary>
            [JsonProperty("loudnessStandard")]
            public string LoudnessStandard { get; set; }
        }

        /// <summary>
        /// Shape of the playback and logging options. Nullable flags keep a missing value distinguishable
        /// from a real false.
        /// </summary>
        private sealed class BehaviorSettings
        {
            /// <summary>Gets or sets whether selecting an item starts playback.</summary>
            [JsonProperty("autoPlayOnSelect")]
            public bool? AutoPlayOnSelect { get; set; }

            /// <summary>Gets or sets whether playback repeats the loop range or whole sound.</summary>
            [JsonProperty("loopPlayback")]
            public bool? LoopPlayback { get; set; }

            /// <summary>Gets or sets whether extraction and rebuild write detailed logs.</summary>
            [JsonProperty("saveDetailedLogs")]
            public bool? SaveDetailedLogs { get; set; }
        }
        #endregion
    }
}
