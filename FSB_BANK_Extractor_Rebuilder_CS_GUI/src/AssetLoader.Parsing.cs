/**
 * @file AssetLoader.Parsing.cs
 * @brief Partial of the asset loader: FSB container parsing.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AssetLoader</c> class (the FMOD .bank/.fsb discovery and
 * analysis engine). It holds the version dispatch (<c>ParseFsbFromSource</c>), the FMOD-API
 * based parser (<c>ParseFsbViaFmod</c>) and the custom binary parser for legacy FSB1-FSB4
 * containers (<c>ParseLegacyFsb</c>). The nested legacy header structs live in
 * this file under the "Internal Structs for Legacy Parsing" region (lines 808-1092).
 * The code is a verbatim move from the former single-file AssetLoader.cs.
 *
 * @acknowledgements
 * The FSB1-FSB4 header and sample-header layout follows fsbext v0.3.5 by Luigi Auriemma
 * (GPL-2.0-or-later, https://github.com/gdawg/fsbext, LICENSES\FSBEXT_LICENSE.txt). It is a format
 * reference for an implementation written here, not copied source.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-16
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AssetLoader
    {
        #region 5. FSB Parsing Methods

        #region Load Cancellation State
        /// <summary>
        /// Cancellation token of the load the parsers in this file run inside, set when the load starts and left set
        /// afterwards (the loader instance serves one load). The legacy walk checks it between samples, so a cancelled
        /// load abandons the file it is on instead of finishing it, and reports the parse as failed without throwing.
        /// </summary>
        /// <remarks>
        /// It is stored on the instance because the legacy parsers are static: the rebuild and decryption callers keep
        /// passing <see cref="CancellationToken.None"/>, while the loader hands its own token to them.
        /// </remarks>
        private CancellationToken _loadToken = CancellationToken.None;

        /// <summary>
        /// Cancellation token of the load in progress, or <see cref="CancellationToken.None"/> before a load sets it.
        /// </summary>
        internal CancellationToken LoadToken
        {
            get { return _loadToken; }
            set { _loadToken = value; }
        }

        #endregion
        #region Version Dispatch & Container Setup
        /// <summary>
        /// Determines the FSB version from the file header and dispatches to the appropriate parser.
        /// </summary>
        /// <param name="path">The path to the source file containing the FSB data.</param>
        /// <param name="offset">The starting offset of the FSB data within the file.</param>
        /// <param name="parentNode">The parent <see cref="TreeNode"/> to which sub-sounds will be added.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates.</param>
        private void ParseFsbFromSource(string path, long offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            // A load that was cancelled or closed parses nothing further: the containment walk reaches this method once
            // per container and once per chunk of a bank, which is the granularity the caller can still act on.
            if (_isClosing || _loadToken.IsCancellationRequested)
            {
                return;
            }

            // Populate FsbFileNode with container-level details.
            if (parentNode.Tag is FsbFileNode fsbNode && offset >= 0 && offset <= uint.MaxValue)
            {
                Sound containerSound = new Sound();
                try
                {
                    // The transient container handle is opened, read and released inside one lock window:
                    // creating and freeing a Sound must not overlap another thread's FMOD call. The
                    // metadata queries below only read that handle and perform no file I/O.
                    lock (_fmodLock)
                    {
                        var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)offset };
                        if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out containerSound) == RESULT.OK)
                        {
                            fsbNode.ContainerInfo = Utilities.GetFsbContainerInfo(containerSound);
                        }

                        // Release the handle under the same lock that created it.
                        Utilities.SafeRelease(ref containerSound);
                    }
                }
                finally
                {
                    // Safety net for the case where the locked block threw before its own release ran. The release
                    // is taken under the lock here too: a free that overlapped another thread's FMOD call is exactly
                    // what the lock exists to prevent.
                    lock (_fmodLock)
                    {
                        Utilities.SafeRelease(ref containerSound);
                    }
                }
            }

            char version = Utilities.GetFsbVersion(path, offset);

            // GetFsbVersion reports an unknown signature as '0'. A password-protected container hides even that
            // signature, so an unknown version at the start of the file is the point where decryption is attempted;
            // the decrypted copy is parsed in its place, which keeps extraction and playback unchanged because they
            // read from the same path the parser reports.
            bool knownVersion = version >= FSB_VERSION_1 && version <= FSB_VERSION_5;
            if (!knownVersion && offset == 0)
            {
                string originalSourcePath = path;
                string decryptedPath;
                if (Utilities.TryDecryptEncryptedFsb(path, progressReporter, LoadToken, out decryptedPath))
                {
                    path = decryptedPath;
                    Utilities.RegisterOriginalSourcePath(decryptedPath, originalSourcePath);
                    version = Utilities.GetFsbVersion(path, 0);
                }
            }

            if (version == Utilities.INVALID_FSB_VERSION_CHAR)
            {
                progressReporter($"[ERROR] Could not determine FSB version at offset 0x{offset:X}", 100);
                AddUnparsedPlaceholder(parentNode, Utilities.INVALID_FSB_VERSION_CHAR);
                return;
            }

            switch (version)
            {
                case FSB_VERSION_5:
                    // FSB5 is modern and well-supported by the FMOD API. CELT, ATRAC9, XMA, IMA ADPCM, GC-ADPCM and
                    // Opus are the exceptions: the bundled FMOD build cannot decode them on Windows, and ATRAC9/XMA
                    // also need the in-house codec configuration from the sample table, so they are enumerated here
                    // first, the API is only tried when the in-house walk fails, and the walk is retried when it
                    // produces nothing.
                    int fsb5Codec = Utilities.ReadFsb5Codec(path, offset);
                    bool inHouseCodec = fsb5Codec == Utilities.Fsb5CodecCelt
                        || fsb5Codec == Utilities.Fsb5CodecAt9
                        || fsb5Codec == Utilities.Fsb5CodecXma
                        || fsb5Codec == Utilities.Fsb5CodecImaAdpcm
                        || fsb5Codec == Utilities.Fsb5CodecGcadpcm
                        || fsb5Codec == Utilities.Fsb5CodecOpus;
                    if (inHouseCodec && ParseFsb5CeltFallback(path, offset, parentNode, progressReporter))
                    {
                        break;
                    }

                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    if (parentNode.Nodes.Count == 0)
                    {
                        ParseFsb5CeltFallback(path, offset, parentNode, progressReporter);
                    }
                    break;

                case FSB_VERSION_1:
                case FSB_VERSION_2:
                case FSB_VERSION_3:
                case FSB_VERSION_4:
                    // Legacy versions (FSB1/2/3/4) are not opened by the modern FMOD API, so the custom binary
                    // parser handles their headers and per-sample data offsets. It is handed the load's token so a
                    // cancelled load stops at the next sample instead of parsing the rest of the table.
                    bool success = ParseLegacyFsb(path, offset, parentNode, version, progressReporter, _loadToken);
                    if (!success)
                    {
                        progressReporter($"[ERROR] Failed to manually parse FSB version '{version}'.", 100);
                    }
                    break;

                default:
                    // An unrecognized signature means the container is encrypted (a password is required) or not
                    // an FSB file at all, so say which possibilities remain before falling back to the API.
                    progressReporter(
                        $"[WARNING] Unsupported FSB version '{version}': the file may be encrypted (a password is required) or not an FSB container. Trying the FMOD API...",
                        50);
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    break;
            }
        }

        #endregion
        #region FMOD API Parsing
        /// <summary>
        /// Parses an FSB container using the FMOD Core API and registers the opened container for instant playback.
        /// </summary>
        /// <param name="path">The full path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data within the file.</param>
        /// <param name="parentNode">The parent <see cref="TreeNode"/> to which sub-sound nodes will be added.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates during parsing.</param>
        private void ParseFsbViaFmod(string path, long offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            if (offset < 0 || offset > uint.MaxValue)
            {
                return;
            }

            Sound sound = new Sound();
            Sound subSound = new Sound();
            bool containerOpened = false;
            FmodManager.ContainerLease containerLease = null;

            try
            {
                List<TreeNode> newNodes = new List<TreeNode>();
                int numSub = 0;
                bool subCountFailed = false;

                // Only the handle-creating and handle-deriving Core calls are serialized here. The
                // per-sub-sound metadata gathering that follows runs outside the lock on purpose:
                // Utilities.GetAudioInfo re-parses the container header from disk, and holding SyncLock
                // across that I/O would stall playback, the analyzer and every worker for the whole file.
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)offset };

                    // Open the sound ignoring tags to speed up loading and avoid metadata parsing overhead.
                    // MODE.OPENONLY is deliberately not used here: this handle stays in the container cache and is
                    // what playback plays from, and FMOD starts sub-sound 0 of an OPENONLY stream at the wrong
                    // position - the whole sub-sound came out as digital silence (measured peak 0.000000 instead
                    // of 0.706466) until another sub-sound had moved the parent stream's cursor. Extraction and
                    // the in-memory decoders open their own OPENONLY handle for readData, so they are unaffected.
                    if (_coreSystem.createSound(path, MODE.CREATESTREAM | MODE.IGNORETAGS, ref exinfo, out sound) == RESULT.OK)
                    {
                        // Register the open container handle with the FmodManager immediately.
                        // This pre-caching strategy keeps the file handle open and its headers parsed,
                        // eliminating playback latency when the user selects the sound.
                        // The cache only takes ownership when it did not already hold this key; otherwise the
                        // handle stays with this method and is released in the finally block below.
                        containerOpened = true;
                        // The lease pins the entry for as long as this method keeps calling into 'sound': from the
                        // registration on, an eviction, a stale-key drop or a cache clear retires the entry instead of
                        // releasing the handle read by the sub-sound walk below.
                        containerLease = _fmodManager.RegisterContainer(path, offset, sound);

                        // A failed count must not be mistaken for "this container has no sub-sounds": the branch
                        // below publishes a single container-level stream for numSub == 0, which would attach a real
                        // data window to a handle that was never a sub-sound. Record the failure and report it.
                        subCountFailed = sound.getNumSubSounds(out numSub) != RESULT.OK;
                    }
                }

                // The container opened exactly when 'containerOpened' is set, so it gates the sub-sound walk that
                // used to sit inside the same lock window.
                if (containerOpened)
                {
                    // An FSB5 container is described from its sample table instead: the table carries the data window,
                    // sample count, rate, channel count and codec of every sub-sound, while the Core walk below costs
                    // about 23 ms per sub-sound. That walk stays for every other container, for a table that cannot be
                    // read, and for a table that does not account for every sub-sound the container declares.
                    if (!subCountFailed && numSub > 0 && !TryAppendFsb5SampleTableNodes(path, offset, numSub, progressReporter, newNodes))
                    {
                        for (int i = 0; i < numSub; i++)
                        {
                            if (_isClosing)
                            {
                                break;
                            }

                            int subSoundProgress = (int)((float)(i + 1) / numSub * 100);
                            progressReporter($"Processing sub-sound {i + 1}/{numSub}", subSoundProgress);

                            // Re-acquire the lock for the single Core call that derives the borrowed child
                            // handle, then drop it again: the metadata read below must not run under it.
                            lock (_fmodLock)
                            {
                                sound.getSubSound(i, out subSound);
                            }

                            // The native metadata read runs under the shared lock; the FSB5 table re-parse this also
                            // performs stays outside it, because it is file I/O and holding the lock across it stalls
                            // playback and the analyzer for the whole file.
                            AudioInfo info = Utilities.GetAudioInfo(subSound, i, path, offset, _fmodLock);

                            string displayName = string.IsNullOrEmpty(info.Name) ? $"Sub_{i}" : info.Name;
                            TreeNode node = new TreeNode(displayName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                            {
                                Tag = new AudioDataNode(info, offset, path)
                            };
                            newNodes.Add(node);

                            // 'subSound' is a borrowed child of 'sound' (from getSubSound), so only its wrapper
                            // handle is cleared here; releasing it is left to the owning parent handle below.
                            Utilities.SafeClearHandle(ref subSound);
                        }
                    }
                    else if (subCountFailed)
                    {
                        // The sub-sound count could not be read. The Core walk cannot be driven without it, but the
                        // handle must not be published as one container-level stream either: that produced a node
                        // whose metadata, extraction and playback all came from the wrong level. FSB5 is retried from
                        // its sample table by the caller, so this line only says the Core count is unavailable.
                        progressReporter($"[WARNING] The sub-sound count of the container at 0x{offset:X} could not be read; it is enumerated from its sample table instead.", 100);
                    }
                    else if (numSub == 0)
                    {
                        // Handle cases where the FSB is a single stream without sub-sounds. The container handle is
                        // registered in the FMOD cache and therefore shared, so its native calls run under the lock.
                        AudioInfo info = Utilities.GetAudioInfo(sound, 0, path, offset, _fmodLock);
                        if (info.LengthMs > 0)
                        {
                            string displayName = string.IsNullOrEmpty(info.Name) ? Path.GetFileNameWithoutExtension(path) : info.Name;
                            TreeNode node = new TreeNode(displayName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                            {
                                Tag = new AudioDataNode(info, offset, path)
                            };
                            newNodes.Add(node);
                        }
                    }
                }

                if (newNodes.Count > 0)
                {
                    parentNode.Nodes.AddRange(newNodes.ToArray());
                }
            }
            finally
            {
                try
                {
                    // Only the cache's copy is retained for playback. When registration lost to an existing entry (or
                    // never happened), this handle is still owned here and must be released, under the shared lock like
                    // every other native call.
                    if (containerLease == null)
                    {
                        lock (_fmodLock)
                        {
                            Utilities.SafeRelease(ref sound);
                        }
                    }
                    else
                    {
                        // The cache owns it now; this wrapper must not keep pointing at the retained handle.
                        Utilities.SafeClearHandle(ref sound);
                    }

                    // 'subSound' is a borrowed child of 'sound', so it is never released - only its wrapper is cleared.
                    Utilities.SafeClearHandle(ref subSound);
                }
                finally
                {
                    // Always dropped, even when a native release above throws: a leaked pin would keep the entry in
                    // the retired list forever. This must be the last statement, after every use of the handle.
                    containerLease?.Dispose();
                }
            }
        }

        #endregion
        #region FSB5 Sample-Table Walk
        /// <summary>
        /// Appends a node for every sub-sound of an FSB5 container from its sample table.
        /// </summary>
        /// <param name="path">The full path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data within the file.</param>
        /// <param name="numSub">The sub-sound count the opened container reports.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates.</param>
        /// <param name="newNodes">The list the sub-sound nodes are appended to.</param>
        /// <returns>
        /// <c>true</c> when this container was handled here, either because the table described every sub-sound of it or
        /// because the walk was abandoned; <c>false</c> when the caller has to enumerate them through the FMOD API.
        /// </returns>
        /// <remarks>
        /// The sample table already carries the data window, sample count, rate, channel count and codec of every
        /// sub-sound, so one table walk replaces the getSubSound/GetAudioInfo pair per sub-sound - measured at about
        /// 23 ms each, which is what made a 2,258-sub-sound bank take 46 s. Every container the table still cannot
        /// describe (a non-FSB5 chunk, an unreadable table, a codec this build has no representation for, or a table
        /// whose entry count disagrees with the container) keeps the API walk unchanged. An entry with a zero-length
        /// data window is *not* one of those cases: it is described and published like any other entry, because a
        /// single empty sub-sound used to send the whole bank - including the thousands of sub-sounds the table does
        /// describe - through the API walk.
        /// </remarks>
        private bool TryAppendFsb5SampleTableNodes(string path, long offset, int numSub,
            Action<string, int> progressReporter, List<TreeNode> newNodes)
        {
            if (_isClosing)
            {
                // Closing the analysis abandons the walk, exactly as the API loop below abandons it at its first entry.
                return true;
            }

            if (Utilities.GetFsbVersion(path, offset) != FSB_VERSION_5)
            {
                return false;
            }

            int codec = Utilities.ReadFsb5Codec(path, offset);
            if (codec < 0)
            {
                return false;
            }

            List<Utilities.Fsb5SampleEntry> entries = Utilities.ParseFsb5SampleTable(path, offset);
            if (entries == null || entries.Count != numSub)
            {
                return false;
            }

            // Loop points live in the type-3 extra flag, not in the entry the table walk returns, so they are read once
            // for the container here and carried into every sub-sound exactly as the in-house codec walk does.
            Utilities.Fsb5LoopInfo[] loopInfos = Utilities.GetCachedFsb5LoopInfos(path, offset);

            var nodes = new List<TreeNode>(entries.Count);
            int noPayloadCount = 0;
            foreach (Utilities.Fsb5SampleEntry entry in entries)
            {
                AudioInfo info;
                Fsb5SampleInfoResult result = TryCreateFsb5SampleInfo(entry, path, offset, codec, loopInfos, out info);
                if (result == Fsb5SampleInfoResult.UnsupportedCodec)
                {
                    // The table drops an entry the API still enumerates, so the API walk keeps the bank: publishing
                    // the nodes collected so far would silently lose those sub-sounds. A codec this build cannot
                    // represent is a property of the container, so it is a different case from an empty entry.
                    return false;
                }

                // An entry with a zero-length data window keeps its node, named from the table index/name exactly like
                // a populated one. Rejecting it here is what sent a whole bank through the API walk because of one
                // empty sub-sound; the node still identifies the sub-sound and simply carries no payload.
                if (result == Fsb5SampleInfoResult.NoPayload)
                {
                    noPayloadCount++;
                }

                nodes.Add(new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                {
                    Tag = new AudioDataNode(info, offset, path)
                });
            }

            if (nodes.Count == 0)
            {
                // Nothing was published, so the caller has to fall back rather than accept an empty bank.
                return false;
            }

            newNodes.AddRange(nodes);
            progressReporter($"Parsed FSB5 {Utilities.GetFsb5CodecLabel(codec)} bank with {nodes.Count} sub-sound(s) from its sample table.", 100);

            // One INFO line for the empty entries, so the bank still reports how many of its sub-sounds carry no data
            // instead of leaving the user to find them one by one.
            if (noPayloadCount > 0)
            {
                progressReporter(
                    $"[INFO] FSB5 {Utilities.GetFsb5CodecLabel(codec)} bank: {noPayloadCount} of {nodes.Count} sub-sound(s) have no payload (0 bytes) and are listed without data.",
                    100);
            }

            return true;
        }

        #endregion
        #region FSB5 Sample Info & Codec Mapping
        /// <summary>
        /// Outcome of describing one FSB5 sample-table entry.
        /// </summary>
        /// <remarks>
        /// The two failures are kept apart on purpose. <see cref="UnsupportedCodec"/> is a property of the container
        /// and makes the caller fall back to the FMOD API walk, which may still enumerate the sub-sounds.
        /// <see cref="NoPayload"/> is a property of one entry: the table describes it completely (index, name, rate,
        /// channel count) and only its data window is empty, so the entry still becomes a node. Reporting both as
        /// "false" is what made a single empty sub-sound abandon the whole table walk.
        /// </remarks>
        private enum Fsb5SampleInfoResult
        {
            /// <summary>The entry describes a sub-sound that carries payload bytes.</summary>
            Ok,

            /// <summary>The entry describes a sub-sound whose data window is empty (zero bytes).</summary>
            NoPayload,

            /// <summary>The container's codec has no representation in this build.</summary>
            UnsupportedCodec
        }

        /// <summary>
        /// Builds the <see cref="AudioInfo"/> of one FSB5 sub-sound from its sample-table entry.
        /// </summary>
        /// <param name="entry">The sample-table entry that describes the sub-sound.</param>
        /// <param name="path">The full path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB5 data within the file.</param>
        /// <param name="codec">The codec identifier from the container's main header.</param>
        /// <param name="loopInfos">The container's loop table, or <c>null</c> when it could not be read.</param>
        /// <param name="info">
        /// Receives the populated entry when the method returns <see cref="Fsb5SampleInfoResult.Ok"/> or
        /// <see cref="Fsb5SampleInfoResult.NoPayload"/>, and the default value for
        /// <see cref="Fsb5SampleInfoResult.UnsupportedCodec"/>.
        /// </param>
        /// <returns>
        /// <see cref="Fsb5SampleInfoResult.Ok"/> when the sub-sound carries payload bytes,
        /// <see cref="Fsb5SampleInfoResult.NoPayload"/> when it describes an entry with a zero-length data window, and
        /// <see cref="Fsb5SampleInfoResult.UnsupportedCodec"/> when the codec has no representation in this build.
        /// </returns>
        /// <remarks>
        /// Shared by the FMOD-API walk and the in-house codec walk so both describe a sub-sound identically. Only the
        /// fields the sample table stores are filled: the priority, 3D, music, tag and sync-point fields are not part of
        /// it and keep their defaults on both paths.
        /// </remarks>
        private static Fsb5SampleInfoResult TryCreateFsb5SampleInfo(Utilities.Fsb5SampleEntry entry, string path, long offset,
            int codec, Utilities.Fsb5LoopInfo[] loopInfos, out AudioInfo info)
        {
            info = default(AudioInfo);

            // A zero-length data window does not make the entry undescribable: the table still carries its index, name,
            // rate and channel count, and the caller publishes a node for it. The flag is turned into the NoPayload
            // result at the end, after the codec has been checked, so an empty entry of an unrepresentable codec still
            // reports the container-level UnsupportedCodec.
            bool hasPayload = entry.DataLength > 0;

            string codecLabel = Utilities.GetFsb5CodecLabel(codec);

            info = new AudioInfo
            {
                Name = string.IsNullOrEmpty(entry.Name)
                    ? codecLabel.ToLowerInvariant() + "_" + entry.Index
                    : entry.Name,
                SourcePath = path,
                OriginalSourcePath = Utilities.GetOriginalSourcePath(path),
                FileOffset = offset,
                Index = entry.Index,
                DataOffset = entry.DataOffset,
                DataLength = entry.DataLength,
                Channels = (ushort)Math.Max(1, entry.Channels),
                Frequency = entry.Frequency > 0 ? entry.Frequency : 44100,
                Bits = 16,
                Format = SOUND_FORMAT.BITSTREAM,
                NonInterleaved = entry.NonInterleaved,
                Fsb5Codec = codec
            };

            // Carry the loop points into the metadata, both as PCM samples and as milliseconds. Extraction uses
            // the sample pair to emit a WAV smpl chunk, which is what keeps the loop across a rebuild.
            // The type-3 payload is untrusted, so the range is validated against this entry's own sample count
            // before it is published: an inverted or out-of-range loop used to reach AudioInfo and the rebuild
            // manifest, where every consumer silently clamped it away while the details panel still showed it.
            if (loopInfos != null && entry.Index >= 0 && entry.Index < loopInfos.Length && loopInfos[entry.Index].HasLoop)
            {
                Utilities.Fsb5LoopInfo loop = loopInfos[entry.Index];
                long entrySampleCount = Math.Max(0, entry.SampleCount);

                // Clamp into the entry instead of rejecting it: the legacy path and every downstream consumer clamp
                // an over-long loop, and an encoder padding the sound to a granule can leave the end a few samples
                // past the declared count. Rejecting here would drop loops the previous release preserved.
                long loopStart = Math.Min(loop.LoopStartSample, entrySampleCount);
                long loopEnd = Math.Min(loop.LoopEndSample, entrySampleCount);
                if (entrySampleCount > 0 && loopStart < loopEnd)
                {
                    info.LoopStartSamples = (uint)loopStart;
                    info.LoopEndSamples = (uint)loopEnd;
                    info.LoopStart = Utilities.SamplesToMs((uint)loopStart, info.Frequency);
                    info.LoopEnd = Utilities.SamplesToMs((uint)loopEnd, info.Frequency);
                }
                else
                {
                    // Debug-only on purpose: the sub-sound itself is still published successfully, and the only
                    // user-visible diagnostics channel appends everything to the "Failed items:" list.
                    System.Diagnostics.Debug.WriteLine(
                        $"TryCreateFsb5SampleInfo: sample {entry.Index} declares an unusable loop ({loop.LoopStartSample}..{loop.LoopEndSample} of {entrySampleCount} samples); it is ignored.");
                }
            }

            switch (codec)
            {
                case Utilities.Fsb5CodecCelt:
                    info.Mode = (FMOD.MODE)LegacyFlagOggCelt;
                    // These synthesized flags are a raw FSB sample mode, not an FMOD MODE value.
                    info.ModeIsFsbSample = true;
                    // SampleCount is expressed at the container/output rate; the decoder converts it to its
                    // internal 44100-rate frame count. Keeping it here also gives the UI a real duration.
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    info.Type = SOUND_TYPE.RAW;
                    // FSB5 stores only codec id 12. The revision is probed by the caller and shared by the container.
                    info.CeltLibVersion = Utilities.DefaultCeltLibVersion;
                    break;

                case Utilities.Fsb5CodecAt9:
                    info.Type = SOUND_TYPE.AT9;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    info.At9ConfigData = entry.At9ConfigData;
                    info.At9ConfigSize = entry.At9ConfigSize;
                    break;

                case Utilities.Fsb5CodecImaAdpcm:
                    // FSB5 codec 7 uses the same Xbox/FSB IMA layouts as the legacy containers.
                    info.Mode = (FMOD.MODE)(uint)FsbModeFlags.ImaAdpcm;
                    info.ModeIsFsbSample = true;
                    info.Type = SOUND_TYPE.RAW;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecGcadpcm:
                    // GC-ADPCM needs the coefficient table stored in the sample's type-7 extra flag.
                    info.Mode = (FMOD.MODE)(uint)FsbModeFlags.GcAdpcm;
                    info.ModeIsFsbSample = true;
                    info.Type = SOUND_TYPE.RAW;
                    info.Format = SOUND_FORMAT.BITSTREAM;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    info.DspCoefficients = entry.DspCoefficients;
                    break;

                case Utilities.Fsb5CodecOpus:
                    // Opus is decoded in-process from the length-prefixed packet stream.
                    info.Type = SOUND_TYPE.OPUS;
                    info.Format = SOUND_FORMAT.BITSTREAM;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecXma:
                    // FSB5 XMA is always XMA2.
                    info.Type = SOUND_TYPE.XMA;
                    info.XmaVersion = 2;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecMpeg:
                    info.Type = SOUND_TYPE.MPEG;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecVorbis:
                    info.Type = SOUND_TYPE.VORBIS;
                    // FMOD reports a Vorbis sub-sound as PCMFLOAT, not as a bitstream: the details panel and the CSV
                    // export showed the value FMOD reported before this walk existed, so it is kept here to stay
                    // identical. Decoding does not depend on it - the Vorbis payload goes to FMOD either way.
                    info.Format = SOUND_FORMAT.PCMFLOAT;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecPcm8:
                    // FSB5 PCM is already the raw sample data. Presenting it as RAW with the matching PCM format is
                    // what routes it through the direct raw-PCM wrap of GetDecodedWavBytes instead of a decoder.
                    info.Type = SOUND_TYPE.RAW;
                    info.Format = SOUND_FORMAT.PCM8;
                    info.Bits = 8;
                    // The sample table stores no payload sign, and FSB writes PCM8 signed, which is the FSOUND
                    // default the legacy parser assumes when neither sign bit is present. Pcm8Unsigned stays clear.
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecPcm16:
                    // FMOD reports an FSB5 PCM sub-sound as a WAV, while the RAW label only means "no compressed
                    // bitstream" to the decoders; both take the same direct wrap path. WAV is kept because it is the
                    // value the details panel and the CSV export showed before this walk existed.
                    info.Type = SOUND_TYPE.WAV;
                    info.Format = SOUND_FORMAT.PCM16;
                    info.Bits = 16;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecPcm24:
                    info.Type = SOUND_TYPE.RAW;
                    info.Format = SOUND_FORMAT.PCM24;
                    info.Bits = 24;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecPcm32:
                    info.Type = SOUND_TYPE.RAW;
                    info.Format = SOUND_FORMAT.PCM32;
                    info.Bits = 32;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecPcmFloat:
                    info.Type = SOUND_TYPE.RAW;
                    info.Format = SOUND_FORMAT.PCMFLOAT;
                    info.Bits = 32;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                case Utilities.Fsb5CodecFadpcm:
                    // FMOD reports an FADPCM sub-sound as PCM16 rather than as a bitstream, which is the value the
                    // details panel and the CSV export carried before this walk existed. Decoding is unaffected: the
                    // FADPCM payload is handed to FMOD either way.
                    info.Type = SOUND_TYPE.FADPCM;
                    info.Format = SOUND_FORMAT.PCM16;
                    info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                    break;

                default:
                    // The table walk runs for every FSB5 codec, so it can reach one this build cannot represent
                    // (VAG, HEVAG, XWMA, or anything newer). Such an entry is rejected: a node for it would carry a
                    // wrong type and then be decoded with the wrong codec.
                    info = default(AudioInfo);
                    return Fsb5SampleInfoResult.UnsupportedCodec;
            }

            if (info.Frequency > 0)
            {
                info.LengthMs = (uint)((long)info.LengthPcm * 1000 / info.Frequency);
            }

            return hasPayload ? Fsb5SampleInfoResult.Ok : Fsb5SampleInfoResult.NoPayload;
        }

        #endregion
        #region FSB5 In-House Codec Fallback
        /// <summary>
        /// Enumerates an FSB5 bank whose codec the bundled FMOD build cannot open (CELT, ATRAC9, XMA, IMA ADPCM,
        /// GC-ADPCM and Opus). The sample table is read here and every sub-sound is registered for the matching
        /// in-house decoder.
        /// </summary>
        /// <param name="path">The path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data.</param>
        /// <param name="parentNode">The parent node for the sub-sounds.</param>
        /// <param name="progressReporter">A delegate for reporting progress.</param>
        /// <returns>
        /// <c>true</c> when at least one sub-sound was described and published, which includes the entries that carry no
        /// payload; <c>false</c> when the table could not be read or produced no usable entry.
        /// </returns>
        private bool ParseFsb5CeltFallback(string path, long offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            int codec = Utilities.ReadFsb5Codec(path, offset);
            if (codec < 0)
            {
                return false;
            }

            List<Utilities.Fsb5SampleEntry> entries = Utilities.ParseFsb5SampleTable(path, offset);
            if (entries == null || entries.Count == 0)
            {
                return false;
            }

            // Loop points live in the type-3 extra flag, not in the entry the table walk returns. They are read once
            // for the container here so each sample can carry them into its decoded WAV: without them a lossy
            // codec's replacement decodes as a one-shot sound after a rebuild.
            Utilities.Fsb5LoopInfo[] loopInfos = Utilities.GetCachedFsb5LoopInfos(path, offset);

            string codecLabel = Utilities.GetFsb5CodecLabel(codec);

            var nodes = new List<TreeNode>(entries.Count);
            uint celtVersion = Utilities.DefaultCeltLibVersion;
            bool celtVersionDetected = false;
            bool celtVersionConclusive = false;
            int noPayloadCount = 0;
            foreach (Utilities.Fsb5SampleEntry entry in entries)
            {
                if (_isClosing)
                {
                    break;
                }

                AudioInfo info;
                Fsb5SampleInfoResult result = TryCreateFsb5SampleInfo(entry, path, offset, codec, loopInfos, out info);
                if (result == Fsb5SampleInfoResult.UnsupportedCodec)
                {
                    // A codec this build cannot represent is skipped: the node for it would carry a wrong type and
                    // then be decoded with the wrong codec.
                    continue;
                }

                // A payload-less entry is described and published like the others; it is only counted, so the bank
                // reports how many of its sub-sounds are empty instead of silently dropping them.
                bool hasPayload = result == Fsb5SampleInfoResult.Ok;
                if (!hasPayload)
                {
                    noPayloadCount++;
                }

                if (codec == Utilities.Fsb5CodecCelt)
                {
                    // The revision is probed from a payload, so an empty entry neither starts nor influences the probe;
                    // it simply carries the version the first payload-carrying entry established (or the default).
                    if (!celtVersionDetected && hasPayload)
                    {
                        celtVersion = Utilities.DetectCeltLibVersion(info, 64, out string detectReason,
                            out bool detectConclusive);
                        celtVersionDetected = true;
                        celtVersionConclusive = detectConclusive;
                        progressReporter("[INFO] FSB5 CELT libcelt " +
                            (celtVersion == 0x80000009 ? "0.6.1" : "0.11.0") +
                            (detectConclusive ? "" : " (inconclusive)") + ": " + detectReason, 100);
                    }

                    info.CeltLibVersion = celtVersion;
                    info.CeltLibVersionConclusive = celtVersionDetected && celtVersionConclusive;
                }

                nodes.Add(new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                {
                    Tag = new AudioDataNode(info, offset, path)
                });
            }

            // A bank whose entries all carry no payload still declares those entries, so it is published like any other:
            // dropping it here is what made an all-empty CELT bank report itself as unparsed and take the API walk
            // instead, which returns nothing for a codec the bundled FMOD build cannot open. Only a walk that produced
            // no node at all - a table whose every entry is of an unsupported codec - keeps the failure and the fallback.
            if (nodes.Count == 0)
            {
                return false;
            }

            parentNode.Nodes.AddRange(nodes.ToArray());
            progressReporter($"[INFO] Parsed FSB5 {codecLabel} bank with {nodes.Count} sub-sound(s) in-house.", 100);

            // One INFO line for the empty entries, matching what the table walk reports for the same bank.
            if (noPayloadCount > 0)
            {
                progressReporter(
                    $"[INFO] FSB5 {codecLabel} bank: {noPayloadCount} of {nodes.Count} sub-sound(s) have no payload (0 bytes) and are listed without data.",
                    100);
            }

            return true;
        }

        #endregion
        #region Internal Structs for Legacy Parsing

        /// <summary>
        /// Represents the binary header structure for FSB version 4 files.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB4Header
        {
            /// <summary>
            /// The 4-byte file signature (e.g., "FSB4").
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;

            /// <summary>
            /// The number of samples contained in the file.
            /// </summary>
            public int NumSamples;

            /// <summary>
            /// The size of the sample headers block in bytes.
            /// </summary>
            public int SHdrSize;

            /// <summary>
            /// The size of the data block in bytes.
            /// </summary>
            public int DataSize;

            /// <summary>
            /// The version identifier.
            /// </summary>
            public uint Version;

            /// <summary>
            /// The mode flags defining the format characteristics.
            /// </summary>
            public uint Mode;

            /// <summary>
            /// Hash/GUID skipped in legacy parsing.
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)]
            public byte[] _reserved;
        }

        /// <summary>
        /// Represents the binary header structure for FSB version 3 files.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB3Header
        {
            /// <summary>
            /// The 4-byte file signature (e.g., "FSB3").
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;

            /// <summary>
            /// The number of samples contained in the file.
            /// </summary>
            public int NumSamples;

            /// <summary>
            /// The size of the sample headers block in bytes.
            /// </summary>
            public int SHdrSize;

            /// <summary>
            /// The size of the data block in bytes.
            /// </summary>
            public int DataSize;

            /// <summary>
            /// The version identifier.
            /// </summary>
            public uint Version;

            /// <summary>
            /// The mode flags defining the format characteristics.
            /// </summary>
            public uint Mode;
        }

        /// <summary>
        /// Represents the header information for a single sample in legacy FSB formats.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct LegacySampleHeader
        {
            /// <summary>
            /// The size of this header structure in bytes (varies by version).
            /// </summary>
            public ushort Size;

            /// <summary>
            /// The name of the sample.
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = FsbSpecs.NameFieldLength)]
            public byte[] Name;

            /// <summary>
            /// The length of the audio data in samples (PCM).
            /// </summary>
            public uint LengthSamples;

            /// <summary>
            /// The compressed size of the audio data in bytes.
            /// </summary>
            public uint LengthCompressedBytes;

            /// <summary>
            /// The loop start point in samples.
            /// </summary>
            public uint LoopStart;

            /// <summary>
            /// The loop end point in samples.
            /// </summary>
            public uint LoopEnd;

            /// <summary>
            /// The mode flags specific to this sample.
            /// </summary>
            public uint Mode;

            /// <summary>
            /// The default playback frequency (sample rate).
            /// </summary>
            public int DefFreq;

            /// <summary>
            /// The default volume level.
            /// </summary>
            public ushort DefVol;

            /// <summary>
            /// The default pan position.
            /// </summary>
            public ushort DefPan;

            /// <summary>
            /// The default priority.
            /// </summary>
            public ushort DefPri;

            /// <summary>
            /// The number of audio channels.
            /// </summary>
            public ushort NumChannels;
        }

        /// <summary>
        /// Represents the 16-byte FSB2 main header. Unlike FSB3/FSB4 it carries no version or mode fields.
        /// </summary>
        /// <remarks>
        /// The FSB1/FSB2 layouts below follow the public FSB specification that fsbext implements
        /// (Luigi Auriemma, GPL-2.0-or-later, http://aluigi.org).
        /// </remarks>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB2Header
        {
            /// <summary>
            /// The 4-byte file signature ("FSB2").
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;

            /// <summary>
            /// The number of samples contained in the file.
            /// </summary>
            public int NumSamples;

            /// <summary>
            /// The size of the sample headers block in bytes.
            /// </summary>
            public int SHdrSize;

            /// <summary>
            /// The size of the data block in bytes.
            /// </summary>
            public int DataSize;
        }

        /// <summary>
        /// Represents the 16-byte FSB1 main header.
        /// </summary>
        /// <remarks>
        /// FSB1 stores the data size where FSB2 stores the sample-header size, keeps one spare field, and has no
        /// version or mode fields. The sample headers are fixed-size entries, so the header size is derived from the
        /// sample count instead of being stored.
        /// </remarks>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB1Header
        {
            /// <summary>
            /// The 4-byte file signature ("FSB1").
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;

            /// <summary>
            /// The number of samples contained in the file.
            /// </summary>
            public int NumSamples;

            /// <summary>
            /// The size of the data block in bytes.
            /// </summary>
            public int DataSize;

            /// <summary>
            /// Unused field that is zero in every known file.
            /// </summary>
            public int Unused;
        }

        /// <summary>
        /// Represents a fixed 64-byte FSB1 sample header.
        /// </summary>
        /// <remarks>
        /// The layout differs from the later formats: the 32-byte name comes first (no size prefix), the default
        /// frequency follows the two length fields, and the entry has no extended information.
        /// </remarks>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct LegacySampleHeader1
        {
            /// <summary>
            /// The name of the sample.
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = FsbSpecs.Fsb1NameFieldLength)]
            public byte[] Name;

            /// <summary>
            /// The length of the audio data in samples (PCM).
            /// </summary>
            public uint LengthSamples;

            /// <summary>
            /// The compressed size of the audio data in bytes.
            /// </summary>
            public uint LengthCompressedBytes;

            /// <summary>
            /// The default playback frequency (sample rate).
            /// </summary>
            public int DefFreq;

            /// <summary>
            /// The default priority.
            /// </summary>
            public ushort DefPri;

            /// <summary>
            /// The number of audio channels.
            /// </summary>
            public ushort NumChannels;

            /// <summary>
            /// The default volume level.
            /// </summary>
            public ushort DefVol;

            /// <summary>
            /// The default pan position.
            /// </summary>
            public ushort DefPan;

            /// <summary>
            /// The mode flags specific to this sample.
            /// </summary>
            public uint Mode;

            /// <summary>
            /// The loop start point in samples.
            /// </summary>
            public uint LoopStart;

            /// <summary>
            /// The loop end point in samples.
            /// </summary>
            public uint LoopEnd;
        }

        #endregion

        #region Legacy Sample Count Cap
        /// <summary>
        /// Hard ceiling on the number of samples the legacy parser accepts, independent of the
        /// sample-header table size. It turns a crafted header such as NumSamples = 100000000 into an
        /// immediate rejection instead of an unbounded loop.
        /// </summary>
        private const int LegacyMaxSampleCount = 1 << 20;

        #endregion
        #region Legacy Format Constants & Flags
        /// <summary>
        /// Main-header flag (FSOUND_FSB_SOURCE_MPEG_PADDED) that rounds each sample's MPEG frames up inside
        /// its own compressed block. The stored compressed length already covers that padding, so the data
        /// pointer needs no extra adjustment; the flag is recognised for completeness only.
        /// </summary>
        private const uint LegacyFlagMpegPadded = 0x00000020;

        /// <summary>
        /// Main-header flag (FSOUND_FSB_SOURCE_MPEG_PADDED4) that pads the end of every sample's data block
        /// up to a 0x20 boundary, so the data pointer has to be aligned after each sample advance.
        /// </summary>
        private const uint LegacyFlagMpegPadded4 = 0x00000040;

        /// <summary>
        /// First four payload bytes of an Ogg Vorbis stream ("OggS"), read as a little-endian word.
        /// </summary>
        private const uint OGG_PAYLOAD_MAGIC = 0x5367674F;

        /// <summary>
        /// Per-sample flag (FSOUND_DUPLICATE) marking a sample that reuses the previous sample's data
        /// instead of appending its own bytes to the data block.
        /// </summary>
        private const uint LegacyFlagDuplicate = 0x00008000;

        /// <summary>
        /// Per-sample flag (FSOUND_OGG / FSOUND_CELT) marking a compressed Ogg Vorbis or CELT payload. It is
        /// treated as opaque bitstream data; the parser sniffs the payload's leading "OggS" magic to tell an Ogg
        /// Vorbis sample from a CELT one and drops the inherited libcelt version when the magic matches.
        /// </summary>
        private const uint LegacyFlagOggCelt = 0x08000000;

        /// <summary>
        /// libcelt bitstream version (0.6.1) stored in the extra data of an Ogg Vorbis / CELT sample. Older FSB4
        /// containers (FMOD ~4.33) were produced with this library.
        /// </summary>
        private const uint CELT_LIB_VERSION_0_6_1 = 0x80000009;

        /// <summary>
        /// libcelt bitstream version (0.11.0) stored in the extra data of an Ogg Vorbis / CELT sample. Newer FSB4
        /// containers (FMOD ~4.34) and FSB5 were produced with this library.
        /// </summary>
        private const uint CELT_LIB_VERSION_0_11_0 = 0x80000010;

        /// <summary>
        /// Main-header flag (FSOUND_FSB_SOURCE_NOTINTERLEAVED) that stores each channel's payload in one contiguous
        /// run instead of interleaving the channels, which matters for PSX (VAG) and GC-ADPCM content.
        /// </summary>
        private const uint LegacyFlagNotInterleaved = 0x00000010;

        /// <summary>
        /// Size of the fixed part of a sample header for FSB3.0/FSB2 containers (FSB3.1/FSB4 use 0x50). The bytes that
        /// follow it are the per-sample extra data (CELT version, DSP coefficients, seek tables).
        /// </summary>
        private const int SampleHeaderMinSize_Short = 0x40;

        /// <summary>
        /// Fixed sample-header size for FSB3.1/FSB4 containers.
        /// </summary>
        private const int SampleHeaderMinSize_Long = 0x50;

        /// <summary>
        /// Per-channel block of GC-ADPCM extra data: 16 big-endian coefficients followed by 14 bytes of state.
        /// </summary>
        private const int DspCoefBlockSize = 0x2E;

        /// <summary>
        /// Single diagnostic emitted for every legacy layout this parser cannot reproduce. It is shared
        /// by the detection sites so a given file reports the warning exactly once.
        /// </summary>
        private const string UnsupportedLegacyLayoutMessage =
            "[WARNING] Unsupported legacy FSB layout (GC-ADPCM / XMA compact extras); parsing aborted to avoid incorrect output.";

        #endregion
        #region Legacy FSB Sample-Header Parsing
        /// <summary>
        /// Parses the sample information of a legacy FSB (FSB1-FSB4) into domain AudioInfo models.
        /// </summary>
        /// <param name="path">The full path to the legacy .fsb file.</param>
        /// <param name="offset">Byte offset of the FSB chunk.</param>
        /// <param name="version">The FSB version character ('1', '2', '3', or '4').</param>
        /// <param name="outSamples">Receives the parsed sub-sound information.</param>
        /// <param name="progressReporter">A delegate for reporting progress.</param>
        /// <param name="token">
        /// Cancels the walk between samples. A cancelled walk returns <c>false</c> with nothing added to
        /// <paramref name="outSamples"/>; it never throws.
        /// </param>
        /// <returns><c>true</c> if parsing was successful; otherwise, <c>false</c>.</returns>
        internal static bool ParseLegacyFsbSamples(string path, long offset, char version, List<AudioInfo> outSamples, Action<string, int> progressReporter, CancellationToken token = default(CancellationToken))
        {
            // A load cancelled before the file was opened has nothing to read: report the parse as failed so the caller
            // keeps its existing "could not parse" line instead of an empty container.
            if (token.IsCancellationRequested)
            {
                return false;
            }

            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(offset, SeekOrigin.Begin);

                    int numSamples = 0;
                    int shdrSize = 0;
                    long sampleHeaderStart = 0;
                    long dataStartOffset = 0;
                    uint globalMode = 0;
                    uint dataSize = 0;
                    int sampleHeaderMinSize = SampleHeaderMinSize_Short;

                    // Step 1: Read the main FSB header based on the version.
                    // Each version has its own layout (FSB1 and FSB2 use a 16-byte header, FSB3 24 bytes, FSB4 48), so
                    // every format is marshaled through its own header struct.
                    if (version == FSB_VERSION_4)
                    {
                        var header = Utilities.ReadStruct<FSB4Header>(br);
                        numSamples = header.NumSamples;
                        shdrSize = header.SHdrSize;
                        globalMode = header.Mode;
                        dataSize = (uint)header.DataSize;
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB4 + shdrSize;
                        sampleHeaderMinSize = SampleHeaderMinSize_Long;
                    }
                    else if (version == FSB_VERSION_3)
                    {
                        var header = Utilities.ReadStruct<FSB3Header>(br);
                        numSamples = header.NumSamples;
                        shdrSize = header.SHdrSize;
                        globalMode = header.Mode;
                        dataSize = (uint)header.DataSize;
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB3 + shdrSize;

                        // FSB 3.1 sample headers carry 0x10 bytes of extra data, FSB 3.0 headers do not.
                        sampleHeaderMinSize = header.Version == 0x00030001 ? SampleHeaderMinSize_Long : SampleHeaderMinSize_Short;
                    }
                    else if (version == FSB_VERSION_2)
                    {
                        var header = Utilities.ReadStruct<FSB2Header>(br);
                        numSamples = header.NumSamples;
                        shdrSize = header.SHdrSize;
                        globalMode = 0;
                        dataSize = (uint)header.DataSize;
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB2 + shdrSize;
                    }
                    else if (version == FSB_VERSION_1)
                    {
                        var header = Utilities.ReadStruct<FSB1Header>(br);
                        numSamples = header.NumSamples;

                        // FSB1 has no per-entry size field, so the table size is derived. That multiplication has to
                        // happen in 64 bits: a corrupt sample count overflows a 32-bit product and the truncation
                        // happened before any validation could reject the header.
                        long derivedShdrSize = (long)numSamples * FsbSpecs.Fsb1SampleHeaderSize;
                        if (numSamples <= 0 || derivedShdrSize > int.MaxValue || derivedShdrSize > fs.Length)
                        {
                            return false;
                        }

                        shdrSize = (int)derivedShdrSize;
                        globalMode = 0;
                        dataSize = (uint)header.DataSize;
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB1 + shdrSize;
                    }
                    else
                    {
                        return false;
                    }

                    // FSOUND_FSB_SOURCE_MPEG_PADDED only changes how each sample's MPEG frames are rounded up
                    // inside its own compressed block, which the per-sample compressed length already covers, so
                    // the data pointer needs no adjustment for it. MPEG_PADDED4 additionally pads the end of every
                    // sample's data block up to a 0x20 boundary, so the pointer advance is aligned when it is set.
                    bool alignSampleDataTo32 = (globalMode & LegacyFlagMpegPadded4) != 0;

                    // The FSOUND_FSB_SOURCE_BASICHEADERS flag switches every sample after the first to the
                    // 8-byte compact header (no size field, name, mode, rate, channels or loop). Sample 0
                    // always keeps the full header; its playback attributes are inherited by the compact
                    // entries, which store no name of their own.
                    // It is resolved here because it selects the minimum legal entry size used by the
                    // geometry check below, which must run before the sample table is walked.
                    bool hasBasicHeaders = (globalMode & FsbSpecs.FlagBasicHeaders) != 0;

                    // Reject implausible container geometry before iterating. The sample-header table can
                    // describe at most shdrSize / minEntrySize entries (compact entries are the smallest
                    // legal stride, otherwise a full header is), and LegacyMaxSampleCount is a hard ceiling
                    // on top of that. This turns a crafted "NumSamples = 100000000" into an immediate false
                    // instead of an unbounded loop that re-parses the same bytes.
                    int minEntrySize = hasBasicHeaders ? FsbSpecs.CompactSampleHeaderSize : SampleHeaderMinSize_Short;
                    if (shdrSize <= 0 || numSamples <= 0 || numSamples > shdrSize / minEntrySize || numSamples > LegacyMaxSampleCount)
                    {
                        return false;
                    }

                    // A container with basic headers starts with one full header and continues with the compact
                    // entries, so its table cannot be shorter than those two parts together. Below that bound a
                    // compact entry runs past the table and reads audio bytes as its length field.
                    if (hasBasicHeaders
                        && shdrSize < SampleHeaderMinSize_Short + (long)(numSamples - 1) * FsbSpecs.CompactSampleHeaderSize)
                    {
                        return false;
                    }

                    // The header table ends here. Every entry has to stay inside it: a stride that walks past the end
                    // reads audio bytes as headers and shifts every following sample.
                    long headerTableEnd = sampleHeaderStart + shdrSize;

                    // The declared data block must start inside the file. Its size is clamped rather than rejected:
                    // encoders that pad each sample's block to a boundary (MPEG_PADDED4) count the final padding in
                    // dataSize, while some archives do not store those trailing padding bytes, which leaves the
                    // declared block a few bytes longer than the file. Reads of individual samples are clamped to the
                    // remaining file length as well, so a truncated tail cannot read past the end.
                    if (dataStartOffset < 0 || dataStartOffset >= fs.Length)
                    {
                        return false;
                    }

                    long availableDataBytes = fs.Length - dataStartOffset;
                    if ((long)dataSize > availableDataBytes)
                    {
                        long declaredDataBytes = dataSize;
                        dataSize = (uint)availableDataBytes;

                        // One line per file is enough to explain why the parsed data is shorter than declared;
                        // this is a tolerated encoder/archive quirk, not a hard failure.
                        progressReporter(
                            $"[WARNING] FSB{version} declares {declaredDataBytes} data bytes but only {availableDataBytes} are present; clamping to the file length.",
                            100);
                    }


                    long currentDataPointer = dataStartOffset;
                    long previousDataPointer = dataStartOffset;
                    uint previousDataLength = 0;

                    uint inheritedMode = 0;
                    int inheritedFrequency = DEFAULT_FREQUENCY;
                    ushort inheritedChannels = 1;
                    uint inheritedLoopStart = 0;
                    uint inheritedLoopEnd = 0;

                    // FSB stores the libcelt version once per container (in the first sub-sound's extra data), not in
                    // every sample header, so the first value found is carried over to the remaining sub-sounds.
                    uint containerCeltLibVersion = 0;

                    // Step 2: Iterate through all sample headers.
                    // Legacy formats store all headers contiguously before the audio data block.
                    // Samples were collected locally and published only after the whole table has been parsed, so
                    // a rejected header or a mid-loop error never leaves partial results.
                    // The declared count is only bounded by the header geometry, so a forged file can still ask
                    // for up to LegacyMaxSampleCount entries. Preallocating that many AudioInfo structs (~168 B
                    // each) multiplied by the parallel workers was an easy way to exhaust a 32-bit process; the
                    // list grows on demand instead.
                    var parsedSamples = new List<AudioInfo>(Math.Min(numSamples, 4096));
                    for (int i = 0; i < numSamples; i++)
                    {
                        // Checked between samples: a cancelled load finishes the sample it is on and abandons the rest
                        // of the table. The samples parsed so far stay in the local list, so the caller receives no
                        // half-populated container and only its failure line.
                        if (token.IsCancellationRequested)
                        {
                            return false;
                        }

                        fs.Seek(sampleHeaderStart, SeekOrigin.Begin);

                        uint lengthSamples;
                        uint lengthCompressedBytes;
                        string name;
                        uint mode;
                        int frequency;
                        ushort channels;
                        uint loopStart;
                        uint loopEnd;
                        uint celtLibVersion = 0;
                        short[] dspCoefficients = null;
                        long nextHeaderOffset;

                        if (version == FSB_VERSION_1)
                        {
                            // FSB1 entries are fixed-size, carry no size field, and keep the sample name in a wider
                            // 32-byte field before the length fields and the default frequency.
                            var legacyHeader = Utilities.ReadStruct<LegacySampleHeader1>(br);
                            lengthSamples = legacyHeader.LengthSamples;
                            lengthCompressedBytes = legacyHeader.LengthCompressedBytes;
                            name = Utilities.DecodeFixedNameField(legacyHeader.Name);
                            mode = legacyHeader.Mode;
                            frequency = legacyHeader.DefFreq > 0 ? legacyHeader.DefFreq : DEFAULT_FREQUENCY;
                            channels = legacyHeader.NumChannels > 0 ? legacyHeader.NumChannels : (ushort)1;
                            loopStart = legacyHeader.LoopStart;
                            loopEnd = legacyHeader.LoopEnd;
                            nextHeaderOffset = sampleHeaderStart + FsbSpecs.Fsb1SampleHeaderSize;
                        }
                        else if (hasBasicHeaders && i > 0)
                        {
                            // Compact header: only the two length fields are stored on disk.
                            lengthSamples = br.ReadUInt32();
                            lengthCompressedBytes = br.ReadUInt32();

                            name = null;
                            mode = inheritedMode;
                            frequency = inheritedFrequency;
                            channels = inheritedChannels;
                            loopStart = inheritedLoopStart;
                            loopEnd = inheritedLoopEnd;
                            nextHeaderOffset = sampleHeaderStart + FsbSpecs.CompactSampleHeaderSize;
                        }
                        else
                        {
                            // Full header, prefixed with a uint16 size field that is the entry stride.
                            if (sampleHeaderStart + SampleHeaderMinSize_Short > headerTableEnd)
                            {
                                return false;
                            }

                            var sampleHeader = Utilities.ReadStruct<LegacySampleHeader>(br);

                            // The size field is the stride to the next header. Zero would stall the table
                            // (re-parsing the same bytes forever) and a stride that leaves the header region would
                            // walk into the audio data, so both are rejected outright.
                            //
                            // The upper bound is the remaining table, not a fixed 128 bytes: a multichannel GC-ADPCM
                            // sample stores 0x2E bytes of coefficients per channel after the 0x50-byte fixed part, so a
                            // 6-channel entry legitimately exceeds the old fixed cap and was rejected outright.
                            long remainingTable = headerTableEnd - sampleHeaderStart;
                            if (sampleHeader.Size < SampleHeaderMinSize_Short
                                || sampleHeader.Size > FsbSpecs.MaxSampleHeaderSize
                                || sampleHeader.Size > remainingTable)
                            {
                                return false;
                            }

                            lengthSamples = sampleHeader.LengthSamples;
                            lengthCompressedBytes = sampleHeader.LengthCompressedBytes;
                            name = Utilities.DecodeFixedNameField(sampleHeader.Name);
                            mode = sampleHeader.Mode;
                            frequency = sampleHeader.DefFreq > 0 ? sampleHeader.DefFreq : DEFAULT_FREQUENCY;
                            channels = sampleHeader.NumChannels > 0 ? sampleHeader.NumChannels : (ushort)1;
                            loopStart = sampleHeader.LoopStart;
                            loopEnd = sampleHeader.LoopEnd;
                            nextHeaderOffset = sampleHeaderStart + sampleHeader.Size;

                            // Ogg Vorbis / CELT samples carry the libcelt bitstream version in the extra data that
                            // follows the fixed part of the header (FSB4 writes it at 0x50, FSB3.1 at 0x50 and
                            // FSB3.0 at 0x40). The value is one of two known constants, so reading both candidate
                            // offsets and keeping the one that matches avoids depending on the container version.
                            if ((mode & LegacyFlagOggCelt) != 0 && sampleHeader.Size > 0x40)
                            {
                                long savedPosition = br.BaseStream.Position;
                                foreach (int candidateOffset in new[] { 0x50, 0x40 })
                                {
                                    if (candidateOffset >= sampleHeader.Size) continue;
                                    br.BaseStream.Position = sampleHeaderStart + candidateOffset;
                                    uint candidate = br.ReadUInt32();
                                    if (candidate == CELT_LIB_VERSION_0_6_1 || candidate == CELT_LIB_VERSION_0_11_0)
                                    {
                                        celtLibVersion = candidate;
                                        containerCeltLibVersion = candidate;
                                        break;
                                    }
                                }
                                br.BaseStream.Position = savedPosition;
                            }

                            // GC-ADPCM keeps its 16 big-endian coefficients per channel in the sample extra data, one
                            // 0x2E-byte block per channel, right after the fixed part of the header.
                            if ((mode & (uint)FsbModeFlags.GcAdpcm) != 0 && sampleHeader.Size > sampleHeaderMinSize)
                            {
                                // The blocks live inside this entry's extra data. A header whose extra data cannot hold
                                // one block per channel yields no coefficients instead of reading into the bytes of the
                                // entry that follows it.
                                if (channels * DspCoefBlockSize <= sampleHeader.Size - sampleHeaderMinSize)
                                {
                                    long savedPosition = br.BaseStream.Position;
                                    short[] coefficients = new short[channels * 16];
                                    try
                                    {
                                        for (int channel = 0; channel < channels; channel++)
                                        {
                                            br.BaseStream.Position = sampleHeaderStart + sampleHeaderMinSize + channel * DspCoefBlockSize;
                                            for (int coefficientIndex = 0; coefficientIndex < 16; coefficientIndex++)
                                            {
                                                coefficients[channel * 16 + coefficientIndex] = (short)((br.ReadByte() << 8) | br.ReadByte());
                                            }
                                        }

                                        dspCoefficients = coefficients;
                                    }
                                    catch (EndOfStreamException)
                                    {
                                        dspCoefficients = null;
                                    }
                                    finally
                                    {
                                        br.BaseStream.Position = savedPosition;
                                    }
                                }
                            }

                            // Cache this full header for the compact entries that follow, which carry no
                            // playback attributes of their own.
                            inheritedMode = mode;
                            inheritedFrequency = frequency;
                            inheritedChannels = channels;
                            inheritedLoopStart = loopStart;
                            inheritedLoopEnd = loopEnd;
                        }

                        // Header offsets must advance strictly forward; this invariant bounds the loop to
                        // numSamples steps over a monotonically moving table window.
                        if (nextHeaderOffset <= sampleHeaderStart)
                        {
                            return false;
                        }

                        // In compact (BASICHEADERS) containers a codec that carries inline extras - GC-ADPCM DSP
                        // coefficients or an XMA seek table - appends those bytes after each header and moves the
                        // next header position as well. Those layouts remain unsupported, so the file is rejected
                        // instead of emitting sub-sounds with incorrect offsets; returning here leaves the local node
                        // list unpublished, so no partial nodes reach the tree.
                        if (hasBasicHeaders && (mode & (uint)(FsbModeFlags.GcAdpcm | FsbModeFlags.Xma)) != 0)
                        {
                            progressReporter(UnsupportedLegacyLayoutMessage, 100);
                            return false;
                        }

                        // FSOUND_DUPLICATE marks a sample that stores no data of its own: it reuses the previous
                        // sample's bytes with different attributes, so the data pointer must not advance for it and
                        // the node has to point at the previous sample's data block.
                        bool isDuplicate = i > 0 && (mode & LegacyFlagDuplicate) != 0;
                        long sampleDataPointer = isDuplicate ? previousDataPointer : currentDataPointer;
                        uint sampleDataLength = lengthCompressedBytes;
                        if (isDuplicate && sampleDataLength == 0)
                        {
                            sampleDataLength = previousDataLength;
                        }

                        // Ogg Vorbis and CELT share one mode bit, and the libcelt version word is inherited across
                        // the container, so an Ogg sample can be given a CELT version and then re-encoded as CELT.
                        // The payload magic decides the codec: Ogg starts with "OggS", CELT with its frame magic.
                        uint sampleCeltVersion = celtLibVersion != 0 ? celtLibVersion : containerCeltLibVersion;
                        if ((mode & LegacyFlagOggCelt) != 0 && sampleCeltVersion != 0 && sampleDataLength >= 4
                            && sampleDataPointer + 4 <= fs.Length)
                        {
                            long savedPosition = br.BaseStream.Position;
                            br.BaseStream.Position = sampleDataPointer;
                            uint payloadMagic = br.ReadUInt32();
                            br.BaseStream.Position = savedPosition;
                            if (payloadMagic == OGG_PAYLOAD_MAGIC)
                            {
                                sampleCeltVersion = 0;
                            }
                        }

                        // Construct the AudioInfo object from the raw header data.
                        // A declared sample length is clamped to what the (already clamped) data block can still hold:
                        // a corrupt header can otherwise claim a window that runs past the block and far past the
                        // file, and that window is carried straight into extraction and rebuild.
                        long dataBlockEnd = dataStartOffset + dataSize;
                        if (sampleDataPointer >= dataBlockEnd)
                        {
                            progressReporter(
                                $"[WARNING] FSB{version} sample {i} starts at the end of the data block; reporting an empty window.",
                                100);
                            sampleDataLength = 0;
                        }
                        else if (sampleDataPointer + sampleDataLength > dataBlockEnd)
                        {
                            long clampedLength = dataBlockEnd - sampleDataPointer;
                            progressReporter(
                                $"[WARNING] FSB{version} sample {i} declares {sampleDataLength} bytes but only {clampedLength} remain; clamping.",
                                100);
                            sampleDataLength = (uint)clampedLength;
                        }

                        bool isLooping = (mode & ((uint)FsbModeFlags.LoopNormal | (uint)FsbModeFlags.LoopBidi)) != 0;

                        // A loop window is validated before it is published: the header is untrusted, and a start past
                        // the sample end (or an inverted range) used to reach AudioInfo and the manifest, where every
                        // consumer silently dropped it. Clamp both ends into the sample and drop the loop when the
                        // result is empty, so the mouse and sample views agree with what decoding will actually do.
                        if (isLooping)
                        {
                            if (loopStart > lengthSamples)
                            {
                                loopStart = lengthSamples;
                            }
                            if (loopEnd > lengthSamples)
                            {
                                loopEnd = lengthSamples;
                            }
                            if (loopEnd <= loopStart)
                            {
                                progressReporter(
                                    $"[WARNING] FSB{version} sample {i} declares an empty or inverted loop ({loopStart}..{loopEnd} of {lengthSamples}); the loop is ignored.",
                                    100);
                                isLooping = false;
                                loopStart = 0;
                                loopEnd = 0;
                            }
                        }

                        // The container-relative offset is kept in 64 bits while it is computed; a value that does not
                        // fit the published uint would wrap and address the wrong bytes, so it is clamped the same way
                        // the data length is.
                        long relativeDataOffset = sampleDataPointer - offset;
                        if (relativeDataOffset < 0 || relativeDataOffset > uint.MaxValue)
                        {
                            progressReporter(
                                $"[WARNING] FSB{version} sample {i} data offset {relativeDataOffset} is outside the representable range; reporting a zero window.",
                                100);
                            relativeDataOffset = 0;
                            sampleDataLength = 0;
                        }

                        var info = new AudioInfo
                        {
                            Name = string.IsNullOrEmpty(name) ? $"Sample_{i}" : name,
                            Index = i,
                            SourcePath = path,
                            OriginalSourcePath = Utilities.GetOriginalSourcePath(path),
                            FileOffset = offset,
                            DataOffset = (uint)relativeDataOffset,
                            DataLength = sampleDataLength,
                            CeltLibVersion = sampleCeltVersion,
                            NonInterleaved = (globalMode & LegacyFlagNotInterleaved) != 0,
                            DspCoefficients = dspCoefficients,
                            Channels = channels,
                            LengthPcm = lengthSamples,
                            LengthMs = frequency > 0 ? (uint)((long)lengthSamples * 1000 / frequency) : 0,
                            Bits = 16,
                            Frequency = frequency,
                            Type = SOUND_TYPE.RAW,
                            Format = SOUND_FORMAT.NONE,
                            Mode = (MODE)mode,
                            ModeIsFsbSample = true,
                            LoopStart = isLooping ? loopStart : 0,
                            LoopEnd = isLooping ? loopEnd : 0,
                            LoopStartSamples = isLooping ? loopStart : 0,
                            LoopEndSamples = isLooping ? loopEnd : 0
                        };

                        // Decode flag bits to determine audio properties.
                        if ((mode & (uint)FsbModeFlags.Bits8) != 0)
                        {
                            info.Bits = 8;
                        }
                        if ((mode & (uint)FsbModeFlags.Mono) != 0)
                        {
                            info.Channels = 1;
                        }
                        if ((mode & (uint)FsbModeFlags.Stereo) != 0)
                        {
                            info.Channels = 2;
                        }

                        // Convert loop points from samples to milliseconds for consistency.
                        if (isLooping && info.Frequency > 0)
                        {
                            info.LoopStart = (uint)(info.LoopStart * 1000.0 / info.Frequency);
                            info.LoopEnd = (uint)(info.LoopEnd * 1000.0 / info.Frequency);
                        }
                        else
                        {
                            info.LoopStart = 0;
                            info.LoopEnd = 0;
                        }

                        // Determine the specific audio format (e.g., MPEG, ADPCM, XMA).
                        if ((mode & (uint)FsbModeFlags.Mpeg) != 0)
                        {
                            info.Type = SOUND_TYPE.MPEG;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
                        {
                            info.Type = SOUND_TYPE.RAW;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.Xma) != 0)
                        {
                            info.Type = SOUND_TYPE.XMA;
                            // FSB3 stores XMA1 and FSB4 stores XMA2; the two differ only in the first
                            // six bits of each 2048-byte packet.
                            info.XmaVersion = version == FSB_VERSION_4 ? 2 : 1;
                        }
                        else if ((mode & (uint)FsbModeFlags.Vag) != 0)
                        {
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.GcAdpcm) != 0)
                        {
                            // GC-ADPCM is decoded from 8-byte DSP frames plus the coefficient table, so it must not be
                            // mistaken for raw PCM.
                            info.Type = SOUND_TYPE.RAW;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & LegacyFlagOggCelt) != 0)
                        {
                            // Ogg Vorbis / CELT payloads are opaque bitstream data to this parser; decoding is left
                            // to whatever backend understands the codec instead of being mistaken for PCM.
                            info.Type = SOUND_TYPE.RAW;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else
                        {
                            if (info.Bits == 8)
                            {
                                info.Format = SOUND_FORMAT.PCM8;
                                // The payload sign is an FSOUND format bit of the raw mode word, not an FSB sample-mode
                                // bit, so it is read here where the word is known to be one: FSOUND_SIGNED is the sign
                                // FSOUND assumes by default, and only FSOUND_UNSIGNED makes the payload unsigned.
                                info.Pcm8Unsigned = (mode & (uint)FsbModeFlags.Unsigned8) != 0
                                    && (mode & (uint)FsbModeFlags.Signed8) == 0;
                            }
                            else
                            {
                                info.Format = SOUND_FORMAT.PCM16;
                            }
                        }

                        parsedSamples.Add(info);

                        // Advance pointers for the next iteration. Compressed sample data is contiguous with no
                        // padding by default; MPEG_PADDED4 pads each sample's block end up to a 0x20 boundary, and a
                        // duplicate sample carries no data of its own so it must not move the pointer at all.
                        sampleHeaderStart = nextHeaderOffset;
                        if (!isDuplicate)
                        {
                            previousDataPointer = currentDataPointer;
                            previousDataLength = lengthCompressedBytes;
                            currentDataPointer += lengthCompressedBytes;

                            if (alignSampleDataTo32)
                            {
                                long alignedRemainder = (currentDataPointer - offset) % 0x20;
                                if (alignedRemainder != 0)
                                {
                                    currentDataPointer += 0x20 - alignedRemainder;
                                }
                            }
                        }
                    }

                    // Publish the samples only once every header has been validated and converted.
                    outSamples.AddRange(parsedSamples);
                }

                progressReporter($"Manually parsed FSB{version}.", 100);
                return true;
            }
            catch (Exception ex)
            {
                // Surface the cause instead of failing silently: the caller still reports the generic
                // failure, but the exception message is preserved here for diagnostics.
                System.Diagnostics.Debug.WriteLine($"[FSB{version}] Legacy parse failed: {ex.Message}");
                return false;
            }
        }

        #endregion
        #region Legacy FSB Parse & Node Attachment
        /// <summary>
        /// Parses a legacy FSB container and attaches resulting TreeNodes to the specified parent.
        /// (UI presentation adapter for ParseLegacyFsbSamples).
        /// </summary>
        /// <param name="path">The path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data.</param>
        /// <param name="parentNode">The parent node for the sub-sounds.</param>
        /// <param name="version">The FSB version character ('1', '2', '3', or '4').</param>
        /// <param name="progressReporter">A delegate for reporting progress.</param>
        /// <returns><c>true</c> when the container was parsed and its nodes were attached.</returns>
        internal static bool ParseLegacyFsb(string path, long offset, TreeNode parentNode, char version, Action<string, int> progressReporter)
        {
            // Callers that have no cancellation to propagate keep the original signature and parse to the end; the
            // decryption probe is one of them, and the loader's own walk uses the token overload below.
            return ParseLegacyFsb(path, offset, parentNode, version, progressReporter, CancellationToken.None);
        }

        /// <summary>
        /// Parses a legacy FSB container and attaches resulting TreeNodes to the specified parent, abandoning the walk
        /// when the given token is cancelled.
        /// </summary>
        /// <param name="path">The path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data.</param>
        /// <param name="parentNode">The parent node for the sub-sounds.</param>
        /// <param name="version">The FSB version character ('1', '2', '3', or '4').</param>
        /// <param name="progressReporter">A delegate for reporting progress.</param>
        /// <param name="token">Cancels the walk between samples; a cancelled walk adds no node and returns <c>false</c>.</param>
        /// <returns><c>true</c> when the container was parsed and its nodes were attached.</returns>
        internal static bool ParseLegacyFsb(string path, long offset, TreeNode parentNode, char version, Action<string, int> progressReporter, CancellationToken token)
        {
            var samples = new List<AudioInfo>();
            if (!ParseLegacyFsbSamples(path, offset, version, samples, progressReporter, token))
            {
                return false;
            }

            // Checked between samples of the presentation walk as well: the samples are already parsed, but a cancelling
            // load must not spend the time to build and attach thousands of nodes it will never show.
            var newNodes = new List<TreeNode>(samples.Count);
            foreach (var info in samples)
            {
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                var node = new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                {
                    Tag = new AudioDataNode(info, offset, path)
                };
                newNodes.Add(node);
            }

            parentNode.Nodes.AddRange(newNodes.ToArray());
            return true;
        }

        #endregion
        #endregion
    }
}