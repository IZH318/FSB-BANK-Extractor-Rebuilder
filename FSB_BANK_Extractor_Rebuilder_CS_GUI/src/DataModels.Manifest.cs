/**
 * @file DataModels.Manifest.cs
 * @brief Manifest schema and rebuild service data models.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the DataModels split: the JSON manifest schema (<c>FsbManifest</c>,
 * <c>SubSoundManifestInfo</c>) and the rebuild service models (<c>RebuildStatus</c>,
 * <c>RebuildResult</c>). The code is a verbatim move from the former single-file DataModels.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, Newtonsoft.Json
 *  - Last Update: 2026-11-13
 */

using System.Collections.Generic;
using FMOD; // Core API
using Newtonsoft.Json; // Required for manifest generation.

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    #region 3. Manifest Models for Rebuilding

    /// <summary>
    /// Defines the root structure of the manifest file used for rebuilding an FSB container.
    /// </summary>
    public class FsbManifest
    {
        /// <summary>
        /// Gets or sets the target encoding format the build was asked to produce.
        /// </summary>
        /// <remarks>
        /// This is the requested output format, not the format of the source container: the rebuild writes
        /// <c>RebuildOptions.EncodingFormat</c> (or the fixed target format of the selected build path) here before
        /// saving the manifest, and the property defaults to <c>SOUND_TYPE.VORBIS</c> when it is never assigned.
        /// Changing this value in the file has no effect on the output, because the service drives the build from the
        /// options it was given.
        /// </remarks>
        [JsonProperty("build_format")]
        public SOUND_TYPE BuildFormat { get; set; } = SOUND_TYPE.VORBIS;

        /// <summary>
        /// Gets or sets the list of metadata for each sub-sound.
        /// </summary>
        [JsonProperty("sub_sounds")]
        public List<SubSoundManifestInfo> SubSounds { get; set; }
    }

    /// <summary>
    /// Contains metadata and timeline information for a single sub-sound within a manifest.
    /// </summary>
    public class SubSoundManifestInfo
    {
        /// <summary>
        /// Gets or sets the index of the sub-sound.
        /// </summary>
        [JsonProperty("index")]
        public int Index { get; set; }

        /// <summary>
        /// Gets or sets the name of the sub-sound.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the original file name of the sub-sound.
        /// </summary>
        [JsonProperty("original_file_name")]
        public string OriginalFileName { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the sub-sound loops.
        /// </summary>
        [JsonProperty("looping")]
        public bool Looping { get; set; }

        /// <summary>
        /// Gets or sets the legacy loop start point in milliseconds. Read-only legacy fallback: never written.
        /// </summary>
        /// <remarks>
        /// Populated only while deserializing a manifest written before <see cref="LoopStartSamples"/> existed.
        /// The current code never assigns it, so the <c>loop_start_ms</c> key is omitted from the serialized JSON
        /// (see <see cref="ShouldSerializeLoopStart"/>), and the consumer converts the value to PCM samples at the
        /// replacement's rate whenever the sample fields are absent.
        /// </remarks>
        [JsonProperty("loop_start_ms", NullValueHandling = NullValueHandling.Ignore)]
        public uint? LoopStart { get; set; }

        /// <summary>
        /// Gets or sets the legacy loop end point in milliseconds. Read-only legacy fallback: never written.
        /// </summary>
        /// <remarks>
        /// Populated only while deserializing a manifest written before <see cref="LoopEndSamples"/> existed.
        /// The current code never assigns it, so the <c>loop_end_ms</c> key is omitted from the serialized JSON
        /// (see <see cref="ShouldSerializeLoopEnd"/>), and the consumer converts the value to PCM samples at the
        /// replacement's rate whenever the sample fields are absent.
        /// </remarks>
        [JsonProperty("loop_end_ms", NullValueHandling = NullValueHandling.Ignore)]
        public uint? LoopEnd { get; set; }

        /// <summary>
        /// Suppresses serialization of the legacy <see cref="LoopStart"/> fallback.
        /// </summary>
        /// <returns>Always <c>false</c>: the legacy millisecond value is read-only and is never written back.</returns>
        public bool ShouldSerializeLoopStart()
        {
            return false;
        }

        /// <summary>
        /// Suppresses serialization of the legacy <see cref="LoopEnd"/> fallback.
        /// </summary>
        /// <returns>Always <c>false</c>: the legacy millisecond value is read-only and is never written back.</returns>
        public bool ShouldSerializeLoopEnd()
        {
            return false;
        }

        /// <summary>
        /// Gets or sets the loop start point in PCM samples.
        /// </summary>
        /// <remarks>
        /// The sample-accurate loop points are what this build writes and reads. A manifest written before this
        /// field existed simply deserializes it as 0 (Newtonsoft.Json leaves a missing member at its default), in
        /// which case the read-only legacy <see cref="LoopStart"/> millisecond value above remains the fallback.
        /// </remarks>
        [JsonProperty("loop_start_samples")]
        public uint LoopStartSamples { get; set; }

        /// <summary>
        /// Gets or sets the loop end point in PCM samples.
        /// </summary>
        /// <remarks>
        /// The sample-accurate loop points are what this build writes and reads. A manifest written before this
        /// field existed simply deserializes it as 0 (Newtonsoft.Json leaves a missing member at its default), in
        /// which case the read-only legacy <see cref="LoopEnd"/> millisecond value above remains the fallback.
        /// </remarks>
        [JsonProperty("loop_end_samples")]
        public uint LoopEndSamples { get; set; }
    }

    #endregion

    #region 4. Rebuild Service Models

    /// <summary>
    /// Enumerates the possible outcomes of a rebuild operation.
    /// </summary>
    public enum RebuildStatus
    {
        /// <summary>
        /// Indicates that the rebuild operation completed successfully.
        /// </summary>
        Success,

        /// <summary>
        /// Indicates that the rebuild operation failed due to an error.
        /// </summary>
        Failed,

        /// <summary>
        /// Indicates that the operation was cancelled by the user.
        /// </summary>
        CancelledByUser,

        /// <summary>
        /// Indicates that the rebuilt file is larger than the original and requires user confirmation.
        /// </summary>
        OversizedConfirmationNeeded
    }

    /// <summary>
    /// Represents the final report of a rebuild operation.
    /// </summary>
    public class RebuildResult
    {
        /// <summary>
        /// Gets or sets the status of the operation.
        /// </summary>
        public RebuildStatus Status { get; set; }

        /// <summary>
        /// Gets or sets a descriptive message regarding the result.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets the path to the temporary workspace used during rebuilding.
        /// </summary>
        public string WorkspacePath { get; set; }

        /// <summary>
        /// Gets a value indicating whether the operation was successful.
        /// </summary>
        public bool Success => Status == RebuildStatus.Success;

        /// <summary>
        /// Gets or sets the path to the rebuilt FSB file in the temporary workspace.
        /// This is used to resume an oversized build without rebuilding.
        /// </summary>
        public string TemporaryFsbPath { get; set; }

        /// <summary>
        /// Gets or sets the size of the original FSB chunk in bytes.
        /// </summary>
        public long OriginalFsbSize { get; set; }

        /// <summary>
        /// Gets or sets the size of the newly built FSB chunk in bytes.
        /// </summary>
        public long NewFsbSize { get; set; }
    }

    #endregion

}