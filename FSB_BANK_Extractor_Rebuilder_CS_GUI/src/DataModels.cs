/**
 * @file DataModels.cs
 * @brief Contains all data structures, enumerations, and node classes used throughout the application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This file centralizes the definitions of core data models, including FMOD-related specifications,
 * file system structures, and manifest schemas for rebuilding. It uses an inheritance-based 
 * approach for TreeView nodes to store FMOD objects and metadata efficiently.
 *
 * Key Features:
 *  - FMOD Specifications: Defines constants and offsets for FSB5, FSB4, and FSB3 headers.
 *  - Node Hierarchy: Provides specialized classes for Banks, Events, Busses, and Audio Data.
 *  - Manifest System: Defines the JSON structure used for maintaining audio metadata during rebuilding.
 *  - Progress Tracking: Includes structures for reporting asynchronous operation status.
 *  - Thread-safe Logging: Implements a synchronized LogWriter for multi-threaded operations.
 *  - Search Data Model: Defines a pure data class for search results, decoupling logic from UI controls.
 *
 * @acknowledgements
 * The constants defined in `FsbSpecs` and the flags in `FsbModeFlags` are based on the FSB file format
 * specifications, which were cross-referenced with the structures and defines found in 'fsbext' v0.3.5 by Luigi Auriemma.
 *
 *  - Legacy Parser Reference: Luigi Auriemma (http://aluigi.altervista.org/)
 *    - GitHub Mirror: https://github.com/gdawg/fsbext
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core/Studio API, Newtonsoft.Json
 *  - Last Update: 2025-12-18
 */

using System;
using System.Collections.Generic;
using System.IO;
using FMOD; // Core API
using FMOD.Studio; // Studio API
using Newtonsoft.Json; // Required for manifest generation.

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    #region 1. Shared Specs & Enums

    /// <summary>
    /// Contains application-wide constants for buffer sizes, units, and algorithm weights.
    /// </summary>
    public static class AppConstants
    {
        // I/O Buffer Sizes

        /// <summary>
        /// 4KB: Used for default FileStream buffering and reading small binary headers.
        /// This size aligns with common filesystem block sizes (4096 bytes), ensuring efficient small-scale I/O operations.
        /// </summary>
        public const int BufferSizeSmall = 4096;

        /// <summary>
        /// 16KB: Used as the chunk size when decoding FMOD Sound data into memory buffers (e.g., in Utilities.GetDecodedWavBytes).
        /// This value offers a balance between minimizing read operations and conserving memory for audio chunk processing.
        /// </summary>
        public const int BufferSizeMedium = 16384;

        /// <summary>
        /// 64KB: Used for efficient sequential reading of large files (e.g., .bank, .fsb) and stream copying.
        /// This size is a multiple of common disk cluster sizes and helps maximize I/O throughput by reducing the number of system calls to the disk.
        /// </summary>
        public const int BufferSizeLarge = 65536;

        /// <summary>
        /// 80KB: Used specifically in RebuildService for high-throughput bulk data transfers to the temporary workspace.
        /// This value is an exact multiple of BufferSizeMedium (16KB * 5), which improves cache efficiency and prevents
        /// performance penalties from unaligned data reads during the subsequent decoding stage of the rebuild process.
        /// </summary>
        public const int BufferSizeXLarge = 81920;

        // Unit Conversions

        /// <summary>
        /// 1048576.0: The conversion factor from bytes to megabytes, derived from the calculation 1024 * 1024.
        /// </summary>
        public const double BytesToMegabytes = 1048576.0;

        // Progress Calculation Weights (AssetLoader)

        /// <summary>
        /// 10.0%: The percentage of the progress bar allocated to the initial file discovery phase in the AssetLoader.
        /// This reflects that discovery is a relatively quick part of the overall loading process.
        /// </summary>
        public const double ProgressWeightInit = 10.0;

        /// <summary>
        /// 85.0%: The percentage of the progress bar allocated to the main parallel file analysis phase in the AssetLoader.
        /// This weight is set high to provide an accurate progress indication during the longest step, leaving the remaining 5% for finalization.
        /// </summary>
        public const double ProgressWeightAnalysis = 85.0;

        // External Tools

        /// <summary>
        /// "fsbankcl.exe": The filename of the external FMOD build tool executable.
        /// This constant centralizes the tool's name for easy updates if the executable's name changes.
        /// </summary>
        public const string FsBankExecutable = "fsbankcl.exe";
    }

    /// <summary>
    /// Contains constant values and offsets related to FMOD Sound Bank (FSB) file structures.
    /// </summary>
    public static class FsbSpecs
    {
        // Signatures for different FSB versions.
        public const string SignatureFSB5 = "FSB5";
        public const string SignatureFSB4 = "FSB4";
        public const string SignatureFSB3 = "FSB3";
        public const uint SignatureLength = 4;

        // FSB5 Header Offsets.
        public const int Offset_0x08 = 0x08;
        public const int Offset_0x0C = 0x0C;
        public const int Offset_0x10 = 0x10;
        public const int HeaderSize_FSB5 = 0x40;

        // FSB5 Sample Header Versioning.
        public const int SampleHeaderSize_Ver0 = 64;
        public const int SampleDataOffset_Ver0 = 52;
        public const int SampleHeaderSize_Ver1 = 80;
        public const int SampleDataOffset_Ver1 = 68;

        // Legacy FSB4/FSB3 Header Offsets.
        public const int HeaderSize_FSB4 = 48;
        public const int Offset_FSB4_NumSamples = 0x04;
        public const int Offset_FSB4_SHdrSize = 0x08;
        public const int Offset_FSB4_DataSize = 0x0C;
        public const int Offset_FSB4_Mode = 0x14;
        public const int LegacyHeaderSkip_FSB4 = 24;
        public const int HeaderSize_FSB3 = 24;
        public const int Offset_FSB3_NumSamples = 0x04;
        public const int Offset_FSB3_SHdrSize = 0x08;
        public const int Offset_FSB3_DataSize = 0x0C;
        public const int Offset_FSB3_Mode = 0x14;

        // Legacy Sample Header field sizes
        public const int LegacySampleHeader_SizeField = 2; // ushort size

        // Generic Legacy Constraints.
        public const int MinSampleHeaderSize = 24;
        public const int MaxSampleHeaderSize = 128;
        public const int NameFieldLength = 30;
        public const int LegacyAlignment = 32;
        public const int ScanOverlapSize = 64;
    }

    /// <summary>
    /// Defines flags for FMOD Sound Bank playback and encoding modes.
    /// </summary>
    [Flags]
    public enum FsbModeFlags : uint
    {
        None = 0x00000000,
        LoopNormal = 0x00000002,
        Bits8 = 0x00000008,
        Mono = 0x00000020,
        Stereo = 0x00000040,
        Mpeg = 0x00020000,
        MpegPadded = 0x00200000,
        ImaAdpcm = 0x00400000,
        Vag = 0x00800000,
        Xma = 0x01000000,
        GcAdpcm = 0x02000000,
        IgnoreTags = 0x02000000
    }

    /// <summary>
    /// Categorizes the types of nodes that can be displayed in the application's hierarchical views.
    /// </summary>
    public enum NodeType { Bank, Event, Bus, VCA, FsbFile, SubSound, AudioData }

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
    /// </summary>
    public struct AudioInfo
    {
        /// <summary>
        /// The display name of the audio sample.
        /// </summary>
        public string Name;

        /// <summary>
        /// The duration of the audio in milliseconds.
        /// </summary>
        public uint LengthMs;

        /// <summary>
        /// The length of the audio in PCM samples.
        /// </summary>
        public uint LengthPcm;

        /// <summary>
        /// The general sound type (e.g., VORBIS, FADPCM).
        /// </summary>
        public SOUND_TYPE Type;

        /// <summary>
        /// The specific audio format (e.g., PCM16, PCMFLOAT).
        /// </summary>
        public SOUND_FORMAT Format;

        /// <summary>
        /// The number of audio channels (e.g., 1 for Mono, 2 for Stereo).
        /// </summary>
        public int Channels;

        /// <summary>
        /// The bit depth of the audio sample.
        /// </summary>
        public int Bits;

        /// <summary>
        /// The sampling frequency in Hz.
        /// </summary>
        public int Frequency;

        /// <summary>
        /// The start point of the loop in milliseconds.
        /// </summary>
        public uint LoopStart;

        /// <summary>
        /// The end point of the loop in milliseconds.
        /// </summary>
        public uint LoopEnd;

        /// <summary>
        /// The FMOD mode flags associated with the sound.
        /// </summary>
        public MODE Mode;

        /// <summary>
        /// The index of the sub-sound within the FSB container.
        /// </summary>
        public int Index;

        /// <summary>
        /// The file path to the source container.
        /// </summary>
        public string SourcePath;

        /// <summary>
        /// The byte offset of the FSB header within the source file.
        /// </summary>
        public long FileOffset;

        /// <summary>
        /// The byte offset of the audio data relative to the FSB header.
        /// </summary>
        public uint DataOffset;

        /// <summary>
        /// The length of the raw compressed audio data in bytes.
        /// </summary>
        public uint DataLength;
    }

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
    }

    #endregion

    #region 2. Node Data Models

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
        /// <returns>A list of key-value pairs representing object metadata.</returns>
        public abstract List<KeyValuePair<string, string>> GetDetails();
    }

    /// <summary>
    /// Represents a leaf node containing specific audio data and its technical properties.
    /// </summary>
    public class AudioDataNode : NodeData
    {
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
        /// <param name="fsbOffset">The offset of the parent FSB container.</param>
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
        /// <returns>A list of technical properties including format, channels, and loop points.</returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            var info = CachedAudio;

            // Basic Information Group.
            details.Add(new KeyValuePair<string, string>("Audio Info", $"Name: {info.Name}"));
            details.Add(new KeyValuePair<string, string>("Audio Info", $"Source File: {Path.GetFileName(info.SourcePath)}"));
            details.Add(new KeyValuePair<string, string>("Audio Info", $"Sub-Sound Index: {info.Index}"));

            // Encoding and Format Group.
            string encodingDisplay = info.Type.ToString();
            string containerDisplay = info.Format.ToString();
            uint modeFlags = (uint)info.Mode;

            // Resolve human-readable encoding names based on FMOD types and flags.
            // Using a standard if-else block instead of complex inline ternary operators to improve readability.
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
                // Check for specific legacy encoding flags.
                if ((modeFlags & (uint)FsbModeFlags.ImaAdpcm) != 0)
                {
                    encodingDisplay = "IMA ADPCM";
                    containerDisplay = "FSB (Compressed)";
                }
                else if ((modeFlags & (uint)FsbModeFlags.GcAdpcm) != 0 && info.Type == SOUND_TYPE.RAW)
                {
                    encodingDisplay = "GameCube ADPCM";
                    containerDisplay = "FSB (Compressed)";
                }
                else if ((modeFlags & (uint)FsbModeFlags.Xma) != 0)
                {
                    encodingDisplay = "XMA (Xbox)";
                    containerDisplay = "FSB (Compressed)";
                }
                else if ((modeFlags & (uint)FsbModeFlags.Vag) != 0)
                {
                    encodingDisplay = "VAG (PlayStation)";
                    containerDisplay = "FSB (Compressed)";
                }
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

            // Physical and Temporal Data.
            details.Add(new KeyValuePair<string, string>("Time", $"Duration (ms): {info.LengthMs}"));
            details.Add(new KeyValuePair<string, string>("Data", $"Data Size (Bytes): {info.DataLength}"));

            // Looping Group.
            bool hasLoop = (info.Mode & MODE.LOOP_NORMAL) != 0 || (info.LoopStart != 0 || info.LoopEnd != 0);
            details.Add(new KeyValuePair<string, string>("Looping", $"Has Loop Points: {hasLoop}"));
            details.Add(new KeyValuePair<string, string>("Looping", $"Loop Range (ms): {info.LoopStart} - {info.LoopEnd}"));

            return details;
        }
    }

    /// <summary>
    /// Represents an FMOD Studio Bank file.
    /// </summary>
    public class BankNode : NodeData
    {
        /// <summary>
        /// Gets the category as Bank.
        /// </summary>
        public override NodeType Type => NodeType.Bank;

        /// <summary>
        /// Gets the native FMOD Studio Bank object.
        /// </summary>
        public Bank BankObject => (Bank)FmodObject;

        /// <summary>
        /// Initializes a new instance of the <see cref="BankNode"/> class.
        /// </summary>
        /// <param name="path">The full path to the .bank file.</param>
        public BankNode(string path)
        {
            ExtraInfo = path;
        }

        /// <summary>
        /// Retrieves the bank's path and GUID.
        /// </summary>
        /// <returns>A list containing bank metadata.</returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>();
            if (FmodObject is Bank bank && bank.isValid())
            {
                bank.getID(out GUID id);
                details.Add(new KeyValuePair<string, string>("Bank", $"Path: {ExtraInfo}"));
                details.Add(new KeyValuePair<string, string>("Bank", $"GUID: {Utilities.GuidToString(id)}"));
            }
            else
            {
                details.Add(new KeyValuePair<string, string>("Bank", $"Path: {ExtraInfo}"));
                details.Add(new KeyValuePair<string, string>("Bank", "Status: Not loaded or invalid"));
            }
            return details;
        }
    }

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
        /// Gets the native FMOD Studio EventDescription object.
        /// </summary>
        public EventDescription EventObject => (EventDescription)FmodObject;

        /// <summary>
        /// Initializes a new instance of the <see cref="EventNode"/> class.
        /// </summary>
        /// <param name="evt">The native FMOD event description.</param>
        public EventNode(EventDescription evt)
        {
            FmodObject = evt;
        }

        /// <summary>
        /// Retrieves the event's full path and GUID.
        /// </summary>
        /// <returns>A list containing event metadata.</returns>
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
        /// Gets the native FMOD Studio Bus object.
        /// </summary>
        public Bus BusObject => (Bus)FmodObject;

        /// <summary>
        /// Initializes a new instance of the <see cref="BusNode"/> class.
        /// </summary>
        /// <param name="bus">The native FMOD bus object.</param>
        public BusNode(Bus bus)
        {
            FmodObject = bus;
        }

        /// <summary>
        /// Retrieves the bus's path and GUID.
        /// </summary>
        /// <returns>A list containing bus metadata.</returns>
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

    /// <summary>
    /// Represents a standalone or embedded FMOD Sound Bank (FSB) container.
    /// </summary>
    public class FsbFileNode : NodeData
    {
        /// <summary>
        /// Gets the category as FsbFile.
        /// </summary>
        public override NodeType Type => NodeType.FsbFile;

        /// <summary>
        /// Initializes a new instance of the <see cref="FsbFileNode"/> class.
        /// </summary>
        /// <param name="sourcePath">The path to the file containing the FSB.</param>
        /// <param name="fsbOffset">The start offset of the FSB within the file.</param>
        public FsbFileNode(string sourcePath, long fsbOffset)
        {
            ExtraInfo = sourcePath;
            FsbChunkOffset = fsbOffset;
        }

        /// <summary>
        /// Retrieves the source file path and byte offset.
        /// </summary>
        /// <returns>A list containing FSB container metadata.</returns>
        public override List<KeyValuePair<string, string>> GetDetails()
        {
            var details = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("FSB Container", $"Source File: {Path.GetFileName(ExtraInfo)}"),
                new KeyValuePair<string, string>("FSB Container", $"File Offset: 0x{FsbChunkOffset:X}")
            };
            return details;
        }
    }

    #endregion

    #region 3. Manifest Models for Rebuilding

    /// <summary>
    /// Defines the root structure of the manifest file used for rebuilding an FSB container.
    /// </summary>
    public class FsbManifest
    {
        /// <summary>
        /// Gets or sets the target encoding format for the rebuild.
        /// </summary>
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

    #endregion

    #region 4. Rebuild Service Models

    /// <summary>
    /// Enumerates the possible outcomes of a rebuild operation.
    /// </summary>
    public enum RebuildStatus
    {
        Success,
        Failed,
        CancelledByUser,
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

    #region 5. Helper Classes & Structs

    /// <summary>
    /// Encapsulates a progress update containing a message and a percentage value.
    /// </summary>
    public struct ProgressReport
    {
        /// <summary>
        /// Gets the current status message.
        /// </summary>
        public string Status { get; }

        /// <summary>
        /// Gets the progress percentage (0-100).
        /// </summary>
        public int Percentage { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ProgressReport"/> struct.
        /// </summary>
        /// <param name="status">The message describing the current step.</param>
        /// <param name="percentage">The completion percentage.</param>
        public ProgressReport(string status, int percentage)
        {
            Status = status;
            Percentage = percentage;
        }
    }

    /// <summary>
    /// Provides thread-safe logging functionality to a text file.
    /// </summary>
    public class LogWriter : IDisposable
    {
        /// <summary>
        /// Defines the severity levels for log entries.
        /// </summary>
        public enum LogLevel { INFO, WARNING, ERROR }

        private StreamWriter _writer;
        private readonly object _lock = new object();

        /// <summary>
        /// Initializes a new instance of the <see cref="LogWriter"/> class and opens the file stream.
        /// </summary>
        /// <param name="path">The full path to the log file.</param>
        public LogWriter(string path)
        {
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                _writer = new StreamWriter(path, false, System.Text.Encoding.UTF8)
                {
                    AutoFlush = true
                };
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FATAL: Failed to initialize LogWriter for path '{path}'. Reason: {ex.Message}");
                _writer = null;
            }
        }

        /// <summary>
        /// Writes a timestamped message to the log.
        /// </summary>
        /// <param name="message">The message to record.</param>
        public void WriteRaw(string message)
        {
            if (_writer == null)
            {
                return;
            }

            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                lock (_lock)
                {
                    _writer.WriteLine($"{timestamp} | {message}");
                }
            }
            catch
            {
                // Silently ignore logging failures.
            }
        }

        /// <summary>
        /// Writes a structured tab-separated entry to the log, primarily for extraction reports.
        /// </summary>
        /// <param name="level">The severity level.</param>
        /// <param name="values">The values to be recorded in columns.</param>
        public void LogTSV(LogLevel level, params string[] values)
        {
            if (_writer == null)
            {
                return;
            }

            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string line = $"{timestamp}\t{level}\t{string.Join("\t", values)}";

                lock (_lock)
                {
                    _writer.WriteLine(line);
                }
            }
            catch
            {
                // Silently ignore logging failures.
            }
        }

        /// <summary>
        /// Closes and disposes of the underlying stream writer.
        /// </summary>
        public void Dispose()
        {
            if (_writer != null)
            {
                try
                {
                    _writer.Close();
                    _writer.Dispose();
                }
                catch
                {
                    // Ignore errors during disposal.
                }

                _writer = null;
            }
        }
    }

    /// <summary>
    /// Represents a single search result item, decoupled from UI controls.
    /// </summary>
    public class SearchResultItem
    {
        /// <summary>
        /// Gets or sets the display name of the item.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the type description of the item.
        /// </summary>
        public string Type { get; set; }

        /// <summary>
        /// Gets or sets the full hierarchical path of the item.
        /// </summary>
        public string FullPath { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the item is checked.
        /// </summary>
        public bool Checked { get; set; }

        /// <summary>
        /// Gets or sets the underlying data object (e.g., TreeNode or NodeData).
        /// </summary>
        public object Tag { get; set; }
    }

    #endregion
}