/**
 * @file Utilities.Audio.cs
 * @brief Partial of the Utilities helper class: Audio Decoding & WAV Generation.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. It holds the members that decode FMOD sounds
 * into WAV byte arrays and that build/repair WAV headers (PCM, IMA ADPCM, smpl chunk).
 * The file began as a verbatim move from the former single-file Utilities.cs and has been extended since.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Audio Decoding & WAV Generation

        #region Decoding Constants
        // A RIFF chunk always carries a 4-byte size field between its signature and its data.
        private const int CHUNK_SIZE_FIELD_SIZE = 4;

        /// <summary>
        /// MPEG audio frame sync mask: the top three bits of the second header byte must all be set. It doubles as
        /// the value the mask has to produce, so a sync test compares <c>byte &amp; MPEG_SYNC_MASK</c> against it.
        /// </summary>
        internal const int MPEG_SYNC_MASK = 0xE0;

        /// <summary>
        /// Byte boundary every MPEG frame of a multichannel FSB sample is padded to.
        /// </summary>
        internal const int MPEG_FRAME_ALIGNMENT = 16;

        /// <summary>
        /// PCM samples one MPEG Layer I frame carries per channel (frame header rule: <c>layer == 3</c>).
        /// </summary>
        internal const int MPEG_LAYER1_FRAME_SAMPLES = 384;

        /// <summary>
        /// PCM samples one MPEG Layer II frame carries per channel (frame header rule: <c>layer == 2</c>).
        /// </summary>
        internal const int MPEG_LAYER2_FRAME_SAMPLES = 1152;

        /// <summary>
        /// PCM samples one MPEG-1 Layer III frame carries per channel (header rule: <c>layer == 1</c> and
        /// <c>version == 3</c>). It is the Layer II length, which is why it is expressed through it.
        /// </summary>
        internal const int MPEG_LAYER3_MPEG1_FRAME_SAMPLES = MPEG_LAYER2_FRAME_SAMPLES;

        /// <summary>
        /// PCM samples one MPEG-2/2.5 Layer III frame carries per channel (header rule: <c>layer == 1</c> and
        /// <c>version != 3</c>).
        /// </summary>
        internal const int MPEG_LAYER3_MPEG2_FRAME_SAMPLES = 576;

        #endregion
        #region In-Memory Decode Policy
        /// <summary>
        /// Determines whether a sound must be decoded entirely in memory instead of through FMOD's
        /// direct file or stream APIs.
        /// </summary>
        /// <param name="info">The <see cref="AudioInfo"/> describing the audio item to inspect.</param>
        /// <returns><c>true</c> when the item must be decoded in memory; <c>false</c> when FMOD can stream it directly from the container.</returns>
        /// <remarks>
        /// FMOD 2.x cannot open legacy (FSB1-FSB4) containers at all, so an item from one must be decoded in
        /// memory; a version character that cannot be read (INVALID_FSB_VERSION_CHAR) stays on the direct
        /// path instead. ATRAC9, XMA and Opus are decoded by the managed decoders, so they always take the
        /// in-memory path too. IMA ADPCM needs it regardless of container version: the managed decoders own
        /// those payloads (DecodeImaAdpcmToPcm16 for the interleaved-header layout, DecodeXboxImaToPcm16 for the
        /// Xbox frame layout), and FMOD only sees the mono/stereo samples whose managed decode failed and that
        /// therefore fall back to a synthetic WAV header. MPEG is the opposite case: handing FMOD the bare
        /// compressed chunk always fails, while the same content streams correctly when FMOD reads it through the
        /// FSB5 container, so an FSB5 MPEG sample stays on the direct path here. Extraction and playback do not
        /// share this single decision: playback asks this method, while extraction asks
        /// RequiresInMemoryExtraction, which lets PlanMpegExtraction decide for MPEG as well.
        /// </remarks>
        public static bool RequiresInMemoryDecoding(AudioInfo info)
        {
            // ATRAC9, XMA and Opus are decoded by the managed decoders, so they must always take the
            // in-memory WAV path rather than be handed to FMOD.
            if (info.Type == SOUND_TYPE.AT9 || info.Type == SOUND_TYPE.XMA || info.Type == SOUND_TYPE.OPUS)
            {
                return true;
            }

            // The raw sample-mode flags are only present in a legacy container mode word; an FSB5 sample carries an
            // FMOD MODE value whose bits collide with them.
            if (info.ModeIsFsbSample && ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                return true;
            }

            // Only FSB5 can be opened directly; every older version has to go through the manual parser, while a
            // version that cannot be read (INVALID_FSB_VERSION_CHAR) stays on the direct path.
            char fsbVersion = GetFsbVersion(info.SourcePath, info.FileOffset);
            return fsbVersion != '5' && fsbVersion != INVALID_FSB_VERSION_CHAR;
        }

        /// <summary>
        /// Decides whether extraction must decode an item in memory instead of streaming it to disk.
        /// </summary>
        /// <param name="info">Sub-sound metadata.</param>
        /// <returns><c>true</c> when the streaming writer cannot produce a correct WAV for this item.</returns>
        /// <remarks>
        /// Playback keeps streaming an FSB5 MPEG sub-sound: FMOD plays it from the container, so the decoded PCM
        /// length never enters the decision. Extraction is different. FMOD reports the sub-sound's PCMBYTES from the
        /// container's declared sample count, its readData does not stop at the end of the sub-sound, and a sample
        /// that declares no count reports zero. A sample whose length is unusable or unverifiable is decoded in
        /// memory, where the sample-table window bounds the read and the header is rebuilt from the bytes actually
        /// decoded - as long as that is affordable for the payload, which
        /// <see cref="PlanMpegExtraction"/> decides. An MPEG payload above that bound is never decoded in memory: it
        /// either streams on its declared length (with a warning) or is refused with a reason the caller reports.
        /// </remarks>
        public static bool RequiresInMemoryExtraction(AudioInfo info)
        {
            if (RequiresInMemoryDecoding(info))
            {
                return true;
            }

            return PlanMpegExtraction(info).UseInMemory;
        }

        #endregion
        #region MPEG Extraction Planning
        /// <summary>
        /// Largest MPEG payload whose decoded length may be recovered by decoding the sample in memory.
        /// </summary>
        /// <remarks>
        /// An unverifiable length leaves two imperfect choices: stream a length FMOD only estimated, or decode the
        /// whole sample in memory and rebuild the header from the bytes actually produced. The second is exact, but
        /// it costs the payload plus its decoded PCM, so it is bounded to a size an ordinary sample can pay for.
        /// Above the bound the sample is streamed on its declared length (with a warning) or refused, never decoded
        /// in memory.
        /// </remarks>
        internal const uint MaxInMemoryMpegPayloadBytes = 64u * 1024u * 1024u;

        /// <summary>
        /// How an MPEG sub-sound's decoded length is known, and therefore how the sample has to be extracted.
        /// </summary>
        internal struct MpegExtractionPlan
        {
            /// <summary>
            /// <c>true</c> when <see cref="PayloadPcmBytes"/> was derived from the stored frame sequence.
            /// </summary>
            public bool LengthVerified;

            /// <summary>
            /// The payload-derived decoded PCM byte count. Valid only when <see cref="LengthVerified"/> is set.
            /// </summary>
            public uint PayloadPcmBytes;

            /// <summary>
            /// <c>true</c> when the sample must be decoded in memory, where the header is rebuilt from the bytes that
            /// are really decoded.
            /// </summary>
            public bool UseInMemory;

            /// <summary>
            /// A clause describing why the sample cannot be extracted safely, or <c>null</c> when it can.
            /// </summary>
            public string FailureReason;

            /// <summary>
            /// A clause describing an unverified length that is streamed anyway, or <c>null</c>.
            /// </summary>
            public string Warning;
        }

        // Classifying an MPEG sub-sound reads a payload of up to the scan bound, and every extraction path asks the
        // same question: the batch loop and the single-item entry point decide the strategy, and the stream writer
        // then needs the payload-derived length. The answer is therefore memoised per sub-sound, so one sample is
        // scanned at most once, and each entry is qualified with the identity of the file it was derived from, so a
        // rebuilt bank is classified again instead of being served the decision of the bytes it replaced.
        private const int MpegExtractionPlanCacheLimit = 256;
        private static readonly Dictionary<string, MpegExtractionPlan> _mpegExtractionPlans = new Dictionary<string, MpegExtractionPlan>();
        private static readonly object _mpegExtractionPlansLock = new object();

        /// <summary>
        /// Resolves how an MPEG sub-sound has to be extracted, deriving its decoded length from the payload when that
        /// is possible.
        /// </summary>
        /// <param name="info">Sub-sound metadata, including the payload window.</param>
        /// <returns>
        /// The plan for this sub-sound; every field is clear when the sub-sound is not MPEG, so a non-MPEG item keeps
        /// streaming exactly as it did before.
        /// </returns>
        /// <remarks>
        /// A sample that declares no sample count has no length FMOD could stream at all, and one whose stored frames
        /// cannot be counted has no length that was verified, so neither is streamed on the container's word: they are
        /// decoded in memory while that is affordable, and reported instead of guessed at when it is not. The one
        /// exception is a declared length above the in-memory bound, which still streams: the payload cannot be held
        /// in memory, so the audio FMOD can decode is kept and the unverified length is reported.
        /// </remarks>
        internal static MpegExtractionPlan PlanMpegExtraction(AudioInfo info)
        {
            if (info.Type != SOUND_TYPE.MPEG)
            {
                return new MpegExtractionPlan();
            }

            string cacheKey = TryBuildMpegPlanCacheKey(info);
            if (cacheKey != null)
            {
                lock (_mpegExtractionPlansLock)
                {
                    if (_mpegExtractionPlans.TryGetValue(cacheKey, out MpegExtractionPlan cached))
                    {
                        return cached;
                    }
                }
            }

            MpegExtractionPlan plan = ComputeMpegExtractionPlan(info);

            if (cacheKey != null)
            {
                lock (_mpegExtractionPlansLock)
                {
                    if (_mpegExtractionPlans.Count >= MpegExtractionPlanCacheLimit)
                    {
                        _mpegExtractionPlans.Clear();
                    }

                    _mpegExtractionPlans[cacheKey] = plan;
                }
            }

            return plan;
        }

        /// <summary>
        /// Classifies one MPEG sub-sound; see <see cref="PlanMpegExtraction"/>.
        /// </summary>
        /// <param name="info">Sub-sound metadata, including the payload window.</param>
        /// <returns>The plan for this sub-sound.</returns>
        private static MpegExtractionPlan ComputeMpegExtractionPlan(AudioInfo info)
        {
            var plan = new MpegExtractionPlan();

            // The container's declared sample count is what FMOD turns into the PCMBYTES of the stream-to-disk path,
            // so a sample that declares none is classified before its payload is scanned: there is no declared length
            // to keep, and the scan therefore cannot change the decision.
            bool declaresSampleCount = info.LengthPcm != 0;
            if (declaresSampleCount && TryComputeMpegPayloadPcmBytes(info, out uint payloadPcmBytes))
            {
                plan.LengthVerified = true;
                plan.PayloadPcmBytes = payloadPcmBytes;
                return plan;
            }

            if (info.DataLength > MaxInMemoryMpegPayloadBytes)
            {
                if (declaresSampleCount)
                {
                    plan.Warning =
                        $"its {info.DataLength}-byte MPEG payload is above the {MaxInMemoryMpegPayloadBytes}-byte bound " +
                        $"for an in-memory decode and no frame count could be derived from it, so the declared " +
                        $"{info.LengthPcm}-sample length is streamed unverified";
                    return plan;
                }

                plan.FailureReason =
                    $"its {info.DataLength}-byte MPEG payload declares no sample count and is above the " +
                    $"{MaxInMemoryMpegPayloadBytes}-byte bound for an in-memory decode, so its decoded length cannot " +
                    "be verified";
                return plan;
            }

            plan.UseInMemory = true;
            return plan;
        }

        /// <summary>
        /// Builds the memo key of a plan, qualified with the identity of the source file.
        /// </summary>
        /// <param name="info">Sub-sound metadata.</param>
        /// <returns>The key, or <c>null</c> when the source cannot be interrogated, so the plan is simply not memoised.</returns>
        private static string TryBuildMpegPlanCacheKey(AudioInfo info)
        {
            if (string.IsNullOrEmpty(info.SourcePath)
                || !TryReadFileIdentity(info.SourcePath, out long fileLength, out long writeTicks))
            {
                return null;
            }

            return string.Concat(
                info.SourcePath, "|", fileLength, "|", writeTicks, "|",
                info.FileOffset, "|", info.DataOffset, "|", info.DataLength, "|",
                info.LengthPcm, "|", info.Channels, "|", info.Index);
        }

        /// <summary>
        /// Derives the decoded PCM byte count of an MPEG sub-sound from its stored frame sequence.
        /// </summary>
        /// <param name="info">Sub-sound metadata, including the payload window.</param>
        /// <param name="pcmBytes">Receives the payload-derived PCM byte count when the scan succeeds.</param>
        /// <returns><c>true</c> when at least one complete MPEG frame was counted.</returns>
        /// <remarks>
        /// FMOD reports PCMBYTES from the container's declared sample count. A bank whose declared count is short
        /// would silently truncate the extraction, and one whose count is long would append the next sample's audio.
        /// Counting the frames in the sample-table window gives an independent length, which is what
        /// <see cref="PlanMpegExtraction"/> turns into an extraction strategy. The window is capped so a pathological
        /// sample cannot turn this into a large allocation; when it is exceeded no length is derived.
        /// </remarks>
        public static bool TryComputeMpegPayloadPcmBytes(AudioInfo info, out uint pcmBytes)
        {
            const uint MaxScanBytes = MaxInMemoryMpegPayloadBytes;

            pcmBytes = 0;
            if (info.Type != SOUND_TYPE.MPEG || info.DataLength == 0)
            {
                return false;
            }

            if (info.DataLength > MaxScanBytes)
            {
                RecordDiagnostic(
                    $"'{info.Name}': MPEG payload is {info.DataLength} bytes, above the {MaxScanBytes}-byte scan " +
                    "limit, so no decoded length was derived from its frames.");
                return false;
            }

            byte[] payload = new byte[info.DataLength];
            try
            {
                using (var stream = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    stream.Seek(info.FileOffset + info.DataOffset, SeekOrigin.Begin);
                    int read = 0;
                    while (read < payload.Length)
                    {
                        int chunk = stream.Read(payload, read, payload.Length - read);
                        if (chunk <= 0)
                        {
                            return false;
                        }
                        read += chunk;
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }

            ulong totalSamples = 0;
            int frames = 0;
            int position = 0;
            int firstSync = -1;
            while (position + 4 <= payload.Length)
            {
                int sync = FindMpegSync(payload, position,
                    Math.Min(65536, payload.Length - position - 1));
                if (sync < 0)
                {
                    break;
                }

                if (!TryGetMpegFrameLength(payload, sync, out int frameLength, out bool freeFormat))
                {
                    if (freeFormat)
                    {
                        // A stream that is free-format from its first frame carries no bitrate field anywhere, so its
                        // length cannot be derived. The same four bits also read as zero in the padding that follows
                        // the last frame of a sample window, where a stray 0xFF 0xEx pair is not a frame at all:
                        // discarding the frames already counted there turned an exactly measurable sample into an
                        // unverified one, so the walk ends with what it has instead.
                        if (frames == 0)
                        {
                            RecordDiagnostic(
                                $"'{info.Name}': free-format MPEG frames carry no bitrate field, so no decoded length " +
                                "was derived from them.");
                            return false;
                        }

                        break;
                    }

                    position = sync + 1;
                    continue;
                }

                // A frame that runs past the sample-table window is truncated data, not a full frame. Counting it
                // would make the derived length longer than the decoded payload and reintroduce the neighbour-sample
                // overread this scan exists to prevent.
                if (sync + frameLength > payload.Length)
                {
                    break;
                }

                int frameSamples = GetMpegFrameSamples(payload, sync);
                if (firstSync < 0)
                {
                    firstSync = sync;
                }

                totalSamples += (ulong)frameSamples;
                frames++;

                // Multichannel MPEG frames are padded to the next 16-byte boundary in FSB containers.
                int aligned = (sync + frameLength + MPEG_FRAME_ALIGNMENT - 1) & ~(MPEG_FRAME_ALIGNMENT - 1);
                if (info.Channels > 2 && aligned + 4 <= payload.Length
                    && payload[aligned] == 0xFF && (payload[aligned + 1] & MPEG_SYNC_MASK) == MPEG_SYNC_MASK)
                {
                    position = aligned;
                }
                else
                {
                    position = sync + frameLength;
                }
            }

            if (frames == 0 || totalSamples == 0)
            {
                RecordDiagnostic(
                    $"'{info.Name}': no MPEG frames could be counted in the payload, so no decoded length was derived.");
                return false;
            }

            int channels = info.Channels;
            if (channels <= 0)
            {
                int mode = firstSync >= 0 ? (payload[firstSync + 3] >> 6) & 3 : 0;
                channels = mode == 3 ? 1 : 2;
            }

            // Above two channels the payload interleaves one MPEG stream per channel pair, and the scan counts every
            // stream's frames. Dividing by the stream count yields the per-channel frame total before expanding it
            // back to the full interleaved channel count. The result deliberately rounds down: the streams normally
            // carry the same frame count, which makes the division exact, and a rounded-up value would claim audio
            // past the end of the payload. A shortfall can only appear when the streams are unequal, and under-
            // declaring is the safe direction because the value replaces FMOD's own length.
            int streams = channels > 2 ? Math.Max(1, channels / 2) : 1;
            ulong samplesPerStream = totalSamples / (ulong)streams;
            ulong bytes = samplesPerStream * (ulong)channels * 2u;
            if (bytes == 0 || bytes > (ulong)(int.MaxValue - 36))
            {
                return false;
            }

            pcmBytes = (uint)bytes;
            return true;
        }

        #endregion
        #region Decode Entry Point
        /// <summary>
        /// Decodes a compressed or raw FMOD sound into a standard WAV format byte array.
        /// </summary>
        /// <param name="coreSystem">The FMOD Core System instance. Must be initialized.</param>
        /// <param name="coreSystemLock">A lock object to ensure thread-safe access to the FMOD system, as FMOD is not inherently thread-safe for all operations.</param>
        /// <param name="info">The <see cref="AudioInfo"/> struct describing the audio to decode.</param>
        /// <returns>A byte array representing the complete WAV file, or <c>null</c> if decoding fails.</returns>
        /// <remarks>
        /// This method serves as a robust fallback for formats not easily handled by direct streaming.
        /// Processing steps:
        ///  1) Read the raw audio data chunk from the source file, clamped to the bytes the file holds and to a fixed limit.
        ///  2) Prepend a temporary WAV/RIFF header if the format is IMA ADPCM (required for FMOD decoding).
        ///  3) Create an in-memory FMOD Sound from the raw data.
        ///  4) Decode the sound to PCM by reading it into a temporary buffer.
        ///  5) Construct the final WAV file (Header + PCM Data) and return it.
        /// IMA ADPCM samples FMOD cannot serve are decoded by the managed decoders and wrapped in a PCM16 WAV
        /// here instead: the interleaved-header FSB layout (more than two channels, the multichannel flag, or a
        /// non-interleaved sample) goes to <see cref="DecodeImaAdpcmToPcm16"/> because FMOD rejects the synthetic
        /// IMA-ADPCM WAV header with ERR_FORMAT there, and mono/stereo samples in the Xbox IMA frame layout go to
        /// the managed Xbox IMA decoder, so FMOD only handles IMA when that decode fails.
        /// </remarks>
        public static byte[] GetDecodedWavBytes(FMOD.System coreSystem, object coreSystemLock, AudioInfo info, CancellationToken token = default(CancellationToken))
        {
            // ATRAC9, XMA and Opus are decoded by the managed decoders: those codecs are handled here before FMOD.
            if (info.Type == SOUND_TYPE.AT9)
            {
                byte[] at9Wav = TryDecodeAt9ToWav(info);
                if (at9Wav != null)
                {
                    return at9Wav;
                }
            }
            else if (info.Type == SOUND_TYPE.XMA)
            {
                byte[] xmaWav = TryDecodeXmaToWav(info);
                if (xmaWav != null)
                {
                    return xmaWav;
                }
            }
            else if (info.Type == SOUND_TYPE.OPUS)
            {
                byte[] opusWav = TryDecodeOpusToWav(info);
                if (opusWav != null)
                {
                    return opusWav;
                }
            }

            byte[] wavBytes = GetDecodedWavBytesCore(coreSystem, coreSystemLock, info);
            if (wavBytes != null)
            {
                return wavBytes;
            }

            // Some legacy FSB codecs (Ogg Vorbis / CELT) have no decoder here or in the linked FMOD build. Legacy
            // CELT is decoded in-process with the bundled libcelt first, and only what that cannot cover is handed
            // to the bundled vgmstream build next to the executable. When that build is absent too the caller keeps
            // its existing failure path instead of receiving partial audio.
            if (RequiresExternalDecoding(info))
            {
                wavBytes = TryDecodeLegacyCeltToWav(info);
                if (wavBytes == null)
                {
                    wavBytes = TryDecodeWithVgmstream(info, token);
                }
            }

            return wavBytes;
        }

        #endregion
        #region Truncation Diagnostics
        /// <summary>
        /// Describes a truncated FSB5 container, where the main header declares more bytes than the file holds.
        /// </summary>
        /// <param name="info">Sub-sound whose container is being extracted.</param>
        /// <returns>A description, or <c>null</c> when the container is not FSB5 or is complete.</returns>
        /// <remarks>
        /// A short file makes the sample-table walk produce a data window that points at the wrong place, so the
        /// per-sample window cannot explain the failure. The container's declared end can, which is what this checks.
        /// </remarks>
        public static string DescribeTruncatedFsb5(AudioInfo info)
        {
            try
            {
                if (string.IsNullOrEmpty(info.SourcePath))
                {
                    return null;
                }

                using (FileStream fs = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new System.IO.BinaryReader(fs))
                {
                    long offset = info.FileOffset;
                    if (offset < 0 || offset + FsbSpecs.HeaderSize_FSB5_V1 > fs.Length)
                    {
                        return null;
                    }

                    fs.Seek(offset, SeekOrigin.Begin);
                    byte[] signature = reader.ReadBytes(4);
                    if (signature.Length < 4 || signature[0] != (byte)'F' || signature[1] != (byte)'S'
                        || signature[2] != (byte)'B' || signature[3] != (byte)'5')
                    {
                        return null;
                    }

                    // The fixed header is 0x3C bytes for sub-version 1 and 0x40 for sub-version 0, so its size is read
                    // from the container instead of being assumed: a v0 container's declared end was under-counted by
                    // 4 bytes, which let a truncated file pass as intact.
                    fs.Seek(offset + 0x04, SeekOrigin.Begin);
                    int headerSize = FsbSpecs.GetFsb5HeaderSize(reader.ReadUInt32());
                    if (offset + headerSize > fs.Length)
                    {
                        return null;
                    }

                    fs.Seek(offset + 0x0C, SeekOrigin.Begin);
                    int sampleHeadersSize = reader.ReadInt32();
                    int nameTableSize = reader.ReadInt32();
                    int dataSize = reader.ReadInt32();
                    if (sampleHeadersSize < 0 || nameTableSize < 0 || dataSize < 0)
                    {
                        return null;
                    }

                    long declaredEnd = offset + headerSize + sampleHeadersSize + nameTableSize + dataSize;
                    long actualLength = fs.Length;
                    if (actualLength >= declaredEnd)
                    {
                        return null;
                    }

                    return string.Format(
                        "the FSB5 container declares {0} bytes but the file ends at {1} ({2} bytes missing); the input is truncated",
                        declaredEnd, actualLength, declaredEnd - actualLength);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        #endregion
        #region Multichannel MPEG Streams
        /// <summary>
        /// Decodes an FSB4 MPEG sample that interleaves one stereo MPEG frame per channel pair (any even
        /// channel count of 4 or more) into a single interleaved WAV. The frames are demultiplexed first, each
        /// pair is decoded independently, and the PCM frames are interleaved in pair order so the channel
        /// count is preserved.
        /// </summary>
        private static byte[] TryDecodeMultichannelMpegWav(FMOD.System coreSystem, object coreSystemLock, AudioInfo info)
        {
            int channels = info.Channels;
            if (channels < 4 || (channels & 1) != 0)
            {
                return null;
            }

            int streamCount = channels / 2;
            long dataStart = info.FileOffset + info.DataOffset;
            byte[] rawAudioData;
            try
            {
                using (var fs = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    long available = Math.Min((long)info.DataLength, fs.Length - dataStart);
                    if (available <= 0 || available > int.MaxValue)
                    {
                        return null;
                    }

                    fs.Seek(dataStart, SeekOrigin.Begin);
                    rawAudioData = new byte[available];
                    int totalRead = 0;
                    while (totalRead < rawAudioData.Length)
                    {
                        int read = fs.Read(rawAudioData, totalRead, rawAudioData.Length - totalRead);
                        if (read <= 0)
                        {
                            return null;
                        }
                        totalRead += read;
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }

            byte[][] stereoStreams;
            if (!TryDemuxMultichannelMpeg(rawAudioData, streamCount, out stereoStreams))
            {
                RecordDiagnostic("Multichannel MPEG demux failed for '" + info.Name + "' (" + channels + " channels, " + rawAudioData.Length + " bytes).");
                return null;
            }

            var streamWavs = new byte[streamCount][];
            var dataOffsets = new int[streamCount];
            int frames = int.MaxValue;

            for (int stream = 0; stream < streamCount; stream++)
            {
                byte[] wav = TryDecodeMpegToWav(stereoStreams[stream], info);
                if (wav == null)
                {
                    RecordDiagnostic("Multichannel MPEG pair " + stream + " decode failed for '" + info.Name + "' (" + stereoStreams[stream].Length + " bytes).");
                    return null;
                }

                int dataOffset;
                int dataLength;
                if (!TryFindWavData(wav, out dataOffset, out dataLength) || dataLength < 4)
                {
                    RecordDiagnostic("Multichannel MPEG pair " + stream + " WAV has no data chunk for '" + info.Name + "'.");
                    return null;
                }

                streamWavs[stream] = wav;
                dataOffsets[stream] = dataOffset;
                frames = Math.Min(frames, dataLength / 4);
            }

            if (frames <= 0 || frames == int.MaxValue)
            {
                return null;
            }

            int outputDataLength = frames * channels * 2;
            byte[] output = new byte[outputDataLength];
            for (int frame = 0; frame < frames; frame++)
            {
                int outputFrame = frame * channels * 2;
                for (int stream = 0; stream < streamCount; stream++)
                {
                    int source = dataOffsets[stream] + frame * 4;
                    int destination = outputFrame + stream * 4;
                    output[destination] = streamWavs[stream][source];
                    output[destination + 1] = streamWavs[stream][source + 1];
                    output[destination + 2] = streamWavs[stream][source + 2];
                    output[destination + 3] = streamWavs[stream][source + 3];
                }
            }

            ResolveWavLoopSamples(info, frames, out uint? loopStart, out uint? loopEnd);
            byte[] header = CreateWavHeader(outputDataLength, info.Frequency, channels, 16, false, loopStart, loopEnd);
            byte[] result = new byte[header.Length + output.Length];
            Buffer.BlockCopy(header, 0, result, 0, header.Length);
            Buffer.BlockCopy(output, 0, result, header.Length, output.Length);
            return result;
        }

        /// <summary>
        /// Demultiplexes the round-robin MPEG frames of a multichannel FSB4 sample into one payload per
        /// stereo pair. FSB4 pads multichannel MPEG frames to 16-byte boundaries, so the scan skips that
        /// padding before reading the next frame header.
        /// </summary>
        private static bool TryDemuxMultichannelMpeg(byte[] raw, int streamCount, out byte[][] streams)
        {
            streams = null;
            if (raw == null || raw.Length < 8 || streamCount < 2)
            {
                return false;
            }

            var outputs = new MemoryStream[streamCount];
            for (int i = 0; i < streamCount; i++)
            {
                outputs[i] = new MemoryStream(raw.Length / streamCount);
            }

            int position = 0;
            int frameIndex = 0;
            try
            {
                while (position + 4 <= raw.Length)
                {
                    if (raw[position] != 0xFF || (raw[position + 1] & MPEG_SYNC_MASK) != MPEG_SYNC_MASK)
                    {
                        int sync = FindMpegSync(raw, position, 16);
                        if (sync < 0)
                        {
                            break;
                        }
                        position = sync;
                    }

                    int frameLength;
                    if (!TryGetMpegFrameLength(raw, position, out frameLength) || position + frameLength > raw.Length)
                    {
                        return false;
                    }

                    outputs[frameIndex % streamCount].Write(raw, position, frameLength);
                    frameIndex++;
                    position += frameLength;

                    // Multichannel MPEG frames are padded to the next 16-byte boundary. Advancing by the
                    // alignment instead of scanning for the next sync avoids matching an 0xFF byte at the
                    // tail of the current frame's payload.
                    int aligned = (position + MPEG_FRAME_ALIGNMENT - 1) & ~(MPEG_FRAME_ALIGNMENT - 1);
                    if (aligned + 4 <= raw.Length && raw[aligned] == 0xFF && (raw[aligned + 1] & MPEG_SYNC_MASK) == MPEG_SYNC_MASK)
                    {
                        position = aligned;
                    }
                    else
                    {
                        int next = FindMpegSync(raw, position + frameLength, 16);
                        if (next < 0)
                        {
                            break;
                        }
                        position = next;
                    }
                }

                if (frameIndex == 0)
                {
                    return false;
                }

                streams = new byte[streamCount][];
                for (int i = 0; i < streamCount; i++)
                {
                    streams[i] = outputs[i].ToArray();
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                for (int i = 0; i < outputs.Length; i++)
                {
                    outputs[i].Dispose();
                }
            }
        }

        #endregion
        #region MPEG Frame & WAV Chunk Parsing
        /// <summary>
        /// Returns the PCM samples one MPEG frame of this header carries per channel.
        /// </summary>
        /// <param name="header">Buffer containing the frame header.</param>
        /// <param name="offset">Offset of the sync word.</param>
        /// <returns>384, 576 or 1152; 1152 (the Layer II length) when the header is too short to tell.</returns>
        internal static int GetMpegFrameSamples(byte[] header, int offset)
        {
            if (header == null || offset < 0 || offset + 2 > header.Length)
            {
                return MPEG_LAYER2_FRAME_SAMPLES;
            }

            int version = (header[offset + 1] >> 3) & 3;
            int layer = (header[offset + 1] >> 1) & 3;
            if (layer == 3)
            {
                return MPEG_LAYER1_FRAME_SAMPLES;
            }

            if (layer == 2)
            {
                return MPEG_LAYER2_FRAME_SAMPLES;
            }

            return version == 3 ? MPEG_LAYER3_MPEG1_FRAME_SAMPLES : MPEG_LAYER3_MPEG2_FRAME_SAMPLES;
        }

        /// <summary>
        /// Derives the per-channel sample count a contiguous single-stream MPEG payload decodes to.
        /// </summary>
        /// <param name="payload">Encoded MPEG frames, one complete frame after another.</param>
        /// <param name="fallback">Sample count to report when no frame header can be read.</param>
        /// <returns>The sample count the frame sequence renders to.</returns>
        /// <remarks>
        /// Every MPEG frame renders its whole sample count, so the length a decoder produces follows from the frames in
        /// the payload, not from the number of samples the encoder was fed: a bitstream whose last frame is only partly
        /// filled still decodes to that frame's full length. The count per frame comes from the frame header
        /// (<see cref="GetMpegFrameSamples"/>), so Layer II/III and MPEG-1/2/2.5 streams are all covered by the same
        /// derivation. The frame bytes themselves are not touched.
        /// </remarks>
        internal static uint GetMpegPayloadSampleCount(byte[] payload, uint fallback)
        {
            if (payload == null || payload.Length < 4)
            {
                return fallback;
            }

            long samples = 0;
            int frames = 0;
            int position = 0;
            while (position + 4 <= payload.Length)
            {
                if (payload[position] != 0xFF || (payload[position + 1] & MPEG_SYNC_MASK) != MPEG_SYNC_MASK)
                {
                    break;
                }

                if (!TryGetMpegFrameLength(payload, position, out int frameLength) || position + frameLength > payload.Length)
                {
                    break;
                }

                samples += GetMpegFrameSamples(payload, position);
                frames++;
                position += frameLength;
            }

            if (frames == 0)
            {
                return fallback;
            }

            return samples > uint.MaxValue ? fallback : (uint)samples;
        }

        private static int FindMpegSync(byte[] data, int start, int window)
        {
            int end = Math.Min(data.Length - 1, start + window);
            for (int i = start; i < end; i++)
            {
                if (data[i] == 0xFF && (data[i + 1] & MPEG_SYNC_MASK) == MPEG_SYNC_MASK)
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool TryGetMpegFrameLength(byte[] data, int offset, out int frameLength)
        {
            return TryGetMpegFrameLength(data, offset, out frameLength, out _);
        }

        private static bool TryGetMpegFrameLength(byte[] data, int offset, out int frameLength, out bool freeFormat)
        {
            frameLength = 0;
            freeFormat = false;
            if (offset + 4 > data.Length || data[offset] != 0xFF || (data[offset + 1] & MPEG_SYNC_MASK) != MPEG_SYNC_MASK)
            {
                return false;
            }

            int version = (data[offset + 1] >> 3) & 3;
            int layer = (data[offset + 1] >> 1) & 3;
            int bitrateIndex = (data[offset + 2] >> 4) & 0xF;
            int sampleRateIndex = (data[offset + 2] >> 2) & 3;
            int padding = (data[offset + 2] >> 1) & 1;
            if (bitrateIndex == 0)
            {
                freeFormat = true;
                return false;
            }

            if (version == 1 || layer == 0 || bitrateIndex == 15 || sampleRateIndex == 3)
            {
                return false;
            }

            int[] bitrates = GetMpegBitrates(version, layer);
            int[] sampleRates = GetMpegSampleRates(version);
            int bitrate = bitrates[bitrateIndex];
            int sampleRate = sampleRates[sampleRateIndex];
            if (bitrate <= 0 || sampleRate <= 0)
            {
                return false;
            }

            if (layer == 3)
            {
                frameLength = (12 * bitrate * 1000 / sampleRate + padding) * 4;
            }
            else if (layer == 2)
            {
                frameLength = 144 * bitrate * 1000 / sampleRate + padding;
            }
            else
            {
                frameLength = (version == 3 ? 144 : 72) * bitrate * 1000 / sampleRate + padding;
            }

            return frameLength > 4;
        }

        private static int[] GetMpegBitrates(int version, int layer)
        {
            if (version == 3)
            {
                if (layer == 3) return new[] { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 };
                if (layer == 2) return new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 };
                return new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
            }

            if (layer == 3) return new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 };
            if (layer == 2) return new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };
            return new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };
        }

        private static int[] GetMpegSampleRates(int version)
        {
            if (version == 3) return new[] { 44100, 48000, 32000 };
            if (version == 2) return new[] { 22050, 24000, 16000 };
            return new[] { 11025, 12000, 8000 };
        }

        /// <summary>
        /// Finds the RIFF data chunk in a WAV byte array.
        /// </summary>
        private static bool TryFindWavData(byte[] wav, out int dataOffset, out int dataLength)
        {
            dataOffset = 0;
            dataLength = 0;
            if (wav == null || wav.Length < 12)
            {
                return false;
            }

            int position = 12;
            while (position + 8 <= wav.Length)
            {
                int chunkSize = BitConverter.ToInt32(wav, position + 4);
                if (chunkSize < 0)
                {
                    return false;
                }

                if (wav[position] == (byte)'d' && wav[position + 1] == (byte)'a'
                    && wav[position + 2] == (byte)'t' && wav[position + 3] == (byte)'a')
                {
                    dataOffset = position + 8;
                    dataLength = Math.Min(chunkSize, wav.Length - dataOffset);
                    return dataLength > 0;
                }

                position += 8 + chunkSize + (chunkSize & 1);
            }

            return false;
        }

        #endregion
        #region Managed FMOD Decode Core
        private static byte[] GetDecodedWavBytesCore(FMOD.System coreSystem, object coreSystemLock, AudioInfo info)
        {
            Sound s = new Sound();
            Sound sub = new Sound();
            byte[] resultBytes = null;
            byte[] rawAudioData = null;
            GCHandle pinnedArray = default(GCHandle);

            try
            {
                // Step 1: Read the raw audio data chunk from the source file.
                // The declared length is container metadata and cannot be trusted: a corrupt or hostile header
                // may claim far more bytes than the file holds. The previous code allocated that length and
                // ignored the single read's return value, so the unread tail stayed zero-filled and an
                // oversized WAV was produced without any error. Clamp the request first, then read until the
                // buffer is full so a partial payload is never decoded as if it were complete.
                if (info.DataLength > 0)
                {
                    const uint MAX_RAW_AUDIO_DATA_LENGTH = 256u * 1024 * 1024;

                    if (info.DataLength > MAX_RAW_AUDIO_DATA_LENGTH)
                    {
                        System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: declared data length {info.DataLength} exceeds the {MAX_RAW_AUDIO_DATA_LENGTH}-byte limit for '{info.Name}'.");
                        return null;
                    }

                    using (FileStream fs = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        long dataStart = info.FileOffset + info.DataOffset;
                        if (dataStart < 0 || dataStart >= fs.Length)
                        {
                            System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: data window at {dataStart} lies outside the {fs.Length}-byte file for '{info.Name}'.");
                            return null;
                        }

                        // Clamp to the bytes the file actually holds at that offset, so the allocation is bounded
                        // by the real payload and the shortfall is reported instead of being padded with zeros.
                        // This stays on the Debug channel (not Utilities.RecordDiagnostic) on purpose: the decode
                        // continues and the item is published as a success, and the diagnostic channel's only
                        // consumer appends every message to the user-visible "Failed items:" list.
                        int requested = (int)Math.Min((long)info.DataLength, fs.Length - dataStart);
                        if (requested < info.DataLength)
                        {
                            System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: declared data length {info.DataLength} exceeds the {fs.Length - dataStart} bytes available at offset {dataStart}; clamped to {requested} for '{info.Name}'.");
                        }

                        // Seek and allocate only after the request has been clamped: FileStream.Length is stream
                        // metadata, so the clamped path adds no data I/O over the single read that follows.
                        fs.Seek(dataStart, SeekOrigin.Begin);
                        rawAudioData = new byte[requested];

                        int totalRead = 0;
                        while (totalRead < requested)
                        {
                            int read = fs.Read(rawAudioData, totalRead, requested - totalRead);
                            if (read <= 0)
                            {
                                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: short read ({totalRead} of {requested} bytes) at offset {dataStart} for '{info.Name}'.");
                                return null;
                            }
                            totalRead += read;
                        }
                    }
                }
                else
                {
                    return null;
                }

                // Step 2: Decode FSB4 multichannel MPEG as one stereo stream per channel pair. FMOD exposes the
                // concatenated streams as separate subsounds, and taking only subsound 0 used to drop every
                // channel after the first pair.
                if (info.Type == SOUND_TYPE.MPEG && info.Channels > 2)
                {
                    byte[] multichannelWav = TryDecodeMultichannelMpegWav(coreSystem, coreSystemLock, info);
                    if (multichannelWav != null)
                    {
                        return multichannelWav;
                    }

                    System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: multichannel MPEG decode failed for '{info.Name}' ({info.Channels} channels).");
                    return null;
                }

                // Step 2: Decode IMA ADPCM directly when FMOD cannot.
                // FMOD rejects the synthetic IMA-ADPCM WAV header built below with ERR_FORMAT for a sample that
                // uses the interleaved-header FSB layout: more than two channels, the multichannel flag, or a
                // non-interleaved payload (measured on Manhunt 2's 8-channel STREAMS.fsb). Mono/stereo samples in
                // the Xbox IMA frame layout are decoded in-process as well, so the managed decoders own IMA ADPCM.
                bool isImaAdpcm = info.ModeIsFsbSample && ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0;

                // Uncompressed PCM needs no decoder: the payload already is the WAV data chunk, so it is wrapped
                // directly. Routing it through FMOD's in-memory stream used to fail for FSB3 containers (their raw
                // memory streams are not a container FMOD accepts), which made every PCM sub-sound of such files
                // unextractable even though its layout was parsed correctly.
                bool isDirectPcm = !isImaAdpcm
                    && (info.Type == SOUND_TYPE.RAW || info.Type == SOUND_TYPE.WAV)
                    && (info.Format == SOUND_FORMAT.PCM8
                        || info.Format == SOUND_FORMAT.PCM16
                        || info.Format == SOUND_FORMAT.PCM24
                        || info.Format == SOUND_FORMAT.PCM32
                        || info.Format == SOUND_FORMAT.PCMFLOAT);

                if (isDirectPcm)
                {
                    int bitsPerSample;
                    bool isFloat = false;

                    switch (info.Format)
                    {
                        case SOUND_FORMAT.PCM8:
                            bitsPerSample = 8;
                            break;
                        case SOUND_FORMAT.PCM16:
                            bitsPerSample = 16;
                            break;
                        case SOUND_FORMAT.PCM24:
                            bitsPerSample = 24;
                            break;
                        case SOUND_FORMAT.PCM32:
                            bitsPerSample = 32;
                            break;
                        case SOUND_FORMAT.PCMFLOAT:
                            bitsPerSample = 32;
                            isFloat = true;
                            break;
                        default:
                            bitsPerSample = info.Bits > 0 ? info.Bits : 16;
                            break;
                    }

                    // RIFF 8-bit PCM is always unsigned, while an FSB payload may store it signed. The sign bit is
                    // therefore flipped for a payload that is not already unsigned; an unsigned payload is written
                    // untouched. Without this an 8-bit sample came out with every sample's sign inverted.
                    if (bitsPerSample == 8 && !info.Pcm8Unsigned)
                    {
                        for (int i = 0; i < rawAudioData.Length; i++)
                        {
                            rawAudioData[i] ^= 0x80;
                        }
                    }

                    int bytesPerSample = bitsPerSample / 8;
                    int frameSize = info.Channels * bytesPerSample;
                    int frameCount = frameSize > 0 ? rawAudioData.Length / frameSize : 0;
                    ResolveWavLoopSamples(info, frameCount, out uint? loopStart, out uint? loopEnd);
                    byte[] pcmHeader = CreateWavHeader(rawAudioData.Length, info.Frequency, info.Channels, bitsPerSample, isFloat, loopStart, loopEnd);
                    byte[] pcmWav = new byte[pcmHeader.Length + rawAudioData.Length];
                    Buffer.BlockCopy(pcmHeader, 0, pcmWav, 0, pcmHeader.Length);
                    Buffer.BlockCopy(rawAudioData, 0, pcmWav, pcmHeader.Length, rawAudioData.Length);
                    return pcmWav;
                }

                if (isImaAdpcm && (info.Channels > 2 || info.NonInterleaved || UsesFsbImaLayout(info)))
                {
                    return DecodeMultichannelImaToWav(rawAudioData, info);
                }

                // Up to two channels without the multichannel flag or a non-interleaved layout use the Xbox IMA
                // frame layout, which is decoded in-process so the sample no longer depends on FMOD's IMA WAV
                // header handling.
                if (isImaAdpcm && !UsesFsbImaLayout(info))
                {
                    byte[] xboxWav = DecodeXboxImaToWav(rawAudioData, info);
                    if (xboxWav != null)
                    {
                        return xboxWav;
                    }
                }

                // VAG (PlayStation ADPCM) payloads are plain 16-byte block streams, so they are decoded in-process.
                // FMOD cannot open the FSB3/4 containers they come from, and the payload carries no VAG file header
                // that an external decoder could use.
                // The raw-flag tests below are gated on ModeIsFsbSample: for an FSB5 sample Mode is an FMOD MODE value
                // whose bits collide with these flags (MODE.IGNORETAGS == FsbModeFlags.GcAdpcm), and decoding on a
                // collision produced noise from a container that had been read correctly.
                bool hasRawSampleMode = info.ModeIsFsbSample;
                if (hasRawSampleMode && ((uint)info.Mode & (uint)FsbModeFlags.Vag) != 0)
                {
                    byte[] vagWav = DecodeVagToWav(rawAudioData, info);
                    if (vagWav != null)
                    {
                        return vagWav;
                    }
                }

                // GC-ADPCM uses 8-byte DSP frames plus the coefficients stored in the sample extra data, so it is
                // decoded in-process as well.
                if (hasRawSampleMode && ((uint)info.Mode & (uint)FsbModeFlags.GcAdpcm) != 0)
                {
                    byte[] dspWav = DecodeGcAdpcmToWav(rawAudioData, info);
                    if (dspWav != null)
                    {
                        return dspWav;
                    }
                }

                // Prepend a temporary WAV/RIFF header if the format is mono/stereo IMA ADPCM.
                // FMOD's createSound requires a header hint for certain raw compressed formats.
                if (isImaAdpcm)
                {
                    rawAudioData = AddImaAdpcmHeader(rawAudioData, info.Channels, info.Frequency);
                }

                // Step 3: Create an in-memory FMOD Sound from the raw data.
                // We pin the array to get a stable pointer for the native FMOD API.
                pinnedArray = GCHandle.Alloc(rawAudioData, GCHandleType.Pinned);
                IntPtr ptrRawData = pinnedArray.AddrOfPinnedObject();

                uint lenBytes = 0;

                // Every native FMOD call below is taken under the shared lock so concurrent FMOD users
                // stay serialized, but the lock is released between calls. The managed work (format
                // assembly, chunk copying, WAV header build, byte-array assembly) runs outside the lock
                // so other callers are not blocked for the whole decode.
                CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                {
                    cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                    length = (uint)rawAudioData.Length
                };

                // Provide format hints if it's raw PCM data and the payload is neither IMA ADPCM nor an Ogg stream.
                // An Ogg payload is a self-describing container, so the raw hints would only confuse the decoder.
                bool isOggVorbis = IsOggVorbisPayload(rawAudioData);
                if (!isImaAdpcm && !isOggVorbis && (info.Type == SOUND_TYPE.RAW || info.Type == SOUND_TYPE.WAV))
                {
                    ex.defaultfrequency = info.Frequency;
                    ex.numchannels = info.Channels;
                    ex.format = info.Format != SOUND_FORMAT.NONE ? info.Format : SOUND_FORMAT.PCM16;
                }

                // A memory buffer carries no filename, so FMOD has to guess the codec from the payload. Layer II
                // streams from FSB3/4 containers are not recognised that way and are rejected, which is why the
                // codec is stated explicitly for MPEG content. FSB Ogg Vorbis payloads are complete Ogg streams and
                // are recognised from their header, but the type is stated anyway so a bare payload cannot be
                // mistaken for raw PCM.
                if (info.Type == SOUND_TYPE.MPEG)
                {
                    ex.suggestedsoundtype = SOUND_TYPE.MPEG;
                }
                else if (info.Type == SOUND_TYPE.XMA)
                {
                    // XMA payloads are raw packets, so FMOD needs the hint as well.
                    ex.suggestedsoundtype = SOUND_TYPE.XMA;
                }
                else if (isOggVorbis)
                {
                    ex.suggestedsoundtype = SOUND_TYPE.OGGVORBIS;
                }

                // Attempt primary creation method.
                // MODE.OPENONLY is mandatory for this in-memory stream: without it FMOD's readData
                // stops early (measured 47-98% of the declared PCM) even though the reported sound
                // length is correct, which would yield a truncated WAV.
                RESULT res;
                if (isOggVorbis)
                {
                    // Ogg payloads are opened as a compressed sample from a copied buffer, while every other format
                    // uses the streaming OPENMEMORY_POINT path. The pointer variant is not usable here: FMOD rejects
                    // a pinned buffer that is not aligned with ERR_MEMORY_CANTPOINT, so the bytes are handed over
                    // with MODE.OPENMEMORY (copied).
                    lock (coreSystemLock)
                    {
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY | MODE.CREATECOMPRESSEDSAMPLE | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);
                    }
                }
                else
                {
                    lock (coreSystemLock)
                    {
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);
                    }
                }

                // Fallback strategy for MPEG formats which may require CREATESAMPLE.
                if (res != RESULT.OK && info.Type == SOUND_TYPE.MPEG)
                {
                    lock (coreSystemLock)
                    {
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATECOMPRESSEDSAMPLE | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);
                    }
                }

                // Final fallback for raw data if standard methods fail.
                if (res != RESULT.OK && !isOggVorbis)
                {
                    ex.defaultfrequency = info.Frequency;
                    ex.numchannels = info.Channels;
                    SOUND_FORMAT rawFormat = info.Format;
                    if (rawFormat != SOUND_FORMAT.PCM8
                        && rawFormat != SOUND_FORMAT.PCM16
                        && rawFormat != SOUND_FORMAT.PCM24
                        && rawFormat != SOUND_FORMAT.PCM32
                        && rawFormat != SOUND_FORMAT.PCMFLOAT)
                    {
                        rawFormat = SOUND_FORMAT.PCM16;
                    }
                    ex.format = rawFormat;
                    lock (coreSystemLock)
                    {
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.OPENRAW | MODE.CREATESAMPLE | MODE.IGNORETAGS, ref ex, out s);
                    }
                }

                // A Layer II stream whose bitrate/ channel-mode combination FMOD refuses (measured: FSB3 banks
                // written by FMOD 4 carrying mono 224 kbps) is decoded in-process instead. The payload is a valid
                // stream - consecutive frames decode byte-exactly against a reference decoder - so the managed
                // decoder is a complete substitute and no external tool is needed.
                if (res != RESULT.OK && info.Type == SOUND_TYPE.MPEG)
                {
                    byte[] managedMpeg = TryDecodeMpegToWav(rawAudioData, info);
                    if (managedMpeg != null)
                    {
                        return managedMpeg;
                    }
                }

                if (res != RESULT.OK)
                {
                    return null;
                }

                // Step 4: Decode the sound to PCM by reading it into a temporary buffer.
                // We extract the sub-sound to ensure we are targeting the playable audio.
                lock (coreSystemLock)
                {
                    s.getSubSound(0, out sub);
                }
                if (!sub.hasHandle())
                {
                    sub = s;
                }

                // Get final properties after decoding setup.
                float rate;
                int ch;
                SOUND_FORMAT fmt;
                int bits;
                lock (coreSystemLock)
                {
                    sub.getLength(out lenBytes, TIMEUNIT.PCMBYTES);
                    sub.getFormat(out _, out fmt, out ch, out bits);
                    sub.getDefaults(out rate, out _);
                }

                int finalRate = (int)(rate < MIN_VALID_SAMPLE_RATE ? info.Frequency : rate);

                // An MPEG stream has no exact PCM byte count: FMOD reports a decoder estimate and can end the stream
                // before reaching it, which used to be treated as a failed decode. Those samples are decoded to EOF
                // and their WAV header is rebuilt from the bytes actually produced, so header and data always agree.
                bool isMpegStream = info.Type == SOUND_TYPE.MPEG;

                // A header is only meaningful for a format that produced usable data: no channel count, no PCM
                // bytes at all for a format other than MPEG, or a byte count that overflows the 32-bit size fields
                // would all yield a WAV whose header contradicts its payload, so such a decode is reported as
                // failed rather than published.
                if (ch < 1 || (!isMpegStream && lenBytes == 0) || lenBytes > (uint)(int.MaxValue - CANONICAL_WAV_HEADER_SIZE))
                {
                    System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: unusable decoder format ({ch} channels, {lenBytes} PCM bytes, {bits} bits) for '{info.Name}'.");
                    return null;
                }

                // Step 5: Construct the final WAV file (Header + PCM Data) and return it.
                using (MemoryStream ms = new MemoryStream())
                {
                    int bytesPerSample = (bits > 0 ? bits : 16) / 8;
                    int frameSize = ch * bytesPerSample;
                    int frameCount = frameSize > 0 ? (int)(lenBytes / frameSize) : 0;
                    ResolveWavLoopSamples(info, frameCount, out uint? loopStart, out uint? loopEnd);
                    byte[] header = CreateWavHeader((int)lenBytes, finalRate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT, loopStart, loopEnd);
                    ms.Write(header, 0, header.Length);

                    // Read decoded data in chunks to handle large files efficiently.
                    byte[] buf = new byte[AppConstants.BufferSizeMedium];
                    uint totalRead = 0;
                    uint read;
                    while (isMpegStream || totalRead < lenBytes)
                    {
                        // Clamp the request to the remaining declared PCM bytes: an oversized request
                        // makes FMOD end the stream early with ERR_FILE_EOF and truncates the tail.
                        if (!isMpegStream)
                        {
                            uint remaining = (uint)(lenBytes - totalRead);
                            if (remaining < (uint)buf.Length)
                            {
                                buf = new byte[remaining];
                            }
                        }

                        lock (coreSystemLock)
                        {
                            sub.readData(buf, out read);
                        }
                        if (read == 0)
                        {
                            break;
                        }
                        ms.Write(buf, 0, (int)read);
                        totalRead += read;
                    }

                    if (isMpegStream)
                    {
                        // The declared PCM length cannot be trusted for MPEG, so the header is rebuilt from the bytes
                        // FMOD actually produced.
                        if (totalRead == 0)
                        {
                            // FMOD accepted the sound but produced no PCM, which happens for the Layer II streams its
                            // decoder cannot handle. Decode those in-process rather than reporting a failure.
                            System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: FMOD produced no PCM for the MPEG sample '{info.Name}'; trying the managed decoder.");
                            byte[] managedMpeg = TryDecodeMpegToWav(rawAudioData, info);
                            if (managedMpeg != null)
                            {
                                return managedMpeg;
                            }

                            return null;
                        }

                        int actualFrameCount = frameSize > 0 ? (int)(totalRead / frameSize) : 0;
                        ResolveWavLoopSamples(info, actualFrameCount, out uint? actualLoopStart, out uint? actualLoopEnd);
                        byte[] actualHeader = CreateWavHeader((int)totalRead, finalRate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT, actualLoopStart, actualLoopEnd);
                        if (actualHeader.Length == header.Length)
                        {
                            ms.Seek(0, SeekOrigin.Begin);
                            ms.Write(actualHeader, 0, actualHeader.Length);
                        }
                        else
                        {
                            byte[] pcmData = new byte[totalRead];
                            ms.Seek(header.Length, SeekOrigin.Begin);
                            ms.Read(pcmData, 0, (int)totalRead);
                            ms.SetLength(0);
                            ms.Write(actualHeader, 0, actualHeader.Length);
                            ms.Write(pcmData, 0, pcmData.Length);
                        }
                    }

                    // A short read means FMOD could not deliver the PCM length it declared, which
                    // would produce a WAV whose header overstates the data chunk. Report the failure
                    // instead of returning a silently truncated file. MPEG is exempt: its declared length is an
                    // estimate and the header above is rebuilt from the real payload.
                    if (!isMpegStream && totalRead < lenBytes)
                    {
                        System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: incomplete decode ({totalRead} of {lenBytes} PCM bytes) for '{info.Name}'.");
                        return null;
                    }
                    resultBytes = ms.ToArray();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes Error: {ex.Message}");
                return null;
            }
            finally
            {
                // Ensure native resources are released and the pinned memory is freed.
                lock (coreSystemLock)
                {
                    if (sub.hasHandle() && s.hasHandle() && sub.handle != s.handle)
                    {
                        // 'sub' is a borrowed child of 's' (from getSubSound); releasing it would free the parent's
                        // child twice, so only the wrapper handle is cleared. The owning 's' is released just below.
                        sub.clearHandle();
                    }
                    SafeRelease(ref s);
                }
                if (pinnedArray.IsAllocated)
                {
                    pinnedArray.Free();
                }
            }
            return resultBytes;
        }

        #endregion
        #region Managed Audio Decoders
        /// <summary>
        /// Decodes an MPEG sub-sound with the bundled managed decoder and wraps it in a PCM16 WAV.
        /// </summary>
        /// <param name="rawAudioData">The raw MPEG payload read from the container.</param>
        /// <param name="info">The <see cref="AudioInfo"/> describing the sample.</param>
        /// <returns>The complete PCM16 WAV file, or <c>null</c> when the payload cannot be decoded.</returns>
        /// <remarks>
        /// FMOD rejects some MPEG sub-sounds outright - measured on FSB3 banks written by FMOD 4, whose mono
        /// Layer II streams use a 224 kbps/ channel-mode combination the FMOD 2 decoder will not open
        /// (<c>ERR_FORMAT</c> for file and memory opens alike). The payload itself is valid, so it is decoded here
        /// instead, which keeps the extraction working without an external tool.
        ///
        /// The declared sample count is not applied: a payload may hold more frames than it declares, and the
        /// reference decoder output for the same bytes is the whole stream. Loop points still come from the
        /// container, so the WAV carries a correct <c>smpl</c> chunk when the sample loops.
        /// </remarks>
        private static byte[] TryDecodeMpegToWav(byte[] rawAudioData, AudioInfo info)
        {
            if (rawAudioData == null || rawAudioData.Length == 0)
            {
                return null;
            }

            try
            {
                float[] samples;
                int channels;
                int rate;

                using (var stream = new MemoryStream(rawAudioData, writable: false))
                using (var mpeg = new NLayer.MpegFile(stream))
                {
                    rate = mpeg.SampleRate > 0 ? mpeg.SampleRate : info.Frequency;
                    channels = mpeg.Channels > 0 ? mpeg.Channels : info.Channels;

                    // A float per byte of compressed data is a rough upper bound on the decoded length, but reserving
                    // that many up front costs four bytes per payload byte: a 128 MiB payload asked for a single
                    // 2 GiB array, which the runtime refuses (no gcAllowVeryLargeObjects). The capacity is therefore
                    // capped and the list grows on demand, the same way the Opus decoder sizes its buffer.
                    const int MaxPreallocatedMpegSamples = 1 << 20;
                    int initialCapacity = (int)Math.Min((long)rawAudioData.Length * 4, MaxPreallocatedMpegSamples);
                    var collected = new List<float>(initialCapacity);
                    var buffer = new float[16384];
                    while (true)
                    {
                        int read = mpeg.ReadSamples(buffer, 0, buffer.Length);
                        if (read <= 0)
                        {
                            break;
                        }

                        collected.AddRange(new ArraySegment<float>(buffer, 0, read));
                    }

                    samples = collected.ToArray();
                }

                if (samples.Length == 0 || channels < 1 || rate <= 0)
                {
                    System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: managed MPEG decode produced no PCM for '{info.Name}' ({rawAudioData.Length} data bytes).");
                    return null;
                }

                int pcmLength = samples.Length * 2;
                ResolveWavLoopSamples(info, samples.Length / channels, out uint? loopStart, out uint? loopEnd);
                byte[] pcmHeader = CreateWavHeader(pcmLength, rate, channels, 16, false, loopStart, loopEnd);
                byte[] pcmWav = new byte[pcmHeader.Length + pcmLength];
                Buffer.BlockCopy(pcmHeader, 0, pcmWav, 0, pcmHeader.Length);

                int offset = pcmHeader.Length;
                for (int i = 0; i < samples.Length; i++)
                {
                    int value = (int)Math.Round(samples[i] * 32767.0);
                    if (value > short.MaxValue)
                    {
                        value = short.MaxValue;
                    }
                    else if (value < short.MinValue)
                    {
                        value = short.MinValue;
                    }

                    pcmWav[offset++] = (byte)(value & 0xFF);
                    pcmWav[offset++] = (byte)((value >> 8) & 0xFF);
                }

                return pcmWav;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: managed MPEG decode failed for '{info.Name}': {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Decodes a mono/stereo Xbox IMA ADPCM sample with the managed decoder and wraps it in a PCM16 WAV.
        /// </summary>
        /// <param name="rawAudioData">The raw Xbox IMA frames read from the container.</param>
        /// <param name="info">The <see cref="AudioInfo"/> describing the sample.</param>
        /// <returns>The complete PCM16 WAV file, or <c>null</c> when the payload cannot be decoded.</returns>
        private static byte[] DecodeXboxImaToWav(byte[] rawAudioData, AudioInfo info)
        {
            // Match the multichannel path: a declared length that cannot be represented as an int frame count is
            // rejected up front instead of being narrowed by the cast (which would wrap it negative).
            int channels = info.Channels;
            if (channels < 1 || info.LengthPcm > int.MaxValue / (channels * 2L))
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: Xbox IMA ADPCM sample '{info.Name}' declares {info.LengthPcm} PCM frames across {info.Channels} channels, which exceeds the supported output size.");
                return null;
            }

            byte[] pcm = DecodeXboxImaToPcm16(rawAudioData, channels, (int)info.LengthPcm);
            if (pcm == null || pcm.Length == 0)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: managed Xbox IMA decode produced no PCM for '{info.Name}' ({info.Channels} channels, {rawAudioData?.Length ?? 0} data bytes).");
                return null;
            }

            int rate = info.Frequency;
            // The loop points travel with the WAV: fsbankcl turns a smpl chunk back into the container's type-3 loop
            // flag, so dropping it here lost the loop of every rebuilt Xbox IMA sample.
            ResolveWavLoopSamples(info, pcm.Length / (2 * info.Channels), out uint? loopStart, out uint? loopEnd);
            byte[] header = CreateWavHeader(pcm.Length, rate, info.Channels, 16, false, loopStart, loopEnd);
            byte[] wav = new byte[header.Length + pcm.Length];
            Buffer.BlockCopy(header, 0, wav, 0, header.Length);
            Buffer.BlockCopy(pcm, 0, wav, header.Length, pcm.Length);
            return wav;
        }

        /// <summary>
        /// Decodes an IMA ADPCM sample that uses the interleaved-header FSB layout with the managed decoder and
        /// wraps it in a PCM16 WAV.
        /// </summary>
        /// <param name="rawAudioData">The raw IMA ADPCM block data read from the container. Must not be <c>null</c>.</param>
        /// <param name="info">The <see cref="AudioInfo"/> describing the sample; its channel count, rate and
        /// declared PCM length drive the decode.</param>
        /// <returns>The complete PCM16 WAV file, or <c>null</c> when the sample geometry makes a decode impossible.</returns>
        /// <remarks>
        /// FMOD cannot decode these samples (it rejects the synthetic header with ERR_FORMAT), so the decode is
        /// done here. A <c>null</c> result is deliberate and carried out with an explicit reason, so callers
        /// report "unsupported" rather than silently emitting an empty or noise-filled WAV.
        /// </remarks>
        private static byte[] DecodeMultichannelImaToWav(byte[] rawAudioData, AudioInfo info)
        {
            if (info.LengthPcm == 0)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: {info.Channels}-channel IMA ADPCM sample '{info.Name}' declares zero PCM frames; nothing to decode.");
                return null;
            }

            // Keep the frame count inside an int and keep frames * channels * 2 bytes a valid array size.
            if (info.LengthPcm > int.MaxValue / (info.Channels * 2L))
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: {info.Channels}-channel IMA ADPCM sample '{info.Name}' declares {info.LengthPcm} PCM frames, which exceeds the supported output size.");
                return null;
            }

            byte[] pcm = DecodeImaAdpcmToPcm16(rawAudioData, info.Channels, (int)info.LengthPcm, info.NonInterleaved);
            if (pcm == null)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: managed IMA ADPCM decode rejected the geometry of '{info.Name}' ({info.Channels} channels, {rawAudioData?.Length ?? 0} data bytes).");
                return null;
            }
            if (pcm.Length == 0)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: managed IMA ADPCM decode produced no PCM for '{info.Name}' ({info.Channels} channels, {rawAudioData.Length} data bytes do not hold a complete block).");
                return null;
            }

            int rate = info.Frequency;
            ResolveWavLoopSamples(info, pcm.Length / (2 * info.Channels), out uint? loopStart, out uint? loopEnd);
            byte[] header = CreateWavHeader(pcm.Length, rate, info.Channels, 16, false, loopStart, loopEnd);
            byte[] wav = new byte[header.Length + pcm.Length];
            Buffer.BlockCopy(header, 0, wav, 0, header.Length);
            Buffer.BlockCopy(pcm, 0, wav, header.Length, pcm.Length);
            return wav;
        }

        #endregion
        #region IMA ADPCM WAV Header Builder
        /// <summary>
        /// Constructs a temporary RIFF header for IMA ADPCM data, which is required for FMOD to decode it from memory.
        /// </summary>
        /// <param name="rawData">The raw IMA ADPCM byte data. Must not be <c>null</c>.</param>
        /// <param name="channels">The number of audio channels. Must be greater than zero.</param>
        /// <param name="frequency">The sample rate of the audio. Must be greater than zero.</param>
        /// <returns>A new byte array containing the WAV header followed by the raw data.</returns>
        public static byte[] AddImaAdpcmHeader(byte[] rawData, int channels, int frequency)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes(RIFF_SIGNATURE));

                // RIFF size counts everything after this field: the "WAVE" tag, both chunk headers (signature plus
                // the 4-byte size field each one carries) and the payload.
                int riffSize = WAVE_TAG_SIZE
                    + (FMT_SIGNATURE.Length + CHUNK_SIZE_FIELD_SIZE + IMA_ADPCM_CHUNK_SIZE)
                    + (DATA_SIGNATURE.Length + CHUNK_SIZE_FIELD_SIZE + rawData.Length);
                bw.Write(riffSize);
                bw.Write(Encoding.ASCII.GetBytes(WAVE_SIGNATURE));
                bw.Write(Encoding.ASCII.GetBytes(FMT_SIGNATURE));

                // Write the size of the fmt chunk.
                bw.Write(IMA_ADPCM_CHUNK_SIZE);

                // Write the audio format code (IMA ADPCM).
                bw.Write(WAV_FORMAT_IMA_ADPCM);

                bw.Write((ushort)channels);
                bw.Write(frequency);

                // Calculate Block Align and Byte Rate, which are standard for IMA ADPCM format.
                short blockAlign = (short)(IMA_ADPCM_BLOCK_SIZE_MONO * channels);
                int byteRate = (frequency * blockAlign) / IMA_ADPCM_SAMPLES_PER_BLOCK;

                bw.Write(byteRate);
                bw.Write(blockAlign);

                // Write extra format bytes required for IMA ADPCM specification.
                bw.Write(IMA_ADPCM_BITS_PER_SAMPLE);
                bw.Write((ushort)IMA_ADPCM_EXTRA_FMT_BYTES);
                bw.Write(IMA_ADPCM_SAMPLES_PER_BLOCK_HINT);

                bw.Write(Encoding.ASCII.GetBytes(DATA_SIGNATURE));
                bw.Write(rawData.Length);
                bw.Write(rawData);
                return ms.ToArray();
            }
        }

        #endregion
        #region Payload Signature Probe
        /// <summary>
        /// Reports whether a payload is a complete Ogg stream, recognised by its page signature.
        /// </summary>
        /// <param name="data">Payload bytes.</param>
        /// <returns><c>true</c> when the payload starts with "OggS".</returns>
        private static bool IsOggVorbisPayload(byte[] data)
        {
            return data != null
                && data.Length >= 4
                && data[0] == (byte)'O'
                && data[1] == (byte)'g'
                && data[2] == (byte)'g'
                && data[3] == (byte)'S';
        }

        #endregion
        #region WAV Header & smpl Chunk Construction
        /// <summary>
        /// Creates a standard 44-byte WAV header for PCM audio data.
        /// </summary>
        /// <param name="length">The length of the raw PCM data in bytes.</param>
        /// <param name="rate">The sample rate (e.g., 44100).</param>
        /// <param name="channels">The number of channels (1 for mono, 2 for stereo).</param>
        /// <param name="bits">The number of bits per sample (e.g., 16).</param>
        /// <param name="isFloat"><c>true</c> if the data is 32-bit floating point; otherwise, <c>false</c>.</param>
        /// <returns>A byte array containing the complete WAV header.</returns>
        public static byte[] CreateWavHeader(int length, int rate, int channels, int bits, bool isFloat)
        {
            return CreateWavHeader(length, rate, channels, bits, isFloat, null, null);
        }

        /// <summary>
        /// Creates a WAV header for PCM audio data, optionally carrying a single forward loop.
        /// </summary>
        /// <param name="length">The length of the raw PCM data in bytes.</param>
        /// <param name="rate">The sample rate (e.g., 44100).</param>
        /// <param name="channels">The number of channels (1 for mono, 2 for stereo).</param>
        /// <param name="bits">The number of bits per sample (e.g., 16).</param>
        /// <param name="isFloat"><c>true</c> if the data is 32-bit floating point; otherwise, <c>false</c>.</param>
        /// <param name="loopStartSample">The loop start point in PCM samples, or <c>null</c> for no loop.</param>
        /// <param name="loopEndSample">The loop end point in PCM samples, or <c>null</c> for no loop.</param>
        /// <returns>A byte array containing the complete WAV header, including a <c>smpl</c> chunk when a loop is supplied.</returns>
        /// <remarks>
        /// When both loop points are supplied, a 68-byte <c>smpl</c> chunk describing one forward loop is written
        /// between the <c>fmt </c> and <c>data</c> chunks and the RIFF size is adjusted accordingly. fsbankcl reads
        /// that chunk and re-emits the loop as an FSB5 sample-header type-3 flag, which is the only way to preserve
        /// loops across a rebuild because the tool exposes no loop-point option of its own.
        /// </remarks>
        public static byte[] CreateWavHeader(int length, int rate, int channels, int bits, bool isFloat, uint? loopStartSample, uint? loopEndSample)
        {
            bool hasLoop = loopStartSample.HasValue && loopEndSample.HasValue;
            int smplSize = hasLoop ? SMPL_CHUNK_TOTAL_SIZE : 0;

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                // Write RIFF chunk descriptor.
                bw.Write(Encoding.ASCII.GetBytes(RIFF_SIGNATURE));
                bw.Write(36 + smplSize + length);
                bw.Write(Encoding.ASCII.GetBytes(WAVE_SIGNATURE));

                // Write "fmt " sub-chunk.
                bw.Write(Encoding.ASCII.GetBytes(FMT_SIGNATURE));

                // Write sub-chunk size (16 for PCM).
                bw.Write(PCM_CHUNK_SIZE);

                // Write audio format (1 for PCM, 3 for Float).
                bw.Write((ushort)(isFloat ? WAV_FORMAT_FLOAT : WAV_FORMAT_PCM));

                bw.Write((short)channels);
                bw.Write(rate);

                // Calculate and write Byte Rate.
                bw.Write(rate * channels * bits / 8);

                // Calculate and write Block Align.
                bw.Write((short)(channels * bits / 8));

                bw.Write((short)bits);

                // Write the optional "smpl" sub-chunk describing a single forward loop.
                if (hasLoop)
                {
                    WriteSmplChunk(bw, rate, loopStartSample.Value, loopEndSample.Value);
                }

                // Write "data" sub-chunk.
                bw.Write(Encoding.ASCII.GetBytes(DATA_SIGNATURE));
                bw.Write(length);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Writes a <c>smpl</c> chunk describing a single forward loop into a WAV stream.
        /// </summary>
        /// <param name="bw">The writer positioned where the chunk must start. Must not be <c>null</c>.</param>
        /// <param name="rate">The sample rate used to derive the sample period.</param>
        /// <param name="loopStartSample">The loop start point in PCM samples.</param>
        /// <param name="loopEndSample">The loop end point in PCM samples.</param>
        private static void WriteSmplChunk(BinaryWriter bw, int rate, uint loopStartSample, uint loopEndSample)
        {
            int safeRate = rate > 0 ? rate : 1;

            bw.Write(Encoding.ASCII.GetBytes(SMPL_SIGNATURE));
            bw.Write(SMPL_CHUNK_DATA_SIZE);

            bw.Write(0u);                                              // manufacturer
            bw.Write(0u);                                              // product
            bw.Write((uint)(SMPL_NANOSECONDS_PER_SECOND / safeRate));  // sample period in nanoseconds
            bw.Write(SMPL_MIDI_UNITY_NOTE);                            // MIDI unity note
            bw.Write(0u);                                              // MIDI pitch fraction
            bw.Write(0u);                                              // SMPTE format
            bw.Write(0u);                                              // SMPTE offset
            bw.Write(SMPL_LOOP_COUNT);                                 // number of sample loops
            bw.Write(0u);                                              // sampler data

            // Single forward loop: cue point id, type, start, end, fraction, play count.
            bw.Write(0u);
            bw.Write(SMPL_FORWARD_LOOP_TYPE);
            bw.Write(loopStartSample);
            bw.Write(loopEndSample);
            bw.Write(0u);
            bw.Write(0u);
        }

        #endregion
        #region WAV Data Layout Probe
        /// <summary>
        /// Describes the RIFF format and data chunks needed to rebuild a canonical WAV header.
        /// </summary>
        internal struct WavDataLayout
        {
            public int Rate;
            public int Channels;
            public int Bits;
            public bool IsFloat;
            public int BlockAlign;
            public long DataOffset;
            public long DataLength;
            /// <summary>Set when a <c>smpl</c> chunk appears after the <c>data</c> chunk, where <see cref="DataOffset"/> hides it.</summary>
            public bool HasLoopChunkAfterData;
        }

        /// <summary>
        /// Reads the format and data chunks of a RIFF/WAVE file, allowing chunks other than fmt/data.
        /// </summary>
        /// <param name="wavPath">The WAV file to inspect.</param>
        /// <param name="layout">Receives the parsed layout when the file is a usable PCM WAV.</param>
        /// <returns><c>true</c> when both a valid fmt chunk and a non-empty data chunk were found.</returns>
        /// <remarks>
        /// Replacement WAVs are not necessarily the 44-byte layout this application writes: a file with loop
        /// metadata carries an <c>smpl</c> chunk before <c>data</c>, and other tools add LIST/JUNK/fact chunks.
        /// Walking the chunk list keeps the sample count and loop rewrite correct for those files as well.
        /// </remarks>
        internal static bool TryReadWavDataLayout(string wavPath, out WavDataLayout layout)
        {
            layout = default(WavDataLayout);
            if (string.IsNullOrEmpty(wavPath) || !File.Exists(wavPath))
            {
                return false;
            }

            try
            {
                using (FileStream fs = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    long fileLength = fs.Length;
                    if (fileLength < 12)
                    {
                        return false;
                    }

                    byte[] riff = new byte[12];
                    if (fs.Read(riff, 0, riff.Length) < riff.Length
                        || Encoding.ASCII.GetString(riff, 0, 4) != RIFF_SIGNATURE
                        || Encoding.ASCII.GetString(riff, 8, 4) != WAVE_SIGNATURE)
                    {
                        return false;
                    }

                    bool hasFormat = false;
                    bool hasData = false;
                    long position = 12;
                    while (position + 8 <= fileLength)
                    {
                        fs.Seek(position, SeekOrigin.Begin);
                        byte[] chunkHeader = new byte[8];
                        if (fs.Read(chunkHeader, 0, chunkHeader.Length) < chunkHeader.Length)
                        {
                            break;
                        }

                        long chunkSize = BitConverter.ToUInt32(chunkHeader, 4);
                        long chunkData = position + 8;
                        if (chunkSize > fileLength - chunkData)
                        {
                            return false;
                        }

                        string chunkId = Encoding.ASCII.GetString(chunkHeader, 0, 4);
                        if (chunkId == FMT_SIGNATURE)
                        {
                            if (chunkSize < 16)
                            {
                                return false;
                            }

                            byte[] format = new byte[16];
                            fs.Seek(chunkData, SeekOrigin.Begin);
                            if (fs.Read(format, 0, format.Length) < format.Length)
                            {
                                return false;
                            }

                            ushort formatCode = BitConverter.ToUInt16(format, 0);
                            layout.Channels = BitConverter.ToUInt16(format, 2);
                            layout.Rate = BitConverter.ToInt32(format, 4);
                            layout.BlockAlign = BitConverter.ToUInt16(format, 12);
                            layout.Bits = BitConverter.ToUInt16(format, 14);
                            layout.IsFloat = formatCode == WAV_FORMAT_FLOAT;
                            hasFormat = true;
                        }
                        else if (chunkId == DATA_SIGNATURE)
                        {
                            layout.DataOffset = chunkData;
                            layout.DataLength = chunkSize;
                            hasData = true;
                        }
                        else if (chunkId == SMPL_SIGNATURE)
                        {
                            // A loop chunk can follow the data chunk. It is remembered so a caller that rewrites the
                            // header knows there is loop metadata to drop even when the PCM itself sits at offset 44.
                            layout.HasLoopChunkAfterData = hasData;
                        }

                        // The walk keeps going after the data chunk is found: stopping there hid any loop chunk that
                        // follows it, which made such a file look like a plain canonical WAV.
                        if (hasFormat && hasData && chunkData + chunkSize >= fileLength)
                        {
                            break;
                        }

                        position = chunkData + chunkSize + (chunkSize & 1);
                    }

                    if (!hasFormat || !hasData || layout.Channels <= 0 || layout.Rate <= 0 || layout.Bits <= 0)
                    {
                        return false;
                    }

                    if (layout.BlockAlign <= 0)
                    {
                        layout.BlockAlign = Math.Max(1, layout.Channels * layout.Bits / 8);
                    }

                    return layout.DataLength > 0 && layout.DataOffset + layout.DataLength <= fileLength;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        #endregion
        #region WAV Loop Chunk Editing
        /// <summary>
        /// Re-writes a PCM WAV file so that it carries a <c>smpl</c> chunk for one loop.
        /// </summary>
        /// <param name="wavPath">The WAV file to update in place. Must not be <c>null</c>.</param>
        /// <param name="loopStartSample">The loop start point in PCM samples.</param>
        /// <param name="loopEndSample">The loop end point in PCM samples.</param>
        /// <returns><c>true</c> when the loop was written; <c>false</c> when the file is not a usable PCM WAV.</returns>
        /// <remarks>
        /// Replacement audio is decoded by the extraction service, but it can also come from a file the user
        /// already looped. The format and data chunks are located by walking the RIFF chunk list, so an existing
        /// <c>smpl</c> or unrelated metadata does not hide the PCM data. The output is a canonical WAV containing
        /// the new header and only the data payload; other chunks are intentionally dropped because this file is
        /// only an encoder input.
        /// </remarks>
        public static bool ApplyLoopToWavFile(string wavPath, uint loopStartSample, uint loopEndSample)
        {
            if (string.IsNullOrEmpty(wavPath) || !File.Exists(wavPath))
            {
                return false;
            }

            if (!TryReadWavDataLayout(wavPath, out WavDataLayout layout) || layout.DataLength > int.MaxValue)
            {
                return false;
            }

            string tempPath = wavPath + INJECT_TEMP_SUFFIX;
            try
            {
                byte[] newHeader = CreateWavHeader(
                    (int)layout.DataLength,
                    layout.Rate,
                    layout.Channels,
                    layout.Bits,
                    layout.IsFloat,
                    loopStartSample,
                    loopEndSample);

                using (FileStream src = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    dst.Write(newHeader, 0, newHeader.Length);
                    src.Seek(layout.DataOffset, SeekOrigin.Begin);

                    byte[] buffer = new byte[128 * 1024];
                    long remaining = layout.DataLength;
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = src.Read(buffer, 0, toRead);
                        if (read <= 0)
                        {
                            return false;
                        }

                        dst.Write(buffer, 0, read);
                        remaining -= read;
                    }
                }

                // Replace atomically so an interrupted write never leaves a truncated WAV behind.
                ReplaceFileAtomic(tempPath, wavPath);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        /// <summary>
        /// Rewrites a WAV file with a canonical header that carries no loop chunk.
        /// </summary>
        /// <param name="wavPath">The WAV file to rewrite. It is replaced atomically.</param>
        /// <returns><c>true</c> when the file was rewritten or already carried no loop; <c>false</c> on failure.</returns>
        /// <remarks>
        /// A replacement file can come from anywhere, including a WAV this tool extracted from a <i>looping</i>
        /// sub-sound (that header carries a <c>smpl</c> chunk). Copying such a file into the workspace handed the loop
        /// to the encoder, so a sub-sound that must not loop was delivered looping. The PCM payload is copied through
        /// unchanged; only the header is rebuilt.
        /// </remarks>
        public static bool StripLoopsFromWavFile(string wavPath)
        {
            if (string.IsNullOrEmpty(wavPath) || !File.Exists(wavPath))
            {
                return false;
            }

            if (!TryReadWavDataLayout(wavPath, out WavDataLayout layout) || layout.DataLength > int.MaxValue)
            {
                return false;
            }

            // A canonical file that the layout walk saw no loop chunk in is left untouched. The check cannot be based
            // on the data offset alone: a third-party WAV may place a smpl/cue chunk after data, which still puts the
            // PCM at 44. The walk reports whether it saw a loop chunk, which is the fact that matters here.
            if (layout.DataOffset == CANONICAL_WAV_HEADER_SIZE && !layout.HasLoopChunkAfterData)
            {
                return true;
            }

            string tempPath = wavPath + INJECT_TEMP_SUFFIX;
            try
            {
                byte[] newHeader = CreateWavHeader(
                    (int)layout.DataLength,
                    layout.Rate,
                    layout.Channels,
                    layout.Bits,
                    layout.IsFloat,
                    null,
                    null);

                using (FileStream src = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    dst.Write(newHeader, 0, newHeader.Length);
                    src.Seek(layout.DataOffset, SeekOrigin.Begin);

                    byte[] buffer = new byte[128 * 1024];
                    long remaining = layout.DataLength;
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = src.Read(buffer, 0, toRead);
                        if (read <= 0)
                        {
                            return false;
                        }

                        dst.Write(buffer, 0, read);
                        remaining -= read;
                    }
                }

                ReplaceFileAtomic(tempPath, wavPath);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        #endregion
        #endregion
    }
}