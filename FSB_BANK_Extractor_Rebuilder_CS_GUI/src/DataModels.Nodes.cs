/**
 * @file DataModels.Nodes.cs
 * @brief TreeView node (tag) data models.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the DataModels split: the <c>NodeData</c> base class and the concrete node
 * types (Bank, Event, Bus, FSB container and audio data) attached to the application's TreeView.
 * The code is a verbatim move from the former single-file DataModels.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-12-03
 */

using System.Collections.Generic;
using System.IO;
using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    #region 2. Node Data Models

    #region Node Base Class
    /// <summary>
    /// Serves as the base class for all data objects attached to TreeView nodes.
    /// </summary>
    public abstract class NodeData
    {
        /// <summary>
        /// Gets the category of the node.
        /// </summary>
        public abstract NodeType Type { get; }

        /// <summary>
        /// Gets or sets the associated native FMOD object (e.g., Bank, EventDescription).
        /// </summary>
        public object FmodObject { get; set; }

        /// <summary>
        /// Gets or sets additional contextual information, such as file paths.
        /// </summary>
        public string ExtraInfo { get; set; }

        /// <summary>
        /// Gets or sets the byte offset of the FSB chunk within a parent bank file.
        /// </summary>
        public long FsbChunkOffset { get; set; }

        /// <summary>
        /// Retrieves a formatted list of properties and their values for the details panel.
        /// </summary>
        /// <returns>
        /// A list of key-value pairs representing object metadata, where the key is a category
        /// header and the value is the formatted property string.
        /// </returns>
        public abstract List<KeyValuePair<string, string>> GetDetails();
    }

    #endregion
    #region Audio Data Node
    /// <summary>
    /// Represents a leaf node containing specific audio data and its technical properties.
    /// </summary>
    public class AudioDataNode : NodeData
    {
        /// <summary>
        /// Defines constants for strings used in the details view UI.
        /// This centralizes UI text for easier maintenance and potential localization.
        /// </summary>
        private static class DetailViewStrings
        {
            // Category Headers.
            public const string CatBasicInfo = "Basic Information";
            public const string CatFormat = "Format";
            public const string Cat3D = "3D Settings";
            public const string CatLooping = "Looping";
            public const string CatMusic = "Music Info";
            public const string CatTags = "Metadata Tags";
            public const string CatSync = "Sync Points";
            public const string CatData = "Data Layout";

            // Encoding Formats.
            public const string EncodingVorbis = "Vorbis";
            public const string EncodingFadpcm = "FADPCM";
            public const string EncodingAtrac9 = "ATRAC9";
            public const string EncodingXma = "XMA";
            public const string EncodingMpeg = "MPEG (MP3)";
            public const string EncodingImaAdpcm = "IMA ADPCM";
            public const string EncodingGcAdpcm = "GameCube ADPCM";
            public const string EncodingVag = "VAG (PlayStation)";
            public const string EncodingPcm16 = "PCM 16-bit";
            public const string EncodingPcm8 = "PCM 8-bit";
            public const string EncodingPcmFloat32 = "PCM Float 32-bit";

            // Container Types.
            public const string ContainerFsbCompressed = "FSB (Compressed)";

            // Default/Fallback Values.
            public const string ValueNone = "None";
        }

        /// <summary>
        /// Gets the category as AudioData.
        /// </summary>
        public override NodeType Type => NodeType.AudioData;

        /// <summary>
        /// Gets the underlying audio metadata structure.
        /// </summary>
        public AudioInfo CachedAudio { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioDataNode"/> class.
        /// </summary>
        /// <param name="audioInfo">The metadata associated with the audio stream.</param>
        /// <param name="fsbOffset">The offset of the parent FSB container within its source file.</param>
        /// <param name="sourcePath">The path to the source file containing this audio.</param>
        public AudioDataNode(AudioInfo audioInfo, long fsbOffset, string sourcePath)
        {
            CachedAudio = audioInfo;
            FsbChunkOffset = fsbOffset;
            ExtraInfo = sourcePath;
        }

        /// <summary>
        /// Generates a detailed list of technical specifications for the audio.
        /// </summary>
        /// <remarks>
        /// This method now includes extended FMOD properties such as 3D settings, metadata tags, and sync points.
        /// </remarks>
        /// <returns>
        /// A list of key-value pairs representing audio metadata, where the key is a category
        /// header and the value is the formatted property string.
        /// </returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            var info = CachedAudio;

            // Add basic information.
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatBasicInfo, $"Name: {info.Name}"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatBasicInfo, $"Source File: {Path.GetFileName(Utilities.GetDisplaySourcePath(info))}"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatBasicInfo, $"Index: {info.Index}"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatBasicInfo, $"Length: {info.LengthMs} ms ({info.LengthPcm} samples)"));

            // Determine the display string for the audio encoding and container format.
            // This logic block translates low-level FMOD enums into human-readable strings.
            string encodingDisplay = info.Type.ToString();
            string containerDisplay = info.Format.ToString();
            uint modeFlags = (uint)info.Mode;

            if (info.Type == SOUND_TYPE.VORBIS)
            {
                encodingDisplay = DetailViewStrings.EncodingVorbis;
            }
            else if (info.Type == SOUND_TYPE.FADPCM)
            {
                encodingDisplay = DetailViewStrings.EncodingFadpcm;
            }
            else if (info.Type == SOUND_TYPE.AT9)
            {
                encodingDisplay = DetailViewStrings.EncodingAtrac9;
            }
            else if (info.Type == SOUND_TYPE.XMA)
            {
                encodingDisplay = DetailViewStrings.EncodingXma;
            }
            else if (info.Type == SOUND_TYPE.MPEG)
            {
                encodingDisplay = DetailViewStrings.EncodingMpeg;
            }
            else
            {
                // Handle legacy and compressed formats by inspecting mode flags.
                // These FSB sample-mode flags are only meaningful when AudioInfo.Mode really is a raw FSB sample mode
                // (it is set by the legacy parser and by the FSB5 branches that synthesize a codec flag). For a sound
                // FMOD reported, Mode is an FMOD MODE value whose bits collide with these flags
                // (MODE.IGNORETAGS == 0x02000000 == FsbModeFlags.GcAdpcm).
                bool isLegacyFsbContainer = info.ModeIsFsbSample;

                if (isLegacyFsbContainer && (modeFlags & (uint)FsbModeFlags.ImaAdpcm) != 0)
                {
                    encodingDisplay = DetailViewStrings.EncodingImaAdpcm;
                    containerDisplay = DetailViewStrings.ContainerFsbCompressed;
                }
                else if (isLegacyFsbContainer && (modeFlags & (uint)FsbModeFlags.GcAdpcm) != 0 && info.Type == SOUND_TYPE.RAW)
                {
                    encodingDisplay = DetailViewStrings.EncodingGcAdpcm;
                    containerDisplay = DetailViewStrings.ContainerFsbCompressed;
                }
                else if (isLegacyFsbContainer && (modeFlags & (uint)FsbModeFlags.Xma) != 0)
                {
                    encodingDisplay = DetailViewStrings.EncodingXma;
                    containerDisplay = DetailViewStrings.ContainerFsbCompressed;
                }
                else if (isLegacyFsbContainer && (modeFlags & (uint)FsbModeFlags.Vag) != 0)
                {
                    encodingDisplay = DetailViewStrings.EncodingVag;
                    containerDisplay = DetailViewStrings.ContainerFsbCompressed;
                }
                else if (info.Format == SOUND_FORMAT.PCM16)
                {
                    encodingDisplay = DetailViewStrings.EncodingPcm16;
                }
                else if (info.Format == SOUND_FORMAT.PCM8)
                {
                    encodingDisplay = DetailViewStrings.EncodingPcm8;
                }
                else if (info.Format == SOUND_FORMAT.PCMFLOAT)
                {
                    encodingDisplay = DetailViewStrings.EncodingPcmFloat32;
                }
            }

            // Add format and technical properties.
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatFormat, $"Encoding: {encodingDisplay}"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatFormat, $"Container: {containerDisplay}"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatFormat, $"Channels: {info.Channels}"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatFormat, $"Frequency: {info.Frequency} Hz"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatFormat, $"Bits: {info.Bits}-bit"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatFormat, $"Priority: {info.Priority}"));

            // Add 3D sound settings if applicable.
            if ((info.Mode & MODE._3D) != 0)
            {
                details.Add(new KeyValuePair<string, string>(DetailViewStrings.Cat3D, $"Min/Max Distance: {info.MinDistance3D:F2} / {info.MaxDistance3D:F2}"));

                // Check if custom cone settings are applied (360 is the default full circle).
                if (info.InsideConeAngle < 360 || info.OutsideConeAngle < 360)
                {
                    details.Add(new KeyValuePair<string, string>(DetailViewStrings.Cat3D, $"Cone (In/Out/Vol): {info.InsideConeAngle}/{info.OutsideConeAngle}/{info.OutsideVolume}"));
                }
            }

            // Add looping information.
            // The loop points are the authoritative source now: for FSB5 they come from the sample-header
            // LOOP flag (FMOD's own mode never carries LOOP_NORMAL for an FSB5 sub-sound) and for legacy
            // FSB1-FSB4 they are parsed straight from the sample header. Detection uses only the millisecond
            // fields LoopStart/LoopEnd, which truncate the sample positions, so a loop whose start and end both
            // truncate to zero is reported as disabled.
            bool hasLoop = info.LoopStart != 0 || info.LoopEnd != 0;
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatLooping, $"Enabled: {hasLoop}"));

            if (hasLoop)
            {
                details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatLooping, $"Range (ms): {info.LoopStart} - {info.LoopEnd}"));
            }
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatLooping, $"Mode Flags: {info.Mode}"));

            // Add music module information.
            if (info.MusicChannelCount > 0)
            {
                details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatMusic, $"Channels: {info.MusicChannelCount}"));
                details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatMusic, $"Speed: {info.MusicSpeed}"));
            }

            // Add metadata tags.
            if (info.Tags != null && info.Tags.Count > 0)
            {
                foreach (var tag in info.Tags)
                {
                    details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatTags, tag));
                }
            }
            else
            {
                details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatTags, DetailViewStrings.ValueNone));
            }

            // Add sync points.
            if (info.SyncPoints != null && info.SyncPoints.Count > 0)
            {
                foreach (var point in info.SyncPoints)
                {
                    details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatSync, point));
                }
            }
            else
            {
                details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatSync, DetailViewStrings.ValueNone));
            }

            // Add raw data layout information.
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatData, $"Offset: 0x{info.DataOffset:X}"));
            details.Add(new KeyValuePair<string, string>(DetailViewStrings.CatData, $"Size: {info.DataLength} bytes"));

            return details;
        }
    }

    #endregion
    #region Bank Node
    /// <summary>
    /// Represents an FMOD Studio Bank file.
    /// </summary>
    public class BankNode : NodeData
    {
        /// <summary>
        /// Defines constants for strings used in the details view UI.
        /// </summary>
        private static class DetailViewStrings
        {
            public const string StatusInvalidObject = "Status: Not loaded or invalid FMOD object";
        }

        /// <summary>
        /// Gets the category as Bank.
        /// </summary>
        public override NodeType Type => NodeType.Bank;

        /// <summary>
        /// Gets the native FMOD Studio Bank object, or an invalid handle when the bank was never loaded into Studio.
        /// </summary>
        /// <remarks>
        /// <see cref="NodeData.FmodObject"/> is <c>null</c> for a bank whose Studio load failed (an FSB-only
        /// container, an encrypted one, or a session where Studio is unavailable). Unboxing that null into this
        /// struct throws <see cref="NullReferenceException"/> before any caller can reach <c>isValid()</c>, which is
        /// how every call site guards its use. Returning the default handle instead makes those guards work: an
        /// unset handle reports <c>isValid() == false</c>, so the caller takes its "not available" path.
        /// </remarks>
        public Bank BankObject => FmodObject is Bank bank ? bank : default(Bank);

        /// <summary>
        /// Initializes a new instance of the <see cref="BankNode"/> class.
        /// </summary>
        /// <param name="path">The full path to the .bank file.</param>
        public BankNode(string path)
        {
            ExtraInfo = path;
        }

        /// <summary>
        /// Retrieves the bank's file path, FMOD path, GUID, and loading status.
        /// </summary>
        /// <returns>
        /// A list of key-value pairs representing bank metadata, where the key is a category
        /// header and the value is the formatted property string.
        /// </returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();

            // Add basic file information.
            details.Add(new KeyValuePair<string, string>("Bank Information", $"File Path: {ExtraInfo}"));

            if (FmodObject is Bank bank && bank.isValid())
            {
                // Retrieve FMOD object identification.
                bank.getID(out GUID id);
                bank.getPath(out string fmodPath);
                details.Add(new KeyValuePair<string, string>("Bank Information", $"FMOD Path: {fmodPath}"));
                details.Add(new KeyValuePair<string, string>("Bank Information", $"GUID: {Utilities.GuidToString(id)}"));

                // Retrieve loading states.
                bank.getLoadingState(out LOADING_STATE loadingState);
                bank.getSampleLoadingState(out LOADING_STATE sampleLoadingState);
                details.Add(new KeyValuePair<string, string>("State", $"Bank Loading: {loadingState}"));
                details.Add(new KeyValuePair<string, string>("State", $"Sample Loading: {sampleLoadingState}"));

                // Retrieve content counts.
                bank.getEventCount(out int eventCount);
                bank.getBusCount(out int busCount);
                bank.getVCACount(out int vcaCount);
                bank.getStringCount(out int stringCount);
                details.Add(new KeyValuePair<string, string>("Contents", $"Event Count: {eventCount}"));
                details.Add(new KeyValuePair<string, string>("Contents", $"Bus Count: {busCount}"));
                details.Add(new KeyValuePair<string, string>("Contents", $"VCA Count: {vcaCount}"));
                details.Add(new KeyValuePair<string, string>("Contents", $"String Count: {stringCount}"));
            }
            else
            {
                details.Add(new KeyValuePair<string, string>("Bank Information", DetailViewStrings.StatusInvalidObject));
            }
            return details;
        }
    }

    #endregion
    #region Event Node
    /// <summary>
    /// Represents an FMOD Studio Event.
    /// </summary>
    public class EventNode : NodeData
    {
        /// <summary>
        /// Gets the category as Event.
        /// </summary>
        public override NodeType Type => NodeType.Event;

        /// <summary>
        /// Gets the native FMOD Studio EventDescription object, or an invalid handle when none is attached.
        /// </summary>
        /// <remarks>
        /// Same contract as <see cref="BankNode.BankObject"/>: a null <see cref="NodeData.FmodObject"/> yields the
        /// default handle so a caller's <c>isValid()</c> guard can report "not available" instead of the unbox
        /// throwing.
        /// </remarks>
        public EventDescription EventObject => FmodObject is EventDescription evt ? evt : default(EventDescription);

        /// <summary>
        /// Initializes a new instance of the <see cref="EventNode"/> class.
        /// </summary>
        /// <param name="evt">The native FMOD event description. Must be a valid handle.</param>
        public EventNode(EventDescription evt)
        {
            FmodObject = evt;
        }

        /// <summary>
        /// Retrieves the event's full path and GUID.
        /// </summary>
        /// <returns>
        /// A list of key-value pairs representing event metadata, where the key is a category
        /// header and the value is the formatted property string.
        /// </returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            if (FmodObject is EventDescription evt && evt.isValid())
            {
                evt.getID(out GUID id);
                evt.getPath(out string path);
                details.Add(new KeyValuePair<string, string>("Event", $"Path: {path}"));
                details.Add(new KeyValuePair<string, string>("Event", $"GUID: {Utilities.GuidToString(id)}"));
            }
            return details;
        }
    }

    #endregion
    #region Bus Node
    /// <summary>
    /// Represents an FMOD Studio Bus.
    /// </summary>
    public class BusNode : NodeData
    {
        /// <summary>
        /// Gets the category as Bus.
        /// </summary>
        public override NodeType Type => NodeType.Bus;

        /// <summary>
        /// Gets the native FMOD Studio Bus object, or an invalid handle when none is attached.
        /// </summary>
        /// <remarks>
        /// Same contract as <see cref="BankNode.BankObject"/>: a null <see cref="NodeData.FmodObject"/> yields the
        /// default handle so a caller's <c>isValid()</c> guard can report "not available" instead of the unbox
        /// throwing.
        /// </remarks>
        public Bus BusObject => FmodObject is Bus bus ? bus : default(Bus);

        /// <summary>
        /// Initializes a new instance of the <see cref="BusNode"/> class.
        /// </summary>
        /// <param name="bus">The native FMOD bus object. Must be a valid handle.</param>
        public BusNode(Bus bus)
        {
            FmodObject = bus;
        }

        /// <summary>
        /// Retrieves the bus's path and GUID.
        /// </summary>
        /// <returns>
        /// A list of key-value pairs representing bus metadata, where the key is a category
        /// header and the value is the formatted property string.
        /// </returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            if (FmodObject is Bus bus && bus.isValid())
            {
                bus.getID(out GUID id);
                bus.getPath(out string path);
                details.Add(new KeyValuePair<string, string>("Bus", $"Path: {path}"));
                details.Add(new KeyValuePair<string, string>("Bus", $"GUID: {Utilities.GuidToString(id)}"));
            }
            return details;
        }
    }

    #endregion
    #region FSB File Node
    /// <summary>
    /// Represents a standalone or embedded FMOD Sound Bank (FSB) container.
    /// </summary>
    public class FsbFileNode : NodeData
    {
        /// <summary>
        /// Defines constants for strings used in the details view UI.
        /// </summary>
        private static class DetailViewStrings
        {
            public const string ValueNone = "None";
        }

        /// <summary>
        /// Gets the category of the node.
        /// </summary>
        public override NodeType Type => NodeType.FsbFile;

        /// <summary>
        /// Gets or sets the summary metadata for the FSB container.
        /// </summary>
        public FsbContainerInfo? ContainerInfo { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="FsbFileNode"/> class.
        /// </summary>
        /// <param name="sourcePath">The path to the file containing this FSB.</param>
        /// <param name="fsbOffset">The byte offset of this FSB within the source file.</param>
        public FsbFileNode(string sourcePath, long fsbOffset)
        {
            ExtraInfo = sourcePath;
            FsbChunkOffset = fsbOffset;
        }

        /// <summary>
        /// Retrieves detailed information about the FSB container.
        /// </summary>
        /// <returns>
        /// A list of key-value pairs representing FSB metadata, where the key is a category
        /// header and the value is the formatted property string.
        /// </returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("FSB Container", $"Source File: {Path.GetFileName(ExtraInfo)}"),
                new KeyValuePair<string, string>("FSB Container", $"File Offset: 0x{FsbChunkOffset:X}")
            };

            // If detailed container info is available, display it.
            if (ContainerInfo.HasValue)
            {
                var info = ContainerInfo.Value;

                // Add basic information.
                details.Add(new KeyValuePair<string, string>("Basic Information", $"Length: {info.LengthMs} ms"));
                details.Add(new KeyValuePair<string, string>("Basic Information", $"Sound Type: {info.Type}"));
                details.Add(new KeyValuePair<string, string>("Basic Information", $"Sound Format: {info.Format}"));
                details.Add(new KeyValuePair<string, string>("Basic Information", $"Channels: {info.Channels}"));
                details.Add(new KeyValuePair<string, string>("Basic Information", $"Bits Per Sample: {info.Bits}"));

                // Add FSB file structure info.
                details.Add(new KeyValuePair<string, string>("FSB Structure", $"Sub Sound Count: {info.NumSubSounds}"));

                // Add default settings.
                details.Add(new KeyValuePair<string, string>("Default Settings", $"Frequency: {info.Frequency}"));
                details.Add(new KeyValuePair<string, string>("Default Settings", $"Priority: {info.Priority}"));
                details.Add(new KeyValuePair<string, string>("Default Settings", $"Mode: {info.Mode}"));

                // Add metadata tags.
                if (info.Tags != null && info.Tags.Count > 0)
                {
                    foreach (var tag in info.Tags)
                    {
                        details.Add(new KeyValuePair<string, string>("Metadata Tags", tag));
                    }
                }
                else
                {
                    details.Add(new KeyValuePair<string, string>("Metadata Tags", DetailViewStrings.ValueNone));
                }

                // Add sync points.
                if (info.SyncPoints != null && info.SyncPoints.Count > 0)
                {
                    foreach (var point in info.SyncPoints)
                    {
                        details.Add(new KeyValuePair<string, string>("Sync Points", point));
                    }
                }
                else
                {
                    details.Add(new KeyValuePair<string, string>("Sync Points", DetailViewStrings.ValueNone));
                }
            }
            return details;
        }
    }

    #endregion
    #region Audio Node Lookup Info
    /// <summary>
    /// Immutable snapshot of tree hierarchy and audio metadata created on the UI thread
    /// before passing to background extraction worker threads.
    /// </summary>
    public sealed class AudioNodeInfo
    {
        public AudioDataNode AudioNode { get; }
        public AudioInfo Audio => AudioNode.CachedAudio;
        public bool IsStandaloneFsb { get; }
        public string BankNodeText { get; }
        public string FsbNodeText { get; }

        public AudioNodeInfo(AudioDataNode audioNode, bool isStandaloneFsb, string bankNodeText, string fsbNodeText)
        {
            AudioNode = audioNode ?? throw new System.ArgumentNullException(nameof(audioNode));
            IsStandaloneFsb = isStandaloneFsb;
            BankNodeText = bankNodeText ?? string.Empty;
            FsbNodeText = fsbNodeText ?? string.Empty;
        }

        public static AudioNodeInfo FromTreeNode(System.Windows.Forms.TreeNode node)
        {
            if (node == null) return null;
            if (!(node.Tag is AudioDataNode audioNode)) return null;

            bool isStandalone = node.Parent?.Parent == null;
            string bankText = node.Parent?.Parent?.Text;
            string fsbText = node.Parent?.Text;

            return new AudioNodeInfo(audioNode, isStandalone, bankText, fsbText);
        }
    }

    #endregion
    #endregion

}