// Form1.cs
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using FMOD;

namespace fsbcsguitest
{
    public partial class Form1 : Form
    {
        private List<string> FileList = new List<string>(); // List of *.fsb files

        public Form1()
        {
            InitializeComponent();

            this.listViewFiles.DragEnter += new DragEventHandler(listViewFiles_DragEnter);
            this.listViewFiles.DragDrop += new DragEventHandler(listViewFiles_DragDrop);
            this.listViewFiles.DoubleClick += new EventHandler(listViewFiles_DoubleClick); // Connect double-click event handler
        }

        #region Constants Class

        static class Constants
        {
            public const string RIFF_HEADER = "RIFF";
            public const string WAVE_FORMAT = "WAVE";
            public const string FMT_CHUNK = "fmt ";
            public const string DATA_CHUNK = "data";
            public const ushort FORMAT_PCM = 1;
            public const ushort FORMAT_PCM_FLOAT = 3;
            public const int BITS_IN_BYTE = 8;
            public const uint CHUNK_SIZE = 4096;
            public const float MAX_SAMPLE_VALUE = 32767.0f;
        }

        #endregion

        #region FMOD Related Classes (FMODSystem, FMODSound)

        class FMODSystem : IDisposable
        {
            private FMOD.System system;

            public FMODSystem()
            {
                FMOD.Factory.System_Create(out system);
                CheckFMODResult(system.getVersion(out uint version), "FMOD::System::getVersion failed");

                if (version < VERSION.number)
                {
                    Form1.LogMessage($" FMOD lib version {version:X} is less than header version {VERSION.number}");
                    throw new Exception("FMOD version mismatch");
                }

                CheckFMODResult(system.init(32, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "FMOD::System::init failed");
            }

            public FMOD.System Get() { return system; }

            public void Dispose()
            {
                if (system.hasHandle())
                {
                    var result = system.close();
                    if (result != FMOD.RESULT.OK)
                    {
                        Form1.LogError($" FMOD::System::close failed: {FMOD.Error.String(result)}");
                    }
                    result = system.release();
                    if (result != FMOD.RESULT.OK)
                    {
                        Form1.LogError($" FMOD::System::release failed: {FMOD.Error.String(result)}");
                    }
                    system.clearHandle();
                }
            }
        }

        class FMODSound : IDisposable
        {
            private FMOD.Sound sound;

            public FMODSound(FMOD.System system, string filePath)
            {
                FMOD.CREATESOUNDEXINFO exinfo = new FMOD.CREATESOUNDEXINFO();
                exinfo.cbsize = Marshal.SizeOf(exinfo);
                var result = system.createSound(filePath, FMOD.MODE.CREATESTREAM, ref exinfo, out sound);
                CheckFMODResult(result, $"FMOD::System::createSound failed for {filePath}");
            }

            public FMOD.Sound Get() { return sound; }

            public void Dispose()
            {
                if (sound.hasHandle())
                {
                    var result = sound.release();
                    if (result != FMOD.RESULT.OK)
                    {
                        Form1.LogError($" FMOD::Sound::release failed: {FMOD.Error.String(result)}");
                    }
                    sound.clearHandle();
                }
            }
        }

        #endregion

        #region Helper Structs and Classes (Pcm24, AudioProcessor, SoundInfo)

        public struct Pcm24 { }

        static class AudioProcessor
        {
            internal static bool WriteAudioDataChunk<T>(FMOD.Sound subSound, Stream wavFile, uint soundLengthBytes, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile, BinaryWriter bw) where T : struct
            {
                uint totalBytesRead = 0;
                int sampleSize = Marshal.SizeOf(typeof(T));
                uint bytesToRead;
                IntPtr bufferPtr = IntPtr.Zero;
                int chunkCount = 0; // Chunk counter

                try
                {
                    while (totalBytesRead < soundLengthBytes)
                    {
                        chunkCount++; // Increment chunk counter
                        bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead);
                        bufferPtr = Marshal.AllocHGlobal((int)bytesToRead);

                        FMOD.RESULT fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out uint bytesRead);

                        if (fmodSystemResult != FMOD.RESULT.OK)
                        {
                            WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Reading chunk {chunkCount} - Bytes to read: {bytesToRead}", verboseLogEnabled);
                            WriteLogMessage(logFile, "ERROR", "WriteAudioDataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount}: {FMOD.Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                            Form1.LogError($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}");
                            return false;
                        }

                        byte[] byteBuffer = new byte[bytesRead];
                        Marshal.Copy(bufferPtr, byteBuffer, 0, byteBuffer.Length);

                        if (typeof(T) == typeof(byte))
                        {
                            bw.Write(byteBuffer, 0, (int)bytesRead);
                        }
                        else if (typeof(T) == typeof(short))
                        {
                            for (int i = 0; i < bytesRead; i += sampleSize)
                            {
                                bw.Write(BitConverter.ToInt16(byteBuffer, i));
                            }
                        }
                        else if (typeof(T) == typeof(int))
                        {
                            for (int i = 0; i < bytesRead; i += sampleSize)
                            {
                                bw.Write(BitConverter.ToInt32(byteBuffer, i));
                            }
                        }
                        else if (typeof(T) == typeof(float))
                        {
                            for (int i = 0; i < bytesRead / sampleSize; ++i)
                            {
                                float sampleValue = BitConverter.ToSingle(byteBuffer, i * sampleSize);

                                if (sampleValue > 1.0f)
                                {
                                    if (verboseLogEnabled)
                                    {
                                        WriteLogMessage(logFile, "WARNING", "WriteAudioDataChunk", $"PCMFLOAT clipping occurred (upper bound): original value={sampleValue}, limited value=1.0", verboseLogEnabled);
                                    }
                                    sampleValue = 1.0f;
                                }
                                else if (sampleValue < -1.0f)
                                {
                                    if (verboseLogEnabled)
                                    {
                                        WriteLogMessage(logFile, "WARNING", "WriteAudioDataChunk", $"PCMFLOAT clipping occurred (lower bound): original value={sampleValue}, limited value=-1.0", verboseLogEnabled);
                                    }
                                    sampleValue = -1.0f;
                                }

                                bw.Write(sampleValue);
                            }
                        }
                        else if (typeof(T) == typeof(Pcm24))
                        {
                            for (int i = 0; i < bytesRead; i += 3)
                            {
                                if (i + 2 < byteBuffer.Length)
                                {
                                    bw.Write(byteBuffer[i]);
                                    bw.Write(byteBuffer[i + 1]);
                                    bw.Write(byteBuffer[i + 2]);
                                }
                            }
                        }
                        else
                        {
                            Form1.LogError("Unsupported type");
                            return false;
                        }

                        totalBytesRead += bytesRead;
                    }

                    return true;
                }
                finally
                {
                    if (bufferPtr != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(bufferPtr);
                    }
                }
            }
        }


        public struct SoundInfo
        {
            public SOUND_FORMAT format;
            public SOUND_TYPE soundType;
            public int sampleRate;
            public int bitsPerSample;
            public int channels;
            public uint soundLengthBytes;
            public uint lengthMs;
            public string subSoundName;
            public int defaultPriority;
        }

        #endregion

        #region Helper Functions (CheckFMODResult, SanitizeFileName, WriteWAVHeader, WriteLogMessage, GetSoundInfo, ProcessSubSound)

        public static void CheckFMODResult(FMOD.RESULT result, string message)
        {
            if (result != FMOD.RESULT.OK)
            {
                throw new Exception(message + ": " + FMOD.Error.String(result));
            }
        }

        static string SanitizeFileName(string fileName)
        {
            var charMap = new Dictionary<char, string>
            {
                {'<', "〈"}, {'>', "〉"}, {':', "："}, {'\"', "＂"}, {'/', "／"},
                {'\\', "￦"}, {'|', "｜"}, {'?', "？"}, {'*', "＊"}
            };

            string sanitized = fileName;
            foreach (var kvp in charMap)
            {
                sanitized = sanitized.Replace(kvp.Key.ToString(), kvp.Value);
            }
            return sanitized;
        }

        static bool WriteWAVHeader(Stream file, int sampleRate, int channels, long dataSize, int bitsPerSample, SOUND_FORMAT format)
        {
            if (!file.CanWrite)
            {
                Form1.LogError(" Error: Output file is not open.");
                return false;
            }

            try
            {
                var bw = new BinaryWriter(file);

                bw.Write(Encoding.ASCII.GetBytes(Constants.RIFF_HEADER));
                bw.Write((uint)(36 + dataSize));
                bw.Write(Encoding.ASCII.GetBytes(Constants.WAVE_FORMAT));
                bw.Write(Encoding.ASCII.GetBytes(Constants.FMT_CHUNK));
                bw.Write((uint)16);
                bw.Write((ushort)(format == SOUND_FORMAT.PCMFLOAT ? Constants.FORMAT_PCM_FLOAT : Constants.FORMAT_PCM));
                bw.Write((ushort)channels);
                bw.Write((uint)sampleRate);
                bw.Write((uint)((long)sampleRate * channels * bitsPerSample / Constants.BITS_IN_BYTE));
                bw.Write((ushort)(channels * bitsPerSample / Constants.BITS_IN_BYTE));
                bw.Write((ushort)bitsPerSample);
                bw.Write(Encoding.ASCII.GetBytes(Constants.DATA_CHUNK));
                bw.Write((uint)dataSize);

                return true;
            }
            catch (Exception e)
            {
                Form1.LogError($" Error writing WAV header: {e.Message}");
                return false;
            }
        }

        static async Task WriteLogMessageAsync(StreamWriter logFile, string level, string functionName, string message, bool verboseLogEnabled, RESULT errorCode = RESULT.OK)
        {
            if (logFile != null && verboseLogEnabled)
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                await logFile.WriteLineAsync($"[{timestamp}] [{level}] [{functionName}] {message}{(errorCode != RESULT.OK ? $" (Error code: {errorCode})" : "")}");
                await logFile.FlushAsync();
            }
        }

        static void WriteLogMessage(StreamWriter logFile, string level, string functionName, string message, bool verboseLogEnabled, RESULT errorCode = RESULT.OK)
        {
            if (logFile != null && verboseLogEnabled)
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                logFile.WriteLine($"[{timestamp}] [{level}] [{functionName}] {message}{(errorCode != RESULT.OK ? $" (Error code: {errorCode})" : "")}");
                logFile.Flush();
            }
        }

        public static SoundInfo GetSoundInfo(FMOD.Sound subSound, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile)
        {
            SoundInfo info = new SoundInfo();

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound format...", verboseLogEnabled);
            var fmodSystemResult = subSound.getFormat(out info.soundType, out info.format, out info.channels, out info.bitsPerSample);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getFormat failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled);
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getFormat failed for sub-sound {subSoundIndex}");
            }
            else
            {
                string formatStr = info.format.ToString();
                string soundTypeStr = info.soundType.ToString();
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getFormat successful - Sound Type: {soundTypeStr}, Format: {formatStr}, Channels: {info.channels}, Bits Per Sample: {info.bitsPerSample}", verboseLogEnabled);
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting default sound parameters...", verboseLogEnabled);
            fmodSystemResult = subSound.getDefaults(out float defaultFrequency, out int defaultPriority);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getDefaults failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled);
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getDefaults failed for sub-sound {subSoundIndex}");
            }
            else
            {
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getDefaults successful - Default Frequency: {defaultFrequency}, Default Priority: {defaultPriority}", verboseLogEnabled);
            }

            info.sampleRate = (defaultFrequency > 0) ? (int)defaultFrequency : 44100;
            WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"Final Sample Rate for WAV header: {info.sampleRate}", verboseLogEnabled);

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound length in bytes...", verboseLogEnabled);
            fmodSystemResult = subSound.getLength(out uint soundLengthBytes, FMOD.TIMEUNIT.PCMBYTES);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getLength (bytes) failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled);
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getLength (bytes) failed for sub-sound {subSoundIndex}");
            }
            else
            {
                info.soundLengthBytes = soundLengthBytes;
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getLength (bytes) successful - Length: {info.soundLengthBytes} bytes", verboseLogEnabled);
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound length in milliseconds...", verboseLogEnabled);
            fmodSystemResult = subSound.getLength(out uint lengthMs, FMOD.TIMEUNIT.MS);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getLength (ms) failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled);
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getLength (ms) failed for sub-sound {subSoundIndex}");
            }
            else
            {
                info.lengthMs = lengthMs;
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getLength (ms) successful - Length: {info.lengthMs} ms", verboseLogEnabled);
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sub-sound name...", verboseLogEnabled);
            fmodSystemResult = subSound.getName(out string subSoundName, 256);
            if (fmodSystemResult != FMOD.RESULT.OK && fmodSystemResult != FMOD.RESULT.ERR_TAGNOTFOUND)
            {
                WriteLogMessage(logFile, "WARNING", "GetSoundInfo", $"FMOD::Sound::getName failed or tag not found for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled);
                info.subSoundName = "";
            }
            else
            {
                info.subSoundName = subSoundName ?? "";
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getName successful - Name: {info.subSoundName}", verboseLogEnabled);
            }

            return info;
        }

        private async Task WriteWavData(FMOD.Sound subSound, Stream wavFile, SoundInfo soundInfo, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile, BinaryWriter bw)
        {
            bool writeSuccess = false;
            switch (soundInfo.format)
            {
                case SOUND_FORMAT.PCM8:
                    writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<byte>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, verboseLogEnabled, logFile, bw));
                    break;
                case SOUND_FORMAT.PCM16:
                    writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, verboseLogEnabled, logFile, bw));
                    break;
                case SOUND_FORMAT.PCM24:
                    writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<Pcm24>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, verboseLogEnabled, logFile, bw));
                    break;
                case SOUND_FORMAT.PCM32:
                    writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, verboseLogEnabled, logFile, bw));
                    break;
                case SOUND_FORMAT.PCMFLOAT:
                    writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<float>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, verboseLogEnabled, logFile, bw));
                    break;
                default:
                    WriteLogMessage(logFile, "WARNING", "ProcessSubSound", $"Unsupported format detected: {soundInfo.format}. Processing as PCM16 (potentially incorrect).", verboseLogEnabled);
                    Form1.LogMessage($" Warning: Unsupported format {soundInfo.format}, attempting to extract as PCM16.");
                    writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, verboseLogEnabled, logFile, bw));
                    break;
            }

            if (!writeSuccess)
            {
                WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing audio data to WAV file for sub-sound {subSoundIndex}", verboseLogEnabled);
                Form1.LogError($" Error writing audio data to WAV file for sub-sound {subSoundIndex}");
                throw new Exception("Failed to write audio data to WAV file");
            }
        }

        private async Task CreateWavFile(string fullOutputPath, SoundInfo soundInfo, int subSoundIndex, StreamWriter logFile, bool verboseLogEnabled, FMOD.Sound subSound, string baseFileName)
        {
            FileStream wavFile = null;
            BinaryWriter bw = null;
            try
            {
                wavFile = new FileStream(fullOutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
                bw = new BinaryWriter(wavFile, Encoding.UTF8, leaveOpen: true);

                WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"WAV file opened successfully: {fullOutputPath}", verboseLogEnabled);

                if (!WriteWAVHeader(wavFile, soundInfo.sampleRate, soundInfo.channels, soundInfo.soundLengthBytes, soundInfo.bitsPerSample, soundInfo.format))
                {
                    WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing WAV header to file: {fullOutputPath}", verboseLogEnabled);
                    Form1.LogError($" Error writing WAV header to file: {fullOutputPath}");
                    throw new Exception("Failed to write WAV header");
                }
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", "WAV header written successfully", verboseLogEnabled);

                await WriteWavData(subSound, wavFile, soundInfo, subSoundIndex, verboseLogEnabled, logFile, bw);

                WriteLogMessage(logFile, "INFO", "ProcessSubSound", "Sub-sound processing finished successfully", verboseLogEnabled);
                Form1.LogMessage(" Status: Success");
            }
            catch (Exception)
            {
                throw; // Exception is already logged in ProcessSubSound, just re-throw
            }
            finally
            {
                bw?.Close();
                wavFile?.Close();
            }
        }

        static void LogSubSoundInfo(SoundInfo soundInfo)
        {
            Form1.LogMessage($" Name: {soundInfo.subSoundName}");
            Form1.LogMessage($" Channels: {soundInfo.channels}");
            Form1.LogMessage($" Sample Rate: {soundInfo.sampleRate} Hz");
            Form1.LogMessage($" Length: {soundInfo.lengthMs} ms");
        }

        static string GetOutputFilePath(string outputDirectoryPath, string baseFileName, SoundInfo soundInfo, int subSoundIndex)
        {
            string outputFileName = string.IsNullOrEmpty(soundInfo.subSoundName) ? SanitizeFileName($"{baseFileName}_{subSoundIndex}") : SanitizeFileName(soundInfo.subSoundName);
            return Path.Combine(outputDirectoryPath, $"{outputFileName}.wav");
        }


        static void PrepareOutputDirectory(string outputDirectory)
        {
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
                Form1.LogMessage(" Created directory: " + outputDirectory);
            }
        }

        static StreamWriter OpenLogFile(string outputDirectory, string baseFileName, bool verboseLogEnabled)
        {
            if (!verboseLogEnabled) return null;

            string logFilePath = Path.Combine(outputDirectory, "_" + baseFileName + ".log");
            try
            {
                StreamWriter logFile = new StreamWriter(logFilePath, false, Encoding.UTF8);
                WriteLogMessage(logFile, "INFO", "Main", $"Log file opened: {logFilePath}", verboseLogEnabled);
                WriteLogMessage(logFile, "INFO", "Main", $"Processing file: {Path.GetFullPath(baseFileName)}", verboseLogEnabled); // Changed to baseFileName
                Form1.LogMessage(" Log file path: " + logFilePath);
                return logFile;
            }
            catch (Exception ex)
            {
                Form1.LogError($" Error creating log file: {logFilePath} - {ex.Message}");
                return null; // Return null if log file creation fails
            }
        }


        static void CloseLogFile(StreamWriter logFile)
        {
            logFile?.Flush();
            logFile?.Close();
        }


        static void LogProcessStart(int subSoundIndex, int totalSubSounds, StreamWriter logFile, bool verboseLogEnabled)
        {
            if (logFile != null) logFile.WriteLine();
            WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}", verboseLogEnabled);
        }

        static void SeekSubSoundData(FMOD.Sound subSound, int subSoundIndex, StreamWriter logFile, bool verboseLogEnabled)
        {
            CheckFMODResult(subSound.seekData(0), $"FMOD::Sound::seekData failed for sub-sound {subSoundIndex}");
            WriteLogMessage(logFile, "INFO", "ProcessSubSound", "FMOD::Sound::seekData successful", verboseLogEnabled);
        }


        private async Task ProcessSubSound(FMOD.System fmodSystem, FMOD.Sound subSound, int totalSubSounds, string baseFileName, string outputDirectoryPath, bool verboseLogEnabled, StreamWriter logFile, int subSoundIndex)
        {
            LogProcessStart(subSoundIndex, totalSubSounds, logFile, verboseLogEnabled);
            SeekSubSoundData(subSound, subSoundIndex, logFile, verboseLogEnabled);

            SoundInfo soundInfo = GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile);

            string fullOutputPath = GetOutputFilePath(outputDirectoryPath, baseFileName, soundInfo, subSoundIndex);

            Form1.LogMessage($"\r\n Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}:");
            LogSubSoundInfo(soundInfo);


            try
            {
                await CreateWavFile(fullOutputPath, soundInfo, subSoundIndex, logFile, verboseLogEnabled, subSound, baseFileName);
            }
            catch (Exception e)
            {
                WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Exception during sub-sound processing: {e.Message}", verboseLogEnabled);
                Form1.LogError($" Exception during sub-sound processing: {e.Message}");
                throw; // Re-throw the exception to be caught in the batch processing loop
            }
        }

        #endregion

        #region GUI event handlers and functions

        private void Button_AddFiles_Click(object sender, EventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Multiselect = true;
            // Add both *.fsb and *.bank files to the filter
            openFileDialog.Filter = "FSB/Bank Files (*.fsb;*.bank)|*.fsb;*.bank|FSB Files (*.fsb)|*.fsb|Bank Files (*.bank)|*.bank|All files (*.*)|*.*";
            openFileDialog.Title = "Add FSB/*.bank Files";

            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                foreach (string filePath in openFileDialog.FileNames)
                {
                    if (!FileList.Contains(filePath))
                    {
                        FileList.Add(filePath);
                        ListViewItem item = new ListViewItem(Path.GetFileName(filePath));
                        item.SubItems.Add("Pending");
                        item.Tag = filePath;
                        listViewFiles.Items.Add(item);
                    }
                }
            }
        }

        private void Button_AddFolder_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog();
            folderBrowserDialog.Description = "Select folder containing FSB/*.bank files";

            if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
            {
                string folderPath = folderBrowserDialog.SelectedPath;
                // Search for both *.fsb and *.bank files
                string[] fsbFiles = Directory.GetFiles(folderPath, "*.fsb", SearchOption.AllDirectories);
                string[] bankFiles = Directory.GetFiles(folderPath, "*.bank", SearchOption.AllDirectories);
                string[] files = fsbFiles.Concat(bankFiles).ToArray(); // Combine *.fsb and *.bank files

                foreach (string filePath in files)
                {
                    if (!FileList.Contains(filePath))
                    {
                        FileList.Add(filePath);
                        ListViewItem item = new ListViewItem(Path.GetFileName(filePath));
                        item.SubItems.Add("Pending");
                        item.Tag = filePath;
                        listViewFiles.Items.Add(item);
                    }
                }
            }
        }

        private void Button_RemoveSelectedFiles_Click(object sender, EventArgs e)
        {
            if (listViewFiles.SelectedItems.Count > 0)
            {
                foreach (ListViewItem selectedItem in listViewFiles.SelectedItems)
                {
                    string filePath = selectedItem.Tag as string;
                    if (filePath != null)
                    {
                        FileList.Remove(filePath);
                    }
                    listViewFiles.Items.Remove(selectedItem);
                }
            }
        }


        private void Button_ClearFileList_Click(object sender, EventArgs e)
        {
            FileList.Clear();
            listViewFiles.Items.Clear();
        }


        private void RadioButton_OutputDirCustom_CheckedChanged(object sender, EventArgs e)
        {
            textBoxOutputDirPath.Enabled = radioButtonOutputDirCustom.Checked;
            buttonOutputDirBrowse.Enabled = radioButtonOutputDirCustom.Checked;
        }

        private void Button_OutputDirBrowse_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog();
            folderBrowserDialog.Description = "Select output folder";

            if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
            {
                textBoxOutputDirPath.Text = folderBrowserDialog.SelectedPath;
                textBoxOutputDirPath.SelectionStart = textBoxOutputDirPath.TextLength;
            }
        }

        #region *.bank file processing related functions

        private bool FindFSB5Signature(BinaryReader reader)
        {
            long startPosition = reader.BaseStream.Position;
            while (reader.BaseStream.Position < reader.BaseStream.Length - 3) // "FSB5" signature (4 bytes)
            {
                byte[] signature = reader.ReadBytes(4);
                if (Encoding.ASCII.GetString(signature) == "FSB5")
                {
                    reader.BaseStream.Seek(-4, SeekOrigin.Current); // Return stream pointer to the start position of "FSB5" signature
                    return true;
                }
                reader.BaseStream.Seek(-3, SeekOrigin.Current); // Search by moving one byte at a time
            }
            reader.BaseStream.Position = startPosition; // Restore stream pointer to original position if not found (optional)
            return false;
        }


        private List<string> ExtractFSBsFromBankFile(string bankFilePath)
        {
            List<string> tempFsbFiles = new List<string>();
            string baseBankFileName = Path.GetFileNameWithoutExtension(bankFilePath); // *.bank file name (without extension)
            string tempPath = Path.GetTempPath(); // Add temporary folder path

            try
            {
                using (FileStream fileStream = new FileStream(bankFilePath, FileMode.Open, FileAccess.Read))
                using (BinaryReader reader = new BinaryReader(fileStream))
                {
                    int fsbCount = 0;
                    while (FindFSB5Signature(reader))
                    {
                        fsbCount++;
                        string tempFileName; // Declare temporary file name variable

                        if (fsbCount > 1)
                        {
                            // Add sequence number to the file name from the second *.fsb file (prevent file name conflicts)
                            tempFileName = $"{baseBankFileName}_{fsbCount}.fsb";
                        }
                        else
                        {
                            // Use the *.bank file name as is for the first *.fsb file
                            tempFileName = $"{baseBankFileName}.fsb";
                        }

                        // Create temporary *.fsb file path
                        string tempFilePath = Path.Combine(tempPath, tempFileName);

                        tempFsbFiles.Add(tempFilePath);

                        try
                        {
                            using (FileStream tempFsbStream = new FileStream(tempFilePath, FileMode.Create, FileAccess.Write))
                            using (BinaryWriter writer = new BinaryWriter(tempFsbStream))
                            {
                                // Read FSB header information (based on QuickBMS script)
                                string fsbSign = Encoding.ASCII.GetString(reader.ReadBytes(4)); // FSB_SIGN (must always be "FSB5")
                                uint version = reader.ReadUInt32();
                                uint numSamples = reader.ReadUInt32();
                                uint shdrSize = reader.ReadUInt32();
                                uint nameSize = reader.ReadUInt32();
                                uint dataSize = reader.ReadUInt32();

                                // Calculate FSB data size
                                uint fsbFileSize = 0x3C + shdrSize + nameSize + dataSize; // 0x3C = 60 (FSB basic header size)

                                // Read FSB data and write to temporary file
                                reader.BaseStream.Seek(-24, SeekOrigin.Current); // Move back to the header start position (header size: 4 + 4*5 = 24 bytes)
                                byte[] fsbData = reader.ReadBytes((int)fsbFileSize);
                                writer.Write(fsbData);
                            }
                        }
                        catch (Exception ex)
                        {
                            Form1.LogError($" Error creating temporary *.fsb file: {tempFilePath} - {ex.Message}");
                            // Remove from temporary file list and delete if error occurs
                            tempFsbFiles.Remove(tempFilePath);
                            if (File.Exists(tempFilePath))
                            {
                                File.Delete(tempFilePath);
                            }
                            continue; // Process next *.fsb file
                        }
                        // OFFSET update for next *.fsb file search is handled by stream pointer movement in FindFSB5Signature function
                    }
                }
            }
            catch (Exception ex)
            {
                Form1.LogError($" Error processing *.bank file: {bankFilePath} - {ex.Message}");
            }
            return tempFsbFiles;
        }

        #endregion


        private async void Button_BatchExtract_Click(object sender, EventArgs e) // async Task -> async void changed
        {
            if (FileList.Count == 0)
            {
                MessageBox.Show("Please add *.fsb or *.bank files.", "Notification", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string outputDirectoryPath = GetOutputDirectoryPath();
            if (string.IsNullOrEmpty(outputDirectoryPath))
            {
                MessageBox.Show("Please specify the output folder.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool verboseLogEnabled = checkBoxVerboseLog.Checked;
            textBoxLog.Clear();
            UpdateCombinedProgressLabel(0, FileList.Count, 0, 0);
            DisableUIForBatchProcess();


            Form1.LogMessage($"\r\n ===== Batch Extraction Process Started =====\r\n");
            Form1.LogMessage($" Starting processing a total of {FileList.Count} files."); // More natural phrasing


            try
            {
                using (FMODSystem fmodSystem = new FMODSystem())
                {
                    for (int i = 0; i < FileList.Count; i++)
                    {
                        string inputFilePath = FileList[i];
                        await ProcessFile(fmodSystem, inputFilePath, outputDirectoryPath, verboseLogEnabled, i, FileList.Count);
                    }
                }

                UpdateCombinedProgressLabel(FileList.Count, FileList.Count, FileList.Count, FileList.Count);
                Form1.LogMessage($"\r\n\r\n\r\n ===== Batch Extraction Process Completed =====");
                MessageBox.Show($"Processing completed for a total of {FileList.Count} files!", "Notification", MessageBoxButtons.OK, MessageBoxIcon.Information); // More natural phrasing
            }
            catch (Exception ex)
            {
                HandleBatchProcessException(ex);
            }
            finally
            {
                EnableUIForBatchProcess();
            }
        }

        private async Task ProcessFile(FMODSystem fmodSystem, string inputFilePath, string outputDirectoryPath, bool verboseLogEnabled, int fileIndex, int totalFiles)
        {
            string baseFileName = Path.GetFileNameWithoutExtension(inputFilePath);
            string outputDirectory = Path.Combine(outputDirectoryPath, baseFileName);

            UpdateFileStatus(inputFilePath, "Processing...");
            Form1.LogMessage($"\r\n\r\n\r\n --- Processing File ({fileIndex + 1}/{totalFiles}): '{Path.GetFileName(inputFilePath)}' Start ---\r\n"); // More natural phrasing

            StreamWriter logFile = null;
            List<string> currentFileListToProcess = new List<string>();

            try
            {
                currentFileListToProcess = GetFileListToProcess(inputFilePath);
                PrepareOutputDirectory(outputDirectory);
                logFile = OpenLogFile(outputDirectory, baseFileName, verboseLogEnabled);


                foreach (string currentFilePath in currentFileListToProcess)
                {
                    await ProcessCurrentFile(fmodSystem, currentFilePath, outputDirectory, verboseLogEnabled, logFile, baseFileName, fileIndex, totalFiles);
                    DeleteTempFsbFile(currentFilePath);
                }

                UpdateFileStatus(inputFilePath, "Completed");
            }
            catch (Exception ex)
            {
                UpdateFileStatus(inputFilePath, "Error");
                UpdateCombinedProgressLabel(fileIndex + 1, totalFiles, 0, 0);
                Form1.LogError($"\r\n ===== Error during file processing for '{Path.GetFileName(inputFilePath)}' ===== "); // More natural phrasing
                Form1.LogError(" Exception caught: " + ex.Message);
                Form1.LogError("\r\n An error occurred during file processing.");
                Form1.LogMessage($" --- Processing File ({fileIndex + 1}/{totalFiles}): '{Path.GetFileName(inputFilePath)}' Error ---"); // More natural phrasing
                throw; // Re-throw to be caught by BatchExtractClick
            }
            finally
            {
                CloseLogFile(logFile);
                await Task.Delay(50);
            }
        }


        private async Task ProcessCurrentFile(FMODSystem fmodSystem, string currentFilePath, string outputDirectory, bool verboseLogEnabled, StreamWriter logFile, string baseFileName, int fileIndex, int totalFiles)
        {
            using (FMODSound soundWrapper = new FMODSound(fmodSystem.Get(), currentFilePath))
            {
                FMOD.Sound sound = soundWrapper.Get();
                CheckFMODResult(sound.getNumSubSounds(out int numSubSounds), "FMOD::Sound::getNumSubSounds failed");

                if (numSubSounds > 0)
                {
                    UpdateCombinedProgressLabel(fileIndex + 1, totalFiles, 0, numSubSounds);

                    for (int subSoundIndex = 0; subSoundIndex < numSubSounds; ++subSoundIndex)
                    {
                        FMOD.Sound subSound = GetSubSound(sound, subSoundIndex); // Removed using here
                        if (subSound.hasHandle())
                        {
                            await ProcessSubSound(fmodSystem.Get(), subSound, numSubSounds, baseFileName, outputDirectory, verboseLogEnabled, logFile, subSoundIndex);
                            subSound.clearHandle(); // Manually clear handle here, outside using block
                        }
                        else
                        {
                            Form1.LogError($" Error: subSound is invalid after getSubSound for sub-sound {subSoundIndex}");
                        }

                        UpdateCombinedProgressLabel(fileIndex + 1, totalFiles, subSoundIndex + 1, numSubSounds);
                    }

                    UpdateCombinedProgressLabel(fileIndex + 1, totalFiles, numSubSounds, numSubSounds);
                    Form1.LogMessage($"\r\n --- Processing File ({fileIndex + 1}/{totalFiles}): '{Path.GetFileName(currentFilePath)}' Completed ---"); // More natural phrasing
                }
                else
                {
                    HandleNoSubSounds(fileIndex, totalFiles, currentFilePath);
                }
            } // using soundWrapper - Dispose soundWrapper here.
        }


        private FMOD.Sound GetSubSound(FMOD.Sound sound, int subSoundIndex)
        {
            FMOD.Sound subSound = new FMOD.Sound();
            FMOD.RESULT result = sound.getSubSound(subSoundIndex, out subSound);

            if (result != FMOD.RESULT.OK)
            {
                Form1.LogError($" FMOD::Sound::getSubSound failed for sub-sound {subSoundIndex}: {FMOD.Error.String(result)}");
            }
            return subSound; // It is the caller's responsibility to dispose of subSound.
        }


        private void HandleNoSubSounds(int fileIndex, int totalFiles, string currentFilePath)
        {
            UpdateCombinedProgressLabel(fileIndex + 1, totalFiles, 0, 0);
            Form1.LogMessage(" No sub-sounds found in the audio file.");
            UpdateCombinedProgressLabel(fileIndex + 1, totalFiles, 0, 0);
            Form1.LogMessage($" --- Processing File ({fileIndex + 1}/{totalFiles}): '{Path.GetFileName(currentFilePath)}' Completed ---"); // More natural phrasing
        }


        private void DeleteTempFsbFile(string currentFilePath)
        {
            if (IsTempFsbFile(currentFilePath) && File.Exists(currentFilePath))
            {
                try
                {
                    File.Delete(currentFilePath);
                    // LogMessage($" 임시 *.fsb 파일 삭제: {currentFilePath}");
                }
                catch (Exception ex)
                {
                    Form1.LogError($" Error deleting temporary *.fsb file: {currentFilePath} - {ex.Message}");
                }
            }
        }

        private static bool IsTempFsbFile(string filePath)
        {
            return filePath.ToLower().StartsWith(Path.GetTempPath().ToLower());
        }


        private List<string> GetFileListToProcess(string inputFilePath)
        {
            if (inputFilePath.ToLower().EndsWith(".bank"))
            {
                return ExtractFSBsFromBankFile(inputFilePath);
            }
            else
            {
                return new List<string> { inputFilePath };
            }
        }


        private void DisableUIForBatchProcess()
        {
            buttonBatchExtract.Enabled = false;
            listViewFiles.Enabled = false;
            buttonAddFiles.Enabled = false;
            buttonAddFolder.Enabled = false;
            buttonRemoveSelectedFiles.Enabled = false;
            buttonClearFileList.Enabled = false;
            groupBoxOutputDir.Enabled = false;
        }

        private void EnableUIForBatchProcess()
        {
            listViewFiles.Enabled = true;
            buttonBatchExtract.Enabled = true;
            buttonAddFiles.Enabled = true;
            buttonAddFolder.Enabled = true;
            buttonRemoveSelectedFiles.Enabled = true;
            buttonClearFileList.Enabled = true;
            groupBoxOutputDir.Enabled = true;
        }


        private void HandleBatchProcessException(Exception ex)
        {
            UpdateCombinedProgressLabel(0, 0, 0, 0);
            Form1.LogError("\r\n ===== Error during batch processing ===== "); // More natural phrasing
            Form1.LogError(" Exception caught: " + ex.Message);
            Form1.LogError("\r\n An error occurred during the batch processing."); // More natural phrasing
            MessageBox.Show("Error occurred during batch processing!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error); // More natural phrasing
        }


        private string GetOutputDirectoryPath()
        {
            if (radioButtonOutputDirRes.Checked)
            {
                if (FileList.Count > 0)
                {
                    return Path.GetDirectoryName(FileList[0]);
                }
                else
                {
                    return AppDomain.CurrentDomain.BaseDirectory;
                }
            }
            else if (radioButtonOutputDirExe.Checked)
            {
                return AppDomain.CurrentDomain.BaseDirectory;
            }
            else if (radioButtonOutputDirCustom.Checked)
            {
                return textBoxOutputDirPath.Text;
            }
            return string.Empty;
        }


        private void UpdateFileStatus(string filePath, string status)
        {
            foreach (ListViewItem item in listViewFiles.Items)
            {
                if (item.Tag as string == filePath)
                {
                    if (item.SubItems.Count > 1)
                    {
                        item.SubItems[1].Text = status;
                    }
                    return;
                }
            }
        }


        private static void LogMessage(string message)
        {
            if (textBoxLog_static == null) return;

            if (textBoxLog_static.InvokeRequired)
            {
                textBoxLog_static.Invoke(new Action(() => textBoxLog_static.AppendText(message + "\r\n")));
            }
            else
            {
                textBoxLog_static.AppendText(message + "\r\n");
            }
        }

        private static void LogError(string errorMessage)
        {
            Form1.LogMessage("[ERROR] " + errorMessage);
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            radioButtonOutputDirRes.Checked = true;
            textBoxOutputDirPath.Enabled = false;
            buttonOutputDirBrowse.Enabled = false;
            textBoxLog_static = textBoxLog;
            toolStripStatusLabelProgress.Text = "Idle"; // Initial state set to "Idle"
            UpdateCombinedProgressLabel(0, 0, 0, 0); // Set initial progress status on Form_Load
        }


        private void UpdateCombinedProgressLabel(int currentFile, int totalFiles, int currentSubSound, int totalSubSounds)
        {
            if (toolStripStatusLabelProgress.Owner.InvokeRequired)
            {
                toolStripStatusLabelProgress.Owner.Invoke(new Action(() =>
                {
                    toolStripStatusLabelProgress.Text = GetProgressText(currentFile, totalFiles, currentSubSound, totalSubSounds);
                }));
            }
            else
            {
                toolStripStatusLabelProgress.Text = GetProgressText(currentFile, totalFiles, currentSubSound, totalSubSounds);
            }
        }

        private string GetProgressText(int currentFile, int totalFiles, int currentSubSound, int totalSubSounds)
        {
            if (currentFile == 0 && totalFiles == 0)
            {
                return "Idle";
            }
            else if ((currentFile == totalFiles) & (currentSubSound == totalSubSounds))
            {
                return "Completed";
            }
            else
            {
                return $"Processing (File: {currentFile}/{totalFiles}, Sub Sound: {currentSubSound}/{totalSubSounds})"; // More natural phrasing
            }
        }


        #region Drag and Drop Functionality (for listViewFiles only)

        private void listViewFiles_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
        }

        private async void listViewFiles_DragDrop(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);

            if (files != null)
            {
                foreach (string filePath in files)
                {
                    // Check for *.fsb or *.bank file extensions
                    if (File.Exists(filePath) && (filePath.ToLower().EndsWith(".fsb") || filePath.ToLower().EndsWith(".bank")))
                    {
                        if (!FileList.Contains(filePath))
                        {
                            FileList.Add(filePath);
                            ListViewItem item = new ListViewItem(Path.GetFileName(filePath));
                            item.SubItems.Add("Pending");
                            item.Tag = filePath;
                            listViewFiles.Items.Add(item);
                        }
                    }
                    else if (Directory.Exists(filePath))
                    {
                        // Search for both *.fsb and *.bank files
                        string[] fsbFiles = Directory.GetFiles(filePath, "*.fsb", SearchOption.AllDirectories);
                        string[] bankFiles = Directory.GetFiles(filePath, "*.bank", SearchOption.AllDirectories);
                        string[] allFiles = fsbFiles.Concat(bankFiles).ToArray();

                        foreach (string FilePath in allFiles)
                        {
                            if (!FileList.Contains(FilePath))
                            {
                                FileList.Add(FilePath);
                                ListViewItem item = new ListViewItem(Path.GetFileName(FilePath));
                                item.SubItems.Add("Pending");
                                item.Tag = FilePath;
                                listViewFiles.Items.Add(item);
                            }
                        }
                    }
                }
            }
        }

        #endregion

        #region Menu event handlers

        private void 끝내기ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Application.Exit();
        }

        private void 도움말ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            HelpForm helpForm = new HelpForm(); // Create HelpForm instance
            helpForm.Show(); // Show help window in non-modal way
        }

        private void 정보ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            MessageBox.Show("FSB/BANK Extractor GUI\n\n\n" +
                            "Version: 1.0\n\n" +
                            "Developer: GitHub IZH318\n\n" +
                            "Using FMOD Studio API version 2.02.26\n" +
                            " - Studio API minor release (build 148250)\n\n\n" +
                            "© 2025 IZH318. All rights reserved.", "Program Information");
        }

        #endregion

        #region ListView Double Click Event Handler (View *.fsb file information)

        private void listViewFiles_DoubleClick(object sender, EventArgs e)
        {
            if (listViewFiles.SelectedItems.Count > 0)
            {
                ListViewItem selectedItem = listViewFiles.SelectedItems[0];
                string FilePath = selectedItem.Tag as string;

                if (FilePath != null)
                {
                    string extension = Path.GetExtension(FilePath).ToLower();

                    if (extension == ".bank")
                    {
                        // When *.bank file is double-clicked
                        List<string> fsbFilesToDelete = ExtractFSBsFromBankFile(FilePath); // Get list of temporary *.fsb files
                        List<string> fsbFilesToShow = new List<string>(fsbFilesToDelete); // Copy list to delete (list to pass to UI)

                        if (fsbFilesToDelete.Count > 0)
                        {
                            // When *.fsb files are extracted from *.bank file
                            string firstFsbFilePath = fsbFilesToShow[0]; // Path of the first *.fsb file (file to display in UI)

                            using (FSBDetailsForm detailsForm = new FSBDetailsForm()) // Use using block (recommended for IDisposable pattern)
                            {
                                detailsForm.ShowLoadingLabel();
                                detailsForm.Text = $"{Path.GetFileName(FilePath)} File Information";
                                detailsForm.LoadFSBInfo(firstFsbFilePath);

                                detailsForm.ShowDialog(); // **Show as Modal Dialog** - Important!

                                // Delete temporary *.fsb files after FSBDetailsForm is closed
                                foreach (string tempFilePath in fsbFilesToDelete)
                                {
                                    try
                                    {
                                        if (File.Exists(tempFilePath))
                                        {
                                            File.Delete(tempFilePath);
                                            // LogMessage($"Delete temporary *.fsb file: {tempFilePath}"); // Log if needed
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        // LogError($"Error deleting temporary *.fsb file: {tempFilePath} - {ex.Message}"); // Log error if needed
                                        MessageBox.Show($"Error occurred while deleting temporary *.fsb file: {tempFilePath} - {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error); // Notify user of error (optional)
                                    }
                                }
                            } // End of using block (detailsForm.Dispose() is called)
                        }
                        else
                        {
                            // When *.fsb files are not extracted from *.bank file
                            MessageBox.Show("*.fsb files not found in *.bank file.", "Notification", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                    }
                    else if (extension == ".fsb")
                    {
                        // When *.fsb file is double-clicked (keep existing logic)
                        FSBDetailsForm detailsForm = new FSBDetailsForm();
                        detailsForm.ShowLoadingLabel();
                        detailsForm.Text = $"{Path.GetFileName(FilePath)} File Information";
                        detailsForm.Show(); // Show as Non-modal (keep existing method)

                        detailsForm.LoadFSBInfo(FilePath);
                    }
                }
            }
        }

        #endregion


        // static member variable added (used in LogMessage)
        private static TextBox textBoxLog_static;
    }
}
#endregion