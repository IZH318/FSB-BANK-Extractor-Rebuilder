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
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Diagnostics;
using System.Linq;


namespace FmodFsbeExtractor
{
    internal static class Constants
    {
        public const string RIFF_HEADER = "RIFF";
        public const string WAVE_FORMAT = "WAVE";
        public const string FMT_CHUNK = "fmt ";
        public const string DATA_CHUNK = "data";
        public const ushort FORMAT_PCM = 1;
        public const ushort FORMAT_PCM_FLOAT = 3;
        public const int BITS_IN_BYTE = 8;
        public const uint CHUNK_SIZE = 4096;
    }

    internal static class UsageHelper
    {
        public static void Usage_Simple()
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

        public static void Usage_Detail()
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
    }

    internal static class FMOD
    {
        public const uint VERSION = 0x00020226;

        public enum RESULT
        {
            OK,
            ERR_TAGNOTFOUND,
            // Add other error codes as needed
        }

        public static string ErrorString(RESULT result)
        {
            switch (result)
            {
                case RESULT.OK: return "OK";
                case RESULT.ERR_TAGNOTFOUND: return "Tag not found";
                // Add other error messages as needed
                default: return "Unknown error";
            }
        }

        [DllImport("fmodL")]
        public static extern RESULT System_Create(out IntPtr system);

        [DllImport("fmodL")]
        public static extern RESULT System_GetVersion(IntPtr system, out uint version);

        [DllImport("fmodL")]
        public static extern RESULT System_Init(IntPtr system, int maxchannels, uint flags, IntPtr extradriverdata);

        [DllImport("fmodL")]
        public static extern RESULT System_Close(IntPtr system);

        [DllImport("fmodL")]
        public static extern RESULT System_Release(IntPtr system);

        [DllImport("fmodL")]
        public static extern RESULT System_CreateSound(IntPtr system, string name_or_data, uint mode, IntPtr exinfo, out IntPtr sound);

        [DllImport("fmodL")]
        public static extern RESULT Sound_Release(IntPtr sound);

        [DllImport("fmodL")]
        public static extern RESULT Sound_GetNumSubSounds(IntPtr sound, out int numsubsounds);

        [DllImport("fmodL")]
        public static extern RESULT Sound_GetSubSound(IntPtr sound, int index, out IntPtr subsound);

        [DllImport("fmodL")]
        public static extern RESULT Sound_SeekData(IntPtr sound, uint pcm);

        [DllImport("fmodL")]
        public static extern RESULT Sound_GetFormat(IntPtr sound, out uint type, out uint format, out int channels, out int bits);
        [DllImport("fmodL")]
        public static extern RESULT Sound_GetLength(IntPtr sound, out uint length, uint lengthtype);

        [DllImport("fmodL")]
        public static extern RESULT Sound_GetDefaults(IntPtr sound, out float frequency, out int priority);

        [DllImport("fmodL")]
        public static extern RESULT Sound_GetName(IntPtr sound, StringBuilder name, int namelen);

        [DllImport("fmodL")]
        public static extern RESULT Sound_ReadData(IntPtr sound, IntPtr buffer, uint lenbytes, out uint read);
    }

    internal class FMODException : Exception
    {
        public FMODException(string message) : base(message) { }
    }

    internal static class FMODSystem
    {
        private static IntPtr _system;

        public static IntPtr System
        {
            get
            {
                if (_system == IntPtr.Zero)
                {
                    Create();
                }
                return _system;
            }
        }

        private static void Create()
        {
            var result = FMOD.System_Create(out _system);
            Helper.CheckFMODResult(result, "FMOD::System_Create failed");

            uint version;
            result = FMOD.System_GetVersion(_system, out version);
            Helper.CheckFMODResult(result, "FMOD::System::getVersion failed");

            if (version < FMOD.VERSION)
            {
                throw new FMODException($"FMOD lib version {version:X} is less than header version {FMOD.VERSION:X}");
            }

            result = FMOD.System_Init(_system, 32, 0, IntPtr.Zero); // FMOD_INIT_NORMAL = 0
            Helper.CheckFMODResult(result, "FMOD::System::init failed");
        }

        public static void Close()
        {
            if (_system != IntPtr.Zero)
            {
                var result = FMOD.System_Close(_system);
                if (result != FMOD.RESULT.OK)
                {
                    Console.Error.WriteLine($"FMOD::System::close failed: {FMOD.ErrorString(result)}");
                }

                result = FMOD.System_Release(_system);
                if (result != FMOD.RESULT.OK)
                {
                    Console.Error.WriteLine($"FMOD::System::release failed: {FMOD.ErrorString(result)}");
                }
                _system = IntPtr.Zero;
            }
        }
    }

    internal class FMODSound : IDisposable
    {
        private IntPtr _sound;

        public IntPtr Sound => _sound;

        public FMODSound(string filePath)
        {
            var result = FMOD.System_CreateSound(FMODSystem.System, filePath, 0x00000200, IntPtr.Zero, out _sound); // FMOD_CREATESTREAM = 0x00000200
            Helper.CheckFMODResult(result, "FMOD::System::createSound failed for " + filePath);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_sound != IntPtr.Zero)
            {
                var result = FMOD.Sound_Release(_sound);
                if (result != FMOD.RESULT.OK)
                {
                    Console.Error.WriteLine($"FMOD::Sound::release failed: {FMOD.ErrorString(result)}");
                }
                _sound = IntPtr.Zero;
            }
        }

        ~FMODSound()
        {
            Dispose(false);
        }
    }

    internal static class Helper
    {
        public static void CheckFMODResult(FMOD.RESULT result, string message)
        {
            if (result != FMOD.RESULT.OK)
            {
                throw new FMODException(message + ": " + FMOD.ErrorString(result));
            }
        }

        public static string SanitizeFileName(string fileName)
        {
            var charMap = new Dictionary<char, string>
            {
                {'<', "〈"}, {'>', "〉"}, {':', "："}, {'\"', "＂"}, {'/', "／"},
                {'\\', "￦"}, {'|', "｜"}, {'?', "？"}, {'*', "＊"}
            };

            var sanitized = new StringBuilder(fileName);
            for (int i = 0; i < sanitized.Length; ++i)
            {
                if (charMap.ContainsKey(sanitized[i]))
                {
                    sanitized.Replace(sanitized[i].ToString(), charMap[sanitized[i]], i, 1);
                    i += charMap[sanitized[i]].Length - 1;
                }
            }
            return sanitized.ToString();
        }

        public static bool WriteWAVHeader(FileStream file, int sampleRate, int channels, uint dataSize, int bitsPerSample, uint format)
        {
            if (!file.CanWrite)
            {
                Console.Error.WriteLine("Error: Output file is not open for writing.");
                return false;
            }

            try
            {
                using (var writer = new BinaryWriter(file, Encoding.UTF8, true))
                {
                    writer.Write(Encoding.UTF8.GetBytes(Constants.RIFF_HEADER));
                    writer.Write((uint)(36 + dataSize));
                    writer.Write(Encoding.UTF8.GetBytes(Constants.WAVE_FORMAT));
                    writer.Write(Encoding.UTF8.GetBytes(Constants.FMT_CHUNK));
                    writer.Write((uint)16);
                    writer.Write((ushort)(format == 3 ? Constants.FORMAT_PCM_FLOAT : Constants.FORMAT_PCM)); // FMOD_SOUND_FORMAT_PCMFLOAT = 3
                    writer.Write((ushort)channels);
                    writer.Write((uint)sampleRate);
                    writer.Write((uint)(sampleRate * channels * bitsPerSample / Constants.BITS_IN_BYTE));
                    writer.Write((ushort)(channels * bitsPerSample / Constants.BITS_IN_BYTE));
                    writer.Write((ushort)bitsPerSample);
                    writer.Write(Encoding.UTF8.GetBytes(Constants.DATA_CHUNK));
                    writer.Write(dataSize);
                }
            }
            catch (IOException e)
            {
                Console.Error.WriteLine($"Error writing WAV header: {e.Message}");
                return false;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Error writing WAV header: " + e.Message);
                return false;
            }
            return true;
        }
        public static void WriteLogMessage(StreamWriter logFile, string level, string functionName, string message, bool verboseLogEnabled, FMOD.RESULT errorCode = FMOD.RESULT.OK)
        {
            if (logFile != null && verboseLogEnabled)
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                logFile.Write($"[{timestamp}] ");
                logFile.Write($"[{level}] ");
                logFile.Write($"[{functionName}] ");
                logFile.Write(message);

                if (errorCode != FMOD.RESULT.OK)
                {
                    logFile.Write($" (Error code: {(int)errorCode})");
                }
                logFile.WriteLine();
            }
        }
    }


    internal static class AudioProcessor
    {
        public static bool WriteAudioDataChunk<T>(IntPtr subSound, FileStream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile) where T : struct
        {
            int bufferSize = (int)Constants.CHUNK_SIZE;
            byte[] buffer = new byte[bufferSize]; // 바이트 배열로 변경
            uint totalBytesRead = 0;

            while (totalBytesRead < soundLengthBytes)
            {
                uint bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead);
                uint bytesRead = 0;

                var fmodSystemResult = FMOD.Sound_ReadData(subSound, Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0), bytesToRead, out bytesRead);

                if (fmodSystemResult != FMOD.RESULT.OK)
                {
                    Helper.WriteLogMessage(logFile, "INFO", nameof(WriteAudioDataChunk), $"Reading chunk {++chunkCount} - Bytes to read: {bytesToRead}", verboseLogEnabled);
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(WriteAudioDataChunk), $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount}: {FMOD.ErrorString(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                    Console.Error.WriteLine($"FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}");
                    return false;
                }
                try
                {
                    wavFile.Write(buffer, 0, (int)bytesRead); // 바이트 배열 사용
                    Helper.WriteLogMessage(logFile, "INFO", nameof(WriteAudioDataChunk), $"Chunk {++chunkCount} data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
                }
                catch (IOException e)
                {
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(WriteAudioDataChunk), $"Error writing WAV data for chunk {chunkCount}: {e.Message}", verboseLogEnabled);
                    Console.Error.WriteLine("Error writing WAV data: " + e.Message);
                    return false;
                }

                totalBytesRead += bytesRead;
            }
            return true;
        }

        public static bool WritePCM24DataChunk(IntPtr subSound, FileStream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile)
        {
            byte[] buffer = new byte[Constants.CHUNK_SIZE];
            uint totalBytesRead = 0;

            while (totalBytesRead < soundLengthBytes)
            {
                uint bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead);
                uint bytesRead = 0;

                var fmodSystemResult = FMOD.Sound_ReadData(subSound, Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0), bytesToRead, out bytesRead);

                if (fmodSystemResult != FMOD.RESULT.OK)
                {
                    Helper.WriteLogMessage(logFile, "INFO", nameof(WritePCM24DataChunk), $"Reading chunk {++chunkCount} (PCM24) - Bytes to read: {bytesToRead}", verboseLogEnabled);
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(WritePCM24DataChunk), $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount} (PCM24): {FMOD.ErrorString(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                    Console.Error.WriteLine($"FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}");
                    return false;
                }

                try
                {
                    for (int i = 0; i < bytesRead; i += 3)
                    {
                        if (i + 2 < bytesRead)
                        {
                            wavFile.Write(buffer, i, 3);
                        }
                    }
                    Helper.WriteLogMessage(logFile, "INFO", nameof(WritePCM24DataChunk), $"Chunk {++chunkCount} (PCM24) data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
                }
                catch (IOException e)
                {
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(WritePCM24DataChunk), $"Error writing WAV data for chunk {chunkCount} (PCM24): {e.Message}", verboseLogEnabled);
                    Console.Error.WriteLine("Error writing WAV data: " + e.Message);
                    return false;
                }
                totalBytesRead += bytesRead;
            }
            return true;
        }

        public static bool WritePCMFloatDataChunk(IntPtr subSound, FileStream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile)
        {
            int bufferSize = (int)Constants.CHUNK_SIZE;
            byte[] buffer = new byte[bufferSize]; // 바이트 배열 사용
            uint totalBytesRead = 0;

            while (totalBytesRead < soundLengthBytes)
            {
                uint bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead);
                uint bytesRead = 0;

                var fmodSystemResult = FMOD.Sound_ReadData(subSound, Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0), bytesToRead, out bytesRead);

                if (fmodSystemResult != FMOD.RESULT.OK)
                {
                    Helper.WriteLogMessage(logFile, "INFO", nameof(WritePCMFloatDataChunk), $"Reading chunk {++chunkCount} (PCMFLOAT) - Bytes to read: {bytesToRead}", verboseLogEnabled);
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(WritePCMFloatDataChunk), $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount} (PCMFLOAT): {FMOD.ErrorString(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                    Console.Error.WriteLine($"FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}");
                    return false;
                }

                try
                {
                    wavFile.Write(buffer, 0, (int)bytesRead); // 바이트 배열 사용
                    Helper.WriteLogMessage(logFile, "INFO", nameof(WritePCMFloatDataChunk), $"Chunk {++chunkCount} (PCMFLOAT) data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
                }
                catch (IOException e)
                {
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(WritePCMFloatDataChunk), $"Error writing WAV data for chunk {chunkCount} (PCMFLOAT): {e.Message}", verboseLogEnabled);
                    Console.Error.WriteLine("Error writing WAV data: " + e.Message);
                    return false;
                }
                totalBytesRead += bytesRead;
            }
            return true;
        }
    }

    internal struct SoundInfo
    {
        public uint format;
        public uint soundType;
        public int sampleRate;
        public int bitsPerSample;
        public int channels;
        public uint soundLengthBytes;
        public uint lengthMs;
        public string subSoundName;
    }


    internal static class SoundInfoHelper
    {
        public static SoundInfo GetSoundInfo(IntPtr subSound, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile)
        {
            SoundInfo info = new SoundInfo();
            float defaultFrequency;
            int defaultPriority;

            Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), "Getting sound format...", verboseLogEnabled);
            var fmodSystemResult = FMOD.Sound_GetFormat(subSound, out info.soundType, out info.format, out info.channels, out info.bitsPerSample);

            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                Helper.WriteLogMessage(logFile, "ERROR", nameof(GetSoundInfo), $"FMOD::Sound::getFormat failed for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}", verboseLogEnabled);
                Helper.CheckFMODResult(fmodSystemResult, "FMOD::Sound::getFormat failed for sub-sound " + subSoundIndex);
            }
            else
            {
                string formatStr = "Unknown";
                string soundTypeStr = "Unknown";

                // C# 7.3 doesn't support switch expressions, use traditional switch statements instead.
                switch (info.format)
                {
                    case 0: formatStr = "FMOD_SOUND_FORMAT_NONE"; break; // FMOD_SOUND_FORMAT_NONE = 0
                    case 1: formatStr = "FMOD_SOUND_FORMAT_PCM8"; break;   // FMOD_SOUND_FORMAT_PCM8 = 1
                    case 2: formatStr = "FMOD_SOUND_FORMAT_PCM16"; break;
                    case 3: formatStr = "FMOD_SOUND_FORMAT_PCM24"; break;
                    case 4: formatStr = "FMOD_SOUND_FORMAT_PCM32"; break;
                    case 5: formatStr = "FMOD_SOUND_FORMAT_PCMFLOAT"; break;
                    case 6: formatStr = "FMOD_SOUND_FORMAT_BITSTREAM"; break;
                        // case 7: formatStr = "FMOD_SOUND_FORMAT_MAX"; break; // No need for this
                }

                switch (info.soundType)
                {
                    case 0: soundTypeStr = "FMOD_SOUND_TYPE_UNKNOWN"; break;
                    case 1: soundTypeStr = "FMOD_SOUND_TYPE_AIFF"; break;
                    case 2: soundTypeStr = "FMOD_SOUND_TYPE_ASF"; break;
                    // case 3: soundTypeStr = "FMOD_SOUND_TYPE_DPCM"; break;
                    case 4: soundTypeStr = "FMOD_SOUND_TYPE_FLAC"; break;
                    case 5: soundTypeStr = "FMOD_SOUND_TYPE_FSB"; break;
                    case 6: soundTypeStr = "FMOD_SOUND_TYPE_IT"; break;
                    case 7: soundTypeStr = "FMOD_SOUND_TYPE_MIDI"; break;
                    case 8: soundTypeStr = "FMOD_SOUND_TYPE_MOD"; break;
                    case 9: soundTypeStr = "FMOD_SOUND_TYPE_MPEG"; break;
                    case 10: soundTypeStr = "FMOD_SOUND_TYPE_OGGVORBIS"; break;
                    case 11: soundTypeStr = "FMOD_SOUND_TYPE_PLAYLIST"; break;
                    case 12: soundTypeStr = "FMOD_SOUND_TYPE_RAW"; break;
                    case 13: soundTypeStr = "FMOD_SOUND_TYPE_S3M"; break;
                    // case 14: soundTypeStr = "FMOD_SOUND_TYPE_STREAM"; break;
                    case 15: soundTypeStr = "FMOD_SOUND_TYPE_USER"; break;
                    case 16: soundTypeStr = "FMOD_SOUND_TYPE_WAV"; break;
                    case 17: soundTypeStr = "FMOD_SOUND_TYPE_XM"; break;
                    case 18: soundTypeStr = "FMOD_SOUND_TYPE_XMA"; break;
                    case 19: soundTypeStr = "FMOD_SOUND_TYPE_AUDIOQUEUE"; break;
                        //case 20: soundTypeStr = "FMOD_SOUND_TYPE_MAX"; break; // No need for this
                }
                Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), $"FMOD::Sound::getFormat successful - Sound Type: {soundTypeStr}, Format: {formatStr}, Channels: {info.channels}, Bits Per Sample: {info.bitsPerSample}", verboseLogEnabled);
            }


            Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), "Getting default sound parameters...", verboseLogEnabled);
            fmodSystemResult = FMOD.Sound_GetDefaults(subSound, out defaultFrequency, out defaultPriority);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                Helper.WriteLogMessage(logFile, "ERROR", nameof(GetSoundInfo), $"FMOD::Sound::getDefaults failed for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}", verboseLogEnabled);
                Helper.CheckFMODResult(fmodSystemResult, "FMOD::Sound::getDefaults failed for sub-sound " + subSoundIndex);
            }
            else
            {
                Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), $"FMOD::Sound::getDefaults successful - Default Frequency: {defaultFrequency}, Default Priority: {defaultPriority}", verboseLogEnabled);
            }

            info.sampleRate = (defaultFrequency > 0) ? (int)defaultFrequency : 44100;
            Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), $"Final Sample Rate for WAV header: {info.sampleRate}", verboseLogEnabled);

            Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), "Getting sound length in bytes...", verboseLogEnabled);
            fmodSystemResult = FMOD.Sound_GetLength(subSound, out info.soundLengthBytes, 256); // FMOD_TIMEUNIT_PCMBYTES = 256
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                Helper.WriteLogMessage(logFile, "ERROR", nameof(GetSoundInfo), $"FMOD::Sound::getLength (bytes) failed for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}", verboseLogEnabled);
                Helper.CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (bytes) failed for sub-sound " + subSoundIndex);
            }
            else
            {
                Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), $"FMOD::Sound::getLength (bytes) successful - Length: {info.soundLengthBytes} bytes", verboseLogEnabled);
            }

            Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), "Getting sound length in milliseconds...", verboseLogEnabled);
            fmodSystemResult = FMOD.Sound_GetLength(subSound, out info.lengthMs, 1);   // FMOD_TIMEUNIT_MS = 1
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                Helper.WriteLogMessage(logFile, "ERROR", nameof(GetSoundInfo), $"FMOD::Sound::getLength (ms) failed for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}", verboseLogEnabled);
                Helper.CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (ms) failed for sub-sound " + subSoundIndex);
            }
            else
            {
                Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), $"FMOD::Sound::getLength (ms) successful - Length: {info.lengthMs} ms", verboseLogEnabled);
            }

            Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), "Getting sub-sound name...", verboseLogEnabled);

            StringBuilder nameBuffer = new StringBuilder(256);
            fmodSystemResult = FMOD.Sound_GetName(subSound, nameBuffer, nameBuffer.Capacity - 1);
            info.subSoundName = nameBuffer.ToString();

            if (fmodSystemResult != FMOD.RESULT.OK && fmodSystemResult != FMOD.RESULT.ERR_TAGNOTFOUND)
            {
                Helper.WriteLogMessage(logFile, "WARNING", nameof(GetSoundInfo), $"FMOD::Sound::getName failed or tag not found for sub-sound {subSoundIndex}: {FMOD.ErrorString(fmodSystemResult)}", verboseLogEnabled);
            }
            else
            {
                Helper.WriteLogMessage(logFile, "INFO", nameof(GetSoundInfo), "FMOD::Sound::getName successful - Name: " + info.subSoundName, verboseLogEnabled);
            }

            return info;
        }
    }

    internal static class Program
    {
        public static void ProcessSubSound(IntPtr fmodSystem, IntPtr subSound, int subSoundIndex, int totalSubSounds, string baseFileName, string outputDirectoryPath, bool verboseLogEnabled, StreamWriter logFile)
        {
            logFile?.WriteLine();
            Helper.WriteLogMessage(logFile, "INFO", nameof(ProcessSubSound), $"Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}", verboseLogEnabled);
            Helper.CheckFMODResult(FMOD.Sound_SeekData(subSound, 0), "FMOD::Sound::seekData failed for sub-sound " + subSoundIndex);
            Helper.WriteLogMessage(logFile, "INFO", nameof(ProcessSubSound), "FMOD::Sound::seekData successful", verboseLogEnabled);

            SoundInfo soundInfo = SoundInfoHelper.GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile);

            string outputFileName = !string.IsNullOrEmpty(soundInfo.subSoundName) ? Helper.SanitizeFileName(soundInfo.subSoundName) : Helper.SanitizeFileName(baseFileName + "_" + subSoundIndex);

            string fullOutputPath = Path.Combine(outputDirectoryPath, outputFileName + ".wav");

            Console.WriteLine($" Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}:");
            Console.WriteLine($" Name: {(string.IsNullOrEmpty(soundInfo.subSoundName) ? "" : soundInfo.subSoundName)}");
            Console.WriteLine($" Channels: {soundInfo.channels}");
            Console.WriteLine($" Sample Rate: {soundInfo.sampleRate} Hz");
            Console.WriteLine($" Length: {soundInfo.lengthMs} ms");

            using (FileStream wavFile = new FileStream(fullOutputPath, FileMode.Create, FileAccess.Write))
            {
                if (!wavFile.CanWrite)
                {
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(ProcessSubSound), $"Error opening output WAV file: {fullOutputPath}", verboseLogEnabled);
                    Console.Error.WriteLine($"Error opening output WAV file: {fullOutputPath}");
                    throw new FMODException("Failed to open output WAV file");
                }
                Helper.WriteLogMessage(logFile, "INFO", nameof(ProcessSubSound), $"WAV file opened successfully: {fullOutputPath}", verboseLogEnabled);

                if (!Helper.WriteWAVHeader(wavFile, soundInfo.sampleRate, soundInfo.channels, soundInfo.soundLengthBytes, soundInfo.bitsPerSample, soundInfo.format))
                {
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(ProcessSubSound), $"Error writing WAV header to file: {fullOutputPath}", verboseLogEnabled);
                    Console.Error.WriteLine($"Error writing WAV header to file: {fullOutputPath}");
                    throw new FMODException("Failed to write WAV header");
                }
                Helper.WriteLogMessage(logFile, "INFO", nameof(ProcessSubSound), "WAV header written successfully", verboseLogEnabled);

                int chunkCount = 0;
                bool writeSuccess = false;

                switch (soundInfo.format)
                {
                    case 1: // FMOD_SOUND_FORMAT_PCM8
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<byte>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile);
                        break;
                    case 2: // FMOD_SOUND_FORMAT_PCM16
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile);
                        break;
                    case 3: // FMOD_SOUND_FORMAT_PCM24
                        writeSuccess = AudioProcessor.WritePCM24DataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile);
                        break;
                    case 4: // FMOD_SOUND_FORMAT_PCM32
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile);
                        break;
                    case 5: // FMOD_SOUND_FORMAT_PCMFLOAT
                        writeSuccess = AudioProcessor.WritePCMFloatDataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile);
                        break;
                    default:
                        Helper.WriteLogMessage(logFile, "WARNING", nameof(ProcessSubSound), $"Unsupported format detected: {soundInfo.format}. Processing as PCM16 (potentially incorrect).", verboseLogEnabled);
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile);
                        break;
                }


                if (!writeSuccess)
                {
                    Helper.WriteLogMessage(logFile, "ERROR", nameof(ProcessSubSound), $"Error writing audio data to WAV file for sub-sound {subSoundIndex}", verboseLogEnabled);
                    Console.Error.WriteLine($"Error writing audio data to WAV file for sub-sound {subSoundIndex}");
                    throw new FMODException("Failed to write audio data to WAV file");
                }

                Helper.WriteLogMessage(logFile, "INFO", nameof(ProcessSubSound), "Sub-sound processing finished successfully", verboseLogEnabled);
                Console.WriteLine(" Status: Success" + Environment.NewLine);
            }
        }

        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

            if (args.Length < 1)
            {
                UsageHelper.Usage_Simple();
                return 1;
            }

            if (args[0] == "-h" || args[0] == "-help")
            {
                UsageHelper.Usage_Detail();
                return 0;
            }

            string inputFilePath = "";
            string outputDirectoryPath = "";
            bool verboseLogEnabled = false;
            StreamWriter logFile = null;

            try
            {
                inputFilePath = args[0];
                outputDirectoryPath = Path.GetDirectoryName(inputFilePath);

                for (int i = 1; i < args.Length; ++i)
                {
                    string arg = args[i];
                    if (arg == "-res")
                    {
                        outputDirectoryPath = Path.GetDirectoryName(inputFilePath);
                    }
                    else if (arg == "-exe")
                    {
                        outputDirectoryPath = AppDomain.CurrentDomain.BaseDirectory;
                    }
                    else if (arg == "-o")
                    {
                        if (i + 1 < args.Length)
                        {
                            outputDirectoryPath = args[++i];
                        }
                        else
                        {
                            Console.Error.WriteLine("Error: -o option requires an output directory path.");
                            return 1;
                        }
                    }
                    else if (arg == "-v")
                    {
                        verboseLogEnabled = true;
                    }
                    else
                    {
                        Console.Error.WriteLine($"Error: Invalid option: {arg}");
                        UsageHelper.Usage_Simple();
                        return 1;
                    }
                }

                using (var soundWrapper = new FMODSound(inputFilePath))
                {
                    IntPtr sound = soundWrapper.Sound;

                    int numSubSounds = 0;
                    Helper.CheckFMODResult(FMOD.Sound_GetNumSubSounds(sound, out numSubSounds), "FMOD::Sound::getNumSubSounds failed");

                    if (numSubSounds > 0)
                    {
                        Console.WriteLine(Environment.NewLine + " ===== '" + Path.GetFileName(inputFilePath) + "' Processing Start =====" + Environment.NewLine);

                        string outputDirectory = Path.Combine(outputDirectoryPath, Path.GetFileNameWithoutExtension(inputFilePath));  // 통합 출력 디렉토리

                        Directory.CreateDirectory(outputDirectory); // CreateDirectory는 이미 존재하면 아무것도 하지 않음.
                        Console.WriteLine(" Created directory: " + outputDirectory);


                        string logFilePath = "";
                        if (verboseLogEnabled)
                        {
                            logFilePath = Path.Combine(outputDirectory, "_" + Path.GetFileNameWithoutExtension(inputFilePath) + ".log");
                            Console.WriteLine($" Log file path: {logFilePath}");
                            Console.Error.WriteLine();
                            logFile = new StreamWriter(logFilePath, false, Encoding.UTF8); // false for overwrite
                            if (logFile == null || !logFile.BaseStream.CanWrite)
                            {
                                Console.Error.WriteLine($"Error creating log file: {logFilePath}");
                                verboseLogEnabled = false;
                            }
                            else
                            {
                                Helper.WriteLogMessage(logFile, "INFO", nameof(Main), $"Log file opened: {logFilePath}", verboseLogEnabled);
                                Helper.WriteLogMessage(logFile, "INFO", nameof(Main), $"Processing FSB file: {inputFilePath}", verboseLogEnabled);
                            }
                        }


                        for (int i = 0; i < numSubSounds; ++i)
                        {
                            IntPtr subSound;
                            var result = FMOD.Sound_GetSubSound(sound, i, out subSound);
                            if (result != FMOD.RESULT.OK)
                            {
                                Console.Error.WriteLine($"FMOD::Sound::getSubSound failed for sub-sound {i}: {FMOD.ErrorString(result)}");
                                continue;
                            }
                            ProcessSubSound(FMODSystem.System, subSound, i, numSubSounds, Path.GetFileNameWithoutExtension(inputFilePath), outputDirectory, verboseLogEnabled, logFile); // outputDirectory 사용

                            // Release each subsound
                            FMOD.Sound_Release(subSound);
                        }

                    }
                    else
                    {
                        Console.WriteLine("No sub-sounds found in the audio file.");
                    }

                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("\n\n\n");
                Console.Error.WriteLine(" ===== ERROR ===== ");
                Console.Error.WriteLine(" Exception caught: " + e.Message);
                Console.Error.WriteLine();
                Console.Error.WriteLine(" Press any key to continue...");
                Console.ReadKey();
                return 1;
            }
            finally
            {
                FMODSystem.Close(); // Ensure FMOD system is closed
                if (logFile != null)
                {
                    logFile.WriteLine();
                    Helper.WriteLogMessage(logFile, "INFO", nameof(Main), $"Processing finished for FSB file: {Path.GetFileName(inputFilePath)}", verboseLogEnabled);
                    logFile.Dispose();
                }

            }
            Console.WriteLine(" ===== '" + Path.GetFileName(inputFilePath) + "' Processing End =====" + Environment.NewLine);

            return 0;
        }
    }
}