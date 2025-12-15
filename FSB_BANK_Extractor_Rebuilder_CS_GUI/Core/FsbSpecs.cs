namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Defines constants for parsing FSB file structures based on reverse-engineered specifications.
    /// These values correspond to the binary offsets and header sizes defined in legacy C headers (fsb.h).
    /// </summary>
    public static class FsbSpecs
    {
        // Header Signatures.
        public const string SignatureFSB5 = "FSB5";
        public const string SignatureFSB4 = "FSB4";
        public const string SignatureFSB3 = "FSB3";

        // FSB5 Header Offsets (in Bytes).
        // Derived from FSOUND_FSB_HEADER_FSB5 structure.
        public const int Offset_Version = 0x04;
        public const int Offset_0x08 = 0x08; // Context dependent: NumSamples or FileSize.
        public const int Offset_0x0C = 0x0C; // SampleHeadersSize.
        public const int Offset_0x10 = 0x10; // Context dependent: NameTableSize or DataSize.
        public const int HeaderSize_FSB5 = 0x40; // 64 bytes.

        // FSB5 Sample Header (Version 0).
        public const int SampleHeaderSize_Ver0 = 64;
        public const int SampleDataOffset_Ver0 = 52;

        // FSB5 Sample Header (Version 1).
        public const int SampleHeaderSize_Ver1 = 80;
        public const int SampleDataOffset_Ver1 = 68;

        // Legacy FSB4 Header Constants.
        // Based on FSOUND_FSB_HEADER_FSB4 (48 bytes + 16 bytes hash/zero padding).
        public const int HeaderSize_FSB4 = 48;
        public const int Offset_FSB4_NumSamples = 0x04;
        public const int Offset_FSB4_SHdrSize = 0x08;
        public const int Offset_FSB4_DataSize = 0x0C;
        public const int Offset_FSB4_Version = 0x10;
        public const int Offset_FSB4_Mode = 0x14;

        // Legacy FSB3 Header Constants.
        // Based on FSOUND_FSB_HEADER_FSB3 (24 bytes).
        public const int HeaderSize_FSB3 = 24;
        public const int Offset_FSB3_NumSamples = 0x04;
        public const int Offset_FSB3_SHdrSize = 0x08;
        public const int Offset_FSB3_DataSize = 0x0C;
        public const int Offset_FSB3_Version = 0x10;
        public const int Offset_FSB3_Mode = 0x14;

        // Legacy Sample Header Constraints.
        public const int MinSampleHeaderSize = 24;
        public const int MaxSampleHeaderSize = 128;
        public const int NameFieldLength = 30; // FSOUND_FSB_NAMELEN.

        // Legacy Alignment.
        public const int LegacyAlignment = 32;
    }

    /// <summary>
    /// Represents legacy FSB (3/4) mode flags as a bitmask.
    /// These flags map directly to the FSOUND_* defines in the original FMOD C API.
    /// </summary>
    [System.Flags]
    public enum FsbModeFlags : uint
    {
        None = 0x00000000,

        // Basic Flags.
        LoopNormal = 0x00000002, // FSOUND_LOOP_NORMAL
        Bits8 = 0x00000008,      // FSOUND_8BITS
        Mono = 0x00000020,       // FSOUND_MONO
        Stereo = 0x00000040,     // FSOUND_STEREO

        // Format Specific Flags (Legacy).
        Mpeg = 0x00020000,       // FSOUND_MPEGACCURATE
        MpegPadded = 0x00200000, // FSOUND_MPEGHALFRATE (Often reused for padding logic)
        ImaAdpcm = 0x00400000,   // FSOUND_IMAADPCM
        Vag = 0x00800000,        // FSOUND_VAG (PS2)
        Xma = 0x01000000,        // FSOUND_XMA (Xbox)
        GcAdpcm = 0x02000000,    // FSOUND_GCADPCM (GameCube)

        // Additional Flags used in analysis.
        IgnoreTags = 0x02000000  // FSOUND_IGNORETAGS (Can collide with GCADPCM in legacy check).
    }
}
