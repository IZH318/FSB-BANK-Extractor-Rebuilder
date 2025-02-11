// SPDX-License-Identifier: MIT

/**
 * @file FSBExtractor.cs
 * @brief Extracts audio streams from FMOD Sound Bank (.fsb) files and saves them as Waveform Audio (.wav) files.
 *
 * @details
 * This program utilizes the FMOD Engine API (via the FMOD for .NET wrapper) to load and process FSB audio files.
 * It extracts individual sounds (sub-sounds) contained within the FSB file and saves each one as a separate WAV file.
 * The program supports different output options for saving the extracted WAV files, such as:
 * - Saving in the same directory as the FSB file (default).
 * - Saving in the same directory as the executable.
 * - Saving in a user-specified directory.
 *
 * Verbose logging is also available to provide detailed information about the extraction process,
 * which can be helpful for debugging or verifying the program's operation.
 *
 * **FMOD Engine Version Compatibility:**
 * - Designed and tested for FMOD Engine v2.02.26 (Studio API minor release, build 148250).
 * - Primary test platform: Windows 10 64-bit.
 * - Compatibility with other FMOD versions or platforms is not guaranteed.
 * - For best results, use FMOD Engine v2.02.26 for development and deployment.
 * - Download v2.02.26 from the FMOD website archive (if available) or your development sources.
 * - Refer to the FMOD Engine v2.02.26 documentation for troubleshooting.
 * - Using different versions may lead to unexpected behavior.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using FMOD;

namespace FSBExtractor
{
    /**
     * @namespace Constants
     * @brief Defines constant values used throughout the program.
     *
     * These constants are related to RIFF/WAVE file format, PCM data, and chunk sizes.
     * Using a static class helps to organize and avoid naming conflicts for these constants in C#.
     */
    static class Constants
    {
        public const string RIFF_HEADER = "RIFF";     // RIFF file header identifier
        public const string WAVE_FORMAT = "WAVE";     // WAVE format identifier within RIFF header
        public const string FMT_CHUNK = "fmt ";      // Format chunk identifier in WAVE file
        public const string DATA_CHUNK = "data";     // Data chunk identifier in WAVE file
        public const ushort FORMAT_PCM = 1;             // PCM format code for WAVE format chunk
        public const ushort FORMAT_PCM_FLOAT = 3;       // PCM Float format code for WAVE format chunk
        public const int BITS_IN_BYTE = 8;                // Number of bits in a byte
        public const uint CHUNK_SIZE = 4096;       // Default chunk size for reading audio data from FSB files (bytes)
        public const float MAX_SAMPLE_VALUE = 32767.0f;    // Maximum sample value for 16-bit PCM (not directly used in WAV header writing, but relevant for audio processing in general)
    }

    class Program
    {
        /**
         * @brief Displays simple usage instructions to the console error stream.
         *
         * This function is called when the program is run without any arguments or with insufficient arguments.
         * It provides a basic overview of how to use the program, including the required audio file path and available options.
         */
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

        /**
         * @brief Displays detailed usage instructions to the console error stream.
         *
         * This function is called when the program is run with the `-h` or `-help` option.
         * It provides comprehensive instructions on how to use the program, including detailed explanations of each option,
         * usage examples, and directory path clarifications.
         */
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

        /**
         * @brief Checks the result of an FMOD API call and throws an exception if it indicates an error.
         *
         * @param result The FMOD.RESULT value returned by an FMOD API function.
         * @param message A descriptive message to include in the exception if an error occurs.
         *
         * @throws System.Exception if the FMOD.RESULT is not FMOD.RESULT.OK.
         *
         * This function simplifies error handling by centralizing the check for FMOD errors.
         * If an error is detected, it throws a `System.Exception` with a combined error message
         * that includes the provided message and the FMOD error string obtained from `FMOD.Error.String`.
         */
        static void CheckFMODResult(FMOD.RESULT result, string message)
        {
            if (result != FMOD.RESULT.OK)
            {
                throw new Exception(message + ": " + FMOD.Error.String(result));
            }
        }

        /**
         * @class FMODSystem
         * @brief Manages the FMOD system object lifecycle using IDisposable pattern.
         *
         * This class is responsible for initializing and releasing the FMOD system.
         * It ensures that the FMOD system is properly created when an `FMODSystem` object is constructed
         * and released when the object is disposed, typically at the end of a `using` block.
         * This follows the RAII (Resource Acquisition Is Initialization) principle and the IDisposable pattern in .NET for resource management.
         */
        class FMODSystem : IDisposable
        {
            private FMOD.System system; // FMOD system object

            /**
             * @brief Constructor for FMODSystem.
             *
             * Initializes the FMOD system and checks for version compatibility.
             *
             * @throws System.Exception if FMOD system creation, version retrieval, or initialization fails.
             */
            public FMODSystem()
            {
                FMOD.Factory.System_Create(out system); // Create the main FMOD system object
                CheckFMODResult(system.getVersion(out uint version), "FMOD::System::getVersion failed"); // Get FMOD version

                // Check if the FMOD library version is compatible with the header version.
                if (version < VERSION.number)
                {
                    Console.Error.WriteLine($" FMOD lib version {version:X} is less than header version {VERSION.number}");
                    throw new Exception("FMOD version mismatch"); // Throw an exception if versions mismatch, indicating incompatibility.
                }

                CheckFMODResult(system.init(32, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "FMOD::System::init failed"); // Initialize the FMOD system
            }

            /**
             * @brief Returns the internal FMOD.System object.
             *
             * @return FMOD.System The FMOD system object.
             */
            public FMOD.System Get() { return system; }

            /**
             * @brief Dispose method (implementation of IDisposable interface).
             *
             * Closes and releases the FMOD system to free resources. Called automatically when the object is disposed, e.g., at the end of a `using` block.
             */
            public void Dispose()
            {
                if (system.hasHandle())
                {
                    var result = system.close(); // Close the FMOD system, releasing internal resources.
                    if (result != FMOD.RESULT.OK)
                    {
                        Console.Error.WriteLine($" FMOD::System::close failed: {FMOD.Error.String(result)}");
                    }
                    result = system.release(); // Release the FMOD system object, freeing up native memory.
                    if (result != FMOD.RESULT.OK)
                    {
                        Console.Error.WriteLine($" FMOD::System::release failed: {FMOD.Error.String(result)}");
                    }
                    system.clearHandle(); // Clear the handle to the FMOD system object, detaching it from the underlying native object.
                }
            }
        }

        /**
         * @class FMODSound
         * @brief Manages the FMOD sound object lifecycle using IDisposable pattern.
         *
         * This class is responsible for creating and releasing FMOD sound objects.
         * It ensures that sounds are properly loaded from files when an `FMODSound` object is constructed
         * and released when the object is disposed, typically at the end of a `using` block.
         * This follows the RAII principle and the IDisposable pattern in .NET for resource management.
         */
        class FMODSound : IDisposable
        {
            private FMOD.Sound sound; // FMOD sound object

            /**
             * @brief Constructor for FMODSound.
             *
             * Creates an FMOD sound object from the specified file path.
             *
             * @param system The initialized FMOD.System object.
             * @param filePath Path to the audio file to load.
             *
             * @throws System.Exception if FMOD sound creation fails.
             */
            public FMODSound(FMOD.System system, string filePath)
            {
                FMOD.CREATESOUNDEXINFO exinfo = new FMOD.CREATESOUNDEXINFO(); // Extra info for sound creation (struct)
                exinfo.cbsize = Marshal.SizeOf(exinfo); // Set the size of the struct to ensure proper data marshaling.
                var result = system.createSound(filePath, FMOD.MODE.CREATESTREAM, ref exinfo, out sound); // Create a sound object from file in stream mode for efficient memory usage.
                CheckFMODResult(result, $"FMOD::System::createSound failed for {filePath}"); // Check for errors during sound creation
            }

            /**
             * @brief Returns the internal FMOD.Sound object.
             *
             * @return FMOD.Sound The FMOD sound object.
             */
            public FMOD.Sound Get() { return sound; }

            /**
             * @brief Dispose method (implementation of IDisposable interface).
             *
             * Releases the FMOD sound object to free resources. Called automatically when the object is disposed, e.g., at the end of a `using` block.
             */
            public void Dispose()
            {
                if (sound.hasHandle())
                {
                    var result = sound.release(); // Release the FMOD sound object, freeing up resources associated with the loaded sound data.
                    if (result != FMOD.RESULT.OK)
                    {
                        Console.Error.WriteLine($" FMOD::Sound::release failed: {FMOD.Error.String(result)}");
                    }
                    sound.clearHandle(); // Clear the handle to the FMOD sound object, detaching it from the underlying native sound object.
                }
            }
        }

        /**
         * @brief Sanitizes a file name by replacing characters that are invalid or problematic in file systems.
         *
         * @param fileName The original file name string.
         * @return string The sanitized file name string.
         *
         * This function replaces characters like `<`, `>`, `:`, `"`, `/`, `\`, `|`, `?`, `*` with safe alternatives
         * to ensure that the file name is valid and does not cause issues when creating files on different operating systems.
         * It uses a Dictionary for efficient character replacement lookup and string manipulation.
         */
        static string SanitizeFileName(string fileName)
        {
            // Dictionary to store character replacements for sanitization.
            // Using a static dictionary improves performance by initializing it only once and reusing it across calls.
            var charMap = new Dictionary<char, string>
            {
                {'<', "〈"}, {'>', "〉"}, {':', "："}, {'\"', "＂"}, {'/', "／"},
                {'\\', "￦"}, {'|', "｜"}, {'?', "？"}, {'*', "＊"}
            };

            string sanitized = fileName; // Create a copy of the input file name to modify, leaving the original unchanged.
            // Replace each invalid character in the filename using the charMap.
            foreach (var kvp in charMap)
            {
                sanitized = sanitized.Replace(kvp.Key.ToString(), kvp.Value); // Replace each occurrence of the invalid character with its sanitized counterpart.
            }
            return sanitized; // Return the sanitized file name, which is safe for use in file systems.
        }

        /**
         * @brief Writes the WAV file header to the specified stream.
         *
         * @param file The output file stream (FileStream).
         * @param sampleRate Sample rate of the audio data in Hz.
         * @param channels Number of audio channels (1 for mono, 2 for stereo, etc.).
         * @param dataSize Size of the audio data in bytes.
         * @param bitsPerSample Number of bits per sample (e.g., 8, 16, 24, 32).
         * @param format FMOD.SOUND_FORMAT indicating the audio format (PCM, PCM Float).
         * @return bool True if the WAV header was written successfully, false otherwise.
         *
         * This function writes the standard WAV file header, including RIFF chunk, WAVE format, format chunk, and data chunk headers.
         * It calculates necessary header fields based on the provided audio parameters and writes them to the file stream in binary format using BinaryWriter.
         * Proper WAV header formatting is crucial for audio players to correctly interpret the WAV file. Error handling is included using try-catch blocks for file write operations.
         */
        static bool WriteWAVHeader(Stream file, int sampleRate, int channels, long dataSize, int bitsPerSample, SOUND_FORMAT format)
        {
            // Check if the output file stream is valid for writing to prevent exceptions and ensure proper operation.
            if (!file.CanWrite)
            {
                Console.Error.WriteLine(" Error: Output file is not open.");
                return false; // Return false if the file is not open, indicating header writing failure.
            }

            try
            {
                var bw = new BinaryWriter(file); // Binary writer for writing header data in binary format to the file stream.

                bw.Write(Encoding.ASCII.GetBytes(Constants.RIFF_HEADER)); // RIFF chunk identifier "RIFF"
                bw.Write((uint)(36 + dataSize));                           // Chunk size: Size of the entire WAV file from here to the end of file, minus 8 bytes (RIFF and WAVE identifiers).
                                                                           //  36 is the size of the standard WAV header (from WAVE format identifier to the data chunk header size).
                bw.Write(Encoding.ASCII.GetBytes(Constants.WAVE_FORMAT)); // WAVE format identifier "WAVE"
                bw.Write(Encoding.ASCII.GetBytes(Constants.FMT_CHUNK));    // Format chunk identifier "fmt " (note the space at the end)
                bw.Write((uint)16);                                       // Format chunk size:  Always 16 for PCM format, indicating the size of the fmt chunk data.
                // Audio format (PCM or PCM float) - determines the 'wFormatTag' field in the WAV header.
                //  Constants.FORMAT_PCM (1) for integer PCM, Constants.FORMAT_PCM_FLOAT (3) for floating-point PCM.
                bw.Write((ushort)(format == SOUND_FORMAT.PCMFLOAT ? Constants.FORMAT_PCM_FLOAT : Constants.FORMAT_PCM));
                bw.Write((ushort)channels);                                 // Number of channels (mono = 1, stereo = 2, etc.) - 'nChannels' field in WAV header.
                bw.Write((uint)sampleRate);                                 // Sample rate (samples per second) - 'nSamplesPerSec' field in WAV header.
                // Byte rate (bytes per second) = SampleRate * Channels * BitsPerSample / 8 - 'nAvgBytesPerSec' field in WAV header.
                bw.Write((uint)((long)sampleRate * channels * bitsPerSample / Constants.BITS_IN_BYTE));
                // Block align (bytes per sample block) = Channels * BitsPerSample / 8 - 'nBlockAlign' field in WAV header.
                //  Number of bytes for one sample including all channels.
                bw.Write((ushort)(channels * bitsPerSample / Constants.BITS_IN_BYTE));
                bw.Write((ushort)bitsPerSample);                            // Bits per sample - 'wBitsPerSample' field in WAV header. e.g., 8, 16, 24, 32.
                bw.Write(Encoding.ASCII.GetBytes(Constants.DATA_CHUNK));   // Data chunk header "data"
                bw.Write((uint)dataSize);                                   // Data chunk size: Size of the actual audio data in bytes - 'cbSize' field in WAV header.

                return true; // Header written successfully
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($" Error writing WAV header: {e.Message}");
                return false; // Error writing header, return false to indicate failure.
            }
        }

        /**
         * @brief Writes a formatted log message to the log file if verbose logging is enabled.
         *
         * @param logFile The log file stream (StreamWriter).
         * @param level Log level string (e.g., "INFO", "WARNING", "ERROR").
         * @param functionName Name of the function where the log message originates.
         * @param message The log message string.
         * @param verboseLogEnabled Boolean flag indicating if verbose logging is enabled.
         * @param errorCode FMOD.RESULT error code to log (optional, defaults to FMOD.RESULT.OK).
         *
         * This function handles writing log messages to the specified log file.
         * It includes a timestamp, log level, function name, and the message in each log entry.
         * If an FMOD error code is provided and not FMOD.RESULT.OK, it also includes the error code in the log message.
         * Logging is only performed if verboseLogEnabled is true and the log file stream is valid (not null).
         */
        static void WriteLogMessage(StreamWriter logFile, string level, string functionName, string message, bool verboseLogEnabled, RESULT errorCode = RESULT.OK)
        {
            // Check if logging is enabled and if the log file stream is valid (not null).
            if (logFile != null && verboseLogEnabled)
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"); // Get current timestamp in yyyy-MM-dd HH:mm:ss.fff format for detailed logging.

                // Format the log message and write to the log file.
                logFile.WriteLine($"[{timestamp}] [{level}] [{functionName}] {message}{(errorCode != RESULT.OK ? $" (Error code: {errorCode})" : "")}"); // Write formatted log entry to the log file.
            }
        }

        /**
         * @namespace AudioProcessor
         * @brief Static class containing functions for processing audio data chunks.
         *
         * This static class groups generic and specific functions responsible for reading audio data from FMOD sounds
         * and writing it to WAV files. It includes methods to handle different PCM formats (PCM8, PCM16, PCM24, PCM32, PCMFloat).
         * Using a static class for these utility functions improves code organization and prevents instantiation.
         */
        static class AudioProcessor
        {
            /**
             * @brief Generic method to write audio data chunk to a WAV file for various PCM formats.
             *
             * @tparam T Data type of the audio buffer (e.g., byte, short, int, float). Must be a struct.
             * @param subSound The FMOD.Sound object representing the sub-sound.
             * @param wavFile The output WAV file stream (FileStream).
             * @param soundLengthBytes Total length of the sub-sound in bytes.
             * @param subSoundIndex Index of the sub-sound being processed (for logging purposes).
             * @param chunkCount Counter for processed data chunks (for logging purposes).
             * @param verboseLogEnabled Boolean flag for verbose logging.
             * @param logFile The log file stream (StreamWriter).
             * @param bw BinaryWriter for writing binary data to the WAV file stream.
             * @return bool True if audio data chunks were written successfully, false otherwise.
             *
             * This generic method reads audio data in chunks from the FMOD sub-sound and writes it to the WAV file using BinaryWriter.
             * It handles PCM8, PCM16, PCM32, and PCMFloat formats based on the generic type parameter <T>, allowing for type-safe data handling.
             * Error handling, verbose logging, and resource management (using Marshal for unmanaged memory) are included to ensure robustness.
             */
            internal static bool WriteAudioDataChunk<T>(FMOD.Sound subSound, Stream wavFile, uint soundLengthBytes, int subSoundIndex, ref int chunkCount, bool verboseLogEnabled, StreamWriter logFile, BinaryWriter bw) where T : struct
            {
                uint totalBytesRead = 0; // Total bytes read from the FMOD sub-sound so far, initialized to 0.
                int sampleSize = Marshal.SizeOf(typeof(T)); // Size of a single audio sample in bytes, determined by the generic type T (e.g., 1 for byte, 2 for short, 4 for int/float).
                uint bytesToRead; // Number of bytes to read in each chunk iteration.
                IntPtr bufferPtr = IntPtr.Zero; // Pointer to the buffer for reading audio data from FMOD (unmanaged memory allocated using Marshal).

                try
                {
                    // Loop until all audio data bytes are read from the sub-sound.
                    while (totalBytesRead < soundLengthBytes)
                    {
                        bytesToRead = Math.Min(Constants.CHUNK_SIZE, soundLengthBytes - totalBytesRead); // Determine bytes to read for the current chunk, limited by CHUNK_SIZE or remaining bytes.
                        bufferPtr = Marshal.AllocHGlobal((int)bytesToRead); // Allocate unmanaged memory for the buffer using Marshal.AllocHGlobal, necessary for FMOD's readData API.

                        // Read audio data from the FMOD sub-sound into the allocated unmanaged buffer.
                        FMOD.RESULT fmodSystemResult = subSound.readData(bufferPtr, bytesToRead, out uint bytesRead);

                        // Check for errors during data reading from FMOD.
                        if (fmodSystemResult != FMOD.RESULT.OK)
                        {
                            WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Reading chunk {++chunkCount} - Bytes to read: {bytesToRead}", verboseLogEnabled); // Log chunk reading start (INFO level) with chunk number.
                            WriteLogMessage(logFile, "ERROR", "WriteAudioDataChunk", $"FMOD::Sound::readData failed for sub-sound {subSoundIndex}, chunk {chunkCount}: {FMOD.Error.String(fmodSystemResult)} (Result code: {(int)fmodSystemResult})", verboseLogEnabled); // Log FMOD error (ERROR level) with detailed error information.
                            Console.Error.WriteLine($" FMOD::Sound::readData failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}"); // Output error message to console error stream.
                            return false; // Indicate that reading data failed, aborting current sub-sound processing.
                        }

                        byte[] byteBuffer = new byte[bytesRead]; // Byte array to hold the read data in managed memory, for easier manipulation in .NET.
                        Marshal.Copy(bufferPtr, byteBuffer, 0, byteBuffer.Length); // Copy data from unmanaged buffer (bufferPtr) to managed byte array (byteBuffer).

                        // Write data to BinaryWriter based on the generic type T, handling different PCM formats appropriately.
                        if (typeof(T) == typeof(byte)) // PCM8 format (byte) - 8-bit unsigned integer PCM.
                        {
                            bw.Write(byteBuffer, 0, (int)bytesRead); // Write directly from the byte buffer to the WAV file for PCM8 format.
                        }
                        else if (typeof(T) == typeof(short)) // PCM16 format (short) - 16-bit signed integer PCM.
                        {
                            // Convert byte array to short array and write to BinaryWriter for PCM16 format.
                            for (int i = 0; i < bytesRead; i += sampleSize)
                            {
                                bw.Write(BitConverter.ToInt16(byteBuffer, i)); // Convert 2 bytes from byteBuffer to Int16 (short) and write to WAV file.
                            }
                        }
                        else if (typeof(T) == typeof(int)) // PCM32 format (int) - 32-bit signed integer PCM.
                        {
                            // Convert byte array to int array and write to BinaryWriter for PCM32 format.
                            for (int i = 0; i < bytesRead; i += sampleSize)
                            {
                                bw.Write(BitConverter.ToInt32(byteBuffer, i)); // Convert 4 bytes from byteBuffer to Int32 (int) and write to WAV file.
                            }
                        }
                        else if (typeof(T) == typeof(float)) // PCMFLOAT format (float) - 32-bit IEEE floating-point PCM.
                        {
                            // Convert byte array to float array and write to BinaryWriter for PCMFloat format.
                            for (int i = 0; i < bytesRead; i += sampleSize)
                            {
                                bw.Write(BitConverter.ToSingle(byteBuffer, i)); // Convert 4 bytes from byteBuffer to Single (float) and write to WAV file.
                            }
                        }
                        else if (typeof(T) == typeof(Pcm24)) // PCM24 format (custom struct, treated as 24-bit packed PCM).
                        {
                            // Special handling for PCM24: write 3 bytes at a time directly from byte buffer, as .NET does not have a built-in 24-bit integer type.
                            for (int i = 0; i < bytesRead; i += 3)
                            {
                                bw.Write(byteBuffer[i]);     // Write byte 1 (LSB for typical little-endian 24-bit PCM)
                                bw.Write(byteBuffer[i + 1]); // Write byte 2
                                bw.Write(byteBuffer[i + 2]); // Write byte 3 (MSB for typical little-endian 24-bit PCM)
                            }
                        }
                        else
                        {
                            Console.Error.WriteLine("Unsupported type"); // Error message for unsupported generic type T.
                            return false; // Indicate unsupported data type, aborting processing.
                        }

                        WriteLogMessage(logFile, "INFO", "WriteAudioDataChunk", $"Chunk {++chunkCount} data written to WAV file - Bytes: {bytesRead}", verboseLogEnabled); // Log chunk write success (INFO level) with chunk number and bytes written.
                        totalBytesRead += bytesRead; // Update total bytes read counter by adding the number of bytes read in this chunk.
                    }

                    return true; // Audio data chunk written successfully for all chunks.
                }
                finally
                {
                    // Ensure that the allocated unmanaged buffer is freed in the finally block to prevent memory leaks.
                    //  Marshal.FreeHGlobal must be called to release memory allocated by Marshal.AllocHGlobal.
                    if (bufferPtr != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(bufferPtr); // Free the unmanaged buffer memory allocated for reading audio data chunks.
                    }
                }
            }
        }

        /**
         * @struct Pcm24
         * @brief Helper struct for handling 24-bit PCM data.
         *
         * This is an empty struct used as a marker type to specifically handle PCM24 format
         * in the generic AudioProcessor.WriteAudioDataChunk method. It doesn't contain any members
         * and is solely used for type discrimination in method overloading or specialization via generic constraints.
         * This allows for specific processing logic for 24-bit PCM within the generic data writing framework.
         */
        public struct Pcm24 { } // Marker struct for PCM24 format, used to trigger special PCM24 handling in generic methods.

        /**
         * @struct SoundInfo
         * @brief Structure to hold detailed information about a sound (sub-sound).
         *
         * This structure is used to collect and store various properties of an FMOD sound,
         * such as format, type, sample rate, bits per sample, channels, length, and name.
         * It simplifies passing sound information between functions and improves code organization and readability by encapsulating related data.
         */
        struct SoundInfo
        {
            public SOUND_FORMAT format;      // Audio format (PCM8, PCM16, PCM24, PCM32, PCMFLOAT, etc.) - enum from FMOD, defines the encoding of the audio data.
            public SOUND_TYPE soundType;       // Sound type (WAV, FSB, OGGVORBIS, etc.) - enum from FMOD, indicates the original file format of the sound.
            public int sampleRate;           // Sample rate in Hz (samples per second), the number of audio samples taken per second.
            public int bitsPerSample;        // Bits per sample (bit depth) - e.g., 8, 16, 24, 32, representing the precision of each audio sample.
            public int channels;             // Number of channels (1 for mono, 2 for stereo, etc.), defining the number of independent audio streams.
            public uint soundLengthBytes;    // Length of the sound data in bytes, the total size of the audio data payload.
            public uint lengthMs;            // Length of the sound in milliseconds, the duration of the audio playback.
            public string subSoundName;      // Name of the sub-sound (extracted from metadata, if available), a descriptive name for the individual sound within the FSB.
        }

        /**
         * @brief Retrieves detailed information about a given FMOD sub-sound.
         *
         * @param subSound The FMOD.Sound object representing the sub-sound.
         * @param subSoundIndex Index of the sub-sound (for logging and identification purposes).
         * @param verboseLogEnabled Boolean flag for verbose logging.
         * @param logFile The log file stream (StreamWriter).
         * @return SoundInfo Structure containing the retrieved sound information.
         *
         * This function queries the FMOD sub-sound object to get comprehensive details about the audio stream,
         * including its format, default parameters (frequency/sample rate, priority), length in bytes and milliseconds, and name.
         * It uses FMOD API functions to retrieve this information and populates the SoundInfo structure.
         * Verbose logging is used to record the retrieval process and any issues encountered, aiding in debugging and verification.
         * Error handling is performed using CheckFMODResult to ensure FMOD API calls are successful and to throw exceptions on failure.
         */
        static SoundInfo GetSoundInfo(FMOD.Sound subSound, int subSoundIndex, bool verboseLogEnabled, StreamWriter logFile)
        {
            SoundInfo info = new SoundInfo(); // Structure to store sound information, initialized with default values by the struct constructor.

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound format...", verboseLogEnabled); // Log: start getting sound format information.
            // Retrieve sound format, sound type, number of channels, and bits per sample from the FMOD sub-sound object.
            var fmodSystemResult = subSound.getFormat(out info.soundType, out info.format, out info.channels, out info.bitsPerSample);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getFormat failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled); // Log error if getFormat fails.
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getFormat failed for sub-sound {subSoundIndex}"); // Check FMOD result and throw exception if error, halting processing.
            }
            else
            {
                string formatStr = info.format.ToString(); // Convert FMOD_SOUND_FORMAT enum to string for logging human-readable format.
                string soundTypeStr = info.soundType.ToString(); // Convert FMOD_SOUND_TYPE enum to string for logging human-readable sound type.
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getFormat successful - Sound Type: {soundTypeStr}, Format: {formatStr}, Channels: {info.channels}, Bits Per Sample: {info.bitsPerSample}", verboseLogEnabled); // Log success and sound format details for verification.
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting default sound parameters...", verboseLogEnabled); // Log: start getting default sound parameters.
            // Retrieve default frequency (sample rate) and priority of the sound. These are default playback settings embedded in the sound data.
            fmodSystemResult = subSound.getDefaults(out float defaultFrequency, out int defaultPriority);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getDefaults failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled); // Log error if getDefaults fails.
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getDefaults failed for sub-sound {subSoundIndex}"); // Check FMOD result and throw exception if error, halting processing.
            }
            else
            {
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getDefaults successful - Default Frequency: {defaultFrequency}, Default Priority: {defaultPriority}", verboseLogEnabled); // Log success and default parameters for informational purposes.
            }

            // Set the sample rate for WAV header. Use default frequency if valid (greater than 0), otherwise fallback to 44100 Hz (a common audio sample rate).
            info.sampleRate = (defaultFrequency > 0) ? (int)defaultFrequency : 44100;
            WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"Final Sample Rate for WAV header: {info.sampleRate}", verboseLogEnabled); // Log the final sample rate that will be used in the WAV header.

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound length in bytes...", verboseLogEnabled); // Log: start getting sound length in bytes.
            // Retrieve sound length in bytes. This is the size of the raw audio data in bytes and is needed for the WAV header.
            fmodSystemResult = subSound.getLength(out uint soundLengthBytes, FMOD.TIMEUNIT.PCMBYTES);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getLength (bytes) failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled); // Log error if getLength (bytes) fails.
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getLength (bytes) failed for sub-sound {subSoundIndex}"); // Check FMOD result and throw exception if error, halting processing.
            }
            else
            {
                info.soundLengthBytes = soundLengthBytes; // Store the retrieved sound length in bytes in the SoundInfo structure.
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getLength (bytes) successful - Length: {info.soundLengthBytes} bytes", verboseLogEnabled); // Log success and sound length in bytes for verification.
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sound length in milliseconds...", verboseLogEnabled); // Log: start getting sound length in milliseconds.
            // Retrieve sound length in milliseconds. This represents the playback duration of the audio and is useful for user information.
            fmodSystemResult = subSound.getLength(out uint lengthMs, FMOD.TIMEUNIT.MS);
            if (fmodSystemResult != FMOD.RESULT.OK)
            {
                WriteLogMessage(logFile, "ERROR", "GetSoundInfo", $"FMOD::Sound::getLength (ms) failed for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled); // Log error if getLength (ms) fails.
                CheckFMODResult(fmodSystemResult, $"FMOD::Sound::getLength (ms) failed for sub-sound {subSoundIndex}"); // Check FMOD result and throw exception if error, halting processing.
            }
            else
            {
                info.lengthMs = lengthMs; // Store the retrieved sound length in milliseconds in the SoundInfo structure.
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getLength (ms) successful - Length: {info.lengthMs} ms", verboseLogEnabled); // Log success and sound length in milliseconds for user info.
            }

            WriteLogMessage(logFile, "INFO", "GetSoundInfo", "Getting sub-sound name...", verboseLogEnabled); // Log: start getting sub-sound name.
            // Retrieve sub-sound name (if available as metadata). Not all FSB files have names for sub-sounds, so ERR_TAGNOTFOUND is handled gracefully.
            fmodSystemResult = subSound.getName(out string subSoundName, 256);
            if (fmodSystemResult != FMOD.RESULT.OK && fmodSystemResult != FMOD.RESULT.ERR_TAGNOTFOUND) // ERR_TAGNOTFOUND is acceptable, indicating no name tag is present.
            {
                WriteLogMessage(logFile, "WARNING", "GetSoundInfo", $"FMOD::Sound::getName failed or tag not found for sub-sound {subSoundIndex}: {FMOD.Error.String(fmodSystemResult)}", verboseLogEnabled); // Log warning if getName fails for reasons other than tag not found.
                info.subSoundName = ""; // Set subSoundName to empty string if retrieval fails or tag is not found, defaulting to no name.
            }
            else
            {
                info.subSoundName = subSoundName ?? ""; // Store retrieved sub-sound name, using empty string if getName returns null (though it shouldn't in this context, null-coalescing for safety).
                WriteLogMessage(logFile, "INFO", "GetSoundInfo", $"FMOD::Sound::getName successful - Name: {info.subSoundName}", verboseLogEnabled); // Log success and sub-sound name for user information and logging.
            }

            return info; // Return the populated SoundInfo structure containing all retrieved sound details for the sub-sound.
        }

        /**
         * @brief Processes a single sub-sound from an FSB file and saves it as a WAV file.
         *
         * @param fmodSystem The initialized FMOD.System object.
         * @param subSound The FMOD.Sound object representing the sub-sound to process.
         * @param subSoundIndex Index of the sub-sound being processed (for naming and logging).
         * @param totalSubSounds Total number of sub-sounds in the FSB file (for progress display in console).
         * @param baseFileName Base file name (without extension) of the input FSB file (used for default output file naming).
         * @param outputDirectoryPath Path to the directory where the output WAV file should be saved.
         * @param verboseLogEnabled Boolean flag to enable verbose logging.
         * @param logFile The log file stream (StreamWriter) for verbose logging.
         *
         * This function is the core of the sub-sound extraction process. It orchestrates the saving of a single sub-sound to a WAV file.
         * It performs the following steps: retrieves sound information, constructs output file paths, writes WAV headers,
         * writes audio data chunks based on format, and handles logging and error reporting throughout the process.
         * Proper resource management (closing files) and exception handling are crucial for robust operation.
         */
        static void ProcessSubSound(FMOD.System fmodSystem, FMOD.Sound subSound, int subSoundIndex, int totalSubSounds, string baseFileName, string outputDirectoryPath, bool verboseLogEnabled, StreamWriter logFile)
        {
            // Log file is passed from main, no need to open/close it here; this function appends to the existing log.

            logFile.WriteLine(); // Add an empty line in log for better readability and separation between sub-sound processing logs.
            WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}", verboseLogEnabled); // Verbose log - sub-sound processing start, indicating progress.
            CheckFMODResult(subSound.seekData(0), $"FMOD::Sound::seekData failed for sub-sound {subSoundIndex}"); // Reset the sound data read pointer to the beginning to ensure complete extraction.
            WriteLogMessage(logFile, "INFO", "ProcessSubSound", "FMOD::Sound::seekData successful", verboseLogEnabled); // Verbose log - seekData success, confirming data pointer reset.

            SoundInfo soundInfo = GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile); // Retrieve detailed sound information needed for WAV header and data processing.

            // Determine the output file name. Use subSoundName if available (from FSB metadata), otherwise create a default name using baseFileName and sub-sound index.
            string outputFileName = string.IsNullOrEmpty(soundInfo.subSoundName) ? SanitizeFileName($"{baseFileName}_{subSoundIndex}") : SanitizeFileName(soundInfo.subSoundName);
            string fullOutputPath = Path.Combine(outputDirectoryPath, $"{outputFileName}.wav"); // Construct the full output path for the WAV file.

            // Output processing information to the console, providing user feedback on the current sub-sound being processed.
            Console.WriteLine($" Processing sub-sound {subSoundIndex + 1}/{totalSubSounds}:");
            Console.WriteLine($" Name: {soundInfo.subSoundName}");
            Console.WriteLine($" Channels: {soundInfo.channels}");
            Console.WriteLine($" Sample Rate: {soundInfo.sampleRate} Hz");
            Console.WriteLine($" Length: {soundInfo.lengthMs} ms");

            FileStream wavFile = null;   // FileStream for writing the WAV file, initialized to null.
            BinaryWriter bw = null;     // BinaryWriter for writing binary data to the WAV file stream, initialized to null.

            try
            {
                // Create and open the output WAV file in Create mode (overwrites if file exists), with Write access, and no file sharing.
                wavFile = new FileStream(fullOutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
                // Initialize BinaryWriter to write binary data to the FileStream, using UTF8 encoding (though WAV is typically ASCII-centric, UTF8 is safe), and leave the stream open for later use.
                bw = new BinaryWriter(wavFile, Encoding.UTF8, leaveOpen: true);

                if (logFile != null)
                {
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", $"WAV file opened successfully: {fullOutputPath}", verboseLogEnabled); // Log WAV file open success for verbose logging.
                }

                // Write the WAV file header to the FileStream using WriteWAVHeader function, which formats and writes the RIFF, WAVE, fmt, and data headers.
                if (!WriteWAVHeader(wavFile, soundInfo.sampleRate, soundInfo.channels, soundInfo.soundLengthBytes, soundInfo.bitsPerSample, soundInfo.format))
                {
                    if (logFile != null)
                    {
                        WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing WAV header to file: {fullOutputPath}", verboseLogEnabled); // Log WAV header write error for verbose logging.
                    }
                    Console.Error.WriteLine($" Error writing WAV header to file: {fullOutputPath}"); // Output error message to console error stream.
                    throw new Exception("Failed to write WAV header"); // Throw exception to halt processing if WAV header writing fails, as WAV data cannot be correctly interpreted without a valid header.
                }
                WriteLogMessage(logFile, "INFO", "ProcessSubSound", "WAV header written successfully", verboseLogEnabled); // Verbose log - WAV header write success confirmation.

                int chunkCount = 0; // Initialize chunk counter for tracking processed data chunks during data writing.
                bool writeSuccess = false; // Flag to track the success of writing audio data chunks to the WAV file.

                // Use a switch statement to select the appropriate AudioProcessor.WriteAudioDataChunk<T> method based on the sound format.
                //  This allows for format-specific data handling (e.g., byte for PCM8, short for PCM16, float for PCMFLOAT).
                switch (soundInfo.format)
                {
                    case SOUND_FORMAT.PCM8: // 8-bit PCM format
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<byte>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    case SOUND_FORMAT.PCM16: // 16-bit PCM format
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    case SOUND_FORMAT.PCM24: // 24-bit PCM format (special handling due to .NET limitations with 24-bit integers)
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<Pcm24>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw); // Use Pcm24 marker type for specialized handling.
                        break;
                    case SOUND_FORMAT.PCM32: // 32-bit PCM format
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    case SOUND_FORMAT.PCMFLOAT: // 32-bit floating-point PCM format
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<float>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw);
                        break;
                    default: // Default case for unsupported formats - attempts to process as PCM16 with a warning, but format may be incompatible.
                        if (logFile != null)
                        {
                            WriteLogMessage(logFile, "WARNING", "ProcessSubSound", $"Unsupported format detected: {soundInfo.format}. Processing as PCM16 (potentially incorrect).", verboseLogEnabled); // Log warning about unsupported format.
                        }
                        Console.WriteLine($"Warning: Unsupported format {soundInfo.format}, attempting to extract as PCM16."); // Output warning to console for user awareness.
                        writeSuccess = AudioProcessor.WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, ref chunkCount, verboseLogEnabled, logFile, bw); // Fallback to PCM16 processing, may result in incorrect or unplayable WAV.
                        break;
                }

                // Check if writing audio data to the WAV file was successful based on the writeSuccess flag.
                if (!writeSuccess)
                {
                    if (logFile != null)
                    {
                        WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Error writing audio data to WAV file for sub-sound {subSoundIndex}", verboseLogEnabled); // Log audio data write error for verbose logging.
                    }
                    Console.Error.WriteLine($" Error writing audio data to WAV file for sub-sound {subSoundIndex}"); // Output error message to console error stream.
                    throw new Exception("Failed to write audio data to WAV file"); // Throw exception to halt processing if audio data writing fails.
                }

                if (logFile != null)
                {
                    WriteLogMessage(logFile, "INFO", "ProcessSubSound", "Sub-sound processing finished successfully", verboseLogEnabled); // Verbose log - sub-sound processing success confirmation.
                }
                Console.WriteLine(" Status: Success"); // Output status "Success" to console for user feedback.
                Console.WriteLine();
            }
            catch (Exception e)
            {
                // Catch any exceptions that occur during sub-sound processing, such as file IO errors or unexpected FMOD API behavior.
                if (logFile != null)
                {
                    WriteLogMessage(logFile, "ERROR", "ProcessSubSound", $"Exception during sub-sound processing: {e.Message}", verboseLogEnabled); // Log exception details for verbose logging.
                }
                Console.Error.WriteLine($" Exception during sub-sound processing: {e.Message}"); // Output exception message to console error stream.
                throw; // Re-throw the exception to be handled by the calling function (Main), allowing for centralized error handling.
            }
            finally
            {
                // Ensure resources are released in the finally block, regardless of whether exceptions occurred during processing.
                // This ensures that file streams are closed and resources are freed, preventing file corruption or resource leaks.
                if (bw != null)
                {
                    bw.Close();  // Close the BinaryWriter, flushing any buffered data to the underlying FileStream and releasing BinaryWriter resources.
                }
                if (wavFile != null)
                {
                    wavFile.Close(); // Close the FileStream, releasing the file handle and ensuring all data is written to disk.
                }
            }
        }

        /**
         * @brief Main entry point of the FSB Extractor program.
         *
         * @param args Command line arguments passed to the program.
         * @return int Program exit code: 0 for successful execution, 1 for errors.
         *
         * This is the main function that controls the program flow from start to finish. It handles command line arguments,
         * initializes the FMOD system, loads the FSB file, iterates through sub-sounds, processes each sub-sound by calling ProcessSubSound,
         * and manages verbose logging and overall program execution flow. It also includes robust error handling using try-catch-finally blocks
         * to gracefully handle exceptions and ensure proper resource cleanup. The function returns an exit code to indicate success or failure to the operating system.
         */
        static int Main(string[] args)
        {
            // Set UTF-8 encoding for console output to properly display Unicode characters in the console, especially for file paths and log messages.
#if _WIN32 // Windows platform specific code - Set console output code page to UTF-8 if running on Windows.
            Console.OutputEncoding = Encoding.UTF8;
#endif
            // Set the default culture to en-US for consistent number formatting. This is important for audio processing to ensure consistent handling of floating-point numbers and other culture-sensitive formats.
            CultureInfo.DefaultThreadCurrentCulture = new CultureInfo("en-US");

            // Check if the user has provided at least one command-line argument, which is expected to be the input FSB file path.
            if (args.Length < 1)
            {
                Usage_Simple(); // Display simple usage instructions to the console error stream if no input file path is provided.
                return 1;        // Return error code 1 to the operating system, indicating incorrect program usage or missing arguments.
            }

            // Handle help options: if the first argument is "-h" or "-help", display detailed usage instructions and exit the program gracefully.
            if (args.Length > 0 && (args[0] == "-h" || args[0] == "-help"))
            {
                Usage_Detail(); // Display detailed usage instructions to the console error stream, explaining program options and usage.
                return 0;        // Return success code 0 to the operating system, indicating successful execution (help information displayed).
            }

            string inputFilePath = null;       // Path to the input FSB file. Initialized to null, to be set from command-line arguments.
            string outputDirectoryPath = null; // Path to the output directory where WAV files will be saved. Initialized to null, default will be derived from input path or executable path.
            bool verboseLogEnabled = false;    // Boolean flag to enable verbose logging. Default is false (disabled) unless -v option is provided.
            StreamWriter logFile = null;      // StreamWriter object for writing verbose log messages to a file. Initialized to null, created and opened only if verbose logging is enabled.

            try
            {
                // Initialize and manage the FMOD system using the FMODSystem class, which implements IDisposable for automatic resource management (RAII pattern).
                using (FMODSystem fmodSystem = new FMODSystem())
                {
                    // Get the input FSB file path from the first command-line argument (args[0]).
                    inputFilePath = args[0];

                    // Validate input file path: check if the specified FSB file actually exists at the given path on the file system.
                    if (!File.Exists(inputFilePath))
                    {
                        Console.Error.WriteLine($"Error: File not found: {inputFilePath}"); // Output error message to console error stream if the file does not exist.
                        Usage_Simple(); // Display simple usage instructions to remind the user of correct command-line usage.
                        return 1;        // Return error code 1 to the operating system, indicating a file not found error.
                    }

                    // Default output directory: if no output directory option is specified, save WAV files in the same directory as the input FSB file.
                    outputDirectoryPath = Path.GetDirectoryName(inputFilePath);
                    if (string.IsNullOrEmpty(outputDirectoryPath))
                    {
                        // If the input file path does not contain directory information (e.g., just a filename),
                        // set the default output directory to the current application's base directory (where the .exe is located).
                        outputDirectoryPath = AppDomain.CurrentDomain.BaseDirectory;
                    }

                    // Process command-line options to override default settings, such as output directory and enabling verbose logging.
                    for (int i = 1; i < args.Length; ++i) // Iterate through command-line arguments starting from the second argument (index 1), as index 0 is the input file path.
                    {
                        string arg = args[i]; // Get the current command-line argument.
                        switch (arg)
                        {
                            case "-res": // Option: Save output WAV files in the same directory as the input FSB file (resource directory option).
                                outputDirectoryPath = Path.GetDirectoryName(inputFilePath);
                                break;
                            case "-exe": // Option: Save output WAV files in the same directory as the executable file (.exe) (executable directory option).
                                outputDirectoryPath = AppDomain.CurrentDomain.BaseDirectory;
                                break;
                            case "-o":   // Option: Specify a custom output directory using the -o <output_directory_path> syntax.
                                if (i + 1 < args.Length) // Check if there is a next argument available to specify the output directory path.
                                {
                                    outputDirectoryPath = args[++i]; // Get the next argument as the output directory path and increment the loop counter to skip processing the output path as an option.
                                }
                                else
                                {
                                    Console.Error.WriteLine(" Error: -o option requires an output directory path."); // Output error message to console error stream if -o option is used without specifying a directory path.
                                    return 1; // Return error code 1 to indicate incorrect option usage (missing output directory path after -o).
                                }
                                break;
                            case "-v":   // Option: Enable verbose logging. When this option is present, detailed log messages will be written to a log file.
                                verboseLogEnabled = true; // Set verboseLogEnabled flag to true to enable detailed logging of the extraction process.
                                break;
                            default:     // Handle invalid command-line options. If an unrecognized option is encountered, display an error message and usage instructions.
                                Console.Error.WriteLine(" Error: Invalid option: " + arg); // Output error message to console error stream for invalid option.
                                Usage_Simple(); // Display simple usage instructions to guide the user on correct option usage.
                                return 1;        // Return error code 1 to indicate invalid command-line option.
                        }
                    }

                    // Load the FSB sound file using the FMODSound class, ensuring proper resource management with a using block (IDisposable pattern).
                    using (FMODSound soundWrapper = new FMODSound(fmodSystem.Get(), inputFilePath))
                    {
                        FMOD.Sound sound = soundWrapper.Get(); // Get the FMOD.Sound object from the FMODSound wrapper for further operations.

                        // Get the number of sub-sounds contained within the loaded FSB file. FSB files can contain multiple individual sounds (sub-sounds).
                        CheckFMODResult(sound.getNumSubSounds(out int numSubSounds), "FMOD::Sound::getNumSubSounds failed");

                        // Process sub-sounds if the FSB file contains one or more sub-sounds.
                        if (numSubSounds > 0)
                        {
                            Console.WriteLine("\n");
                            if (!string.IsNullOrEmpty(inputFilePath))
                            {
                                Console.WriteLine($" ===== '{Path.GetFileName(inputFilePath)}' Processing Start ====="); // Output message to console indicating start of processing for the input FSB file.
                            }
                            else
                            {
                                Console.WriteLine(" ===== Processing Start ====="); // Generic processing start message if input file path is somehow not available.
                            }
                            Console.WriteLine();

                            string outputDirectory; // Variable to hold the integrated output directory path where WAV files for all sub-sounds from the FSB will be saved.
                            string logFilePath;      // Variable to hold the full path to the log file, which will be created only if verbose logging is enabled.

                            // Create a subdirectory within the specified output directory, named after the input FSB file (without the extension).
                            // This helps organize the output WAV files by grouping them in a folder named after the original FSB file.
                            outputDirectory = Path.Combine(outputDirectoryPath, Path.GetFileNameWithoutExtension(inputFilePath));

                            // Attempt to create the output directory. If the directory already exists, this operation will typically succeed without throwing an exception.
                            try
                            {
                                if (!Directory.Exists(outputDirectory))
                                {
                                    Directory.CreateDirectory(outputDirectory); // Create the directory if it does not already exist.
                                }
                                Console.WriteLine(" Created directory: " + outputDirectory); // Output message to console indicating successful creation of the output directory.
                            }
                            catch (Exception ex)
                            {
                                Console.Error.WriteLine($"Error creating directory: {outputDirectory} - {ex.Message}"); // Output error message to console error stream if directory creation fails.
                                outputDirectory = outputDirectoryPath; // Fallback to the base output directory path if subdirectory creation fails for any reason.
                            }

                            // Initialize verbose logging if the -v option was specified in the command line arguments.
                            if (verboseLogEnabled)
                            {
                                logFilePath = Path.Combine(outputDirectory, "_" + Path.GetFileNameWithoutExtension(inputFilePath) + ".log"); // Define the log file path within the output directory, prefixed with "_" for easy identification.

                                try
                                {
                                    logFile = new StreamWriter(logFilePath, false, Encoding.UTF8); // Create StreamWriter to write to the log file, overwriting the file if it already exists (false for append would be 'true').

                                    WriteLogMessage(logFile, "INFO", "Main", $"Log file opened: {logFilePath}", verboseLogEnabled); // Log message to indicate successful opening of the log file.
                                    WriteLogMessage(logFile, "INFO", "Main", $"Processing FSB file: {Path.GetFullPath(inputFilePath)}", verboseLogEnabled); // Log message to indicate the start of FSB file processing, including the full input file path.

                                    Console.WriteLine(" Log file path: " + logFilePath); // Output the log file path to the console for user information.
                                    Console.WriteLine();
                                }
                                catch (Exception ex)
                                {
                                    Console.Error.WriteLine($"Error creating log file: {logFilePath} - {ex.Message}"); // Output error message to console error stream if log file creation fails.
                                    verboseLogEnabled = false; // Disable verbose logging if the log file cannot be created, to prevent further logging attempts.
                                    logFile = null;          // Set logFile to null to avoid NullReferenceExceptions in subsequent logging attempts.
                                }
                            }

                            // Iterate through each sub-sound in the FSB file to extract and save it as a separate WAV file.
                            for (int i = 0; i < numSubSounds; ++i)
                            {
                                FMOD.Sound subSound = new FMOD.Sound(); // Create a new FMOD.Sound object for each sub-sound to be extracted.
                                FMOD.RESULT result = sound.getSubSound(i, out subSound); // Get the i-th sub-sound from the FSB file.

                                if (result != FMOD.RESULT.OK)
                                {
                                    Console.Error.WriteLine($" FMOD::Sound::getSubSound failed for sub-sound {i}: {FMOD.Error.String(result)}"); // Output error message to console error stream if getting sub-sound fails.
                                    continue; // Skip to the next sub-sound if retrieval of the current one fails, continuing with the extraction process for other sub-sounds.
                                }

                                // Process the retrieved sub-sound by calling the ProcessSubSound function, which handles extraction and saving as WAV.
                                if (result == FMOD.RESULT.OK) // Double check result to ensure subSound is valid before processing.
                                {
                                    ProcessSubSound(fmodSystem.Get(), subSound, i, numSubSounds, Path.GetFileNameWithoutExtension(inputFilePath), outputDirectory, verboseLogEnabled, logFile); // Process the sub-sound and save it as a WAV file in the specified output directory.
                                    subSound.clearHandle(); // Release the handle of the sub-sound object after processing to free up resources immediately and avoid potential resource leaks.
                                }
                                else
                                {
                                    Console.Error.WriteLine($"Error: subSound is invalid after getSubSound for sub-sound {i}"); // Output error message if subSound is invalid after getSubSound.
                                }
                            }
                        }
                        else
                        {
                            Console.WriteLine(" No sub-sounds found in the audio file."); // Output message to console if no sub-sounds are found in the FSB file.
                        }
                    } // End using FMODSound - soundWrapper.Dispose() is called here, ensuring FMOD sound resources are released.
                } // End using FMODSystem - fmodSystem.Dispose() is called here, ensuring FMOD system resources are released.
            }
            catch (Exception e)
            {
                // Catch any exceptions that may occur during the entire program execution, providing a centralized error handling mechanism.
                Console.Error.WriteLine("\n\n\n");
                Console.Error.WriteLine(" ===== ERROR ===== ");
                Console.Error.WriteLine(" Exception caught: " + e.Message); // Output the exception message to the console error stream, providing details about the error.
                Console.Error.WriteLine("\n");
                Console.Error.WriteLine(" Press any key to continue..."); // Prompt the user to press any key to continue, allowing them to read the error message before the program exits.
                Console.ReadKey(); // Wait for a key press from the user before proceeding, pausing the program execution.
                return 1;        // Return error code 1 to the operating system, indicating that the program terminated due to an error.
            }
            finally
            {
                // Ensure that the log file is closed in the finally block, guaranteeing log file closure even if exceptions occur during program execution.
                if (logFile != null)
                {
                    logFile.WriteLine(); // Add a newline character to the log file for better formatting and readability at the end of the log.
                    WriteLogMessage(logFile, "INFO", "Main", $"Processing finished for FSB file: {Path.GetFileName(inputFilePath)}", verboseLogEnabled, FMOD.RESULT.OK); // Write a final log message indicating successful or completed processing of the FSB file.
                    logFile.Close(); // Close the log file stream, ensuring all buffered log messages are written to the file and releasing the file handle.
                }
            }

            Console.WriteLine($" ===== '{Path.GetFileName(inputFilePath)}' Processing End ====="); // Output message to console indicating successful completion of FSB file processing.
            Console.WriteLine();

            return 0; // Return success code 0 to the operating system, indicating successful program execution without any errors.
        }
    }
}