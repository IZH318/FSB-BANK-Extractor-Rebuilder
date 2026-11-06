/**
 * @file ExtractionService.Helpers.cs
 * @brief Partial of the extraction service: decode and report helpers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>ExtractionService</c> class (the FMOD container-to-WAV
 * extraction engine). It holds the private PCM/WAV writer <c>ExtractSoundDataAsync</c>,
 * the per-session <c>DisposeLoggers</c> helper, the output path reservation helpers
 * <c>ReserveUniqueOutputPath</c> and <c>TryDeleteFile</c>, and the recursive CSV row
 * builder <c>ExportNodesRecursive</c>.
 * The code is a verbatim move from the former single-file ExtractionService.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class ExtractionService
    {
        #region 5. Private Helper Methods

        #region PCM Extraction & WAV Writing
        /// <summary>
        /// Extracts decoded PCM audio data from a given FMOD Sound handle and writes it to a WAV file.
        /// </summary>
        /// <param name="sound">The FMOD Sound handle (typically a subsound) to extract. Must be a valid handle.</param>
        /// <param name="info">Metadata about the audio, used for fallback values like frequency.</param>
        /// <param name="outputPath">The destination path for the WAV file. Must not be null.</param>
        /// <param name="progress">The progress reporter. Can be null.</param>
        /// <param name="overwriteExisting">
        /// <c>true</c> to overwrite an existing file at <paramref name="outputPath"/>; <c>false</c> to fail when the file already exists.
        /// </param>
        /// <returns>The number of bytes written to the file, or -1 on failure.</returns>
        private async Task<long> ExtractSoundDataAsync(Sound sound, AudioInfo info, string outputPath, IProgress<ProgressReport> progress, bool overwriteExisting = true)
        {
            long bytesWritten = 0;
            try
            {
                // Retrieve audio format metadata directly from the FMOD sound handle. These three reads are made
                // outside _coreSystemLock, unlike the other native FMOD calls that take that lock in this class.
                sound.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                sound.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                sound.getDefaults(out float rate, out _);

                // FMOD can sometimes return an invalid default rate; fall back to our parsed metadata.
                if (rate < MIN_VALID_SAMPLE_RATE)
                {
                    rate = info.Frequency;
                }

                progress?.Report(new ProgressReport("Writing to disk...", 0));

                FileMode fileMode = overwriteExisting ? FileMode.Create : FileMode.CreateNew;
                using (FileStream fs = new FileStream(outputPath, fileMode, FileAccess.Write, FileShare.None, AppConstants.BufferSizeLarge, FileOptions.Asynchronous))
                {
                    // Create and write the WAV header first.
                    byte[] header = Utilities.CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                    await fs.WriteAsync(header, 0, header.Length);

                    // Reset the read position to the start of the sub-sound's data.
                    // This is critical when reusing a parent container handle to prevent reading stale or incorrect data.
                    lock (_coreSystemLock)
                    {
                        sound.seekData(0);
                    }

                    // Read the decoded PCM data in chunks and write to the file.
                    byte[] buf = new byte[AppConstants.BufferSizeLarge];
                    uint totalRead = 0;

                    while (totalRead < lenBytes)
                    {
                        // Never request more than the remaining declared PCM bytes: FMOD ends a stream
                        // permanently with ERR_FILE_EOF once a request exceeds what is immediately
                        // available, which silently truncates the rest of the sound.
                        uint remaining = (uint)(lenBytes - totalRead);
                        if (remaining < (uint)buf.Length)
                        {
                            buf = new byte[remaining];
                        }

                        uint read = 0;
                        lock (_coreSystemLock)
                        {
                            sound.readData(buf, out read);
                        }
                        if (read == 0)
                        {
                            break;
                        }

                        await fs.WriteAsync(buf, 0, (int)read);
                        totalRead += read;

                        // Report real-time progress in megabytes for better user feedback on large files.
                        if (lenBytes > 0)
                        {
                            double currentMb = totalRead / AppConstants.BytesToMegabytes;
                            double totalMb = lenBytes / AppConstants.BytesToMegabytes;
                            int percent = (int)((double)totalRead / lenBytes * 100);
                            progress?.Report(new ProgressReport($"{currentMb:F2} MB / {totalMb:F2} MB", percent));
                        }
                    }

                    // A short read means the stream ended before the declared PCM length, so the WAV
                    // would overstate its data chunk; report the failure so the caller can fall back.
                    if (totalRead < lenBytes)
                    {
                        return -1;
                    }

                    bytesWritten = fs.Length;
                }
                return bytesWritten;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ExtractSoundDataAsync Error: {ex.Message}");
                return -1;
            }
        }

        #endregion
        #region Session Log Cleanup
        /// <summary>
        /// Disposes every per-directory logger created for the current extraction session.
        /// </summary>
        /// <remarks>
        /// <see cref="LogWriter.Dispose"/> is idempotent, so this is safe to call both when a session
        /// starts and from the <c>finally</c> that runs when the extraction body exits.
        /// </remarks>
        private void DisposeLoggers()
        {
            foreach (var logger in _loggers.Values)
            {
                logger?.Dispose();
            }
        }

        #endregion
        #region Output Path Reservation
        /// <summary>
        /// Reserves a unique output path for an extracted Waveform Audio file within the current session.
        /// </summary>
        /// <remarks>
        /// Sub-sounds can share the same internal name, and name sanitization can also collapse distinct names
        /// into the same value. Appending an incremental numeric suffix (e.g. "_1", "_2") when a path is already
        /// reserved or already exists on disk prevents one extracted sound from silently overwriting another.
        /// </remarks>
        /// <param name="directory">The target directory for the output file. Must not be null.</param>
        /// <param name="baseName">The sanitized base name of the sound, without an extension. Must not be null.</param>
        /// <returns>A path that has been reserved for this session and does not exist on disk.</returns>
        private string ReserveUniqueOutputPath(string directory, string baseName)
        {
            lock (_outputPathsLock)
            {
                string candidate = Path.Combine(directory, baseName + WAV_EXTENSION);
                int suffix = 1;

                while (!_reservedOutputPaths.Add(candidate) || File.Exists(candidate))
                {
                    candidate = Path.Combine(directory, $"{baseName}_{suffix++}{WAV_EXTENSION}");
                }

                return candidate;
            }
        }

        #endregion
        #region File Deletion Helper
        /// <summary>
        /// Deletes a file if it exists, ignoring any I/O errors.
        /// </summary>
        /// <param name="path">The path of the file to delete. Can be null or empty.</param>
        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // A locked or partially written file is left in place; the caller reports the failure instead.
            }
        }

        #endregion
        #region CSV Row Builder (Recursive)
        /// <summary>
        /// Recursively traverses a collection of TreeNodes and appends their data to a StringBuilder for CSV export.
        /// </summary>
        /// <param name="nodes">The collection of TreeNodes to process.</param>
        /// <param name="sb">The StringBuilder to append CSV lines to. Must not be null.</param>
        /// <param name="path">The current hierarchical path string, used to build the full path for the current node.</param>
        private void ExportNodesRecursive(TreeNodeCollection nodes, StringBuilder sb, string path)
        {
            foreach (TreeNode node in nodes)
            {
                string currentPath = string.IsNullOrEmpty(path) ? node.Text : $"{path}/{node.Text}";
                if (node.Tag is NodeData data)
                {
                    var fields = new List<string>(26);

                    // Common fields.
                    fields.Add(data.Type.ToString());
                    fields.Add(Utilities.SanitizeCsvField(currentPath));
                    fields.Add(Utilities.SanitizeCsvField(node.Text));

                    if (data is AudioDataNode audioNode)
                    {
                        AudioInfo info = audioNode.CachedAudio;
                        var details = audioNode.GetDetails();
                        string GetDetailValue(string group, string propName)
                        {
                            var detail = details.FirstOrDefault(d => d.Key.Equals(group, StringComparison.OrdinalIgnoreCase) && d.Value.StartsWith(propName, StringComparison.OrdinalIgnoreCase));
                            return detail.Value?.Split(new[] { ':' }, 2).LastOrDefault()?.Trim() ?? "";
                        }
                        string encoding = GetDetailValue("Format", "Encoding");
                        string container = GetDetailValue("Format", "Container");

                        // Add fields in the exact order of the header.
                        fields.Add(info.Index.ToString());
                        fields.Add(Utilities.SanitizeCsvField(Path.GetFileName(info.SourcePath)));
                        fields.Add(info.LengthMs.ToString());
                        fields.Add(info.LengthPcm.ToString());
                        fields.Add(encoding);
                        fields.Add(container);
                        fields.Add(info.Channels.ToString());
                        fields.Add(info.Bits.ToString());
                        fields.Add(info.Frequency.ToString());
                        fields.Add(info.Priority.ToString());
                        fields.Add(Utilities.SanitizeCsvField(info.Mode.ToString()));
                        fields.Add(info.LoopStart.ToString());
                        fields.Add(info.LoopEnd.ToString());
                        fields.Add(info.MinDistance3D.ToString("F2"));
                        fields.Add(info.MaxDistance3D.ToString("F2"));
                        fields.Add(info.InsideConeAngle.ToString("F2"));
                        fields.Add(info.OutsideConeAngle.ToString("F2"));
                        fields.Add(info.OutsideVolume.ToString("F2"));
                        fields.Add(info.MusicChannelCount > 0 ? info.MusicChannelCount.ToString() : "");
                        fields.Add(info.MusicChannelCount > 0 ? info.MusicSpeed.ToString("F2") : "");
                        fields.Add((info.Tags != null && info.Tags.Count > 0) ? Utilities.SanitizeCsvField(string.Join("; ", info.Tags)) : "");
                        fields.Add((info.SyncPoints != null && info.SyncPoints.Count > 0) ? Utilities.SanitizeCsvField(string.Join("; ", info.SyncPoints)) : "");
                        fields.Add("");
                    }
                    else
                    {
                        string guid = "";
                        string source = "";
                        string duration = "";

                        if (data is EventNode eventNode && eventNode.EventObject.isValid())
                        {
                            eventNode.EventObject.getID(out GUID id);
                            guid = Utilities.GuidToString(id);
                            eventNode.EventObject.getLength(out int len);
                            duration = len.ToString();
                        }
                        else if (data is BankNode bankNode)
                        {
                            if (bankNode.BankObject.isValid())
                            {
                                bankNode.BankObject.getID(out GUID id);
                                guid = Utilities.GuidToString(id);
                            }
                            source = Utilities.SanitizeCsvField(data.ExtraInfo);
                        }

                        // Correctly pad with empty fields for non-audio nodes to align the GUID.
                        fields.Add(""); // Index
                        fields.Add(source); // Source
                        fields.Add(duration); // Duration
                        fields.Add(""); // Length(pcm)
                        fields.Add(""); // Encoding
                        fields.Add(""); // Container
                        fields.Add(""); // Channels
                        fields.Add(""); // Bits
                        fields.Add(""); // Frequency(Hz)
                        fields.Add(""); // Priority
                        fields.Add(""); // Mode
                        fields.Add(""); // LoopStart
                        fields.Add(""); // LoopEnd
                        fields.Add(""); // 3D_MinDistance
                        fields.Add(""); // 3D_MaxDistance
                        fields.Add(""); // 3D_ConeInsideAngle
                        fields.Add(""); // 3D_ConeOutsideAngle
                        fields.Add(""); // 3D_ConeOutsideVolume
                        fields.Add(""); // Music_Channels
                        fields.Add(""); // Music_Speed
                        fields.Add(""); // Tags
                        fields.Add(""); // SyncPoints
                        fields.Add(guid); // GUID
                    }
                    sb.AppendLine(string.Join(",", fields));
                }
                if (node.Nodes.Count > 0)
                {
                    ExportNodesRecursive(node.Nodes, sb, currentPath);
                }
            }
        }

        #endregion
        #endregion
    }
}