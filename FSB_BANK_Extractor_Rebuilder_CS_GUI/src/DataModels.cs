/**
* @file DataModels.cs
* @brief Contains all data structures, enums, and node classes for the application.
* @author (Github) IZH318 (https://github.com/IZH318)
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FMOD;
using FMOD.Studio;
using Newtonsoft.Json;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    #region Shared Specs & Enums

    public static class FsbSpecs
    {
        public const string SignatureFSB5 = "FSB5";
        public const string SignatureFSB4 = "FSB4";
        public const string SignatureFSB3 = "FSB3";
        public const int Offset_0x08 = 0x08;
        public const int Offset_0x0C = 0x0C;
        public const int Offset_0x10 = 0x10;
        public const int HeaderSize_FSB5 = 0x40;
        public const int SampleHeaderSize_Ver0 = 64;
        public const int SampleDataOffset_Ver0 = 52;
        public const int SampleHeaderSize_Ver1 = 80;
        public const int SampleDataOffset_Ver1 = 68;
        public const int HeaderSize_FSB4 = 48;
        public const int Offset_FSB4_NumSamples = 0x04;
        public const int Offset_FSB4_SHdrSize = 0x08;
        public const int Offset_FSB4_DataSize = 0x0C;
        public const int Offset_FSB4_Mode = 0x14;
        public const int HeaderSize_FSB3 = 24;
        public const int Offset_FSB3_NumSamples = 0x04;
        public const int Offset_FSB3_SHdrSize = 0x08;
        public const int Offset_FSB3_DataSize = 0x0C;
        public const int Offset_FSB3_Mode = 0x14;
        public const int MinSampleHeaderSize = 24;
        public const int MaxSampleHeaderSize = 128;
        public const int NameFieldLength = 30;
        public const int LegacyAlignment = 32;
        public const int ScanOverlapSize = 64;
    }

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

    public enum NodeType { Bank, Event, Bus, VCA, FsbFile, SubSound, AudioData }

    public struct BatchItem
    {
        public int TargetIndex;
        public string NewFilePath;
    }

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
        public long FileOffset;
        public uint DataOffset;
        public uint DataLength;
    }

    public class RebuildOptions
    {
        public SOUND_TYPE EncodingFormat { get; set; }
        public int Quality { get; set; }
    }

    #endregion

    #region Node Data Models

    public abstract class NodeData
    {
        public abstract NodeType Type { get; }
        public object FmodObject { get; set; }
        public string ExtraInfo { get; set; }
        public long FsbChunkOffset { get; set; }

        public abstract List<KeyValuePair<string, string>> GetDetails();
    }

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

            string encodingDisplay = info.Type.ToString();
            string containerDisplay = info.Format.ToString();
            uint modeFlags = (uint)info.Mode;

            if (info.Type == SOUND_TYPE.VORBIS) encodingDisplay = "Vorbis";
            else if (info.Type == SOUND_TYPE.FADPCM) encodingDisplay = "FADPCM";
            else if (info.Type == SOUND_TYPE.AT9) encodingDisplay = "ATRAC9";
            else if (info.Type == SOUND_TYPE.XMA) encodingDisplay = "XMA";
            else if (info.Type == SOUND_TYPE.MPEG) encodingDisplay = "MPEG (MP3)";
            else
            {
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
                else if (info.Format == SOUND_FORMAT.PCM16) encodingDisplay = "PCM 16-bit";
                else if (info.Format == SOUND_FORMAT.PCM8) encodingDisplay = "PCM 8-bit";
                else if (info.Format == SOUND_FORMAT.PCMFLOAT) encodingDisplay = "PCM Float 32-bit";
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

    public class BankNode : NodeData
    {
        public override NodeType Type => NodeType.Bank;
        public Bank BankObject => (Bank)FmodObject;

        public BankNode(string path) { ExtraInfo = path; }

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

    public class EventNode : NodeData
    {
        public override NodeType Type => NodeType.Event;
        public EventDescription EventObject => (EventDescription)FmodObject;

        public EventNode(EventDescription evt) { FmodObject = evt; }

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

    public class BusNode : NodeData
    {
        public override NodeType Type => NodeType.Bus;
        public Bus BusObject => (Bus)FmodObject;

        public BusNode(Bus bus) { FmodObject = bus; }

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
            var details = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("FSB Container", $"Source File: {Path.GetFileName(ExtraInfo)}"),
                new KeyValuePair<string, string>("FSB Container", $"File Offset: 0x{FsbChunkOffset:X}")
            };
            return details;
        }
    }

    #endregion

    #region Manifest Models for Rebuilding

    public class FsbManifest
    {
        [JsonProperty("build_format")]
        public SOUND_TYPE BuildFormat { get; set; } = SOUND_TYPE.VORBIS;

        [JsonProperty("sub_sounds")]
        public List<SubSoundManifestInfo> SubSounds { get; set; }
    }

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

    #region Rebuild Service Models

    public enum RebuildStatus
    {
        Success,
        Failed,
        CancelledByUser,
        OversizedConfirmationNeeded
    }

    public class RebuildResult
    {
        public RebuildStatus Status { get; set; }
        public string Message { get; set; }
        public string WorkspacePath { get; set; }
        public bool Success => Status == RebuildStatus.Success;

        public long OriginalFsbSize { get; set; }
        public long NewFsbSize { get; set; }
    }

    #endregion

    #region Helper Classes & Structs

    /// <summary>
    /// Represents a progress update report, containing a status message and a percentage.
    /// </summary>
    public struct ProgressReport
    {
        public string Status { get; }
        public int Percentage { get; }

        public ProgressReport(string status, int percentage)
        {
            Status = status;
            Percentage = percentage;
        }
    }

    public class LogWriter : IDisposable
    {
        public enum LogLevel { INFO, WARNING, ERROR }
        private StreamWriter _writer;
        private readonly object _lock = new object();

        public LogWriter(string path)
        {
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                _writer = new StreamWriter(path, false, System.Text.Encoding.UTF8) { AutoFlush = true };
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FATAL: Failed to initialize LogWriter for path '{path}'. Reason: {ex.Message}");
                _writer = null;
            }
        }

        public void WriteRaw(string message)
        {
            if (_writer == null) return;
            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                lock (_lock)
                {
                    _writer.WriteLine($"{timestamp} | {message}");
                }
            }
            catch { }
        }

        public void LogTSV(LogLevel level, params string[] values)
        {
            if (_writer == null) return;
            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string line = $"{timestamp}\t{level}\t{string.Join("\t", values)}";
                lock (_lock) { _writer.WriteLine(line); }
            }
            catch { }
        }

        public void Dispose()
        {
            if (_writer != null)
            {
                try { _writer.Close(); _writer.Dispose(); } catch { }
                _writer = null;
            }
        }
    }

    #endregion
}