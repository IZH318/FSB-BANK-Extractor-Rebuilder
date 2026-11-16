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
 * AssetLoader.LegacyHeaders.cs.
 * The code is a verbatim move from the former single-file AssetLoader.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: Any CPU (Optimized for x64)
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-16
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AssetLoader
    {
        #region 5. FSB Parsing Methods

        #region Version Dispatch & Container Setup
        /// <summary>
        /// Determines the FSB version from the file header and dispatches to the appropriate parser.
        /// </summary>
        /// <param name="path">The path to the source file containing the FSB data.</param>
        /// <param name="offset">The starting offset of the FSB data within the file.</param>
        /// <param name="parentNode">The parent <see cref="TreeNode"/> to which sub-sounds will be added.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates.</param>
        private void ParseFsbFromSource(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            if (_isClosing)
            {
                return;
            }

            // Populate FsbFileNode with container-level details.
            if (parentNode.Tag is FsbFileNode fsbNode)
            {
                Sound containerSound = new Sound();
                try
                {
                    // The transient container handle is opened, read and released inside one lock window:
                    // creating and freeing a Sound must not overlap another thread's FMOD call. The
                    // metadata queries below only read that handle and perform no file I/O.
                    lock (_fmodLock)
                    {
                        var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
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
                string decryptedPath;
                if (Utilities.TryDecryptEncryptedFsb(path, progressReporter, out decryptedPath))
                {
                    path = decryptedPath;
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
                    // parser handles their headers and per-sample data offsets.
                    bool success = ParseLegacyFsb(path, offset, parentNode, version, progressReporter);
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
        private void ParseFsbViaFmod(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            Sound sound = new Sound();
            Sound subSound = new Sound();
            bool containerOpened = false;
            bool cacheOwnsHandle = false;

            try
            {
                List<TreeNode> newNodes = new List<TreeNode>();
                int numSub = 0;

                // Only the handle-creating and handle-deriving Core calls are serialized here. The
                // per-sub-sound metadata gathering that follows runs outside the lock on purpose:
                // Utilities.GetAudioInfo re-parses the container header from disk, and holding SyncLock
                // across that I/O would stall playback, the analyzer and every worker for the whole file.
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };

                    // Open the sound ignoring tags to speed up loading and avoid metadata parsing overhead.
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM | MODE.IGNORETAGS, ref exinfo, out sound) == RESULT.OK)
                    {
                        // Register the open container handle with the FmodManager immediately.
                        // This pre-caching strategy keeps the file handle open and its headers parsed,
                        // eliminating playback latency when the user selects the sound.
                        // The cache only takes ownership when it did not already hold this key; otherwise the
                        // handle stays with this method and is released in the finally block below.
                        containerOpened = true;
                        cacheOwnsHandle = _fmodManager.RegisterContainer(path, offset, sound);

                        sound.getNumSubSounds(out numSub);
                    }
                }

                // The container opened exactly when 'containerOpened' is set, so it gates the sub-sound walk that
                // used to sit inside the same lock window.
                if (containerOpened)
                {
                    if (numSub > 0)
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
                    else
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
                // Only the cache's copy is retained for playback. When registration lost to an existing entry (or
                // never happened), this handle is still owned here and must be released, under the shared lock like
                // every other native call.
                if (!cacheOwnsHandle)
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
        /// <returns><c>true</c> when at least one sub-sound was registered.</returns>
        private bool ParseFsb5CeltFallback(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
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

            string codecLabel = codec == Utilities.Fsb5CodecCelt ? "CELT"
                : codec == Utilities.Fsb5CodecAt9 ? "ATRAC9"
                : codec == Utilities.Fsb5CodecImaAdpcm ? "IMA"
                : codec == Utilities.Fsb5CodecGcadpcm ? "GC-ADPCM"
                : codec == Utilities.Fsb5CodecOpus ? "OPUS"
                : codec == Utilities.Fsb5CodecVag ? "VAG"
                : codec == Utilities.Fsb5CodecMpeg ? "MPEG"
                : codec == Utilities.Fsb5CodecVorbis ? "VORBIS" : "XMA";

            var nodes = new List<TreeNode>(entries.Count);
            uint celtVersion = Utilities.DefaultCeltLibVersion;
            bool celtVersionDetected = false;
            bool celtVersionConclusive = false;
            foreach (Utilities.Fsb5SampleEntry entry in entries)
            {
                if (entry.DataLength == 0)
                {
                    continue;
                }

                var info = new AudioInfo
                {
                    Name = string.IsNullOrEmpty(entry.Name)
                        ? codecLabel.ToLowerInvariant() + "_" + entry.Index
                        : entry.Name,
                    SourcePath = path,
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
                if (loopInfos != null && entry.Index >= 0 && entry.Index < loopInfos.Length && loopInfos[entry.Index].HasLoop)
                {
                    Utilities.Fsb5LoopInfo loop = loopInfos[entry.Index];
                    info.LoopStartSamples = loop.LoopStartSample;
                    info.LoopEndSamples = loop.LoopEndSample;
                    info.LoopStart = Utilities.SamplesToMs(loop.LoopStartSample, info.Frequency);
                    info.LoopEnd = Utilities.SamplesToMs(loop.LoopEndSample, info.Frequency);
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
                        // FSB5 stores only codec id 12. The revision is probed below and shared by the container.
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
                        info.LengthPcm = (uint)Math.Max(0, entry.SampleCount);
                        break;

                    default:
                        // The table walk now runs for every FSB5 codec, so it can reach one this build cannot represent
                        // (VAG, or anything newer). Such an entry is skipped: a node for it would carry a wrong type and
                        // then be decoded with the wrong codec.
                        continue;
                }

                if (codec == Utilities.Fsb5CodecCelt)
                {
                    if (!celtVersionDetected)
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
                    info.CeltLibVersionConclusive = celtVersionConclusive;
                }

                if (info.Frequency > 0)
                {
                    info.LengthMs = (uint)((long)info.LengthPcm * 1000 / info.Frequency);
                }

                nodes.Add(new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                {
                    Tag = new AudioDataNode(info, offset, path)
                });
            }

            if (nodes.Count == 0)
            {
                return false;
            }

            parentNode.Nodes.AddRange(nodes.ToArray());
            progressReporter($"[INFO] Parsed FSB5 {codecLabel} bank with {nodes.Count} sub-sound(s) in-house.", 100);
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
        #region Legacy FSB Parse & Node Attachment
        /// <summary>
        /// Parses a legacy FSB (version 1, 2, 3, or 4) container by reading its binary structure using Marshaling.
        /// </summary>
        /// <param name="path">The path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data.</param>
        /// <param name="parentNode">The parent node for the sub-sounds.</param>
        /// <param name="version">The FSB version character ('1', '2', '3', or '4').</param>
        /// <param name="progressReporter">A delegate for reporting progress.</param>
        /// <returns><c>true</c> if parsing was successful; otherwise, <c>false</c>.</returns>
        internal static bool ParseLegacyFsb(string path, uint offset, TreeNode parentNode, char version, Action<string, int> progressReporter)
        {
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
                    if (shdrSize <= 0 || numSamples > shdrSize / minEntrySize || numSamples > LegacyMaxSampleCount)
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
                    List<TreeNode> newNodes = new List<TreeNode>();
                    for (int i = 0; i < numSamples; i++)
                    {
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

                        var info = new AudioInfo
                        {
                            Name = string.IsNullOrEmpty(name) ? $"Sample_{i}" : name,
                            Index = i,
                            SourcePath = path,
                            FileOffset = offset,
                            DataOffset = (uint)(sampleDataPointer - offset),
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
                            LoopStart = loopStart,
                            LoopEnd = loopEnd > lengthSamples ? lengthSamples : loopEnd,
                            LoopStartSamples = loopStart,
                            LoopEndSamples = loopEnd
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
                        if (info.Frequency > 0)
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

                        var node = new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                        {
                            Tag = new AudioDataNode(info, offset, path)
                        };
                        newNodes.Add(node);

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

                    // Publish the nodes only once every header has been validated and converted.
                    parentNode.Nodes.AddRange(newNodes.ToArray());
                }

                progressReporter($"Manually parsed FSB{version}.", 100);
                return true;
            }
            catch (Exception ex)
            {
                // Surface the cause instead of failing silently: the caller still reports the generic
                // failure, but the exception message is preserved here for diagnostics.
                System.Diagnostics.Debug.WriteLine($"[FSB{version}] Legacy parse failed: {ex.Message}");
                progressReporter($"[ERROR] Legacy FSB{version} parse exception: {ex.Message}", 100);
                return false;
            }
        }

        #endregion
        #endregion
    }
}