using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FMOD;
using System.Globalization;
using System.Runtime.InteropServices;

namespace fsbcstest
{
    public static class Constants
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
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(" ===== Welcome to FSB Extractor =====");
            Console.Error.WriteLine(" This program extracts sounds from *.fsb files and saves them as *.wav files.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(" Usage: program <audio_file_path> [Options]");
            Console.Error.WriteLine("        (* If you omit the option, the '-res' option is applied by default.)");
            Console.Error.WriteLine("        (** For detailed usage instructions, please refer to `program -h` or `program -help`.)");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("   <audio_file_path> : Path to the FSB audio file");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("   [Options]         : -res                  : Save wav files in the same folder as fsb file (default)");
            Console.Error.WriteLine("                       -exe                  : Save wav files in the same folder as exe file");
            Console.Error.WriteLine("                       -o <output_directory> : Save wav files in the user-specified folder");
            Console.Error.WriteLine("                       -v                    : Enable verbose logging for chunk processing verification");
        }

        static void Usage_Detail()
        {
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(" ===== Welcome to FSB Extractor =====");
            Console.Error.WriteLine(" This program extracts sounds from *.fsb files and saves them as *.wav files.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(" Usage: program <audio_file_path> [Options]");
            Console.Error.WriteLine("        (* If you omit the option, the '-res' option is applied by default.)");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(" <audio_file_path> : This is the required path to the *.fsb audio file.");
            Console.Error.WriteLine("                     (* Example: \"C:\\sounds\\music.fsb\" or \"audio.fsb\")");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(" [Options] : These are optional settings. You can choose one of the following options to specify the output folder.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("   -res    : Save *.wav files in the same folder as the *.fsb file. (Default option)");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("             If the *.fsb file path is 'C:\\sounds\\music.fsb', output files will be saved in the 'C:\\sounds' folder.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("             This is generally useful when you want to manage output files together within the resource folder.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("   -exe    : Save *.wav files in the folder where the executable (*.exe) file is located.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("             If the program is 'D:\\tools\\audio_extractor.exe' and you use the '-exe' option,");
            Console.Error.WriteLine("               output files will be saved in the 'D:\\tools' folder.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("             This is useful when you want to manage output files in the same location as the executable.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("   -o <output_directory>");
            Console.Error.WriteLine("           : Save *.wav files in the user-specified directory.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("             You need to enter the path of the folder where you want to save the *.wav files");
            Console.Error.WriteLine("               in the <output_directory> place. (* Example: -o \"C:\\output\" or -o \"output_wav\")");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("   -v      : Enable verbose logging to verify chunk processing.");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine("             When this option is enabled, detailed information about each audio chunk");
            Console.Error.WriteLine("               read from the FSB file will be logged to a file (*.log).");
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(Environment.NewLine);
            Console.Error.WriteLine(" Usage Examples:");
            Console.Error.WriteLine("   program audio.fsb                           (Default option: same as -res)");
            Console.Error.WriteLine("   program music.fsb -res                      (Save in the same folder as the *.fsb file)");
            Console.Error.WriteLine("   program sounds.fsb -exe                     (Save in the same folder as the executable file)");
            Console.Error.WriteLine("   program voices.fsb -o \"C:\\output\\audio\"     (Save in the absolute path folder)");
            Console.Error.WriteLine("   program effects.fsb -o \"output_wav\"         (Save in the relative path folder)");
            Console.Error.WriteLine("   program music.fsb -v                        (Enable verbose logging)");
        }

        static void CheckFMODResult(RESULT result, string message)
        {
            if (result != RESULT.OK)
            {
                throw new Exception(message + ": " + Error.String(result));
            }
        }

        class FMODSystemWrapper : IDisposable
        {
            private FMOD.System system;

            public FMODSystemWrapper()
            {
                // Explicitly load fmodL.dll from current directory
                string dllPath = Path.Combine(Environment.CurrentDirectory, "fmodL.dll");
                if (!File.Exists(dllPath))
                {
                    throw new FileNotFoundException("fmodL.dll not found in current directory.", dllPath);
                }
                IntPtr dllHandle = LoadLibrary(dllPath);
                if (dllHandle == IntPtr.Zero)
                {
                    int lastError = Marshal.GetLastWin32Error();
                    throw new Exception($"Failed to load fmodL.dll. Error code: {lastError}");
                }
                // FMOD.Factory.SetOutputByAddress(dllHandle); // Set dll handle for FMOD factory

                RESULT result = FMOD.Factory.System_Create(out system);
                CheckFMODResult(result, "FMOD::System_Create failed");

                uint version = 0;
                result = system.getVersion(out version);
                CheckFMODResult(result, "FMOD::System::getVersion failed");

                if (version < VERSION.number)
                {
                    Console.Error.WriteLine($" FMOD lib version {version:X} is less than header version {VERSION.number}");
                    throw new Exception("FMOD version mismatch");
                }

                result = system.init(32, INITFLAGS.NORMAL, IntPtr.Zero);
                CheckFMODResult(result, "FMOD::System::init failed");
            }

            public FMOD.System GetSystem()
            {
                return system;
            }

            public void Dispose()
            {
                if (system.hasHandle())
                {
                    RESULT result = system.close();
                    if (result != RESULT.OK)
                    {
                        Console.Error.WriteLine($" FMOD::System::close failed: {Error.String(result)}");
                    }
                    result = system.release();
                    if (result != RESULT.OK)
                    {
                        Console.Error.WriteLine($" FMOD::System::release failed: {Error.String(result)}");
                    }
                    system.clearHandle();
                }
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            private static extern IntPtr LoadLibrary(string dllToLoad);
        }


        class FMODSoundWrapper : IDisposable
        {
            private FMOD.Sound sound;

            public FMODSoundWrapper(FMOD.System system, string filePath)
            {
                CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO();
                exinfo.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(exinfo);
                RESULT result = system.createSound(filePath, MODE.CREATESTREAM, ref exinfo, out sound);
                CheckFMODResult(result, "FMOD::System::createSound failed for " + filePath);
            }

            public FMOD.Sound GetSound()
            {
                return sound;
            }

            public void Dispose()
            {
                if (sound.hasHandle())
                {
                    RESULT result = sound.release();
                    if (result != RESULT.OK)
                    {
                        Console.Error.WriteLine($" FMOD::Sound::release failed: {Error.String(result)}");
                    }
                    sound.clearHandle();
                }
            }
        }

        static string SanitizeFileName(string fileName)
        {
            Dictionary<char, string> charMap = new Dictionary<char, string>() {
                {'<', "〈"}, {'>', "〉"}, {':', "："}, {'\"', "＂"}, {'/', "／"},
                {'\\', "￦"}, {'|', "｜"}, {'?', "？"}, {'*', "＊"}
            };
            string sanitized = fileName;
            foreach (var pair in charMap)
            {
                sanitized = sanitized.Replace(pair.Key.ToString(), pair.Value);
            }
            return sanitized;
        }

        static bool WriteWAVHeader(FileStream fileStream, int sampleRate, int channels, uint dataSize, int bitsPerSample, SOUND_FORMAT format)
        {
            if (!fileStream.CanWrite)
            {
                Console.Error.WriteLine(" Error: Output file is not open.");
                return false;
            }

            using (BinaryWriter writer = new BinaryWriter(fileStream, Encoding.UTF8, true))
            {
                try
                {
                    writer.Write(Encoding.ASCII.GetBytes(Constants.RIFF_HEADER));
                    writer.Write((uint)(36 + dataSize));
                    writer.Write(Encoding.ASCII.GetBytes(Constants.WAVE_FORMAT));
                    writer.Write(Encoding.ASCII.GetBytes(Constants.FMT_CHUNK));
                    writer.Write((uint)16);
                    writer.Write((ushort)(format == SOUND_FORMAT.PCMFLOAT ? Constants.FORMAT_PCM_FLOAT : Constants.FORMAT_PCM));
                    writer.Write((ushort)channels);
                    writer.Write((uint)sampleRate);
                    writer.Write((uint)((ulong)sampleRate * (ulong)channels * (ulong)bitsPerSample / Constants.BITS_IN_BYTE));
                    writer.Write((ushort)(channels * bitsPerSample / Constants.BITS_IN_BYTE));
                    writer.Write((ushort)bitsPerSample);
                    writer.Write(Encoding.ASCII.GetBytes(Constants.DATA_CHUNK));
                    writer.Write((uint)dataSize);

                }
                catch (IOException e)
                {
                    Console.Error.WriteLine(" Error writing WAV header: " + e.Message);
                    return false;
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine(" Error writing WAV header: " + e.Message);
                    return false;
                }
            }
            return true;
        }

        static void WriteLogMessage(StreamWriter logFile, string level, string functionName, string message, bool verboseLogEnabled)
        {
            if (logFile != null && verboseLogEnabled)
            {
                DateTime now = DateTime.Now;
                string timestamp = now.ToString("yyyy-MM-dd HH:mm:ss");
                logFile.WriteLine($"[{timestamp}] [{level}] [{functionName}] {message}");
            }
        }

        static class AudioProcessor
        {
            public static bool WriteAudioDataChunk<BufferType>(FMOD.Sound subSound, FileStream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile) where BufferType : struct
            {
                uint bufferSizeInBytes = Constants.CHUNK_SIZE;
                BufferType[] buffer = new BufferType[bufferSizeInBytes / System.Runtime.InteropServices.Marshal.SizeOf(typeof(BufferType))];
                uint totalBytesRead = 0;
                GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned); // Pin the buffer

                WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Start WriteAudioDataChunk - subSoundIndex: {subSoundIndex}, soundLengthBytes: {soundLengthBytes}, BufferType: {typeof(BufferType).Name}", verboseLogEnabled); // 함수 시작 로그 추가

                try
                {
                    while (totalBytesRead < soundLengthBytes)
                    {
                        uint bytesToRead = Math.Min(bufferSizeInBytes, (uint)(soundLengthBytes - totalBytesRead));
                        WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Reading chunk {++chunkCount} - Bytes to read: {bytesToRead}", verboseLogEnabled);

                        uint bytesRead = 0;
                        IntPtr bufferPtr = handle.AddrOfPinnedObject(); // Get pointer to pinned buffer
                        RESULT fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out bytesRead);
                        if (fmodSystemResult != RESULT.OK)
                        {
                            WriteLogMessage(logFile, "ERROR", "WriteAudioDataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount}: {Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                            Console.Error.WriteLine($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}");
                            return false;
                        }
                        WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"FMOD::Sound::readData successful - Bytes read: {bytesRead}", verboseLogEnabled);

                        try
                        {
                            using (BinaryWriter writer = new BinaryWriter(wavFile, Encoding.UTF8, true))
                            {
                                writer.Write(ToByteArray<BufferType>(buffer), 0, (int)bytesRead);
                            }
                            WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Chunk {chunkCount} data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
                        }
                        catch (IOException e)
                        {
                            WriteLogMessage(logFile, "ERROR", "WriteAudioDataChunk", $"Error writing WAV data for chunk {chunkCount}: {e.Message}", verboseLogEnabled);
                            Console.Error.WriteLine(" Error writing WAV data: " + e.Message);
                            return false;
                        }
                        totalBytesRead += bytesRead;
                    }
                    WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Finished WriteAudioDataChunk - subSoundIndex: {subSoundIndex}, totalBytesRead: {totalBytesRead}", verboseLogEnabled); // 함수 종료 로그 추가
                    return true;
                }
                finally
                {
                    handle.Free(); // Unpin the buffer in finally block to ensure it's always unpinned
                }
            }


            public static bool WritePCM24DataChunk(FMOD.Sound subSound, FileStream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile)
            {
                byte[] buffer = new byte[Constants.CHUNK_SIZE];
                uint totalBytesRead = 0;
                GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned); // Pin the buffer

                WriteLogMessage(logFile, "INFO", "WritePCM24DataChunk", $"Start WritePCM24DataChunk - subSoundIndex: {subSoundIndex}, soundLengthBytes: {soundLengthBytes}", verboseLogEnabled); // 함수 시작 로그 추가

                try
                {
                    while (totalBytesRead < soundLengthBytes)
                    {
                        uint bytesToRead = Math.Min(Constants.CHUNK_SIZE, (uint)(soundLengthBytes - totalBytesRead));
                        WriteLogMessage(logFile, "INFO", "WritePCM24DataChunk", $"Reading chunk {++chunkCount} (PCM24) - Bytes to read: {bytesToRead}", verboseLogEnabled);

                        uint bytesRead = 0;
                        IntPtr bufferPtr = handle.AddrOfPinnedObject(); // Get pointer to pinned buffer
                        RESULT fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out bytesRead);
                        if (fmodSystemResult != RESULT.OK)
                        {
                            WriteLogMessage(logFile, "ERROR", "WritePCM24DataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount} (PCM24): {Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                            Console.Error.WriteLine($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}");
                            return false;
                        }
                        WriteLogMessage(logFile, "INFO", "WritePCM24DataChunk", $"FMOD::Sound::readData successful - Bytes read: {bytesRead}", verboseLogEnabled);

                        try
                        {
                            using (BinaryWriter writer = new BinaryWriter(wavFile, Encoding.UTF8, true))
                            {
                                for (uint i = 0; i < bytesRead; i += 3)
                                {
                                    if (i + 2 < bytesRead)
                                    {
                                        writer.Write(buffer[i]);
                                        writer.Write(buffer[i + 1]);
                                        writer.Write(buffer[i + 2]);
                                    }
                                }
                            }
                            WriteLogMessage(logFile, "INFO", "WritePCM24DataChunk", $"Chunk {chunkCount} (PCM24) data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
                        }
                        catch (IOException e)
                        {
                            WriteLogMessage(logFile, "ERROR", "WritePCM24DataChunk", $"Error writing WAV data for chunk {chunkCount} (PCM24): {e.Message}", verboseLogEnabled);
                            Console.Error.WriteLine(" Error writing WAV data: " + e.Message);
                            return false;
                        }
                        totalBytesRead += bytesRead;
                    }
                    WriteLogMessage(logFile, "INFO", "WritePCM24DataChunk", $"Finished WritePCM24DataChunk - subSoundIndex: {subSoundIndex}, totalBytesRead: {totalBytesRead}", verboseLogEnabled); // 함수 종료 로그 추가
                    return true;
                }
                finally
                {
                    handle.Free(); // Unpin the buffer in finally block to ensure it's always unpinned
                }
            }

            public static bool WritePCMFloatDataChunk(FMOD.Sound subSound, FileStream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile)
            {
                uint bufferSizeInBytes = Constants.CHUNK_SIZE;
                float[] floatBuffer = new float[bufferSizeInBytes / System.Runtime.InteropServices.Marshal.SizeOf(typeof(float))];
                uint totalBytesRead = 0;
                GCHandle handle = GCHandle.Alloc(floatBuffer, GCHandleType.Pinned); // Pin the buffer

                WriteLogMessage(logFile, "INFO", "WritePCMFloatDataChunk", $"Start WritePCMFloatDataChunk - subSoundIndex: {subSoundIndex}, soundLengthBytes: {soundLengthBytes}", verboseLogEnabled); // 함수 시작 로그 추가

                try
                {
                    while (totalBytesRead < soundLengthBytes)
                    {
                        uint bytesToRead = Math.Min(bufferSizeInBytes, (uint)(soundLengthBytes - totalBytesRead));
                        WriteLogMessage(logFile, "INFO", "WritePCMFloatDataChunk", $"Reading chunk {++chunkCount} (PCMFLOAT) - Bytes to read: {bytesToRead}", verboseLogEnabled);

                        uint bytesRead = 0;
                        IntPtr bufferPtr = handle.AddrOfPinnedObject(); // Get pointer to pinned buffer
                        RESULT fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out bytesRead);
                        if (fmodSystemResult != RESULT.OK)
                        {
                            WriteLogMessage(logFile, "ERROR", "WritePCMFloatDataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount} (PCMFLOAT): {Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled);
                            Console.Error.WriteLine($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}");
                            return false;
                        }
                        WriteLogMessage(logFile, "INFO", "WritePCMFloatDataChunk", $"FMOD::Sound::readData successful - Bytes read: {bytesRead}", verboseLogEnabled);

                        try
                        {
                            using (BinaryWriter writer = new BinaryWriter(wavFile, Encoding.UTF8, true))
                            {
                                writer.Write(ToByteArray<float>(floatBuffer), 0, (int)bytesRead);
                            }
                            WriteLogMessage(logFile, "INFO", "WritePCMFloatDataChunk", $"Chunk {chunkCount} (PCMFLOAT) data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled);
                        }
                        catch (IOException e)
                        {
                            WriteLogMessage(logFile, "ERROR", "WritePCMFloatDataChunk", $"Error writing WAV data for chunk {chunkCount} (PCMFLOAT): {e.Message}", verboseLogEnabled);
                            Console.Error.WriteLine(" Error writing WAV data: " + e.Message);
                            return false;
                        }
                        totalBytesRead += bytesRead;
                    }
                    WriteLogMessage(logFile, "INFO", "WritePCMFloatDataChunk", $"Finished WritePCMFloatDataChunk - subSoundIndex: {subSoundIndex}, totalBytesRead: {totalBytesRead}", verboseLogEnabled); // 함수 종료 로그 추가
                    return true;
                }
                finally
                {
                    handle.Free(); // Unpin the buffer in finally block to ensure it's always unpinned
                }
            }

            static byte[] ToByteArray<T>(T[] values) where T : struct
            {
                int size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(T));
                byte[] bytes = new byte[size * values.Length];
                Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
                return bytes;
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

        static SoundInfo GetSoundInfo(FMOD.Sound subSound, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile) // logFile 파라미터 추가
        {
            SoundInfo info = new SoundInfo();
            RESULT fmodSystemResult;
            float defaultFrequency;
            int defaultPriority;

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"Start GetSoundInfo - subSoundIndex: {subSoundIndex}", verboseLogEnabled); // 함수 시작 로그 추가

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound format...", verboseLogEnabled); // logFile 전달
            fmodSystemResult = subSound.getFormat(out info.soundType, out info.format, out info.channels, out info.bitsPerSample);
            WriteLogMessage(logFile, "DEBUG", "GetSoundInfo", $"FMOD::Sound::getFormat raw result: {fmodSystemResult}, Enum Result Code: {(int)fmodSystemResult}", verboseLogEnabled); // Raw Result Code 추가
            if (fmodSystemResult != RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getFormat failed for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}", verboseLogEnabled); // logFile 전달
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getFormat failed for sub-sound {subSoundIndex}");
            }
            else
            {
                string formatStr, soundTypeStr;
                switch (info.format)
                {
                    case SOUND_FORMAT.PCM8: formatStr = "FMOD_SOUND_FORMAT_PCM8"; break;
                    case SOUND_FORMAT.PCM16: formatStr = "FMOD_SOUND_FORMAT_PCM16"; break;
                    case SOUND_FORMAT.PCM24: formatStr = "FMOD_SOUND_FORMAT_PCM24"; break;
                    case SOUND_FORMAT.PCM32: formatStr = "FMOD_SOUND_FORMAT_PCM32"; break;
                    case SOUND_FORMAT.PCMFLOAT: formatStr = "FMOD_SOUND_FORMAT_PCMFLOAT"; break;
                    case SOUND_FORMAT.BITSTREAM: formatStr = "FMOD_SOUND_FORMAT_BITSTREAM"; break;
                    case SOUND_FORMAT.MAX: formatStr = "FMOD_SOUND_FORMAT_MAX"; break;
                    default: formatStr = "Unknown"; break;
                }
                switch (info.soundType)
                {
                    case SOUND_TYPE.UNKNOWN: soundTypeStr = "FMOD_SOUND_TYPE_UNKNOWN"; break;
                    case SOUND_TYPE.AIFF: soundTypeStr = "FMOD_SOUND_TYPE_AIFF"; break;
                    case SOUND_TYPE.ASF: soundTypeStr = "FMOD_SOUND_TYPE_ASF"; break;
                    case SOUND_TYPE.FLAC: soundTypeStr = "FMOD_SOUND_TYPE_FLAC"; break;
                    case SOUND_TYPE.FSB: soundTypeStr = "FMOD_SOUND_TYPE_FSB"; break;
                    case SOUND_TYPE.IT: soundTypeStr = "FMOD_SOUND_TYPE_IT"; break;
                    case SOUND_TYPE.MIDI: soundTypeStr = "FMOD_SOUND_TYPE_MIDI"; break;
                    case SOUND_TYPE.MOD: soundTypeStr = "FMOD_SOUND_TYPE_MOD"; break;
                    case SOUND_TYPE.MPEG: soundTypeStr = "FMOD_SOUND_TYPE_MPEG"; break;
                    case SOUND_TYPE.OGGVORBIS: soundTypeStr = "FMOD_SOUND_TYPE_OGGVORBIS"; break;
                    case SOUND_TYPE.PLAYLIST: soundTypeStr = "FMOD_SOUND_TYPE_PLAYLIST"; break;
                    case SOUND_TYPE.RAW: soundTypeStr = "FMOD_SOUND_TYPE_RAW"; break;
                    case SOUND_TYPE.S3M: soundTypeStr = "FMOD_SOUND_TYPE_S3M"; break;
                    case SOUND_TYPE.USER: soundTypeStr = "FMOD_SOUND_TYPE_USER"; break;
                    case SOUND_TYPE.WAV: soundTypeStr = "FMOD_SOUND_TYPE_WAV"; break;
                    case SOUND_TYPE.XM: soundTypeStr = "FMOD_SOUND_TYPE_XM"; break;
                    case SOUND_TYPE.XMA: soundTypeStr = "FMOD_SOUND_TYPE_XMA"; break;
                    case SOUND_TYPE.AUDIOQUEUE: soundTypeStr = "FMOD_SOUND_TYPE_AUDIOQUEUE"; break;
                    case SOUND_TYPE.MAX: soundTypeStr = "FMOD_SOUND_TYPE_MAX"; break;
                    default: soundTypeStr = "Unknown"; break;
                }
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getFormat successful - Sound Type: {soundTypeStr} ({info.soundType}, {(int)info.soundType}), Format: {formatStr} ({info.format}, {(int)info.format}), Channels: {info.channels}, Bits Per Sample: {info.bitsPerSample}", verboseLogEnabled); // logFile 전달 + 열거형 값과 숫자 값 모두 로깅
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting default sound parameters...", verboseLogEnabled); // logFile 전달
            fmodSystemResult = subSound.getDefaults(out defaultFrequency, out defaultPriority);
            WriteLogMessage(logFile, "DEBUG", "GetSoundInfo", $"FMOD::Sound::getDefaults raw result: {fmodSystemResult}, Enum Result Code: {(int)fmodSystemResult}", verboseLogEnabled); // Raw Result Code 추가
            if (fmodSystemResult != RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getDefaults failed for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}", verboseLogEnabled); // logFile 전달
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getDefaults failed for sub-sound {subSoundIndex}");
            }
            else
            {
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getDefaults successful - Default Frequency: {defaultFrequency}, Default Priority: {defaultPriority}", verboseLogEnabled); // logFile 전달 + 획득한 값 로깅
            }

            info.sampleRate = (defaultFrequency > 0) ? (int)defaultFrequency : 44100;
            WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"Default frequency from FMOD: {defaultFrequency}, Fallback Sample Rate: 44100, Final Sample Rate: {info.sampleRate}", verboseLogEnabled); // 주파수 관련 정보 상세 로그
            if (defaultFrequency <= 0)
            {
                WriteLogMessage(logFile, "WARNING", "GetSoundInfo", $"Default frequency from FMOD is invalid ({defaultFrequency} Hz). Using fallback sample rate: {info.sampleRate} Hz", verboseLogEnabled); // logFile 전달
                Console.WriteLine($" Warning: Invalid default frequency from FMOD, using fallback sample rate: {info.sampleRate} Hz");
            }
            WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"Final Sample Rate for WAV header: {info.sampleRate}", verboseLogEnabled); // logFile 전달

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound length in bytes...", verboseLogEnabled); // logFile 전달
            fmodSystemResult = subSound.getLength(out info.soundLengthBytes, TIMEUNIT.PCMBYTES);
            WriteLogMessage(logFile, "DEBUG", "GetSoundInfo", $"FMOD::Sound::getLength (bytes) raw result: {fmodSystemResult}, Enum Result Code: {(int)fmodSystemResult}", verboseLogEnabled); // Raw Result Code 추가
            if (fmodSystemResult != RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getLength (bytes) failed for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}", verboseLogEnabled); // logFile 전달
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getLength (bytes) failed for sub-sound {subSoundIndex}");
            }
            else
            {
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getLength (bytes) successful - Length: {info.soundLengthBytes} bytes", verboseLogEnabled); // logFile 전달 + 획득한 값 로깅
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound length in milliseconds...", verboseLogEnabled); // logFile 전달
            fmodSystemResult = subSound.getLength(out info.lengthMs, TIMEUNIT.MS);
            WriteLogMessage(logFile, "DEBUG", "GetSoundInfo", $"FMOD::Sound::getLength (ms) raw result: {fmodSystemResult}, Enum Result Code: {(int)fmodSystemResult}", verboseLogEnabled); // Raw Result Code 추가
            if (fmodSystemResult != RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getLength (ms) failed for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}", verboseLogEnabled); // logFile 전달
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getLength (ms) failed for sub-sound {subSoundIndex}");
            }
            else
            {
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getLength (ms) successful - Length: {info.lengthMs} ms", verboseLogEnabled); // logFile 전달 + 획득한 값 로깅
            }

            // StringBuilder nameBuilder = new StringBuilder(256); // Removed StringBuilder
            string nameString = ""; // Changed to string
            fmodSystemResult = subSound.getName(out nameString, 256); // Modified to out string, and capacity directly as int
            WriteLogMessage(logFile, "DEBUG", "GetSoundInfo", $"FMOD::Sound::getName raw result: {fmodSystemResult}, Enum Result Code: {(int)fmodSystemResult}", verboseLogEnabled); // Raw Result Code 추가
            if (fmodSystemResult != RESULT.OK && fmodSystemResult != RESULT.ERR_TAGNOTFOUND)
            {
                WriteLogMessage(logFile, "WARNING", "GetSoundInfo", $"FMOD::Sound::getName failed or tag not found for sub-sound {subSoundIndex}: {Error.String(fmodSystemResult)}", verboseLogEnabled); // logFile 전달
                info.subSoundName = "";
            }
            else
            {
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getName {(fmodSystemResult == RESULT.OK ? "successful" : "tag not found")} - Raw Name: \"{nameString}\", Sanitized Name: \"{SanitizeFileName(nameString)}\"", verboseLogEnabled); // logFile 전달 + raw 이름과 sanitized 이름 모두 로깅 + 성공/실패 케이스 명시
                info.subSoundName = nameString;
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"Finished GetSoundInfo - subSoundIndex: {subSoundIndex}, subSoundName: {info.subSoundName}", verboseLogEnabled); // 함수 종료 로그 추가

            return info;
        }

        static void ProcessSubSound(FMOD.System fmodSystem, FMOD.Sound subSound, int subSoundIndex, int totalSubSounds, string baseFileName, string outputDirectoryPath, bool verboseLogEnabled)
        {
            StreamWriter logFile = null;
            string outputFileName = "";
            string fullOutputPath = "";
            string logFilePath = "";

            WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Start ProcessSubSound - subSoundIndex: {subSoundIndex}, totalSubSounds: {totalSubSounds}, baseFileName: {baseFileName}, outputDirectoryPath: {outputDirectoryPath}", verboseLogEnabled); // 함수 시작 로그 추가

            try
            {
                SoundInfo soundInfo = GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile); // GetSoundInfo에 logFile 전달 (인수 4개 - 정상)

                outputFileName = !string.IsNullOrEmpty(soundInfo.subSoundName) ? SanitizeFileName(soundInfo.subSoundName) : SanitizeFileName(baseFileName + "_" + (subSoundIndex + 1));
                fullOutputPath = Path.Combine(outputDirectoryPath, outputFileName + ".wav");

                if (verboseLogEnabled)
                {
                    logFilePath = Path.ChangeExtension(fullOutputPath, ".log"); // Modified line
                    logFile = new StreamWriter(logFilePath, false, Encoding.UTF8);
                }

                WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}", verboseLogEnabled); // 인수 5개 - 정상
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Output file name: {outputFileName}, Full output path: {fullOutputPath}, Log file path: {logFilePath}", verboseLogEnabled); // 파일 경로 정보 로그 추가
                CheckFMODResult(subSound.seekData(0), $"FMOD::Sound::seekData failed for sub-sound {subSoundIndex}");
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", "FMOD::Sound::seekData successful", verboseLogEnabled); // 인수 5개 - 정상


                // ===>  콘솔 출력 코드 복구 (이 부분 추가) <===
                Console.WriteLine($" Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}:");
                Console.WriteLine($" Name: {(string.IsNullOrEmpty(soundInfo.subSoundName) ? "" : soundInfo.subSoundName)}");
                Console.WriteLine($" Channels: {soundInfo.channels}");
                Console.WriteLine($" Sample Rate: {soundInfo.sampleRate} Hz");
                Console.WriteLine($" Length: {soundInfo.lengthMs} ms");


                using (FileStream wavFile = new FileStream(fullOutputPath, FileMode.Create, FileAccess.Write))
                {
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Output WAV file opened successfully: {fullOutputPath}", verboseLogEnabled); // 수정 완료: 인수 5개 - 정상
                    if (!WriteWAVHeader(wavFile, soundInfo.sampleRate, soundInfo.channels, soundInfo.soundLengthBytes, soundInfo.bitsPerSample, soundInfo.format))
                    {
                        WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing WAV header to file: {fullOutputPath}", verboseLogEnabled); // 수정 완료: 인수 5개 - 정상
                        Console.Error.WriteLine($" Error writing WAV header to file: {fullOutputPath}");
                        throw new Exception("Failed to write WAV header");
                    }
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", "WAV header written successfully", verboseLogEnabled); // 수정 완료: 인수 5개 - 정상
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"WAV Header parameters - Sample Rate: {soundInfo.sampleRate}, Channels: {soundInfo.channels}, Data Size: {soundInfo.soundLengthBytes}, Bits Per Sample: {soundInfo.bitsPerSample}, Format: {soundInfo.format}", verboseLogEnabled); // WAV 헤더 파라미터 로그 추가


                    int chunkCount = 0;
                    bool writeSuccess = false;

                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Starting data chunk processing - Format: {soundInfo.format}", verboseLogEnabled); // 데이터 청크 처리 시작 로그 추가
                    switch (soundInfo.format)
                    {
                        case SOUND_FORMAT.PCM8: writeSuccess = AudioProcessor.WriteAudioDataChunk<byte>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile); break;
                        case SOUND_FORMAT.PCM16: writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile); break;
                        case SOUND_FORMAT.PCM24: writeSuccess = AudioProcessor.WritePCM24DataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile); break;
                        case SOUND_FORMAT.PCM32: writeSuccess = AudioProcessor.WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile); break;
                        case SOUND_FORMAT.PCMFLOAT: writeSuccess = AudioProcessor.WritePCMFloatDataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile); break;
                        default:
                            WriteLogMessage(logFile, "WARNING", "ProcessSubSound", $"Unsupported format detected: {(int)soundInfo.format}. Processing as PCM16 (potentially incorrect).", verboseLogEnabled); // 수정 완료: 인수 5개 - 정상
                            writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile);
                            break;
                    }
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Data chunk processing finished - Success: {writeSuccess}", verboseLogEnabled); // 데이터 청크 처리 종료 로그 추가


                    if (!writeSuccess)
                    {
                        WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing audio data to WAV file for sub-sound {subSoundIndex}", verboseLogEnabled); // 수정 완료: 인수 5개 - 정상
                        Console.Error.WriteLine($" Error writing audio data to WAV file for sub-sound {subSoundIndex}");
                        throw new Exception("Failed to write audio data to WAV file");
                    }

                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", "Sub-sound processing finished successfully", verboseLogEnabled); // 수정 완료: 인수 5개 - 정상
                    Console.WriteLine(" Status: Successfully");
                    Console.WriteLine(Environment.NewLine);
                }
            }
            catch (Exception e)
            {
                WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Exception caught: {e.Message}", verboseLogEnabled); // 수정 완료: 인수 5개 - 정상
                Console.Error.WriteLine($" Exception caught in ProcessSubSound: {e.Message}");
                throw;
            }
            finally
            {
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Finished ProcessSubSound - subSoundIndex: {subSoundIndex}", verboseLogEnabled); // 함수 종료 로그 추가
                logFile?.Dispose();
            }
        }








        static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            CultureInfo.DefaultThreadCurrentCulture = new CultureInfo("en-US");

            if (args.Length < 1)
            {
                Usage_Simple();
                Environment.ExitCode = 1;
                return;
            }

            if (args[0] == "-h" || args[0] == "-help")
            {
                Usage_Detail();
                Environment.ExitCode = 0;
                return;
            }

            string inputFilePath = "";
            string outputDirectoryPath = "";
            bool verboseLogEnabled = false;

            WriteLogMessage(null, "INFO", "Main", "Program Start", verboseLogEnabled); // 프로그램 시작 로그 - logFile 이 null 이어도 verboseLogEnabled 가 false 이면 로그 안 남김

            try
            {
                using (FMODSystemWrapper fmodSystemWrapper = new FMODSystemWrapper())
                {
                    FMOD.System fmodSystem = fmodSystemWrapper.GetSystem();
                    inputFilePath = args[0];
                    outputDirectoryPath = Path.GetDirectoryName(inputFilePath);

                    WriteLogMessage(null, "INFO", "Main", $"Input File Path: {inputFilePath}, Initial Output Directory: {outputDirectoryPath}", verboseLogEnabled); // 입력 및 출력 경로 로그

                    for (int i = 1; i < args.Length; ++i)
                    {
                        string arg = args[i];
                        if (arg == "-res") outputDirectoryPath = Path.GetDirectoryName(inputFilePath);
                        else if (arg == "-exe") outputDirectoryPath = Environment.CurrentDirectory;
                        else if (arg == "-o")
                        {
                            if (i + 1 < args.Length) outputDirectoryPath = args[++i];
                            else
                            {
                                Console.Error.WriteLine(" Error: -o option requires an output directory path.");
                                Environment.ExitCode = 1;
                                return;
                            }
                        }
                        else if (arg == "-v") verboseLogEnabled = true;
                        else
                        {
                            Console.Error.WriteLine(" Error: Invalid option: " + arg);
                            Usage_Simple();
                            Environment.ExitCode = 1;
                            return;
                        }
                        WriteLogMessage(null, "INFO", "Main", $"Option processed: {arg}, Current Output Directory: {outputDirectoryPath}, Verbose Log Enabled: {verboseLogEnabled}", verboseLogEnabled); // 옵션 처리 로그
                    }

                    using (FMODSoundWrapper soundWrapper = new FMODSoundWrapper(fmodSystem, inputFilePath))
                    {
                        FMOD.Sound sound = soundWrapper.GetSound();

                        int numSubSounds = 0;
                        CheckFMODResult(sound.getNumSubSounds(out numSubSounds), "FMOD::Sound::getNumSubSounds failed");
                        WriteLogMessage(null, "INFO", "Main", $"Number of sub sounds found: {numSubSounds}", verboseLogEnabled); // 서브 사운드 개수 로그

                        if (numSubSounds > 0)
                        {
                            Console.WriteLine(Environment.NewLine + $" ===== '{Path.GetFileName(inputFilePath)}' Processing Start =====" + Environment.NewLine);
                            string finalOutputDirectoryPath = Path.Combine(outputDirectoryPath, Path.GetFileNameWithoutExtension(inputFilePath));
                            if (!Directory.Exists(finalOutputDirectoryPath))
                            {
                                try
                                {
                                    Directory.CreateDirectory(finalOutputDirectoryPath);
                                    Console.WriteLine(" Created directory: " + finalOutputDirectoryPath);
                                    WriteLogMessage(null, "INFO", "Main", $"Created output directory: {finalOutputDirectoryPath}", verboseLogEnabled); // 디렉토리 생성 로그
                                }
                                catch (IOException e)
                                {
                                    Console.Error.WriteLine("Error creating directory: " + finalOutputDirectoryPath + " - " + e.Message);
                                    finalOutputDirectoryPath = outputDirectoryPath;
                                    WriteLogMessage(null, "ERROR", "Main", $"Error creating directory: {finalOutputDirectoryPath} - {e.Message}", verboseLogEnabled); // 디렉토리 생성 에러 로그
                                }
                                catch (Exception e)
                                {
                                    Console.Error.WriteLine("Error creating directory: " + finalOutputDirectoryPath + " - " + e.Message);
                                    finalOutputDirectoryPath = outputDirectoryPath;
                                    WriteLogMessage(null, "ERROR", "Main", $"Error creating directory: {finalOutputDirectoryPath} - {e.Message}", verboseLogEnabled); // 디렉토리 생성 에러 로그
                                }
                            }


                            for (int i = 0; i < numSubSounds; ++i)
                            {
                                FMOD.Sound subSound = new FMOD.Sound();
                                RESULT result = sound.getSubSound(i, out subSound);
                                if (result != RESULT.OK)
                                {
                                    Console.Error.WriteLine($" FMOD::Sound::getSubSound failed for sub-sound {i}: {Error.String(result)}");
                                    WriteLogMessage(null, "ERROR", "Main", $"FMOD::Sound::getSubSound failed for sub-sound {i}: {Error.String(result)}", verboseLogEnabled); // getSubSound 실패 로그
                                    continue;
                                }
                                ProcessSubSound(fmodSystem, subSound, i, numSubSounds, Path.GetFileNameWithoutExtension(inputFilePath), finalOutputDirectoryPath, verboseLogEnabled);
                                subSound.release();
                                WriteLogMessage(null, "INFO", "Main", $"Sub-sound {i + 1} processing released", verboseLogEnabled); // 서브 사운드 release 로그
                            }
                        }
                        else
                        {
                            Console.WriteLine(" No sub-sounds found in the audio file.");
                            WriteLogMessage(null, "WARNING", "Main", "No sub-sounds found in the audio file.", verboseLogEnabled); // 서브 사운드 없음 경고 로그
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(" Exception caught: " + e.Message);
                WriteLogMessage(null, "ERROR", "Main", $"Exception caught in Main: {e.Message}", verboseLogEnabled); // Main 함수 예외 로그
                Environment.ExitCode = 1;
                return;
            }

            WriteLogMessage(null, "INFO", "Main", "Program End", verboseLogEnabled); // 프로그램 종료 로그
            Console.WriteLine($" ===== '{Path.GetFileName(inputFilePath)}' Processing End =====" + Environment.NewLine);
            Environment.ExitCode = 0;
        }
    }
}