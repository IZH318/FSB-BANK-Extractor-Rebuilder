using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Represents a snapshot of audio properties to avoid repeated FMOD API calls.
    /// </summary>
    public struct AudioInfo
    {
        public string Name;
        public uint LengthMs;
        public uint LengthPcm;
        public SOUND_TYPE Type;
        public SOUND_FORMAT Format;
        public int Channels;
        public int Bits;
        public int Frequency;
        public uint LoopStart;
        public uint LoopEnd;
        public MODE Mode;
        public int Index;
        public string SourcePath;
        public long FileOffset; // Offset of the containing FSB chunk within the source file.
        public uint DataOffset; // Offset of the raw audio data within the FSB chunk.
        public uint DataLength; // Length in bytes of the raw audio data stream.
    }
}
