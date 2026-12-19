/**
 * @file DataModels.cs
 * @brief Contains the shared specifications, enumerations and rebuild format profile used throughout the application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This file is the shared part of the DataModels split. It holds the application-wide constants, the FSB
 * format specifications, the enumerations and data structures, and the rebuild format profile; the
 * TreeView node classes, manifest schema and helper types live in the other DataModels files.
 *
 * Key Features:
 *  - FMOD Specifications: Defines constants and offsets for FSB5, FSB4, FSB3, FSB2 and FSB1 headers.
 *  - Shared Constants: Defines I/O buffer sizes, unit conversions and progress weights.
 *  - Rebuild Profile: Derives the valid rebuild path and selectable target formats for a source container.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-12
 */

using System;
using System.Collections.Generic;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    #region 1. Shared Specs & Enums

    #region App Constants & Buffer Sizes
    /// <summary>
    /// Contains application-wide constants for buffer sizes, units, and algorithm weights.
    /// </summary>
    public static class AppConstants
    {
        // I/O Buffer Sizes.

        /// <summary>
        /// Defines the buffer size (4KB) used for default FileStream buffering and reading small binary headers.
        /// This size aligns with common filesystem block sizes (4096 bytes), ensuring efficient small-scale I/O operations.
        /// </summary>
        public const int BufferSizeSmall = 4096;

        /// <summary>
        /// Defines the buffer size (16KB) used as the chunk size when decoding FMOD Sound data into memory buffers.
        /// This value offers a balance between minimizing read operations and conserving memory for audio chunk processing.
        /// </summary>
        public const int BufferSizeMedium = 16384;

        /// <summary>
        /// Defines the buffer size (64KB) used for efficient sequential reading of large files (e.g., .bank, .fsb).
        /// This size is a multiple of common disk cluster sizes and helps maximize I/O throughput by reducing the number of system calls.
        /// </summary>
        public const int BufferSizeLarge = 65536;

        /// <summary>
        /// Defines the buffer size (80KB) used specifically in RebuildService for high-throughput bulk data transfers.
        /// This value is an exact multiple of BufferSizeMedium (16KB * 5), which improves cache efficiency.
        /// </summary>
        public const int BufferSizeXLarge = 81920;

        // Unit Conversions.

        /// <summary>
        /// Represents the conversion factor from bytes to megabytes (1048576.0).
        /// </summary>
        public const double BytesToMegabytes = 1048576.0;

        /// <summary>
        /// Represents the conversion factor from bytes to gigabytes (1073741824.0).
        /// </summary>
        public const double BytesToGigabytes = 1073741824.0;

        // Progress Calculation Weights (AssetLoader).

        /// <summary>
        /// Represents the percentage (10.0%) of the progress bar allocated to the initial file discovery phase.
        /// </summary>
        public const double ProgressWeightInit = 10.0;

        /// <summary>
        /// Represents the percentage (85.0%) of the progress bar allocated to the main parallel file analysis phase.
        /// </summary>
        public const double ProgressWeightAnalysis = 85.0;

        // External Tools.

        /// <summary>
        /// Specifies the filename ("fsbankcl.exe") of the external FMOD build tool executable.
        /// </summary>
        public const string FsBankExecutable = "fsbankcl.exe";
    }

    #endregion
    #region FSB Header Layout Specs
    /// <summary>
    /// Contains constant values and offsets related to FMOD Sound Bank (FSB) file structures.
    /// </summary>
    public static class FsbSpecs
    {
        // Signatures for different FSB versions.

        /// <summary>
        /// Represents the signature string for FSB5 format.
        /// </summary>
        public const string SignatureFSB5 = "FSB5";

        /// <summary>
        /// Represents the signature string for FSB4 format.
        /// </summary>
        public const string SignatureFSB4 = "FSB4";

        /// <summary>
        /// Represents the signature string for FSB3 format.
        /// </summary>
        public const string SignatureFSB3 = "FSB3";

        /// <summary>
        /// Defines the length of the FSB signature string (4 bytes).
        /// </summary>
        public const uint SignatureLength = 4;

        // FSB5 Header Offsets.

        /// <summary>
        /// Defines the offset 0x08 in the FSB5 header.
        /// </summary>
        public const int Offset_0x08 = 0x08;

        /// <summary>
        /// Defines the offset 0x0C in the FSB5 header.
        /// </summary>
        public const int Offset_0x0C = 0x0C;

        /// <summary>
        /// Defines the offset 0x10 in the FSB5 header, which holds the size of the name table.
        /// </summary>
        public const int Offset_0x10 = 0x10;

        /// <summary>
        /// Defines the offset 0x14 in the FSB5 header, which holds the size of the sample data section.
        /// </summary>
        public const int Offset_0x14 = 0x14;

        /// <summary>
        /// Defines the standard size of the FSB5 header (0x40 bytes).
        /// </summary>
        public const int HeaderSize_FSB5 = 0x40;

        /// <summary>
        /// Defines the size of the FSB5 version 0 header (0x40 bytes).
        /// </summary>
        public const int HeaderSize_FSB5_V0 = 0x40;

        /// <summary>
        /// Defines the size of the FSB5 version 1 header (0x3C bytes).
        /// </summary>
        public const int HeaderSize_FSB5_V1 = 0x3C;

        /// <summary>
        /// Gets the fixed header size for the specified FSB5 sub-version.
        /// </summary>
        /// <param name="version">The FSB5 sub-version stored at offset 0x04 of the header.</param>
        /// <returns>The header size in bytes for version 0 or 1; the version 0 size for any other value.</returns>
        public static int GetFsb5HeaderSize(uint version)
        {
            return version == 1 ? HeaderSize_FSB5_V1 : HeaderSize_FSB5_V0;
        }

        // FSB5 Sample Header Versioning.

        /// <summary>
        /// Defines the sample header size for FSB5 version 0.
        /// </summary>
        public const int SampleHeaderSize_Ver0 = 64;

        /// <summary>
        /// Defines the sample data offset for FSB5 version 0.
        /// </summary>
        public const int SampleDataOffset_Ver0 = 52;

        /// <summary>
        /// Defines the sample header size for FSB5 version 1.
        /// </summary>
        public const int SampleHeaderSize_Ver1 = 80;

        /// <summary>
        /// Defines the sample data offset for FSB5 version 1.
        /// </summary>
        public const int SampleDataOffset_Ver1 = 68;

        // Legacy FSB4/FSB3 Header Offsets.

        /// <summary>
        /// Defines the standard size of the FSB4 header.
        /// </summary>
        public const int HeaderSize_FSB4 = 48;

        /// <summary>
        /// Defines the offset to the number of samples in FSB4.
        /// </summary>
        public const int Offset_FSB4_NumSamples = 0x04;

        /// <summary>
        /// Defines the offset to the sample header size in FSB4.
        /// </summary>
        public const int Offset_FSB4_SHdrSize = 0x08;

        /// <summary>
        /// Defines the offset to the data size in FSB4.
        /// </summary>
        public const int Offset_FSB4_DataSize = 0x0C;

        /// <summary>
        /// Defines the offset to the mode flags in FSB4.
        /// </summary>
        public const int Offset_FSB4_Mode = 0x14;

        /// <summary>
        /// Defines the size of the initial legacy header data to skip for FSB4.
        /// </summary>
        public const int LegacyHeaderSkip_FSB4 = 24;

        /// <summary>
        /// Defines the standard size of the FSB3 header.
        /// </summary>
        public const int HeaderSize_FSB3 = 24;

        /// <summary>
        /// Size of the FSB2 main header in bytes (signature, sample count, sample-header size, data size).
        /// </summary>
        public const int HeaderSize_FSB2 = 16;

        /// <summary>
        /// Size of the FSB1 main header in bytes (signature, sample count, data size, unused field).
        /// </summary>
        public const int HeaderSize_FSB1 = 16;

        /// <summary>
        /// Fixed size of an FSB1 sample header in bytes. FSB1 has no per-entry size field, so every entry is exactly
        /// this wide and carries a 32-byte name (the later formats store 30 bytes after a 2-byte size field).
        /// </summary>
        public const int Fsb1SampleHeaderSize = 64;

        /// <summary>
        /// Length of the FSB1 sample name field, which is wider than the later formats' 30-byte field.
        /// </summary>
        public const int Fsb1NameFieldLength = 32;

        /// <summary>
        /// Defines the offset to the number of samples in FSB3.
        /// </summary>
        public const int Offset_FSB3_NumSamples = 0x04;

        /// <summary>
        /// Defines the offset to the sample header size in FSB3.
        /// </summary>
        public const int Offset_FSB3_SHdrSize = 0x08;

        /// <summary>
        /// Defines the offset to the data size in FSB3.
        /// </summary>
        public const int Offset_FSB3_DataSize = 0x0C;

        /// <summary>
        /// Defines the offset to the mode flags in FSB3.
        /// </summary>
        public const int Offset_FSB3_Mode = 0x14;

        // Legacy FSB header flags (the uint32 at offset 0x14).

        /// <summary>
        /// Defines the main-header flag (FSOUND_FSB_SOURCE_BASICHEADERS) that switches every sample
        /// after the first to the 8-byte compact header. The first sample always keeps the full header.
        /// </summary>
        public const uint FlagBasicHeaders = 0x00000002;

        // Legacy Sample Header field sizes.

        /// <summary>
        /// Defines the size of the compact (basic) sample header in legacy headers (8 bytes:
        /// a uint32 length in samples followed by a uint32 compressed size).
        /// </summary>
        public const int CompactSampleHeaderSize = 8;

        /// <summary>
        /// Defines the size of the sample size field in legacy headers (2 bytes).
        /// </summary>
        public const int LegacySampleHeader_SizeField = 2;

        // Generic Legacy Constraints.

        /// <summary>
        /// Defines the minimum allowed size for a sample header.
        /// </summary>
        /// <remarks>Declared for reference only: no parsing code reads this constant, so it does not bound any sample header.</remarks>
        public const int MinSampleHeaderSize = 24;

        /// <summary>
        /// Defines the maximum allowed size for a sample header.
        /// </summary>
        /// <remarks>
        /// This is a sanity bound, not the structural limit: the parser also requires the stride to stay inside the
        /// declared sample-header table. It is set high enough for a multichannel GC-ADPCM entry, which stores
        /// 0x2E bytes of coefficients per channel after the 0x50-byte fixed part (8 channels already reach 0x1C0),
        /// because the previous 128-byte value rejected those containers outright.
        /// </remarks>
        public const int MaxSampleHeaderSize = 4096;

        /// <summary>
        /// Defines the length of the name field in legacy headers.
        /// </summary>
        public const int NameFieldLength = 30;

        /// <summary>
        /// Defines the overlap size used during scanning.
        /// </summary>
        public const int ScanOverlapSize = 64;
    }

    #endregion
    #region FSB Mode Flags & Node Types
    /// <summary>
    /// Defines flags for FMOD Sound Bank playback and encoding modes.
    /// </summary>
    [Flags]
    public enum FsbModeFlags : uint
    {
        /// <summary>
        /// Represents no specific mode or flag.
        /// </summary>
        None = 0x00000000,

        /// <summary>
        /// Indicates that the sound loops normally.
        /// </summary>
        LoopNormal = 0x00000002,

        /// <summary>
        /// Indicates that the sound loops bi-directionally (ping-pong).
        /// </summary>
        LoopBidi = 0x00000004,

        /// <summary>
        /// Indicates 8-bit audio data.
        /// </summary>
        Bits8 = 0x00000008,

        /// <summary>
        /// Indicates monaural audio (single channel).
        /// </summary>
        Mono = 0x00000020,

        /// <summary>
        /// Indicates stereo audio (two channels).
        /// </summary>
        Stereo = 0x00000040,

        /// <summary>
        /// Indicates 8-bit PCM stored unsigned (FSOUND_UNSIGNED).
        /// </summary>
        /// <remarks>
        /// This is an FSOUND format bit, not an FSB sample-mode bit: it shares its value with <c>MODE.CREATESTREAM</c>,
        /// so it may only be tested against a raw FSOUND mode word, i.e. gated on <see cref="AudioInfo.ModeIsFsbSample"/>
        /// the same way <see cref="GcAdpcm"/> is.
        /// </remarks>
        Unsigned8 = 0x00000080,

        /// <summary>
        /// Indicates PCM stored signed (FSOUND_SIGNED). It is the default FSOUND sign, so an 8-bit payload carrying
        /// neither sign bit is signed.
        /// </summary>
        /// <remarks>
        /// This is an FSOUND format bit, not an FSB sample-mode bit: it shares its value with <c>MODE.CREATESAMPLE</c>,
        /// so it may only be tested against a raw FSOUND mode word, i.e. gated on <see cref="AudioInfo.ModeIsFsbSample"/>
        /// the same way <see cref="GcAdpcm"/> is.
        /// </remarks>
        Signed8 = 0x00000100,

        /// <summary>
        /// Indicates MPEG (MP3) compression. This is FSOUND_MPEG; verified against real MPEG banks
        /// whose samples carry this bit (e.g., 0x00002220 = MPEG | MONO).
        /// </summary>
        Mpeg = 0x00000200,

        /// <summary>
        /// Indicates IMA ADPCM compression.
        /// </summary>
        ImaAdpcm = 0x00400000,

        /// <summary>
        /// Indicates VAG (PlayStation) compression.
        /// </summary>
        Vag = 0x00800000,

        /// <summary>
        /// Indicates XMA (Xbox) compression.
        /// </summary>
        Xma = 0x01000000,

        /// <summary>
        /// Indicates GameCube ADPCM compression.
        /// </summary>
        /// <remarks>
        /// This flag shares the same value as <see cref="IgnoreTags"/>. The FMOD SDK likely repurposed this bit in the mode flags over time.
        /// </remarks>
        GcAdpcm = 0x02000000,

        /// <summary>
        /// Indicates that the sample interleaves more than two channels (FSOUND_MULTICHANNEL).
        /// For IMA ADPCM this selects the interleaved-header FSB layout instead of Xbox IMA.
        /// </summary>
        Multichannel = 0x04000000,

        /// <summary>
        /// Indicates that IMA ADPCM is true stereo rather than two interleaved mono streams
        /// (FSOUND_IMAADPCMSTEREO).
        /// </summary>
        ImaAdpcmStereo = 0x20000000,

        /// <summary>
        /// Indicates that tags should be ignored.
        /// </summary>
        /// <remarks>
        /// This flag shares the same value as <see cref="GcAdpcm"/>. The context determines its meaning.
        /// </remarks>
        IgnoreTags = 0x02000000
    }

    /// <summary>
    /// Categorizes the types of nodes that can be displayed in the application's hierarchical TreeView.
    /// </summary>
    public enum NodeType
    {
        /// <summary>
        /// Represents a Bank node, typically a root node in the tree.
        /// </summary>
        Bank,

        /// <summary>
        /// Represents an Event node, a playable sound entity within a bank.
        /// </summary>
        Event,

        /// <summary>
        /// Represents a Bus node, used for audio signal routing and mixing.
        /// </summary>
        Bus,

        /// <summary>
        /// Represents a VCA node, used for controlling the volume of multiple busses.
        /// </summary>
        VCA,

        /// <summary>
        /// Represents an FSB file container node, which holds one or more sub-sounds.
        /// </summary>
        FsbFile,

        /// <summary>
        /// Represents a SubSound node, an individual audio asset within an FSB.
        /// </summary>
        SubSound,

        /// <summary>
        /// Represents a raw AudioData node, the leaf node containing detailed audio metadata.
        /// </summary>
        AudioData
    }

    #endregion
    #region Batch & Audio Data Structs
    /// <summary>
    /// Represents a single audio replacement task in a batch rebuild operation.
    /// </summary>
    public struct BatchItem
    {
        /// <summary>
        /// Gets or sets the index of the sub-sound to be replaced.
        /// </summary>
        public int TargetIndex;

        /// <summary>
        /// Gets or sets the full path to the new audio file.
        /// </summary>
        public string NewFilePath;
    }

    /// <summary>
    /// Contains comprehensive metadata about a specific audio sub-sound.
    /// Expanded to include advanced FMOD attributes (Tags, 3D, SyncPoints, etc.).
    /// </summary>
    public struct AudioInfo
    {
        // Basic Info.

        /// <summary>
        /// The name of the audio asset.
        /// </summary>
        public string Name;

        /// <summary>
        /// The total length of the audio in milliseconds.
        /// </summary>
        public uint LengthMs;

        /// <summary>
        /// The total length of the audio in PCM samples.
        /// </summary>
        public uint LengthPcm;

        /// <summary>
        /// The encoding type of the sound.
        /// </summary>
        public SOUND_TYPE Type;

        /// <summary>
        /// The container format of the sound data.
        /// </summary>
        public SOUND_FORMAT Format;

        /// <summary>
        /// The number of audio channels (e.g., 1 for mono, 2 for stereo).
        /// </summary>
        public int Channels;

        /// <summary>
        /// The bit depth of the audio data.
        /// </summary>
        public int Bits;

        /// <summary>
        /// Whether an 8-bit PCM payload is stored unsigned (FSOUND_UNSIGNED). RIFF 8-bit PCM is always unsigned, so
        /// the wrap path has to flip the sign of a payload stored signed. The flag only describes
        /// <see cref="SOUND_FORMAT.PCM8"/> samples.
        /// </summary>
        public bool Pcm8Unsigned;

        /// <summary>
        /// The sample rate of the audio in Hertz (Hz).
        /// </summary>
        public int Frequency;

        /// <summary>
        /// The playback priority of the sound.
        /// </summary>
        public int Priority;

        // Looping.

        /// <summary>
        /// The loop start point in milliseconds.
        /// </summary>
        /// <remarks>
        /// Milliseconds, not samples: both producers (the FMOD API read and the legacy parser's conversion) store the
        /// millisecond form here. The exact sample positions are carried by
        /// <see cref="LoopStartSamples"/>/<see cref="LoopEndSamples"/>.
        /// </remarks>
        public uint LoopStart;

        /// <summary>
        /// The loop end point in milliseconds.
        /// </summary>
        public uint LoopEnd;

        /// <summary>
        /// The loop start point exactly as stored in the legacy sample header, in PCM samples. It is kept
        /// alongside the millisecond value in <see cref="LoopStart"/> so a rebuild can restore precise points.
        /// </summary>
        public uint LoopStartSamples;

        /// <summary>
        /// The loop end point exactly as stored in the legacy sample header, in PCM samples. It is kept
        /// alongside the millisecond value in <see cref="LoopEnd"/> so a rebuild can restore precise points.
        /// </summary>
        public uint LoopEndSamples;

        /// <summary>
        /// The mode flags, including looping and 3D settings.
        /// </summary>
        /// <remarks>
        /// This holds a raw FSB sample-mode word only when <see cref="ModeIsFsbSample"/> is set (the legacy FSB3/4
        /// parser); otherwise it is an <see cref="MODE"/> value reported by FMOD. The two share bit positions -
        /// <c>MODE.IGNORETAGS</c> equals <see cref="FsbModeFlags.GcAdpcm"/> and
        /// <c>MODE.CREATECOMPRESSEDSAMPLE</c> equals <see cref="FsbModeFlags.Mpeg"/> - so a raw-flag test must be
        /// gated on that flag to avoid decoding every FSB5 sample as the wrong codec.
        /// </remarks>
        public MODE Mode;

        /// <summary>
        /// Whether <see cref="Mode"/> carries a raw FSB sample-mode word instead of an FMOD <see cref="MODE"/> value.
        /// </summary>
        public bool ModeIsFsbSample;

        // File Info.

        /// <summary>
        /// The index of this sub-sound within its parent FSB container.
        /// </summary>
        public int Index;

        /// <summary>
        /// The full path to the source file (.bank or .fsb) containing this sound.
        /// </summary>
        public string SourcePath;

        /// <summary>
        /// The container path the user actually loaded, when <see cref="SourcePath"/> points at a decrypted
        /// temporary copy. <c>null</c> or empty for an ordinary source file.
        /// </summary>
        public string OriginalSourcePath;

        /// <summary>
        /// The file offset of the parent FSB container.
        /// </summary>
        public long FileOffset;

        /// <summary>
        /// The offset of the raw audio data within the FSB container.
        /// </summary>
        public uint DataOffset;

        /// <summary>
        /// The length of the raw audio data in bytes.
        /// </summary>
        public uint DataLength;

        /// <summary>
        /// The libcelt bitstream version of an Ogg Vorbis / CELT sample, or 0 when it is not known. FSB3.1/FSB4
        /// store the value; FSB5 stores only codec id 12, so the parser fills this after a bounded 0.6.1/0.11.0
        /// probe. It decides which bundled libcelt build can decode the payload
        /// (<c>0x80000009</c> = libcelt 0.6.1, <c>0x80000010</c> = libcelt 0.11.0).
        /// </summary>
        public uint CeltLibVersion;

        /// <summary>
        /// Whether <see cref="CeltLibVersion"/> came from a reliable source. Legacy FSB3/4 read it from the
        /// container; FSB5 fills it from the bounded probe, which can be inconclusive.
        /// </summary>
        public bool CeltLibVersionConclusive;

        /// <summary>
        /// Whether the container stores the per-channel payloads one after another instead of interleaving them.
        /// FSB sets this for PSX/DSP content so the decoder knows the block layout of multi-channel samples.
        /// </summary>
        public bool NonInterleaved;

        /// <summary>
        /// GC-ADPCM coefficients of the sample, 16 per channel in channel-major order, or <c>null</c> when the
        /// container stores none. Each pair describes one predictor used by the 8-byte DSP frames.
        /// </summary>
        public short[] DspCoefficients;

        /// <summary>
        /// ATRAC9 configuration word of an FSB5 AT9 sample, or 0 when the container stores none. The value is
        /// kept in file (big-endian) order; <see cref="Utilities.TryDecodeAt9ToWav"/> turns it back into the
        /// four bytes the decoder expects.
        /// </summary>
        public uint At9ConfigData;

        /// <summary>
        /// Size in bytes of the FSB5 AT9 extra-data block that carried the configuration.
        /// </summary>
        public int At9ConfigSize;

        /// <summary>
        /// XMA revision of the sample: 1 for XMA1 (FSB3), 2 for XMA2 (FSB4/FSB5), or 0 when unknown.
        /// </summary>
        public int XmaVersion;

        /// <summary>
        /// Codec identifier of the FSB5 container the sample came from, or 0 for legacy containers.
        /// </summary>
        public int Fsb5Codec;

        // Extended FMOD Info (For Detailed View).

        /// <summary>
        /// The minimum distance for 3D sound attenuation.
        /// </summary>
        public float MinDistance3D;

        /// <summary>
        /// The maximum distance for 3D sound attenuation.
        /// </summary>
        public float MaxDistance3D;

        /// <summary>
        /// The inside angle of the 3D sound projection cone.
        /// </summary>
        public float InsideConeAngle;

        /// <summary>
        /// The outside angle of the 3D sound projection cone.
        /// </summary>
        public float OutsideConeAngle;

        /// <summary>
        /// The volume outside the 3D sound projection cone.
        /// </summary>
        public float OutsideVolume;

        /// <summary>
        /// The number of channels in a music module file.
        /// </summary>
        public int MusicChannelCount;

        /// <summary>
        /// The playback speed of a music module file.
        /// </summary>
        public float MusicSpeed;

        /// <summary>
        /// A list of metadata tags associated with the sound.
        /// </summary>
        public List<string> Tags;

        /// <summary>
        /// A list of synchronization points defined for the sound.
        /// </summary>
        public List<string> SyncPoints;
    }

    #endregion
    #region FSB Container Info
    /// <summary>
    /// Contains summary metadata for an entire FSB container.
    /// </summary>
    public struct FsbContainerInfo
    {
        /// <summary>
        /// The number of sub-sounds within the container.
        /// </summary>
        public int NumSubSounds;

        /// <summary>
        /// The total length of the container's primary sound in milliseconds.
        /// </summary>
        public uint LengthMs;

        /// <summary>
        /// The encoding type of the sounds in the container.
        /// </summary>
        public SOUND_TYPE Type;

        /// <summary>
        /// The container format of the sound data.
        /// </summary>
        public SOUND_FORMAT Format;

        /// <summary>
        /// The number of audio channels.
        /// </summary>
        public int Channels;

        /// <summary>
        /// The bit depth of the audio data.
        /// </summary>
        public int Bits;

        /// <summary>
        /// The sample rate of the audio in Hertz (Hz).
        /// </summary>
        public int Frequency;

        /// <summary>
        /// The playback priority of the sound.
        /// </summary>
        public int Priority;

        /// <summary>
        /// The mode flags for the container.
        /// </summary>
        public MODE Mode;

        /// <summary>
        /// A list of metadata tags associated with the container.
        /// </summary>
        public List<string> Tags;

        /// <summary>
        /// A list of synchronization points defined for the container.
        /// </summary>
        public List<string> SyncPoints;
    }

    #endregion
    #region Rebuild Format Profiles
    /// <summary>
    /// Describes which rebuild path a source container uses and which output formats are valid for it.
    /// </summary>
    public enum RebuildFormatKind
    {
        /// <summary>FSB1~4, patched in place so the container version and codec are preserved.</summary>
        Legacy,

        /// <summary>FSB5 CELT, re-encoded with the source libcelt revision and spliced into the original data window.</summary>
        Fsb5Celt,

        /// <summary>FSB5 GC-ADPCM, re-encoded and spliced into the original data window.</summary>
        Fsb5GcAdpcm,

        /// <summary>FSB5 IMA ADPCM, re-encoded and spliced into the original data window.</summary>
        Fsb5Ima,

        /// <summary>FSB5 built by fsbankcl, with a selectable target format.</summary>
        Fsb5Generic,

        /// <summary>Container or codec that the rebuild pipeline cannot handle.</summary>
        Unsupported
    }

    /// <summary>
    /// Holds the rebuild capabilities derived from the source container. The legacy branch marks every FSB1-FSB4
    /// container as rebuildable from the container version alone; it does not check whether the codec has an
    /// encoder. The rebuild service runs that check per sub-sound, so the UI can offer a legacy rebuild that the
    /// service later rejects.
    /// </summary>
    public sealed class RebuildFormatProfile
    {
        /// <summary>
        /// The source FSB version character, or <see cref="Utilities.INVALID_FSB_VERSION_CHAR"/> when unknown.
        /// </summary>
        public char FsbVersion { get; private set; }

        /// <summary>
        /// The rebuild path selected for this source.
        /// </summary>
        public RebuildFormatKind Kind { get; private set; }

        /// <summary>
        /// The FSB5 codec identifier, or zero for legacy containers.
        /// </summary>
        public int Fsb5Codec { get; private set; }

        /// <summary>
        /// Human-readable source codec, for example <c>FSB4 / MPEG</c>.
        /// </summary>
        public string SourceFormatLabel { get; private set; }

        /// <summary>
        /// The single fixed format shown while the selector is disabled.
        /// </summary>
        public string FixedFormatLabel { get; private set; }

        /// <summary>
        /// Whether the target format can actually be selected for this source.
        /// </summary>
        public bool CanSelectFormat { get; private set; }

        /// <summary>
        /// Whether the source can be rebuilt at all.
        /// </summary>
        public bool CanRebuild { get; private set; }

        /// <summary>
        /// Whether the generic FSB5 path requires fsbankcl.exe.
        /// </summary>
        public bool RequiresFsBank { get; private set; }

        /// <summary>
        /// The format selected by default. It is the original format whenever that format is a valid target.
        /// </summary>
        public SOUND_TYPE DefaultFormat { get; private set; }

        /// <summary>
        /// Formats the generic FSB5 path can write. Empty when the selector is fixed.
        /// </summary>
        public IList<SOUND_TYPE> AllowedFormats { get; private set; }

        /// <summary>
        /// Why the source cannot be rebuilt, or an empty string when it can.
        /// </summary>
        public string Reason { get; private set; }

        private RebuildFormatProfile()
        {
            AllowedFormats = new List<SOUND_TYPE>();
            SourceFormatLabel = "Unknown";
            FixedFormatLabel = "Unknown";
            Reason = string.Empty;
        }

        /// <summary>
        /// Builds the capability profile for the first sample of one container.
        /// </summary>
        /// <param name="items">The samples selected for the rebuild. All must belong to the same container.</param>
        /// <returns>A profile that describes the only valid rebuild path for the source.</returns>
        public static RebuildFormatProfile Create(IList<AudioInfo> items)
        {
            if (items == null || items.Count == 0)
            {
                return Unsupported("No audio samples were supplied for the rebuild.", Utilities.INVALID_FSB_VERSION_CHAR, 0);
            }

            AudioInfo first = items[0];
            char version = Utilities.GetFsbVersion(first.SourcePath, first.FileOffset);
            if (version >= '1' && version <= '4')
            {
                string codec = GetLegacyCodecLabel(first);
                return new RebuildFormatProfile
                {
                    FsbVersion = version,
                    Kind = RebuildFormatKind.Legacy,
                    SourceFormatLabel = "FSB" + version + " / " + codec,
                    FixedFormatLabel = codec + " (preserved)",
                    CanSelectFormat = false,
                    CanRebuild = true,
                    RequiresFsBank = false,
                    DefaultFormat = first.Type,
                    Reason = string.Empty
                };
            }

            if (version != '5')
            {
                string versionLabel = version == Utilities.INVALID_FSB_VERSION_CHAR ? "unknown" : version.ToString();
                return Unsupported("Unsupported source FSB version: " + versionLabel + ".", version, 0);
            }

            int fsb5Codec = first.Fsb5Codec > 0
                ? first.Fsb5Codec
                : Utilities.ReadFsb5Codec(first.SourcePath, first.FileOffset);
            if (fsb5Codec < 0)
            {
                return Unsupported("The FSB5 codec identifier could not be read.", version, fsb5Codec);
            }

            string codecLabel = Utilities.GetFsb5CodecLabel(fsb5Codec);
            string sourceLabel = "FSB5 / " + codecLabel;

            if (fsb5Codec == Utilities.Fsb5CodecCelt)
            {
                return new RebuildFormatProfile
                {
                    FsbVersion = version,
                    Kind = RebuildFormatKind.Fsb5Celt,
                    Fsb5Codec = fsb5Codec,
                    SourceFormatLabel = sourceLabel,
                    FixedFormatLabel = "CELT (preserved)",
                    CanSelectFormat = false,
                    CanRebuild = true,
                    RequiresFsBank = false,
                    DefaultFormat = SOUND_TYPE.UNKNOWN,
                    Reason = string.Empty
                };
            }

            if (fsb5Codec == Utilities.Fsb5CodecGcadpcm)
            {
                return new RebuildFormatProfile
                {
                    FsbVersion = version,
                    Kind = RebuildFormatKind.Fsb5GcAdpcm,
                    Fsb5Codec = fsb5Codec,
                    SourceFormatLabel = sourceLabel,
                    FixedFormatLabel = "GC-ADPCM (preserved)",
                    CanSelectFormat = false,
                    CanRebuild = true,
                    RequiresFsBank = false,
                    DefaultFormat = SOUND_TYPE.UNKNOWN,
                    Reason = string.Empty
                };
            }

            if (fsb5Codec == Utilities.Fsb5CodecImaAdpcm)
            {
                return new RebuildFormatProfile
                {
                    FsbVersion = version,
                    Kind = RebuildFormatKind.Fsb5Ima,
                    Fsb5Codec = fsb5Codec,
                    SourceFormatLabel = sourceLabel,
                    FixedFormatLabel = "IMA ADPCM (preserved)",
                    CanSelectFormat = false,
                    CanRebuild = true,
                    RequiresFsBank = false,
                    DefaultFormat = SOUND_TYPE.UNKNOWN,
                    Reason = string.Empty
                };
            }

            if (IsUnsupportedFsb5Codec(fsb5Codec))
            {
                return Unsupported(
                    "FSB5 " + codecLabel + " cannot be rebuilt:\nFMOD cannot enumerate this bank and fsbankcl has no matching encoder/workspace.",
                    version,
                    fsb5Codec);
            }

            if (fsb5Codec == Utilities.Fsb5CodecMpeg)
            {
                return new RebuildFormatProfile
                {
                    FsbVersion = version,
                    Kind = RebuildFormatKind.Fsb5Generic,
                    Fsb5Codec = fsb5Codec,
                    SourceFormatLabel = sourceLabel,
                    FixedFormatLabel = codecLabel + " (source)",
                    CanSelectFormat = true,
                    CanRebuild = true,
                    RequiresFsBank = true,
                    DefaultFormat = SOUND_TYPE.MPEG,
                    AllowedFormats = new List<SOUND_TYPE>
                    {
                        SOUND_TYPE.MPEG,
                        SOUND_TYPE.VORBIS,
                        SOUND_TYPE.FADPCM,
                        SOUND_TYPE.USER,
                        SOUND_TYPE.OPUS
                    },
                    Reason = string.Empty
                };
            }

            return new RebuildFormatProfile
            {
                FsbVersion = version,
                Kind = RebuildFormatKind.Fsb5Generic,
                Fsb5Codec = fsb5Codec,
                SourceFormatLabel = sourceLabel,
                FixedFormatLabel = codecLabel + " (source)",
                CanSelectFormat = true,
                CanRebuild = true,
                RequiresFsBank = true,
                DefaultFormat = GetDefaultTargetFormat(fsb5Codec),
                AllowedFormats = new List<SOUND_TYPE>
                {
                    SOUND_TYPE.VORBIS,
                    SOUND_TYPE.FADPCM,
                    SOUND_TYPE.USER,
                    SOUND_TYPE.OPUS
                },
                Reason = string.Empty
            };
        }

        private static RebuildFormatProfile Unsupported(string reason, char version, int fsb5Codec)
        {
            return new RebuildFormatProfile
            {
                FsbVersion = version,
                Kind = RebuildFormatKind.Unsupported,
                Fsb5Codec = fsb5Codec,
                SourceFormatLabel = fsb5Codec > 0 ? "FSB5 / " + Utilities.GetFsb5CodecLabel(fsb5Codec) : "Unknown",
                FixedFormatLabel = "Unavailable",
                CanSelectFormat = false,
                CanRebuild = false,
                RequiresFsBank = false,
                DefaultFormat = SOUND_TYPE.UNKNOWN,
                Reason = reason
            };
        }

        private static string GetLegacyCodecLabel(AudioInfo info)
        {
            switch (info.Type)
            {
                case SOUND_TYPE.MPEG:
                    return "MPEG";
                case SOUND_TYPE.OGGVORBIS:
                case SOUND_TYPE.VORBIS:
                    return "Vorbis";
                case SOUND_TYPE.FADPCM:
                    return "FADPCM";
                case SOUND_TYPE.RAW:
                    return info.Format == SOUND_FORMAT.PCM8
                        || info.Format == SOUND_FORMAT.PCM16
                        || info.Format == SOUND_FORMAT.PCM24
                        || info.Format == SOUND_FORMAT.PCM32
                        || info.Format == SOUND_FORMAT.PCMFLOAT
                        ? "PCM"
                        : "RAW";
                default:
                    return info.Type.ToString();
            }
        }

        private static bool IsUnsupportedFsb5Codec(int codec)
        {
            // These are the codes the fsbankcl pipeline cannot rebuild: it enumerates the source through FMOD first
            // (RebuildService.Workflow.SetupWorkspaceAsync), and the bundled FMOD build cannot open FSB5 XMA, ATRAC9
            // or VAG. CELT, GC-ADPCM and IMA ADPCM have their own same-codec splice paths and Opus has an in-house
            // decode workspace, so none of those four is rejected here.
            //
            // This is deliberately NOT the same set as AssetLoader.Discovery.IsInHouseFsb5Codec: CELT is absent here
            // because it has its own same-codec splice path (RebuildService.Fsb5Celt), while VAG is present here but
            // absent there because this build has no VAG FSB5 parser.
            return codec == Utilities.Fsb5CodecXma
                || codec == Utilities.Fsb5CodecAt9
                || codec == Utilities.Fsb5CodecVag;
        }

        private static SOUND_TYPE GetDefaultTargetFormat(int codec)
        {
            switch (codec)
            {
                case Utilities.Fsb5CodecVorbis:
                    return SOUND_TYPE.VORBIS;
                case Utilities.Fsb5CodecFadpcm:
                    return SOUND_TYPE.FADPCM;
                case Utilities.Fsb5CodecMpeg:
                    return SOUND_TYPE.MPEG;
                case Utilities.Fsb5CodecOpus:
                    return SOUND_TYPE.OPUS;
                case Utilities.Fsb5CodecPcm8:
                case Utilities.Fsb5CodecPcm16:
                case Utilities.Fsb5CodecPcm24:
                case Utilities.Fsb5CodecPcm32:
                case Utilities.Fsb5CodecPcmFloat:
                    return SOUND_TYPE.USER;
                default:
                    return SOUND_TYPE.VORBIS;
            }
        }
    }

    #endregion
    #region Rebuild Options
    /// <summary>
    /// Defines the configuration settings for the FMOD Sound Bank rebuilding process.
    /// </summary>
    public class RebuildOptions
    {
        /// <summary>
        /// Gets or sets the target encoding format for the rebuilt bank.
        /// </summary>
        public SOUND_TYPE EncodingFormat { get; set; }

        /// <summary>
        /// Gets or sets the compression quality (primarily for Vorbis).
        /// </summary>
        public int Quality { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the Vorbis quality search is skipped and the bank is encoded once
        /// at <see cref="Quality"/>.
        /// </summary>
        /// <remarks>
        /// The search tries several qualities to make the rebuilt bank fit the original chunk exactly. Each trial
        /// encodes every sub-sound, so a bank of twenty thousand samples needs hours per trial and the search turned
        /// a rebuild into days. A caller that only needs the bank rebuilt sets this to trade the best quality for a
        /// single pass; the size check, the loop restoration and the padding all still run.
        /// </remarks>
        public bool SkipQualitySearch { get; set; }

        /// <summary>
        /// Forces the FSB5 CELT libcelt revision; any known value overrides the automatic probe, and zero means auto.
        /// </summary>
        public uint ForcedCeltLibVersion { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="RebuildOptions"/> class.
        /// </summary>
        public RebuildOptions()
        {
            // Default constructor.
        }
    }

    #endregion
    #endregion

}