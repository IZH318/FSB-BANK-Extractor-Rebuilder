using System;
using System.Collections.Generic;
using System.IO;
using FMOD;
using FMOD.Studio;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Enumerates the types of nodes represented in the tree view.
    /// </summary>
    public enum NodeType { Bank, Event, Bus, VCA, FsbFile, SubSound, AudioData }

    /// <summary>
    /// Simple container for batch replacement operations.
    /// </summary>
    public struct BatchItem
    {
        public int TargetIndex;     // The internal FMOD sub-sound index
        public string NewFilePath;  // The path to the replacement .wav/.ogg file on disk
    }

    /// <summary>
    /// Represents the base class for data attached to a TreeView Node or ListView Item.
    /// This abstract class defines the contract for providing details for the UI.
    /// </summary>
    public abstract class NodeData
    {
        /// <summary>
        /// Gets the type of the node.
        /// </summary>
        public abstract NodeType Type { get; }

        /// <summary>
        /// Gets or sets the raw FMOD object (e.g., Bank, EventDescription).
        /// </summary>
        public object FmodObject { get; set; }

        /// <summary>
        /// Gets or sets extra string information, typically a file path.
        /// </summary>
        public string ExtraInfo { get; set; }

        /// <summary>
        /// Gets or sets the start offset of the FSB chunk within its container file.
        /// </summary>
        public long FsbChunkOffset { get; set; }

        /// <summary>
        /// When overridden in a derived class, returns a list of properties for display in the details view.
        /// </summary>
        /// <returns>A list of KeyValuePairs, where the Key is the group name and the Value is the property line.</returns>
        public abstract List<KeyValuePair<string, string>> GetDetails();

        // Helper for converting FMOD GUIDs, accessible by all derived classes.
        protected string GuidToString(GUID g) => $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{BitConverter.ToString(BitConverter.GetBytes(g.Data4)).Replace("-", "")}";
    }

    /// <summary>
    /// Represents data for a node that contains audio information.
    /// Ensures correct handling of flag collisions between IGNORETAGS and GCADPCM in GetDetails.
    /// </summary>
    public class AudioDataNode : NodeData
    {
        public override NodeType Type => NodeType.AudioData;
        public AudioInfo CachedAudio { get; }

        public AudioDataNode(AudioInfo audioInfo, long fsbOffset, string sourcePath)
        {
            CachedAudio = audioInfo;
            FsbChunkOffset = fsbOffset;
            ExtraInfo = sourcePath;
        }

        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            var info = CachedAudio;

            details.Add(new KeyValuePair<string, string>("Audio Info", $"Name: {info.Name}"));
            details.Add(new KeyValuePair<string, string>("Audio Info", $"Source File: {Path.GetFileName(info.SourcePath)}"));
            details.Add(new KeyValuePair<string, string>("Audio Info", $"Sub-Sound Index: {info.Index}"));

            // Format Name Conversion Logic.
            string encodingDisplay = info.Type.ToString();
            string containerDisplay = info.Format.ToString();
            uint modeFlags = (uint)info.Mode;

            // Priority Check: Standard FMOD Types (FSB5) should override Legacy Flag Checks.
            // This prevents FMOD_MODE.IGNORETAGS (0x02000000) from being misinterpreted as GCADPCM.
            if (info.Type == SOUND_TYPE.VORBIS)
            {
                encodingDisplay = "Vorbis";
            }
            else if (info.Type == SOUND_TYPE.FADPCM)
            {
                encodingDisplay = "FADPCM";
            }
            else if (info.Type == SOUND_TYPE.AT9)
            {
                encodingDisplay = "ATRAC9";
            }
            else if (info.Type == SOUND_TYPE.XMA)
            {
                encodingDisplay = "XMA";
            }
            else if (info.Type == SOUND_TYPE.MPEG)
            {
                encodingDisplay = "MPEG (MP3)";
            }
            else
            {
                // Only check legacy flags if it's NOT a standard modern type.
                // Legacy Flags (Manual Parsing Fallbacks)
                if ((modeFlags & 0x00400000) != 0) // FSOUND_IMAADPCM
                {
                    encodingDisplay = "IMA ADPCM";
                    containerDisplay = "FSB (Compressed)";
                }
                // Check for GCADPCM only if Type is RAW (prevents collision with IGNORETAGS)
                else if ((modeFlags & 0x02000000) != 0 && info.Type == SOUND_TYPE.RAW)
                {
                    encodingDisplay = "GameCube ADPCM";
                    containerDisplay = "FSB (Compressed)";
                }
                else if ((modeFlags & 0x01000000) != 0) // FSOUND_XMA (Legacy)
                {
                    encodingDisplay = "XMA (Xbox)";
                    containerDisplay = "FSB (Compressed)";
                }
                else if ((modeFlags & 0x00800000) != 0) // FSOUND_VAG
                {
                    encodingDisplay = "VAG (PlayStation)";
                    containerDisplay = "FSB (Compressed)";
                }
                // PCM Fallbacks
                else if (info.Format == SOUND_FORMAT.PCM16)
                {
                    encodingDisplay = "PCM 16-bit";
                }
                else if (info.Format == SOUND_FORMAT.PCM8)
                {
                    encodingDisplay = "PCM 8-bit";
                }
                else if (info.Format == SOUND_FORMAT.PCMFLOAT)
                {
                    encodingDisplay = "PCM Float 32-bit";
                }
            }

            details.Add(new KeyValuePair<string, string>("Format", $"Encoding: {encodingDisplay}"));
            details.Add(new KeyValuePair<string, string>("Format", $"Container: {containerDisplay}"));
            details.Add(new KeyValuePair<string, string>("Format", $"Channels: {info.Channels}"));
            details.Add(new KeyValuePair<string, string>("Format", $"Frequency: {info.Frequency} Hz"));
            details.Add(new KeyValuePair<string, string>("Format", $"Bits: {info.Bits}"));

            details.Add(new KeyValuePair<string, string>("Time", $"Duration (ms): {info.LengthMs}"));
            details.Add(new KeyValuePair<string, string>("Data", $"Data Size (Bytes): {info.DataLength}"));

            bool hasLoop = (info.Mode & MODE.LOOP_NORMAL) != 0 || (info.LoopStart != 0 || info.LoopEnd != 0);
            details.Add(new KeyValuePair<string, string>("Looping", $"Has Loop Points: {hasLoop}"));
            details.Add(new KeyValuePair<string, string>("Looping", $"Loop Range (ms): {info.LoopStart} - {info.LoopEnd}"));

            return details;
        }
    }

    /// <summary>
    /// Represents data for an FMOD Bank node.
    /// </summary>
    public class BankNode : NodeData
    {
        public override NodeType Type => NodeType.Bank;
        public Bank BankObject => (Bank)FmodObject;

        public BankNode(string path)
        {
            ExtraInfo = path;
        }

        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            if (FmodObject != null && ((Bank)FmodObject).isValid())
            {
                var bank = (Bank)FmodObject;
                bank.getID(out GUID id);
                details.Add(new KeyValuePair<string, string>("Bank", $"Path: {ExtraInfo}"));
                details.Add(new KeyValuePair<string, string>("Bank", $"GUID: {GuidToString(id)}"));
            }
            else
            {
                details.Add(new KeyValuePair<string, string>("Bank", $"Path: {ExtraInfo}"));
                details.Add(new KeyValuePair<string, string>("Bank", $"Status: Not loaded or invalid"));
            }
            return details;
        }
    }

    /// <summary>
    /// Represents data for an FMOD Event node.
    /// </summary>
    public class EventNode : NodeData
    {
        public override NodeType Type => NodeType.Event;
        public EventDescription EventObject => (EventDescription)FmodObject;

        public EventNode(EventDescription evt)
        {
            FmodObject = evt;
        }

        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            if (FmodObject != null && ((EventDescription)FmodObject).isValid())
            {
                var evt = (EventDescription)FmodObject;
                evt.getID(out GUID id);
                evt.getPath(out string path);
                details.Add(new KeyValuePair<string, string>("Event", $"Path: {path}"));
                details.Add(new KeyValuePair<string, string>("Event", $"GUID: {GuidToString(id)}"));
            }
            return details;
        }
    }

    /// <summary>
    /// Represents data for an FMOD Bus node.
    /// </summary>
    public class BusNode : NodeData
    {
        public override NodeType Type => NodeType.Bus;
        public Bus BusObject => (Bus)FmodObject;

        public BusNode(Bus bus)
        {
            FmodObject = bus;
        }

        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            if (FmodObject != null && ((Bus)FmodObject).isValid())
            {
                var bus = (Bus)FmodObject;
                bus.getID(out GUID id);
                bus.getPath(out string path);
                details.Add(new KeyValuePair<string, string>("Bus", $"Path: {path}"));
                details.Add(new KeyValuePair<string, string>("Bus", $"GUID: {GuidToString(id)}"));
            }
            return details;
        }
    }

    /// <summary>
    /// Represents data for a node that is a container for an FSB file.
    /// </summary>
    public class FsbFileNode : NodeData
    {
        public override NodeType Type => NodeType.FsbFile;

        public FsbFileNode(string sourcePath, long fsbOffset)
        {
            ExtraInfo = sourcePath;
            FsbChunkOffset = fsbOffset;
        }

        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            details.Add(new KeyValuePair<string, string>("FSB Container", $"Source File: {Path.GetFileName(ExtraInfo)}"));
            details.Add(new KeyValuePair<string, string>("FSB Container", $"File Offset: 0x{FsbChunkOffset:X}"));
            return details;
        }
    }
}
