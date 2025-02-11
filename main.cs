// FMOD Engine Version Compatibility:
//
// Designed and tested for FMOD Engine v2.02.26 (Studio API minor release, build 148250).
// Primary test platform: Windows 10 64-bit.
// Compatibility with other FMOD versions or platforms is not guaranteed.
//
// For best results, use FMOD Engine v2.02.26 for development and deployment.
// Download v2.02.26 from the FMOD website archive (if available) or your development sources.
//
// Refer to the FMOD Engine v2.02.26 documentation for troubleshooting.
// Using different versions may lead to unexpected behavior.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using FMOD;

namespace FSBExtractor
{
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

    class Program
    {
        static void Usage_Simple()
        {
            Console.Error.WriteLine("\n\n\n");
            Console.Error.WriteLine(" ===== Welcome to FSB Extractor =====");
            Console.Error.WriteLine(" This program extracts sounds from *.fsb files and saves them as *.wav files.");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine(" Usage: program <audio_file_path> [Options]");
            Console.Error.WriteLine("        (* If you omit the option, the '-res' option is applied by default.)");
            Console.Error.WriteLine("        (** For detailed usage instructions, please refer to `program -h` or `program -help`.)");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine("   <audio_file_path> : Path to the FSB audio file");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("   [Options]         : -res                  : Save wav files in the same folder as fsb file (default)");
            Console.Error.WriteLine("                       -exe                  : Save wav files in the same folder as exe file");
            Console.Error.WriteLine("                       -o <output_directory> : Save wav files in the user-specified folder");
            Console.Error.WriteLine("                       -v                    : Enable verbose logging for chunk processing verification");
        }

        static void Usage_Detail()
        {
            Console.Error.WriteLine("\n\n\n");
            Console.Error.WriteLine(" ===== Welcome to FSB Extractor =====");
            Console.Error.WriteLine(" This program extracts sounds from *.fsb files and saves them as *.wav files.");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine(" Usage: program <audio_file_path> [Options]");
            Console.Error.WriteLine("        (* If you omit the option, the '-res' option is applied by default.)");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine(" <audio_file_path> : This is the required path to the *.fsb audio file.");
            Console.Error.WriteLine("                     (* Example: \"C:\\sounds\\music.fsb\" or \"audio.fsb\")");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine(" [Options] : These are optional settings. You can choose one of the following options to specify the output folder.");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("   -res    : Save *.wav files in the same folder as the *.fsb file. (Default option)");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             If the *.fsb file path is 'C:\\sounds\\music.fsb', output files will be saved in the 'C:\\sounds' folder.");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             This is generally useful when you want to manage output files together within the resource folder.");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine("   -exe    : Save *.wav files in the folder where the executable (*.exe) file is located.");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             If the program is 'D:\\tools\\audio_extractor.exe' and you use the '-exe' option,");
            Console.Error.WriteLine("               output files will be saved in the 'D:\\tools' folder.");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             This is useful when you want to manage output files in the same location as the executable.");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine("   -o <output_directory>");
            Console.Error.WriteLine("           : Save *.wav files in the user-specified directory.");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             You need to enter the path of the folder where you want to save the *.wav files");
            Console.Error.WriteLine("               in the <output_directory> place. (* Example: -o \"C:\\output\" or -o \"output_wav\")");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             The path can be an absolute path or a relative path based on the current execution location.");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine("   -v      : Enable verbose logging to verify chunk processing.");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             When this option is enabled, detailed information about each audio chunk");
            Console.Error.WriteLine("               read from the FSB file will be logged to a file (*.log).");
            Console.Error.WriteLine("\n");
            Console.Error.WriteLine("             This is helpful for developers to verify if the audio data is being read and processed correctly.");
            Console.Error.WriteLine("\n\n");
            Console.Error.WriteLine(" Usage Examples:");
            Console.Error.WriteLine("   program audio.fsb                           (Default option: same as -res)");
            Console.Error.WriteLine("   program music.fsb -res                      (Save in the same folder as the *.fsb file)");
            Console.Error.WriteLine("   program sounds.fsb -exe                     (Save in the same folder as the executable file)");
            Console.Error.WriteLine("   program voices.fsb -o \"C:\\output\\audio\"     (Save in the absolute path folder)");
            Console.Error.WriteLine("   program effects.fsb -o \"output_wav\"         (Save in the relative path folder)");
            Console.Error.WriteLine("   program music.fsb -v                        (Enable verbose logging)");
        }

        static void CheckFMODResult(FMOD.RESULT result, string message)
        {
            if (result != FMOD.RESULT.OK)
            {
                throw new Exception(message + ": " + FMOD.Error.String(result));
            }
        }

        class FMODSystem : IDisposable
        {
            private FMOD.System system;

            public FMODSystem()
            {
                FMOD.Factory.System_Create(out system);
                CheckFMODResult(system.getVersion(out uint version), "FMOD::System::getVersion failed");

                if (version < VERSION.number)
                {
                    Console.Error.WriteLine($" FMOD lib version {version:X} is less than header version {VERSION.number}");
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
                        Console.Error.WriteLine($" FMOD::System::close failed: {FMOD.Error.String(result)}");
                    }
                    result = system.release();
                    if (result != FMOD.RESULT.OK)
                    {
                        Console.Error.WriteLine($" FMOD::System::release failed: {FMOD.Error.String(result)}");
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
                        Console.Error.WriteLine($" FMOD::Sound::release failed: {FMOD.Error.String(result)}");
                    }
                    sound.clearHandle();
                }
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
                Console.Error.WriteLine(" Error: Output file is not open.");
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
                Console.Error.WriteLine($" Error writing WAV header: {e.Message}");
                return false;
            }
        }

        static void WriteLogMessage(StreamWriter logFile, string level, string functionName, string message, bool verboseLogEnabled, RESULT errorCode = RESULT.OK)
        {
            if (logFile != null && verboseLogEnabled)
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");

                logFile.WriteLine($"[{timestamp}] [{level}] [{functionName}] {message}{(errorCode != RESULT.OK ? $" (Error code: {errorCode})" : "")}");
            }
        }

        static class AudioProcessor
        {

            internal static bool WriteAudioDataChunk<T>(FMOD.Sound subSound, Stream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile, BinaryWriter bw) where T : struct
            {
                uint totalBytesRead = 0;
                int sampleSize = Marshal.SizeOf(typeof(T));
                uint bytesToRead;
                IntPtr bufferPtr = IntPtr.Zero;

                try
                {
                    while (totalBytesRead < soundLengthBytes)
                    {
                        bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead);
                        bufferPtr = Marshal.AllocHGlobal((int)bytesToRead);

                        FMOD.RESULT fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out uint bytesRead);

                        if (fmodSystemResult != FMOD.RESULT.OK)
                        {
                            WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Reading chunk {++chunkCount} - Bytes to read: {bytesToRead}", verboseLogEnabled);
                            WriteLogMessage(logFile, "ERROR", "WriteAudioDataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount}: {FMOD.Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                            Console.Error.WriteLine($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}");
                            return false;
                        }

                        // 버퍼에서 float 값을 읽기 위해 임시 float 배열을 사용합니다.
                        if (typeof(T) == typeof(float))
                        {
                            float[] floatBuffer = new float[bytesRead / sizeof(float)];
                            Marshal.Copy(bufferPtr, floatBuffer, 0, floatBuffer.Length);

                            for (int i = 0; i < floatBuffer.Length; ++i)
                            {
                                bw.Write(floatBuffer[i]);
                            }
                        }
                        else
                        {
                            byte[] byteBuffer = new byte[bytesRead];
                            Marshal.Copy(bufferPtr, byteBuffer, 0, byteBuffer.Length);

                            for (int i = 0; i < bytesRead; i += sampleSize)
                            {
                                if (typeof(T) == typeof(byte))
                                {
                                    bw.Write(byteBuffer[i]);
                                }
                                else if (typeof(T) == typeof(short))
                                {
                                    bw.Write(BitConverter.ToInt16(byteBuffer, i));
                                }
                                else if (typeof(T) == typeof(int))
                                {
                                    bw.Write(BitConverter.ToInt32(byteBuffer, i));
                                }
                                else
                                {
                                    Console.Error.WriteLine("Unsupported type");
                                    return false;
                                }
                            }
                        }

                        WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Chunk {++chunkCount} data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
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


            internal static bool WritePCMFloatDataChunk(FMOD.Sound subSound, Stream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile, BinaryWriter bw)
            {
                uint totalBytesRead = 0;
                uint bytesToRead;
                IntPtr floatBufferPtr = IntPtr.Zero;

                try
                {
                    while (totalBytesRead < soundLengthBytes)
                    {
                        bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead);
                        floatBufferPtr = Marshal.AllocHGlobal((int)bytesToRead);

                        var fmodSystemResult = subSound.readData(floatBufferPtr, bytesToRead, out uint bytesRead);

                        if (fmodSystemResult != FMOD.RESULT.OK)
                        {
                            WriteLogMessage(logFile, "INFO", "WritePCMFloatDataChunk", $"Reading chunk {++chunkCount} (PCMFLOAT) - Bytes to read: {bytesToRead}", verboseLogEnabled);
                            WriteLogMessage(logFile, "ERROR", "WritePCMFloatDataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount} (PCMFLOAT): {FMOD.Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                            Console.Error.WriteLine($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}");
                            return false;
                        }

                        // 버퍼에서 float 값을 읽기 위해 임시 float 배열을 사용합니다.
                        float[] floatBuffer = new float[bytesRead / sizeof(float)];
                        Marshal.Copy(floatBufferPtr, floatBuffer, 0, floatBuffer.Length);

                        foreach (float val in floatBuffer)
                        {
                            bw.Write(val);
                        }

                        WriteLogMessage(logFile, "INFO", "WritePCMFloatDataChunk", $"Chunk {++chunkCount} (PCMFLOAT) data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
                        totalBytesRead += bytesRead;
                    }
                    return true;
                }
                finally
                {
                    if (floatBufferPtr != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(floatBufferPtr);
                    }
                }
            }

            internal static bool WritePCM24DataChunk(FMOD.Sound subSound, Stream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile, BinaryWriter bw)
            {
                uint totalBytesRead = 0;
                uint bytesToRead;
                IntPtr bufferPtr = IntPtr.Zero;

                try
                {
                    while (totalBytesRead < soundLengthBytes)
                    {
                        bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead);
                        bufferPtr = Marshal.AllocHGlobal((int)bytesToRead);

                        var fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out uint bytesRead);

                        if (fmodSystemResult != FMOD.RESULT.OK)
                        {
                            WriteLogMessage(logFile, "INFO", "WritePCM24DataChunk", $"Reading chunk {++chunkCount} (PCM24) - Bytes to read: {bytesToRead}", verboseLogEnabled);
                            WriteLogMessage(logFile, "ERROR", "WritePCM24DataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount} (PCM24): {FMOD.Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                            Console.Error.WriteLine($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}");
                            return false;
                        }

                        for (int i = 0; i < bytesRead; i += 3)
                        {
                            if (i + 2 < bytesRead)
                            {
                                bw.Write(Marshal.ReadByte(bufferPtr, i));
                                bw.Write(Marshal.ReadByte(bufferPtr, i + 1));
                                bw.Write(Marshal.ReadByte(bufferPtr, i + 2));
                            }
                        }

                        WriteLogMessage(logFile, "INFO", "WritePCM24DataChunk", $"Chunk {++chunkCount} (PCM24) data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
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

        struct SoundInfo
        {
            public SOUND_FORMAT format;
            public SOUND_TYPE soundType;
            public int sampleRate;
            public int bitsPerSample;
            public int channels;
            public uint soundLengthBytes;
            public uint lengthMs;
            public string subSoundName;
        }

        static SoundInfo GetSoundInfo(FMOD.Sound subSound, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile)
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

        static void ProcessSubSound(FMOD.System fmodSystem, FMOD.Sound subSound, int subSoundIndex, int totalSubSounds, string baseFileName, string outputDirectoryPath, bool verboseLogEnabled, StreamWriter logFile)
        {
            if (logFile != null)
            {
                logFile.WriteLine();
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}", verboseLogEnabled);
            }

            CheckFMODResult(subSound.seekData(0), $"FMOD::Sound::seekData failed for sub-sound {subSoundIndex}");

            if (logFile != null)
            {
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", "FMOD::Sound::seekData successful", verboseLogEnabled);
            }

            SoundInfo soundInfo = GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile);
            string outputFileName = string.IsNullOrEmpty(soundInfo.subSoundName) ? SanitizeFileName($"{baseFileName}_{subSoundIndex}") : SanitizeFileName(soundInfo.subSoundName);
            string fullOutputPath = Path.Combine(outputDirectoryPath, $"{outputFileName}.wav");

            Console.WriteLine($" Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}:");
            Console.WriteLine($" Name: {soundInfo.subSoundName}");
            Console.WriteLine($" Channels: {soundInfo.channels}");
            Console.WriteLine($" Sample Rate: {soundInfo.sampleRate} Hz");
            Console.WriteLine($" Length: {soundInfo.lengthMs} ms");

            FileStream wavFile = null;
            BinaryWriter bw = null;

            try
            {
                wavFile = new FileStream(fullOutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
                bw = new BinaryWriter(wavFile, Encoding.UTF8, leaveOpen: true);  // FileStream 버퍼링 활용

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
                    Console.Error.WriteLine($" Error writing WAV header to file: {fullOutputPath}");
                    throw new Exception("Failed to write WAV header");
                }

                if (logFile != null)
                {
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", "WAV header written successfully", verboseLogEnabled);
                }

                int chunkCount = 0;
                bool writeSuccess = false;

                switch (soundInfo.format)
                {
                    case SOUND_FORMAT.PCM8:
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<byte>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    case SOUND_FORMAT.PCM16:
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    case SOUND_FORMAT.PCM24:
                        writeSuccess = AudioProcessor.WritePCM24DataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    case SOUND_FORMAT.PCM32:
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    case SOUND_FORMAT.PCMFLOAT:
                        writeSuccess = AudioProcessor.WritePCMFloatDataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    default:
                        if (logFile != null)
                        {
                            WriteLogMessage(logFile, "WARNING", "ProcessSubSound", $"Unsupported format detected: {soundInfo.format}. Processing as PCM16 (potentially incorrect).", verboseLogEnabled);
                        }
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                }

                if (!writeSuccess)
                {
                    if (logFile != null)
                    {
                        WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing audio data to WAV file for sub-sound {subSoundIndex}", verboseLogEnabled);
                    }
                    Console.Error.WriteLine($" Error writing audio data to WAV file for sub-sound {subSoundIndex}");
                    throw new Exception("Failed to write audio data to WAV file");
                }

                if (logFile != null)
                {
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", "Sub-sound processing finished successfully", verboseLogEnabled);
                }
                Console.WriteLine(" Status: Success");
                Console.WriteLine();
            }
            catch (Exception e)
            {
                if (logFile != null)
                {
                    WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Exception during sub-sound processing: {e.Message}", verboseLogEnabled);
                }
                Console.Error.WriteLine($" Exception during sub-sound processing: {e.Message}");
                throw;
            }
            finally
            {
                if (bw != null)
                {
                    bw.Close();  // FileStream 버퍼링 Flush & Close
                }
                if (wavFile != null)
                {
                    wavFile.Close();
                }
            }
        }

        static int Main(string[] args)
        {
            // UTF-8 인코딩 설정 (Windows)
#if _WIN32
            Console.OutputEncoding = Encoding.UTF8;
#endif
            CultureInfo.DefaultThreadCurrentCulture = new CultureInfo("en-US");

            // 인수 부족 시 사용법 출력
            if (args.Length < 1)
            {
                Usage_Simple();
                return 1;
            }

            // -h 또는 -help 옵션 처리
            if (args.Length > 0 && (args[0] == "-h" || args[0] == "-help"))
            {
                Usage_Detail();
                return 0;
            }

            string inputFilePath = null;
            string outputDirectoryPath = null;
            bool verboseLogEnabled = false;
            string outputOption = null;
            StreamWriter logFile = null;

            try
            {
                using (FMODSystem fmodSystem = new FMODSystem())
                {
                    // 파일 경로 설정
                    inputFilePath = args[0];

                    // 파일 경로 유효성 검사
                    if (!File.Exists(inputFilePath))
                    {
                        Console.Error.WriteLine($"Error: File not found: {inputFilePath}");
                        Usage_Simple();
                        return 1;
                    }

                    // outputDirectoryPath 설정
                    outputDirectoryPath = Path.GetDirectoryName(inputFilePath);
                    if (string.IsNullOrEmpty(outputDirectoryPath))
                    {
                        // 파일 경로에 디렉터리 정보가 없는 경우, 실행 파일의 디렉터리를 사용
                        outputDirectoryPath = AppDomain.CurrentDomain.BaseDirectory;
                    }

                    // 옵션 처리
                    for (int i = 1; i < args.Length; ++i)
                    {
                        string arg = args[i];
                        if (arg == "-res") outputDirectoryPath = Path.GetDirectoryName(inputFilePath);
                        else if (arg == "-exe") outputDirectoryPath = AppDomain.CurrentDomain.BaseDirectory;
                        else if (arg == "-o")
                        {
                            if (i + 1 < args.Length)
                            {
                                outputDirectoryPath = args[++i];
                            }
                            else
                            {
                                Console.Error.WriteLine(" Error: -o option requires an output directory path.");
                                return 1;
                            }
                        }
                        else if (arg == "-v") verboseLogEnabled = true;
                        else
                        {
                            Console.Error.WriteLine(" Error: Invalid option: " + arg);
                            Usage_Simple();
                            return 1;
                        }
                    }

                    using (FMODSound soundWrapper = new FMODSound(fmodSystem.Get(), inputFilePath))
                    {
                        FMOD.Sound sound = soundWrapper.Get();

                        CheckFMODResult(sound.getNumSubSounds(out int numSubSounds), "FMOD::Sound::getNumSubSounds failed");

                        if (numSubSounds > 0)
                        {
                            Console.WriteLine("\n");
                            if (!string.IsNullOrEmpty(inputFilePath))
                            {
                                Console.WriteLine($" ===== '{Path.GetFileName(inputFilePath)}' Processing Start =====");
                            }
                            else
                            {
                                Console.WriteLine(" ===== Processing Start =====");
                            }
                            Console.WriteLine();

                            string outputDirectory; // 통합 출력 디렉토리 경로
                            string logFilePath;

                            // 통합 디렉토리 경로 설정 (입력 파일 이름 기준)
                            outputDirectory = Path.Combine(outputDirectoryPath, Path.GetFileNameWithoutExtension(inputFilePath));

                            // 디렉토리 생성
                            try
                            {
                                if (!Directory.Exists(outputDirectory))
                                {
                                    Directory.CreateDirectory(outputDirectory);
                                }
                                Console.WriteLine(" Created directory: " + outputDirectory);
                            }
                            catch (Exception ex)
                            {
                                Console.Error.WriteLine($"Error creating directory: {outputDirectory} - {ex.Message}");
                                outputDirectory = outputDirectoryPath; // 디렉토리 생성 실패 시 기본 출력 경로 사용
                            }



                            // verboseLogEnabled에 따라 로그 파일 생성
                            if (verboseLogEnabled)
                            {
                                logFilePath = Path.Combine(outputDirectory, "_" + Path.GetFileNameWithoutExtension(inputFilePath) + ".log");

                                try
                                {
                                    logFile = new StreamWriter(logFilePath, false, Encoding.UTF8);

                                    // 로그 파일이 성공적으로 열렸다는 메시지 로깅 (먼저 기록)
                                    WriteLogMessage(logFile, "INFO", "Main", $"Log file opened: {logFilePath}", verboseLogEnabled);

                                    // FSB 파일 처리 시작 메시지 로깅 (두 번째 기록)
                                    WriteLogMessage(logFile, "INFO", "Main", $"Processing FSB file: {inputFilePath}", verboseLogEnabled);

                                    // 콘솔에 로그 파일 경로 출력
                                    Console.WriteLine(" Log file path: " + logFilePath);
                                    Console.WriteLine();

                                }
                                catch (Exception ex)
                                {
                                    Console.Error.WriteLine($"Error creating log file: {logFilePath} - {ex.Message}");
                                    verboseLogEnabled = false; // 로그 파일 생성 실패 시 verbose log 비활성화
                                    logFile = null;
                                }
                            }

                            for (int i = 0; i < numSubSounds; ++i)
                            {
                                FMOD.Sound subSound = new FMOD.Sound(); // 기본값으로 초기화
                                FMOD.RESULT result = sound.getSubSound(i, out subSound);

                                if (result != FMOD.RESULT.OK)
                                {
                                    Console.Error.WriteLine($" FMOD::Sound::getSubSound failed for sub-sound {i}: {FMOD.Error.String(result)}");
                                    continue;
                                }

                                // subSound가 유효한지 확인 (FMOD_RESULT 확인)
                                if (result == FMOD.RESULT.OK)
                                {
                                    ProcessSubSound(fmodSystem.Get(), subSound, i, numSubSounds, Path.GetFileNameWithoutExtension(inputFilePath), outputDirectory, verboseLogEnabled, logFile);
                                    subSound.clearHandle(); // Release handle after function
                                }
                                else
                                {
                                    Console.Error.WriteLine($"Error: subSound is invalid after getSubSound for sub-sound {i}");
                                }
                            }
                        }
                        else
                        {
                            Console.WriteLine(" No sub-sounds found in the audio file.");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("\n\n\n");
                Console.Error.WriteLine(" ===== ERROR ===== ");
                Console.Error.WriteLine(" Exception caught: " + e.Message);
                Console.Error.WriteLine("\n");
                Console.Error.WriteLine(" Press any key to continue...");
                Console.ReadKey();
                return 1;
            }
            finally
            {
                // 로그 파일 닫기
                if (logFile != null)
                {
                    logFile.WriteLine();
                    WriteLogMessage(logFile, "INFO", "Main", $"Processing finished for FSB file: {Path.GetFileName(inputFilePath)}", verboseLogEnabled, FMOD.RESULT.OK);
                    logFile.Close();
                }
            }

            Console.WriteLine($" ===== '{Path.GetFileName(inputFilePath)}' Processing End =====");
            Console.WriteLine();

            return 0;
        }
    }
}