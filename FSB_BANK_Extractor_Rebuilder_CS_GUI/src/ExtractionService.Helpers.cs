/**
 * @file ExtractionService.Helpers.cs
 * @brief Partial of the extraction service: decode and report helpers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>ExtractionService</c> class (the FMOD container-to-WAV
 * extraction engine). It holds the private PCM/WAV writer <c>ExtractSoundDataAsync</c>,
 * the per-session <c>DisposeLoggers</c> helper, the output path reservation helper
 * <c>ReserveUniqueOutputPath</c>, the encoding-aware CSV export entry
 * point <c>ExportToCsvAsync</c>, and the recursive CSV snapshot builder <c>SnapshotNodesForCsv</c>.
 * The code is a verbatim move from the former single-file ExtractionService.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-15
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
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
        /// <param name="cancellationToken">
        /// Cancels the write. The token is read while the PCM data is streamed and again before the scratch file is
        /// moved into place, so a cancelled request never replaces the destination; the scratch file is removed either way.
        /// </param>
        /// <returns>The number of bytes written to the file, or -1 on failure.</returns>
        private async Task<long> ExtractSoundDataAsync(Sound sound, AudioInfo info, string outputPath, IProgress<ProgressReport> progress, bool overwriteExisting = true, CancellationToken cancellationToken = default(CancellationToken))
        {
            // The WAV is written to a sibling scratch file and only moved into place once it is complete, so a
            // failed or interrupted decode can never truncate an existing file at the destination.
            string partialPath = outputPath + PARTIAL_FILE_SUFFIX;

            long bytesWritten = 0;
            try
            {
                // Retrieve audio format metadata directly from the FMOD sound handle. These three reads are made
                // outside _coreSystemLock, unlike the other native FMOD calls that take that lock in this class.
                sound.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                sound.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                sound.getDefaults(out float rate, out _);

                // Decide how this MPEG sub-sound's decoded length is known before anything is written. A sample whose
                // length no frame count could confirm is decoded in memory by the caller while its payload fits the
                // in-memory bound, and streams its declared length with a warning when the payload is above that bound.
                // Only one that is too large for the decoder and also declares no sample count is refused here with
                // the reason: streaming it would publish whatever FMOD estimated, and the scratch file is removed by the
                // finally below, so nothing is published for it.
                Utilities.MpegExtractionPlan mpegPlan = Utilities.PlanMpegExtraction(info);
                if (mpegPlan.FailureReason != null)
                {
                    Utilities.RecordDiagnostic($"Sub-sound '{info.Name}' was not written: {mpegPlan.FailureReason}.");
                    System.Diagnostics.Debug.WriteLine($"ExtractSoundDataAsync: sub-sound '{info.Name}' was not written: {mpegPlan.FailureReason}.");
                    return -1;
                }

                // FMOD derives the MPEG PCMBYTES from the container's declared sample count, and readData does not
                // stop at the end of the sub-sound. A short declaration therefore truncates the tail and a long one
                // appends the next sample's audio. The stored frame sequence gives an independent length; when the
                // scan is unavailable the declared value is kept.
                if (mpegPlan.LengthVerified && mpegPlan.PayloadPcmBytes != lenBytes)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"ExtractSoundDataAsync: MPEG PCM length for '{info.Name}' declared {lenBytes} but payload has {mpegPlan.PayloadPcmBytes}; using the payload value.");
                    lenBytes = mpegPlan.PayloadPcmBytes;
                }

                // A payload above the in-memory bound keeps its declared length because the frames cannot be held,
                // which is safe for memory but leaves the length unverified, so that is reported with the item.
                if (mpegPlan.Warning != null)
                {
                    Utilities.RecordDiagnostic($"Sub-sound '{info.Name}': {mpegPlan.Warning}.");
                    System.Diagnostics.Debug.WriteLine($"ExtractSoundDataAsync: sub-sound '{info.Name}': {mpegPlan.Warning}.");
                }

                // FMOD can sometimes return an invalid default rate; fall back to our parsed metadata.
                if (rate < MIN_VALID_SAMPLE_RATE)
                {
                    rate = info.Frequency;
                }

                // A format FMOD cannot describe is refused here only for zero channels or negative bits: both leave the
                // header without a usable frame layout. A zero bit depth is not a failure though: FMOD reports 0 when
                // it does not know, and the fallback below substitutes 16 bits. A non-byte-aligned bit depth is also
                // normalized to a byte-aligned fallback below, not rejected.
                if (ch < 1 || bits < 0)
                {
                    Utilities.RecordDiagnostic($"Sub-sound '{info.Name}' was not written: FMOD reported an unusable format ({ch} channels, {bits} bits).");
                    System.Diagnostics.Debug.WriteLine($"ExtractSoundDataAsync: sub-sound '{info.Name}' was not written: unusable format ({ch} channels, {bits} bits).");
                    return -1;
                }

                // A zero or non-byte-aligned bit depth falls back to the sample's own value and then to 16 bits,
                // keeping the WAV header byte-aligned.
                if (bits <= 0 || (bits % 8) != 0)
                {
                    int fallbackBits = info.Bits > 0 ? info.Bits : 16;
                    if ((fallbackBits % 8) != 0)
                    {
                        fallbackBits = 16;
                    }
                    if (bits != fallbackBits)
                    {
                        System.Diagnostics.Debug.WriteLine($"ExtractSoundDataAsync: sub-sound '{info.Name}' reported {bits} bits; using {fallbackBits}.");
                        bits = fallbackBits;
                    }
                }

                // RIFF 8-bit PCM is always unsigned while an FSB payload may store it signed. The in-memory
                // direct-PCM path already applies this sign flip; the streaming path wrote the raw bytes, so the
                // same sample changed polarity depending on which path produced it.
                bool flipPcm8 = bits == 8 && !info.Pcm8Unsigned;

                // The WAV header carries the data length in a signed 32-bit field and counts 36 of its bytes in the RIFF
                // chunk size, so 'int.MaxValue - 36' is the largest PCM length a header can describe. A longer sound
                // would make '36 + lenBytes' wrap and publish a file whose declared sizes are bogus, so it is refused
                // before anything is written. The loop chunk adds its own 68 bytes to that RIFF total, so a sample
                // that carries loop points has a lower ceiling; both are checked because the loop is resolved below.
                // A zero length has nothing to write at all and is refused for every codec: publishing a 44-byte
                // header alone would report an empty extraction as a success. An FSB5 MPEG sub-sound whose container
                // declares no sample count reports PCMBYTES 0 and used to hit the old MPEG exemption; the caller's
                // MPEG plan now routes it to the in-memory decoder or refuses it before this check is reached.
                const int riffSizeOverhead = 36;
                bool lengthTooLarge = lenBytes > int.MaxValue - riffSizeOverhead;
                if (!lengthTooLarge)
                {
                    // CreateWavHeader writes '36 + smplSize + length' into the RIFF chunk size and the same total into
                    // the header it returns, so a length in the window just below the plain ceiling would wrap once the
                    // loop chunk is present.
                    int frameSizeForLoop = (ch > 0 ? ch : 1) * ((bits > 0 ? bits : 16) / 8);
                    int frameCountForLoop = frameSizeForLoop > 0 ? (int)(lenBytes / frameSizeForLoop) : 0;
                    Utilities.ResolveWavLoopSamples(info, frameCountForLoop, out uint? probeLoopStart, out uint? probeLoopEnd);
                    if (probeLoopStart.HasValue && probeLoopEnd.HasValue)
                    {
                        lengthTooLarge = lenBytes > int.MaxValue - riffSizeOverhead - Utilities.SMPL_CHUNK_TOTAL_SIZE;
                    }
                }
                if (lengthTooLarge || lenBytes == 0)
                {
                    string reason = lengthTooLarge
                        ? $"PCM length {lenBytes} bytes exceeds the 32-bit WAV header range"
                        : "the decoded PCM length is zero";
                    Utilities.RecordDiagnostic($"Sub-sound '{info.Name}' was not written: {reason}.");
                    System.Diagnostics.Debug.WriteLine($"ExtractSoundDataAsync: sub-sound '{info.Name}' was not written: {reason}.");
                    return -1;
                }

                progress?.Report(new ProgressReport("Writing to disk...", 0));

                int originalHeaderLength = 0;
                bool rebuildHeader = false;
                byte[] rebuiltHeader = null;
                long rebuiltDataLength = 0;

                using (FileStream fs = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeLarge, FileOptions.Asynchronous))
                {
                    // Create and write the WAV header first.
                    int bytesPerSample = (bits > 0 ? bits : 16) / 8;
                    int frameSize = ch * bytesPerSample;
                    int frameCount = frameSize > 0 ? (int)(lenBytes / frameSize) : 0;
                    Utilities.ResolveWavLoopSamples(info, frameCount, out uint? loopStart, out uint? loopEnd);
                    byte[] header = Utilities.CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT, loopStart, loopEnd);
                    originalHeaderLength = header.Length;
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
                        if (cancellationToken.IsCancellationRequested)
                        {
                            return -1;
                        }

                        // Never request more than the remaining declared PCM bytes: FMOD ends a stream
                        // permanently with ERR_FILE_EOF once a request exceeds what is immediately
                        // available, which silently truncates the rest of the sound.
                        uint remaining = (uint)(lenBytes - totalRead);
                        if (remaining < (uint)buf.Length)
                        {
                            buf = new byte[remaining];
                        }

                        uint read = 0;
                        RESULT readResult;
                        lock (_coreSystemLock)
                        {
                            readResult = sound.readData(buf, out read);
                        }
                        if (read == 0)
                        {
                            // Only the end of the data may end the loop quietly; any other result would otherwise be
                            // published as a successfully short WAV, indistinguishable from a clean EOF.
                            if (readResult != RESULT.OK && readResult != RESULT.ERR_FILE_EOF)
                            {
                                Utilities.RecordDiagnostic(
                                    $"Sub-sound '{info.Name}' could not be read ({readResult}); using the in-memory decoder.");
                                return -1;
                            }
                            break;
                        }

                        if (flipPcm8)
                        {
                            for (int i = 0; i < (int)read; i++)
                            {
                                buf[i] ^= 0x80;
                            }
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

                    // A short read means the stream ended before the declared PCM length.
                    // If bytes were written, update the WAV header with actual data length so the file
                    // is canonical and valid rather than failing over to in-memory fallback.
                    if (totalRead < lenBytes)
                    {
                        if (totalRead == 0)
                        {
                            return -1;
                        }

                        // The item is still published as a success below, so the truncation cannot go to the failure
                        // list: that list is fed by RecordDiagnostic and would name a truncated item under
                        // "Failed items:" while the run still counts it as written. The status line carries it
                        // instead, which is where a recoverable notice belongs and which is visible in a release
                        // build.
                        progress?.Report(new ProgressReport(
                            $"[WARNING] {info.Name}: stream ended early, {totalRead} of {lenBytes} PCM bytes decoded.", -1));
                        System.Diagnostics.Debug.WriteLine(
                            $"ExtractSoundDataAsync: '{info.Name}' was short: {totalRead}/{lenBytes} bytes.");

                        int newFrameCount = frameSize > 0 ? (int)(totalRead / frameSize) : 0;
                        Utilities.ResolveWavLoopSamples(info, newFrameCount, out uint? updatedLoopStart, out uint? updatedLoopEnd);
                        byte[] updatedHeader = Utilities.CreateWavHeader((int)totalRead, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT, updatedLoopStart, updatedLoopEnd);

                        if (updatedHeader.Length == header.Length)
                        {
                            fs.Seek(0, SeekOrigin.Begin);
                            await fs.WriteAsync(updatedHeader, 0, updatedHeader.Length);
                            fs.SetLength(updatedHeader.Length + totalRead);
                        }
                        else
                        {
                            // The short read dropped the loop, so the replacement header is smaller (112 -> 44).
                            // Overwriting it in place would leave the old smpl bytes in front of the PCM and cut
                            // the tail, so the file is rebuilt after this stream is closed.
                            rebuildHeader = true;
                            rebuiltHeader = updatedHeader;
                            rebuiltDataLength = totalRead;
                        }
                    }

                    // Flush the managed buffer to the OS before publishing. A device-level flush (fsync) here
                    // costs tens of milliseconds per file and dominated bulk-extraction time; the .partial name
                    // plus the atomic move already keep a killed process from publishing a half-written WAV.
                    fs.Flush(false);
                    bytesWritten = fs.Length;
                }

                if (rebuildHeader)
                {
                    bytesWritten = await RewriteWavWithHeaderAsync(
                        partialPath, originalHeaderLength, rebuiltDataLength, rebuiltHeader, cancellationToken).ConfigureAwait(false);
                    if (bytesWritten < 0)
                    {
                        return -1;
                    }
                }

                // A request cancelled during the decode is not published: the destination keeps whatever it held
                // before, and the finally below removes the completed scratch file.
                if (cancellationToken.IsCancellationRequested)
                {
                    return -1;
                }

                PublishExtractedFile(partialPath, outputPath, overwriteExisting);
                return bytesWritten;
            }
            catch (Exception ex)
            {
                if (IsDiskFullException(ex))
                {
                    throw;
                }
                System.Diagnostics.Debug.WriteLine($"ExtractSoundDataAsync Error: {ex.Message}");
                return -1;
            }
            finally
            {
                // A failed or short decode leaves the scratch file behind; the destination is untouched.
                Utilities.TryDeleteFile(partialPath);
            }
        }

        #endregion
        #region WAV Header Rewrite
        /// <summary>
        /// Rewrites a scratch WAV with a new header, streaming the PCM data through unchanged.
        /// </summary>
        /// <param name="path">The scratch WAV whose header is being replaced.</param>
        /// <param name="oldHeaderLength">The length of the header currently in front of the PCM data.</param>
        /// <param name="dataLength">The number of PCM bytes to carry over.</param>
        /// <param name="newHeader">The replacement header. Its length may differ from <paramref name="oldHeaderLength"/>.</param>
        /// <param name="cancellationToken">Cancels the copy.</param>
        /// <returns>The new file length, or -1 when the rewrite failed or was cancelled.</returns>
        /// <remarks>
        /// A short read can drop the loop, which makes the replacement header smaller. Overwriting the old header
        /// in place would leave the old <c>smpl</c> bytes in front of the PCM and truncate the tail, so the data is
        /// moved to its new offset in a separate file and published atomically.
        /// </remarks>
        private static async Task<long> RewriteWavWithHeaderAsync(string path, long oldHeaderLength, long dataLength,
            byte[] newHeader, CancellationToken cancellationToken)
        {
            string rebuiltPath = path + ".hdr";
            try
            {
                using (FileStream src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeLarge, FileOptions.Asynchronous))
                using (FileStream dst = new FileStream(rebuiltPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeLarge, FileOptions.Asynchronous))
                {
                    await dst.WriteAsync(newHeader, 0, newHeader.Length).ConfigureAwait(false);
                    src.Seek(oldHeaderLength, SeekOrigin.Begin);

                    byte[] buffer = new byte[AppConstants.BufferSizeLarge];
                    long remaining = dataLength;
                    while (remaining > 0)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            return -1;
                        }

                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = await src.ReadAsync(buffer, 0, toRead).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            return -1;
                        }

                        await dst.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                        remaining -= read;
                    }

                    dst.Flush(true);
                }

                Utilities.ReplaceFileAtomic(rebuiltPath, path);
                return new FileInfo(path).Length;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"RewriteWavWithHeaderAsync failed: {ex.Message}");
                return -1;
            }
            finally
            {
                Utilities.TryDeleteFile(rebuiltPath);
            }
        }

        #endregion
        #region Published Output Swap
        /// <summary>
        /// Moves a completed scratch file into its final location.
        /// </summary>
        /// <param name="partialPath">The completed scratch file. Must exist.</param>
        /// <param name="outputPath">The destination path. Must not be null.</param>
        /// <param name="overwriteExisting">
        /// <c>true</c> to replace a file that already exists; <c>false</c> to fail instead.
        /// </param>
        /// <exception cref="IOException">
        /// Thrown when <paramref name="overwriteExisting"/> is <c>false</c> and the destination already exists.
        /// </exception>
        /// <remarks>
        /// The move happens on the same volume as the destination, so it is a rename rather than a copy. An overwrite
        /// goes through <see cref="Utilities.ReplaceFileAtomic"/>, which replaces the destination in one step and
        /// leaves the previous file untouched when that fails. Deleting the destination first and moving afterwards
        /// was the earlier shape here; it destroyed the user's file whenever the move itself then failed.
        /// </remarks>
        private static void PublishExtractedFile(string partialPath, string outputPath, bool overwriteExisting)
        {
            if (!overwriteExisting)
            {
                // A caller that did not ask to overwrite must still fail when the destination exists.
                File.Move(partialPath, outputPath);
                return;
            }

            Utilities.ReplaceFileAtomic(partialPath, outputPath);
        }

        #endregion
        #region Session Log Cleanup
        /// <summary>
        /// Disposes the log writer created for the current extraction session.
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
        /// Reserves an output path for an extracted Waveform Audio file within the current session.
        /// </summary>
        /// <remarks>
        /// Sub-sounds can share the same internal name, and name sanitization can also collapse distinct names
        /// into the same value. A name already reserved by this session always receives an incremental numeric
        /// suffix (e.g. "_1", "_2"), so one extracted sound cannot overwrite another. A name that only exists on
        /// disk from an earlier run follows the saved duplicate policy: rename (suffix), overwrite, or skip.
        /// </remarks>
        /// <param name="directory">The target directory for the output file. Must not be null.</param>
        /// <param name="baseName">The sanitized base name of the sound, without an extension. Must not be null.</param>
        /// <param name="skip"><c>true</c> when the existing file must be left alone and the item skipped.</param>
        /// <returns>A path reserved for this session, or <c>null</c> when the item is skipped.</returns>
        private string ReserveUniqueOutputPath(string directory, string baseName, out bool skip)
        {
            skip = false;

            lock (_outputPathsLock)
            {
                string candidate = Path.Combine(directory, baseName + WAV_EXTENSION);

                if (!_reservedOutputPaths.Contains(candidate) && File.Exists(candidate))
                {
                    string policy = AppSettings.DuplicatePolicy;
                    if (policy == "skip")
                    {
                        skip = true;
                        return null;
                    }

                    if (policy == "overwrite")
                    {
                        _reservedOutputPaths.Add(candidate);
                        return candidate;
                    }
                }

                int suffix = 1;
                while (!_reservedOutputPaths.Add(candidate) || File.Exists(candidate))
                {
                    candidate = Path.Combine(directory, $"{baseName}_{suffix++}{WAV_EXTENSION}");
                }

                return candidate;
            }
        }

        #endregion
        #endregion

        #region 6. CSV Export & Disk-Full Detection

        #region CSV Row Model
        /// <summary>
        /// One flattened CSV row: the node's full path, its display text and its data payload.
        /// </summary>
        private sealed class CsvNodeRecord
        {
            public string CurrentPath;
            public string NodeText;
            public NodeData Data;
        }

        #endregion
        #region CSV Export Entry
        /// <summary>
        /// Asynchronously exports the structure of all loaded nodes to a CSV file using the supplied encoding.
        /// </summary>
        /// <param name="nodes">The root collection of TreeNodes to export. Must not be null.</param>
        /// <param name="filePath">The path where the CSV file will be saved. Must be a valid and writable path.</param>
        /// <param name="encoding">
        /// The encoding the CSV is written with. Pass <see cref="Encoding.UTF8"/> to emit a byte order mark;
        /// <c>null</c> falls back to UTF-8 without one.
        /// </param>
        /// <remarks>
        /// The header and the column layout live here next to the row builder that produces them. The CSV is
        /// meant to be opened in Excel, so this entry point writes UTF-8 with a BOM: without it Excel guesses
        /// the encoding and mangles Korean and Japanese names. The BOM-less overload that manifest writers use
        /// is left untouched.
        /// </remarks>
        public async Task ExportToCsvAsync(TreeNodeCollection nodes, string filePath, Encoding encoding, CancellationToken cancellationToken = default(CancellationToken))
        {
            var records = new List<CsvNodeRecord>();
            SnapshotNodesForCsv(nodes, records, "");

            await Task.Run(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sb = new StringBuilder();
                sb.AppendLine(CSV_HEADER);
                foreach (var record in records)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AppendCsvRecord(record, sb);
                }
                cancellationToken.ThrowIfCancellationRequested();

                // Write beside the destination and swap it in, so a failed or cancelled export cannot destroy an
                // existing CSV at that path. Writing straight to filePath truncated it before the first byte
                // landed, which lost the previous export whenever the write then failed.
                //
                // The suffix is appended to the already-complete ".csv" name, so it cannot collide with the audio
                // scratch path, which is the ".partial" of the WAV being extracted (two different files, and the
                // two operations are mutually exclusive anyway).
                string scratchPath = filePath + ".partial";
                try
                {
                    await Utilities.WriteAllTextAsync(scratchPath, sb.ToString(), encoding);
                    cancellationToken.ThrowIfCancellationRequested();
                    Utilities.ReplaceFileAtomic(scratchPath, filePath);
                }
                finally
                {
                    Utilities.TryDeleteFile(scratchPath);
                }
            }, cancellationToken);
        }

        #endregion
        #region CSV Row Snapshot & Building
        /// <summary>
        /// Flattens the node tree into CSV snapshot rows; this must be called on the UI thread.
        /// </summary>
        private static void SnapshotNodesForCsv(TreeNodeCollection nodes, List<CsvNodeRecord> records, string path)
        {
            if (nodes == null)
            {
                return;
            }

            foreach (TreeNode node in nodes)
            {
                string currentPath = string.IsNullOrEmpty(path) ? node.Text : $"{path}/{node.Text}";
                if (node.Tag is NodeData data)
                {
                    records.Add(new CsvNodeRecord
                    {
                        CurrentPath = currentPath,
                        NodeText = node.Text,
                        Data = data
                    });
                }
                if (node.Nodes.Count > 0)
                {
                    SnapshotNodesForCsv(node.Nodes, records, currentPath);
                }
            }
        }

        /// <summary>
        /// Emits one CSV row, writing its fields in the exact column order defined by CSV_HEADER.
        /// </summary>
        private void AppendCsvRecord(CsvNodeRecord record, StringBuilder sb)
        {
            string currentPath = record.CurrentPath;
            string nodeText = record.NodeText;
            NodeData data = record.Data;
            var fields = new List<string>(26);

            // Common fields.
            fields.Add(data.Type.ToString());
            fields.Add(Utilities.SanitizeCsvField(currentPath));
            fields.Add(Utilities.SanitizeCsvField(nodeText));

                    if (data is AudioDataNode audioNode)
                    {
                        AudioInfo info = audioNode.CachedAudio;
                        var details = audioNode.GetDetails();
                        string encoding = Utilities.GetDetailValue(details, "Format", "Encoding");
                        string container = Utilities.GetDetailValue(details, "Format", "Container");

                        // Add fields in the exact order of the header.
                        fields.Add(FormatCsvNumber(info.Index));
                        fields.Add(Utilities.SanitizeCsvField(Path.GetFileName(Utilities.GetDisplaySourcePath(info))));
                        fields.Add(FormatCsvNumber(info.LengthMs));
                        fields.Add(FormatCsvNumber(info.LengthPcm));
                        fields.Add(encoding);
                        fields.Add(container);
                        fields.Add(FormatCsvNumber(info.Channels));
                        fields.Add(FormatCsvNumber(info.Bits));
                        fields.Add(FormatCsvNumber(info.Frequency));
                        fields.Add(FormatCsvNumber(info.Priority));
                        fields.Add(Utilities.SanitizeCsvField(info.Mode.ToString()));
                        fields.Add(FormatCsvNumber(info.LoopStart));
                        fields.Add(FormatCsvNumber(info.LoopEnd));
                        fields.Add(FormatCsvNumber(info.MinDistance3D, "F2"));
                        fields.Add(FormatCsvNumber(info.MaxDistance3D, "F2"));
                        fields.Add(FormatCsvNumber(info.InsideConeAngle, "F2"));
                        fields.Add(FormatCsvNumber(info.OutsideConeAngle, "F2"));
                        fields.Add(FormatCsvNumber(info.OutsideVolume, "F2"));
                        fields.Add(info.MusicChannelCount > 0 ? FormatCsvNumber(info.MusicChannelCount) : "");
                        fields.Add(info.MusicChannelCount > 0 ? FormatCsvNumber(info.MusicSpeed, "F2") : "");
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
                            // Studio calls are serialised on the shared engine lock:
                            // this row builder runs on a pool thread and used to race playback, the analyzer and the
                            // parallel analysis workers, which all take the same lock.
                            lock (_coreSystemLock)
                            {
                                eventNode.EventObject.getID(out GUID id);
                                guid = Utilities.GuidToString(id);
                                eventNode.EventObject.getLength(out int len);
                                duration = FormatCsvNumber(len);
                            }
                        }
                        else if (data is BankNode bankNode)
                        {
                            if (bankNode.BankObject.isValid())
                            {
                                lock (_coreSystemLock)
                                {
                                    bankNode.BankObject.getID(out GUID id);
                                    guid = Utilities.GuidToString(id);
                                }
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

        #endregion
        #region CSV Number Formatting
        /// <summary>
        /// Formats a numeric value as a CSV field using the invariant culture.
        /// </summary>
        /// <param name="value">The numeric value to format. Must not be null.</param>
        /// <param name="format">An optional numeric format string such as "F2"; <c>null</c> uses the value's default format.</param>
        /// <returns>The formatted value, quoted when it contains a comma, double quote or line break.</returns>
        /// <remarks>
        /// The invariant culture is mandatory rather than cosmetic: on a comma-decimal locale such as de-DE a
        /// plain <c>ToString("F2")</c> renders 1.00 as "1,00", which every comma-separated reader - Excel
        /// included - treats as two columns and shifts the whole row.
        ///
        /// This does not go through <see cref="Utilities.SanitizeCsvField"/> in full: that helper prefixes an
        /// apostrophe to a leading <c>+</c>, <c>-</c> or <c>@</c> to defuse spreadsheet formulas, which would turn
        /// the legitimate number -1 into the text "'-1" and make a numeric column unparseable. A formatted number
        /// cannot be a formula, so only the quoting half of that helper is needed here, and quoting is applied only
        /// when the invariant rendering contains a comma, double quote or line break (a custom format string can).
        /// </remarks>
        private static string FormatCsvNumber(IFormattable value, string format = null)
        {
            string text = value.ToString(format, CultureInfo.InvariantCulture);
            if (text.IndexOf(',') < 0 && text.IndexOf('"') < 0
                && text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
            {
                return text;
            }

            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        #endregion
        #region Disk-Full Detection
        /// <summary>
        /// Determines whether the exception represents a disk full condition (ERROR_DISK_FULL or ERROR_HANDLE_DISK_FULL).
        /// </summary>
        internal static bool IsDiskFullException(Exception ex)
        {
            const int HR_ERROR_HANDLE_DISK_FULL = unchecked((int)0x80070027);
            const int HR_ERROR_DISK_FULL = unchecked((int)0x80070070);

            for (Exception cur = ex; cur != null; cur = cur.InnerException)
            {
                if (cur is IOException)
                {
                    int hr = cur.HResult;
                    if (hr == HR_ERROR_DISK_FULL || hr == HR_ERROR_HANDLE_DISK_FULL)
                    {
                        return true;
                    }
                    int win32 = hr & 0xFFFF;
                    if ((win32 == 0x27 || win32 == 0x70) && ((hr & 0xFFFF0000) == unchecked((int)0x80070000)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        #endregion
        #endregion
    }
}