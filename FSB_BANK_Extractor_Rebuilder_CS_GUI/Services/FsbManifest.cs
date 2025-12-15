using System.Collections.Generic;
using FMOD;
using Newtonsoft.Json;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Represents the manifest file structure for FSB rebuilding.
    /// </summary>
    internal class FsbManifest
    {
        [JsonProperty("build_format")]
        public SOUND_TYPE BuildFormat { get; set; } = SOUND_TYPE.VORBIS;

        [JsonProperty("sub_sounds")]
        public List<SubSoundManifestInfo> SubSounds { get; set; }
    }

    /// <summary>
    /// Represents the metadata for a single sub-sound in the rebuilding manifest.
    /// </summary>
    internal class SubSoundManifestInfo
    {
        [JsonProperty("index")]
        public int Index { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("original_file_name")]
        public string OriginalFileName { get; set; }

        [JsonProperty("looping")]
        public bool Looping { get; set; }

        [JsonProperty("loop_start_ms")]
        public uint LoopStart { get; set; }

        [JsonProperty("loop_end_ms")]
        public uint LoopEnd { get; set; }
    }
}
