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
        private List<string> FileList = new List<string>(); // *.fsb 파일 목록

        public Form1()
        {
            InitializeComponent();

            this.listViewFiles.DragEnter += new DragEventHandler(listViewFiles_DragEnter);
            this.listViewFiles.DragDrop += new DragEventHandler(listViewFiles_DragDrop);
            this.listViewFiles.DoubleClick += new EventHandler(listViewFiles_DoubleClick); // 더블클릭 이벤트 핸들러 연결
        }

        #region Constants 클래스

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

        #region FMOD 관련 클래스 (FMODSystem, FMODSound)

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
            internal static bool WriteAudioDataChunk<T>(FMOD.Sound subSound, Stream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile, BinaryWriter bw) where T : struct
            {
                ++chunkCount; // Increment chunk counter before processing current chunk
                uint totalBytesRead = 0; // Initialize total bytes read counter
                int sampleSize = Marshal.SizeOf(typeof(T)); // Gets the size of the data type T in bytes
                uint bytesToRead; // Variable to store number of bytes to read in each chunk
                IntPtr bufferPtr = IntPtr.Zero; // Initialize buffer pointer to IntPtr.Zero

                try
                {
                    while (totalBytesRead < soundLengthBytes) // Loop until all sound data is read
                    {
                        bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead); // Determine bytes to read for this chunk, ensuring not to exceed the remaining sound length or the maximum chunk size.
                        bufferPtr = Marshal.AllocHGlobal((int)bytesToRead); // Allocate unmanaged memory for the buffer

                        FMOD.RESULT fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out uint bytesRead); // Read data from FMOD sub-sound into buffer

                        if (fmodSystemResult != FMOD.RESULT.OK) // Checks if reading data was successful
                        {
                            WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Reading chunk {chunkCount} - Bytes to read: {bytesToRead}", verboseLogEnabled); // Logs chunk read attempt (INFO level)
                            WriteLogMessage(logFile, "ERROR", "WriteAudioDataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount}: {FMOD.Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled); // Logs FMOD error (ERROR level)
                            Form1.LogError($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}"); // Prints error to Console.Error (in Form1 context, LogError is used)
                            return false; // Return false to indicate failure
                        }

                        byte[] byteBuffer = new byte[bytesRead]; // Create a byte array buffer to copy data to
                        Marshal.Copy(bufferPtr, byteBuffer, 0, byteBuffer.Length); // Copy data from unmanaged buffer to managed byte array

                        if (typeof(T) == typeof(byte)) // Handle byte (PCM8) data
                        {
                            bw.Write(byteBuffer, 0, (int)bytesRead); // Write byte buffer directly to BinaryWriter
                        }
                        else if (typeof(T) == typeof(short)) // Handle short (PCM16) data
                        {
                            for (int i = 0; i < bytesRead; i += sampleSize) // Iterate through byte buffer in sample-sized steps (byte-based iteration for integer PCM)
                            {
                                bw.Write(BitConverter.ToInt16(byteBuffer, i)); // Convert byte chunk to short and write to BinaryWriter
                            }
                        }
                        else if (typeof(T) == typeof(int)) // Handle int (PCM32) data
                        {
                            for (int i = 0; i < bytesRead; i += sampleSize) // Iterate through byte buffer in sample-sized steps (byte-based iteration for integer PCM)
                            {
                                bw.Write(BitConverter.ToInt32(byteBuffer, i)); // Convert byte chunk to int and write to BinaryWriter
                            }
                        }
                        else if (typeof(T) == typeof(float)) // Handle float (PCMFLOAT) data
                        {
                            for (int i = 0; i < bytesRead / sampleSize; ++i) // Iterate through samples (sample-based iteration for PCMFLOAT)
                            {
                                float sampleValue = BitConverter.ToSingle(byteBuffer, i * sampleSize); // Convert byte chunk to a single float sample

                                // ** Clipping Prevention Logic for PCMFLOAT **
                                // Check for and handle upper/lower clipping for PCMFLOAT
                                if (sampleValue > 1.0f)
                                {
                                    if (verboseLogEnabled) // Verbose logging enabled, log upper bound clipping
                                    {
                                        WriteLogMessage(logFile, "WARNING", "WriteAudioDataChunk", $"PCMFLOAT clipping occurred (upper bound): original value={sampleValue}, limited value=1.0", verboseLogEnabled); // Log upper clipping event
                                    }
                                    sampleValue = 1.0f; // Apply upper clipping limit to prevent distortion
                                }
                                // Check for and handle upper/lower clipping for PCMFLOAT
                                else if (sampleValue < -1.0f)
                                {
                                    if (verboseLogEnabled) // Verbose logging enabled, log lower bound clipping
                                    {
                                        WriteLogMessage(logFile, "WARNING", "WriteAudioDataChunk", $"PCMFLOAT clipping occurred (lower bound): original value={sampleValue}, limited value=-1.0", verboseLogEnabled); // Log lower clipping event
                                    }
                                    sampleValue = -1.0f; // Apply lower clipping limit to prevent distortion
                                }

                                bw.Write(sampleValue); // Write the (possibly clipped) float sample to the WAV file
                            }
                        }
                        else if (typeof(T) == typeof(Pcm24)) // Handle Pcm24 (PCM24) data - special handling for 24-bit PCM
                        {
                            for (int i = 0; i < bytesRead; i += 3) // Iterate through byte buffer in 3-byte steps (24-bit samples)
                            {
                                if (i + 2 < byteBuffer.Length) // IndexOutOfRangeException 방지 - already present in original code.
                                {
                                    bw.Write(byteBuffer[i]);     // Write the first byte of the 24-bit sample
                                    bw.Write(byteBuffer[i + 1]); // Write the second byte of the 24-bit sample
                                    bw.Write(byteBuffer[i + 2]); // Write the third byte of the 24-bit sample
                                }
                            }
                        }
                        else // Unsupported data type
                        {
                            Form1.LogError("Unsupported type"); // Prints error to Form1's log (in Form1 context, LogError is used)
                            return false; // Return false to indicate failure
                        }

                        totalBytesRead += bytesRead; // Update total bytes read counter
                    }

                    return true; // Return true to indicate success after writing all data chunks
                }
                finally // Ensure unmanaged memory is freed even if exceptions occur
                {
                    if (bufferPtr != IntPtr.Zero) // Check if buffer pointer is valid
                    {
                        Marshal.FreeHGlobal(bufferPtr); // Free allocated unmanaged memory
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

        public static void CheckFMODResult(FMOD.RESULT result, string message) // public static 변경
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
                await logFile.FlushAsync(); // 비동기 Flush 사용
            }
        }

        static void WriteLogMessage(StreamWriter logFile, string level, string functionName, string message, bool verboseLogEnabled, RESULT errorCode = RESULT.OK)
        {
            if (logFile != null && verboseLogEnabled)
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                logFile.WriteLine($"[{timestamp}] [{level}] [{functionName}] {message}{(errorCode != RESULT.OK ? $" (Error code: {errorCode})" : "")}");
                logFile.Flush(); // 동기 Flush 유지 (UI 스레드에서 호출될 가능성 고려)
            }
        }

        public static SoundInfo GetSoundInfo(FMOD.Sound subSound, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile) // public static 변경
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

        static async Task ProcessSubSound(FMOD.System fmodSystem, FMOD.Sound subSound, int totalSubSounds, string baseFileName, string outputDirectoryPath, bool verboseLogEnabled, StreamWriter logFile, int subSoundIndex)
        {
            logFile?.WriteLine();
            WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}", verboseLogEnabled);
            CheckFMODResult(subSound.seekData(0), $"FMOD::Sound::seekData failed for sub-sound {subSoundIndex}");
            WriteLogMessage(logFile, "INFO", "ProcessSubSound", "FMOD::Sound::seekData successful", verboseLogEnabled);

            SoundInfo soundInfo = GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile);

            string outputFileName = string.IsNullOrEmpty(soundInfo.subSoundName) ? SanitizeFileName($"{baseFileName}_{subSoundIndex}") : SanitizeFileName(soundInfo.subSoundName);
            string fullOutputPath = Path.Combine(outputDirectoryPath, $"{outputFileName}.wav");

            Form1.LogMessage($" Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}:");
            Form1.LogMessage($" Name: {soundInfo.subSoundName}");
            Form1.LogMessage($" Channels: {soundInfo.channels}");
            Form1.LogMessage($" Sample Rate: {soundInfo.sampleRate} Hz");
            Form1.LogMessage($" Length: {soundInfo.lengthMs} ms");

            FileStream wavFile = null;
            BinaryWriter bw = null;

            try
            {
                wavFile = new FileStream(fullOutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
                bw = new BinaryWriter(wavFile, Encoding.UTF8, leaveOpen: true);

                if (logFile != null)
                {
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"WAV file opened successfully: {fullOutputPath}", verboseLogEnabled);
                }

                if (!WriteWAVHeader(wavFile, soundInfo.sampleRate, soundInfo.channels, soundInfo.soundLengthBytes, soundInfo.bitsPerSample, soundInfo.format))
                {
                    if (logFile != null)
                    {
                        WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing WAV header to file: {fullOutputPath}", verboseLogEnabled);
                    }
                    Form1.LogError($" Error writing WAV header to file: {fullOutputPath}");
                    throw new Exception("Failed to write WAV header");
                }
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", "WAV header written successfully", verboseLogEnabled);

                int chunkCount = 0;
                bool writeSuccess = false;

                switch (soundInfo.format)
                {
                    case SOUND_FORMAT.PCM8:
                        writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<byte>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw));
                        break;
                    case SOUND_FORMAT.PCM16:
                        writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw));
                        break;
                    case SOUND_FORMAT.PCM24:
                        writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<Pcm24>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw));
                        break;
                    case SOUND_FORMAT.PCM32:
                        writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw));
                        break;
                    case SOUND_FORMAT.PCMFLOAT:
                        writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<float>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw));
                        break;
                    default:
                        if (logFile != null)
                        {
                            WriteLogMessage(logFile, "WARNING", "ProcessSubSound", $"Unsupported format detected: {soundInfo.format}. Processing as PCM16 (potentially incorrect).", verboseLogEnabled);
                        }
                        Form1.LogMessage($" Warning: Unsupported format {soundInfo.format}, attempting to extract as PCM16.");
                        writeSuccess = await Task.Run(() => AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw));
                        break;
                }

                if (!writeSuccess)
                {
                    if (logFile != null)
                    {
                        WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing audio data to WAV file for sub-sound {subSoundIndex}", verboseLogEnabled);
                    }
                    Form1.LogError($" Error writing audio data to WAV file for sub-sound {subSoundIndex}");
                    throw new Exception("Failed to write audio data to WAV file");
                }

                if (logFile != null)
                {
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", "Sub-sound processing finished successfully", verboseLogEnabled);
                }
                Form1.LogMessage(" Status: Success");
                Form1.LogMessage("");
            }
            catch (Exception e)
            {
                if (logFile != null)
                {
                    WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Exception during sub-sound processing: {e.Message}", verboseLogEnabled);
                }
                Form1.LogError($" Exception during sub-sound processing: {e.Message}");
                throw;
            }
            finally
            {
                bw?.Close();
                wavFile?.Close();
            }
        }

        #endregion

        #region GUI 이벤트 핸들러 및 함수

        private void Button_AddFiles_Click(object sender, EventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Multiselect = true;
            // *.fsb 파일과 *.bank 파일 모두 필터에 추가
            openFileDialog.Filter = "FSB/Bank Files (*.fsb;*.bank)|*.fsb;*.bank|FSB Files (*.fsb)|*.fsb|Bank Files (*.bank)|*.bank|All files (*.*)|*.*";
            openFileDialog.Title = "FSB/*.bank 파일 추가";

            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                foreach (string filePath in openFileDialog.FileNames)
                {
                    if (!FileList.Contains(filePath))
                    {
                        FileList.Add(filePath);
                        ListViewItem item = new ListViewItem(Path.GetFileName(filePath));
                        item.SubItems.Add("대기");
                        item.Tag = filePath;
                        listViewFiles.Items.Add(item);
                    }
                }
            }
        }

        private void Button_AddFolder_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog();
            folderBrowserDialog.Description = "FSB/*.bank 파일이 있는 폴더 선택";

            if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
            {
                string folderPath = folderBrowserDialog.SelectedPath;
                // *.fsb 파일과 *.bank 파일 모두 검색
                string[] fsbFiles = Directory.GetFiles(folderPath, "*.fsb", SearchOption.AllDirectories);
                string[] bankFiles = Directory.GetFiles(folderPath, "*.bank", SearchOption.AllDirectories);
                string[] files = fsbFiles.Concat(bankFiles).ToArray(); // *.fsb 파일과 *.bank 파일을 합침

                foreach (string filePath in files)
                {
                    if (!FileList.Contains(filePath))
                    {
                        FileList.Add(filePath);
                        ListViewItem item = new ListViewItem(Path.GetFileName(filePath));
                        item.SubItems.Add("대기");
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
            folderBrowserDialog.Description = "출력 폴더 선택";

            if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
            {
                textBoxOutputDirPath.Text = folderBrowserDialog.SelectedPath;
                textBoxOutputDirPath.SelectionStart = textBoxOutputDirPath.TextLength;
            }
        }

        #region *.bank 파일 처리 관련 함수

        private bool FindFSB5Signature(BinaryReader reader)
        {
            long startPosition = reader.BaseStream.Position;
            while (reader.BaseStream.Position < reader.BaseStream.Length - 3) // "FSB5" 시그니처 (4 bytes)
            {
                byte[] signature = reader.ReadBytes(4);
                if (Encoding.ASCII.GetString(signature) == "FSB5")
                {
                    reader.BaseStream.Seek(-4, SeekOrigin.Current); // "FSB5" 시그니처 시작 위치로 스트림 포인터 되돌리기
                    return true;
                }
                reader.BaseStream.Seek(-3, SeekOrigin.Current); // 한 바이트씩 이동하며 검색
            }
            reader.BaseStream.Position = startPosition; // 찾지 못했을 경우, 원래 위치로 스트림 포인터 복원 (선택 사항)
            return false;
        }


        private List<string> ExtractFSBsFromBankFile(string bankFilePath)
        {
            List<string> tempFsbFiles = new List<string>();
            string baseBankFileName = Path.GetFileNameWithoutExtension(bankFilePath); // *.bank 파일 이름 (확장자 제외)
            string tempPath = Path.GetTempPath(); // 임시 폴더 경로 추가

            try
            {
                using (FileStream fileStream = new FileStream(bankFilePath, FileMode.Open, FileAccess.Read))
                using (BinaryReader reader = new BinaryReader(fileStream))
                {
                    int fsbCount = 0;
                    while (FindFSB5Signature(reader))
                    {
                        fsbCount++;
                        string tempFileName; // 임시 파일 이름 변수 선언

                        if (fsbCount > 1)
                        {
                            // 두 번째 *.fsb 파일부터는 순번을 파일 이름에 추가 (파일 이름 충돌 방지)
                            tempFileName = $"{baseBankFileName}_{fsbCount}.fsb";
                        }
                        else
                        {
                            // 첫 번째 *.fsb 파일은 *.bank 파일 이름 그대로 사용
                            tempFileName = $"{baseBankFileName}.fsb";
                        }

                        // 임시 *.fsb 파일 경로 생성
                        string tempFilePath = Path.Combine(tempPath, tempFileName);

                        tempFsbFiles.Add(tempFilePath);

                        try
                        {
                            using (FileStream tempFsbStream = new FileStream(tempFilePath, FileMode.Create, FileAccess.Write))
                            using (BinaryWriter writer = new BinaryWriter(tempFsbStream))
                            {
                                // FSB 헤더 정보 읽기 (QuickBMS 스크립트 기반)
                                string fsbSign = Encoding.ASCII.GetString(reader.ReadBytes(4)); // FSB_SIGN (항상 "FSB5" 여야 함)
                                uint version = reader.ReadUInt32();
                                uint numSamples = reader.ReadUInt32();
                                uint shdrSize = reader.ReadUInt32();
                                uint nameSize = reader.ReadUInt32();
                                uint dataSize = reader.ReadUInt32();

                                // FSB 데이터 크기 계산
                                uint fsbFileSize = 0x3C + shdrSize + nameSize + dataSize; // 0x3C = 60 (FSB 기본 헤더 크기)

                                // FSB 데이터 읽고 임시 파일에 쓰기
                                reader.BaseStream.Seek(-24, SeekOrigin.Current); // 헤더 시작 위치로 다시 이동 (헤더 크기: 4 + 4*5 = 24 bytes)
                                byte[] fsbData = reader.ReadBytes((int)fsbFileSize);
                                writer.Write(fsbData);
                            }
                        }
                        catch (Exception ex)
                        {
                            Form1.LogError($"임시 *.fsb 파일 생성 중 오류 발생: {tempFilePath} - {ex.Message}");
                            // 오류 발생 시 임시 파일 목록에서 제거하고 삭제
                            tempFsbFiles.Remove(tempFilePath);
                            if (File.Exists(tempFilePath))
                            {
                                File.Delete(tempFilePath);
                            }
                            continue; // 다음 *.fsb 파일 처리
                        }
                        // 다음 *.fsb 파일 검색을 위해 OFFSET 업데이트는 FindFSB5Signature 함수에서 스트림 포인터 이동으로 처리됨
                    }
                }
            }
            catch (Exception ex)
            {
                Form1.LogError($"*.bank 파일 처리 중 오류 발생: {bankFilePath} - {ex.Message}");
            }
            return tempFsbFiles;
        }

        #endregion


        private async void Button_BatchExtract_Click(object sender, EventArgs e)
        {
            if (FileList.Count == 0)
            {
                MessageBox.Show("*.fsb 또는 *.*.bank 파일을 추가해주세요.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string outputDirectoryPath = GetOutputDirectoryPath();
            if (string.IsNullOrEmpty(outputDirectoryPath))
            {
                MessageBox.Show("출력 폴더를 지정해 주세요.", "오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool verboseLogEnabled = checkBoxVerboseLog.Checked;
            textBoxLog.Clear();
            UpdateCombinedProgressLabel(0, FileList.Count, 0, 0);
            buttonBatchExtract.Enabled = false;

            listViewFiles.Enabled = false;
            buttonAddFiles.Enabled = false;
            buttonAddFolder.Enabled = false;
            buttonRemoveSelectedFiles.Enabled = false;
            buttonClearFileList.Enabled = false;
            groupBoxOutputDir.Enabled = false;


            Form1.LogMessage($"\r\n ===== 작업 시작 =====\r\n");
            Form1.LogMessage($" 총 {FileList.Count}개의 파일 작업 시작"); // 파일 종류 무관하게 표시


            try
            {
                using (FMODSystem fmodSystem = new FMODSystem())
                {
                    for (int i = 0; i < FileList.Count; i++)
                    {
                        string inputFilePath = FileList[i];
                        string baseFileName = Path.GetFileNameWithoutExtension(inputFilePath);
                        string outputDirectory = Path.Combine(outputDirectoryPath, baseFileName);

                        UpdateFileStatus(inputFilePath, "처리 중...");
                        Form1.LogMessage($"\r\n\r\n\r\n --- 파일 ({i + 1}/{FileList.Count}): '{Path.GetFileName(inputFilePath)}' 처리 시작 ---\r\n");

                        StreamWriter logFile = null;
                        List<string> currentFileListToProcess = new List<string>(); // 현재 처리할 파일 목록 (FSB 또는 Bank에서 추출된 임시 FSB)

                        try
                        {
                            // 파일 종류에 따라 처리 분기
                            if (inputFilePath.ToLower().EndsWith(".bank"))
                            {
                                currentFileListToProcess = ExtractFSBsFromBankFile(inputFilePath); // *.bank 파일에서 FSB 추출
                            }
                            else
                            {
                                currentFileListToProcess.Add(inputFilePath); // *.fsb 파일은 그대로 처리 목록에 추가
                            }


                            foreach (string currentFilePath in currentFileListToProcess) // 추출된 FSB 또는 원본 *.fsb 파일 목록 순회
                            {
                                using (FMODSound soundWrapper = new FMODSound(fmodSystem.Get(), currentFilePath)) // currentFilePath 사용
                                {
                                    FMOD.Sound sound = soundWrapper.Get();
                                    CheckFMODResult(sound.getNumSubSounds(out int numSubSounds), "FMOD::Sound::getNumSubSounds failed");

                                    if (numSubSounds > 0)
                                    {
                                        UpdateCombinedProgressLabel(i + 1, FileList.Count, 0, numSubSounds); // 파일 진행률 업데이트, Sub-Sound 진행률 초기화

                                        if (!Directory.Exists(outputDirectory))
                                        {
                                            Directory.CreateDirectory(outputDirectory);
                                            Form1.LogMessage(" Created directory: " + outputDirectory);
                                        }

                                        string logFilePath = "";

                                        if (verboseLogEnabled)
                                        {
                                            logFilePath = Path.Combine(outputDirectory, "_" + baseFileName + ".log");
                                            try
                                            {
                                                logFile = new StreamWriter(logFilePath, false, Encoding.UTF8);
                                                await WriteLogMessageAsync(logFile, "INFO", "Main", $"Log file opened: {logFilePath}", verboseLogEnabled);
                                                await WriteLogMessageAsync(logFile, "INFO", "Main", $"Processing file: {Path.GetFullPath(inputFilePath)}", verboseLogEnabled);
                                                Form1.LogMessage(" Log file path: " + logFilePath);
                                            }
                                            catch (Exception ex)
                                            {
                                                Form1.LogError($"Error creating log file: {logFilePath} - {ex.Message}");
                                                verboseLogEnabled = false;
                                                logFile = null;
                                            }
                                        }

                                        Form1.LogMessage("");

                                        for (int subSoundIndex = 0; subSoundIndex < numSubSounds; ++subSoundIndex)
                                        {
                                            FMOD.Sound subSound = new FMOD.Sound();
                                            FMOD.RESULT result = sound.getSubSound(subSoundIndex, out subSound);

                                            if (result != FMOD.RESULT.OK)
                                            {
                                                Form1.LogError($" FMOD::Sound::getSubSound failed for sub-sound {subSoundIndex}: {FMOD.Error.String(result)}");
                                                continue;
                                            }

                                            if (result == FMOD.RESULT.OK)
                                            {
                                                await ProcessSubSound(fmodSystem.Get(), subSound, numSubSounds, baseFileName, outputDirectory, verboseLogEnabled, logFile, subSoundIndex);
                                                subSound.clearHandle();
                                            }
                                            else
                                            {
                                                Form1.LogError($"Error: subSound is invalid after getSubSound for sub-sound {subSoundIndex}");
                                            }

                                            UpdateCombinedProgressLabel(i + 1, FileList.Count, subSoundIndex + 1, numSubSounds);
                                        }

                                        UpdateCombinedProgressLabel(i + 1, FileList.Count, numSubSounds, numSubSounds);
                                        Form1.LogMessage($" --- 파일 ({i + 1}/{FileList.Count}): '{Path.GetFileName(currentFilePath)}' 처리 완료 ---"); // currentFilePath 파일명 표시
                                    }
                                    else
                                    {
                                        UpdateCombinedProgressLabel(i + 1, FileList.Count, 0, 0);
                                        Form1.LogMessage(" No sub-sounds found in the audio file.");
                                        UpdateCombinedProgressLabel(i + 1, FileList.Count, 0, 0);
                                        Form1.LogMessage($" --- 파일 ({i + 1}/{FileList.Count}): '{Path.GetFileName(currentFilePath)}' 처리 완료 ---"); // currentFilePath 파일명 표시
                                    }
                                }

                                // 임시 *.fsb 파일 삭제 (*.bank 파일에서 추출된 경우)
                                if (currentFilePath.ToLower().StartsWith(Path.GetTempPath().ToLower()) && File.Exists(currentFilePath))
                                {
                                    try
                                    {
                                        File.Delete(currentFilePath);
                                        // LogMessage($" 임시 *.fsb 파일 삭제: {currentFilePath}");
                                    }
                                    catch (Exception ex)
                                    {
                                        Form1.LogError($"임시 *.fsb 파일 삭제 오류: {currentFilePath} - {ex.Message}");
                                    }
                                }
                            } // foreach (string currentFilePath in currentFileListToProcess) 종료


                            UpdateFileStatus(inputFilePath, "완료");
                        }
                        catch (Exception ex)
                        {
                            UpdateFileStatus(inputFilePath, "오류");
                            UpdateCombinedProgressLabel(i + 1, FileList.Count, 0, 0);
                            Form1.LogError($"\r\n===== 파일 '{Path.GetFileName(inputFilePath)}' 처리 중 오류 발생 ===== ");
                            Form1.LogError(" Exception caught: " + ex.Message);
                            Form1.LogError("\r\n파일 작업 중 오류가 발생했습니다.");
                            Form1.LogMessage($" --- 파일 ({i + 1}/{FileList.Count}): '{Path.GetFileName(inputFilePath)}' 처리 오류 ---");
                        }
                        finally
                        {
                            if (logFile != null)
                            {
                                await logFile.FlushAsync();
                                logFile.Close();
                            }
                            await Task.Delay(50);
                        }
                    }
                }

                UpdateCombinedProgressLabel(FileList.Count, FileList.Count, FileList.Count, FileList.Count);
                Form1.LogMessage($"\r\n\r\n\r\n ===== 작업 완료 =====");
                MessageBox.Show($"총 {FileList.Count}개의 파일 작업 완료!", "알림", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                UpdateCombinedProgressLabel(0, 0, 0, 0);
                Form1.LogError("\r\n===== 작업 중 오류 발생 ===== ");
                Form1.LogError(" Exception caught: " + ex.Message);
                Form1.LogError("\r\n작업 중 오류가 발생했습니다.");
                MessageBox.Show("작업 중 오류 발생!", "오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                listViewFiles.Enabled = true;
                buttonBatchExtract.Enabled = true;
                buttonAddFiles.Enabled = true;
                buttonAddFolder.Enabled = true;
                buttonRemoveSelectedFiles.Enabled = true;
                buttonClearFileList.Enabled = true;
                groupBoxOutputDir.Enabled = true;
            }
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
            toolStripStatusLabelProgress.Text = "대기중"; // 초기 상태 "대기중"으로 설정
            UpdateCombinedProgressLabel(0, 0, 0, 0); // Form_Load 시 초기 진행률 상태 설정
        }


        private void UpdateCombinedProgressLabel(int currentFile, int totalFiles, int currentSubSound, int totalSubSounds) // 새로운 통합 진행률 표시 함수
        {
            if (toolStripStatusLabelProgress.Owner.InvokeRequired)
            {
                toolStripStatusLabelProgress.Owner.Invoke(new Action(() =>
                {
                    string progressText;
                    if (currentFile == 0 && totalFiles == 0) // 초기 상태 또는 오류 상태
                    {
                        progressText = "대기중"; // 또는 "오류" 등 상황에 맞는 텍스트 설정
                    }
                    else if ((currentFile == totalFiles) & (currentSubSound == totalSubSounds)) // 모든 파일 처리 완료
                    {
                        progressText = "완료";
                    }
                    else // 작업 중
                    {
                        progressText = $"작업중 (파일: {currentFile}/{totalFiles}, 서브 사운드: {currentSubSound}/{totalSubSounds})";
                    }
                    toolStripStatusLabelProgress.Text = progressText;
                }));
            }
            else
            {
                string progressText;
                if (currentFile == 0 && totalFiles == 0) // 초기 상태 또는 오류 상태
                {
                    progressText = "대기중"; // 또는 "오류" 등 상황에 맞는 텍스트 설정
                }
                else if ((currentFile == totalFiles) & (currentSubSound == totalSubSounds)) // 모든 파일 처리 완료
                {
                    progressText = "완료";
                }
                else // 작업 중
                {
                    progressText = $"작업중 (파일: {currentFile}/{totalFiles}, 서브 사운드: {currentSubSound}/{totalSubSounds})";
                }
                toolStripStatusLabelProgress.Text = progressText;
            }
        }

        #region 드래그 앤 드롭 기능 (listViewFiles 전용)

        private void listViewFiles_DragEnter(object sender, DragEventArgs e) // 이벤트 핸들러 이름 변경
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
                    // *.fsb 파일 또는 *.bank 파일 확장자 확인
                    if (File.Exists(filePath) && (filePath.ToLower().EndsWith(".fsb") || filePath.ToLower().EndsWith(".bank")))
                    {
                        if (!FileList.Contains(filePath))
                        {
                            FileList.Add(filePath);
                            ListViewItem item = new ListViewItem(Path.GetFileName(filePath));
                            item.SubItems.Add("대기");
                            item.Tag = filePath;
                            listViewFiles.Items.Add(item);
                        }
                    }
                    else if (Directory.Exists(filePath))
                    {
                        // *.fsb 파일과 *.bank 파일 모두 검색
                        string[] fsbFiles = Directory.GetFiles(filePath, "*.fsb", SearchOption.AllDirectories);
                        string[] bankFiles = Directory.GetFiles(filePath, "*.bank", SearchOption.AllDirectories);
                        string[] allFiles = fsbFiles.Concat(bankFiles).ToArray();

                        foreach (string FilePath in allFiles)
                        {
                            if (!FileList.Contains(FilePath))
                            {
                                FileList.Add(FilePath);
                                ListViewItem item = new ListViewItem(Path.GetFileName(FilePath));
                                item.SubItems.Add("대기");
                                item.Tag = FilePath;
                                listViewFiles.Items.Add(item);
                            }
                        }
                    }
                }
            }
        }

        #endregion

        #region 메뉴 이벤트 핸들러

        private void 끝내기ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Application.Exit();
        }

        private void 도움말ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            HelpForm helpForm = new HelpForm(); // HelpForm 인스턴스 생성
            helpForm.Show(); // 비 모달 방식으로 도움말 창 띄우기
        }

        private void 정보ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            MessageBox.Show("FSB/BANK Extractor GUI\n\n" +
                            "버전: 1.0\n" +
                            "개발자: [개발자 이름 또는 팀 이름]\n" +
                            "FMOD 라이브러리 사용\n\n" +
                            "© [저작권 표시] All rights reserved.", "프로그램 정보");
        }

        #endregion

        #region ListView 더블 클릭 이벤트 핸들러 (*.fsb 파일 정보 보기)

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
                        // *.bank 파일을 더블 클릭한 경우
                        List<string> fsbFilesToDelete = ExtractFSBsFromBankFile(FilePath); // 임시 *.fsb 파일 목록 받기
                        List<string> fsbFilesToShow = new List<string>(fsbFilesToDelete); // 삭제할 목록 복사 (UI에 전달할 목록)

                        if (fsbFilesToDelete.Count > 0)
                        {
                            // *.bank 파일에서 *.fsb 파일을 추출한 경우
                            string firstFsbFilePath = fsbFilesToShow[0]; // 첫 번째 *.fsb 파일 경로 (UI에 표시할 파일)

                            using (FSBDetailsForm detailsForm = new FSBDetailsForm()) // using 블록 사용 (IDisposable 패턴 권장)
                            {
                                detailsForm.ShowLoadingLabel();
                                detailsForm.Text = $"{Path.GetFileName(FilePath)} 파일 정보";
                                detailsForm.LoadFSBInfo(firstFsbFilePath);

                                detailsForm.ShowDialog(); // **Modal Dialog로 표시** - 중요!

                                // FSBDetailsForm이 닫힌 후 임시 *.fsb 파일 삭제
                                foreach (string tempFilePath in fsbFilesToDelete)
                                {
                                    try
                                    {
                                        if (File.Exists(tempFilePath))
                                        {
                                            File.Delete(tempFilePath);
                                            // LogMessage($"임시 *.fsb 파일 삭제: {tempFilePath}"); // 필요하다면 로그 기록
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        // LogError($"임시 *.fsb 파일 삭제 오류: {tempFilePath} - {ex.Message}"); // 필요하다면 오류 로그 기록
                                        MessageBox.Show($"임시 *.fsb 파일 삭제 중 오류 발생: {tempFilePath} - {ex.Message}", "오류", MessageBoxButtons.OK, MessageBoxIcon.Error); // 사용자에게 오류 알림 (선택 사항)
                                    }
                                }
                            } // using 블록 종료 (detailsForm.Dispose() 호출)
                        }
                        else
                        {
                            // *.bank 파일에서 *.fsb 파일을 추출하지 못한 경우
                            MessageBox.Show("*.bank 파일에서 *.fsb 파일을 찾을 수 없습니다.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                    }
                    else if (extension == ".fsb")
                    {
                        // *.fsb 파일을 더블 클릭한 경우 (기존 로직 유지)
                        FSBDetailsForm detailsForm = new FSBDetailsForm();
                        detailsForm.ShowLoadingLabel();
                        detailsForm.Text = $"{Path.GetFileName(FilePath)} 파일 정보";
                        detailsForm.Show(); // Non-modal로 표시 (기존 방식 유지)

                        detailsForm.LoadFSBInfo(FilePath);
                    }
                }
            }
        }

        #endregion


        // static 멤버 변수 추가 (LogMessage 에서 사용)
        private static TextBox textBoxLog_static;
    }
}
#endregion