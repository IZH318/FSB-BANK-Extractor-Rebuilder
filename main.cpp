// SPDX-License-Identifier: MIT

/**
 * @file FSBExtractor.cpp
 * @brief Extracts audio streams from FMOD Sound Bank (.fsb) files and saves them as Waveform Audio (.wav) files.
 *
 * @details
 * This program utilizes the FMOD Engine API to load and process FSB audio files.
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

#include <iostream> // For standard input/output operations
#include <fstream>  // For file input/output operations
#include <string>   // For string manipulation
#include <vector>   // For dynamic arrays
#include <cstring>  // For C-style string manipulation (strlen, etc.)
#include <cstdlib>  // For general utilities (exit, etc.)
#include <filesystem> // For filesystem operations (paths, directories, etc.)
#include <algorithm> // For standard algorithms (min, etc.)
#include <cmath>    // For mathematical functions (not directly used in this snippet, but included)
#include <memory>   // For smart pointers (not directly used in this snippet, but included)
#include <unordered_map> // For hash maps (used for character sanitization)
#include <locale>   // For locale settings (used for UTF-8 support)
#include <codecvt>  // For code conversion (not directly used in this snippet, but included for potential wide char conversions)
#include <chrono>   // For time and duration measurements (used for logging timestamps)
#include <sstream>  // For string stream operations (used for timestamp formatting)
#include <iomanip>  // For input/output manipulation (used for timestamp formatting)

#ifdef _WIN32 // Windows specific includes
#include <windows.h> // For Windows API functions (SetConsoleOutputCP for UTF-8 console output)
#endif

#include <fmod.hpp>       // Main FMOD Engine header
#include <fmod_errors.h> // FMOD error codes and error string conversion

 /**
  * @namespace Constants
  * @brief Defines constant values used throughout the program.
  *
  * These constants are related to RIFF/WAVE file format, PCM data, and chunk sizes.
  * Using a namespace helps to organize and avoid naming conflicts for these constants.
  */
namespace Constants {
    constexpr const char* RIFF_HEADER = "RIFF";     // RIFF file header identifier
    constexpr const char* WAVE_FORMAT = "WAVE";     // WAVE format identifier within RIFF header
    constexpr const char* FMT_CHUNK = "fmt ";      // Format chunk identifier in WAVE file
    constexpr const char* DATA_CHUNK = "data";     // Data chunk identifier in WAVE file
    constexpr uint16_t FORMAT_PCM = 1;             // PCM format code for WAVE format chunk
    constexpr uint16_t FORMAT_PCM_FLOAT = 3;       // PCM Float format code for WAVE format chunk
    constexpr int BITS_IN_BYTE = 8;                // Number of bits in a byte
    constexpr unsigned int CHUNK_SIZE = 4096;       // Default chunk size for reading audio data from FSB files
    constexpr float MAX_SAMPLE_VALUE = 32767.0f;    // Maximum sample value for 16-bit PCM (not directly used in WAV writing, but might be relevant for other audio processing)
}

/**
 * @brief Displays simple usage instructions to the standard error stream.
 *
 * This function is called when the program is run without any arguments or with insufficient arguments.
 * It provides a basic overview of how to use the program, including the required audio file path and available options.
 */
void Usage_Simple() {
    std::cerr << "\n\n\n";
    std::cerr << " ===== Welcome to FSB Extractor =====" << std::endl;
    std::cerr << " This program extracts sounds from *.fsb files and saves them as *.wav files." << std::endl;
    std::cerr << "\n\n";
    std::cerr << " Usage: program <audio_file_path> [Options]" << std::endl;
    std::cerr << "        (* If you omit the option, the '-res' option is applied by default.)" << std::endl;
    std::cerr << "        (** For detailed usage instructions, please refer to `program -h` or `program -help`.)" << std::endl;
    std::cerr << "\n\n";
    std::cerr << "   <audio_file_path> : Path to the FSB audio file" << std::endl;
    std::cerr << "\n";
    std::cerr << "   [Options]         : -res                  : Save wav files in the same folder as fsb file (default)" << std::endl;
    std::cerr << "                       -exe                  : Save wav files in the same folder as exe file" << std::endl;
    std::cerr << "                       -o <output_directory> : Save wav files in the user-specified folder" << std::endl;
    std::cerr << "                       -v                    : Enable verbose logging for chunk processing verification" << std::endl;
}

/**
 * @brief Displays detailed usage instructions to the standard error stream.
 *
 * This function is called when the program is run with the `-h` or `-help` option.
 * It provides comprehensive instructions on how to use the program, including detailed explanations of each option,
 * usage examples, and directory path clarifications.
 */
void Usage_Detail() {
    std::cerr << "\n\n\n";
    std::cerr << " ===== Welcome to FSB Extractor =====" << std::endl;
    std::cerr << " This program extracts sounds from *.fsb files and saves them as *.wav files." << std::endl;
    std::cerr << "\n\n";
    std::cerr << " Usage: program <audio_file_path> [Options]" << std::endl;
    std::cerr << "        (* If you omit the option, the '-res' option is applied by default.)" << std::endl;
    std::cerr << "\n";
    std::cerr << " <audio_file_path> : This is the required path to the *.fsb audio file." << std::endl;
    std::cerr << "                     (* Example: \"C:\\sounds\\music.fsb\" or \"audio.fsb\")" << std::endl;
    std::cerr << "\n\n";
    std::cerr << " [Options] : These are optional settings. You can choose one of the following options to specify the output folder." << std::endl;
    std::cerr << "\n";
    std::cerr << "   -res    : Save *.wav files in the same folder as the *.fsb file. (Default option)" << std::endl;
    std::cerr << "\n";
    std::cerr << "             If the *.fsb file path is 'C:\\sounds\\music.fsb', output files will be saved in the 'C:\\sounds' folder." << std::endl;
    std::cerr << "\n";
    std::cerr << "             This is generally useful when you want to manage output files together within the resource folder." << std::endl;
    std::cerr << "\n\n";
    std::cerr << "   -exe    : Save *.wav files in the folder where the executable (*.exe) file is located." << std::endl;
    std::cerr << "\n";
    std::cerr << "             If the program is 'D:\\tools\\audio_extractor.exe' and you use the '-exe' option," << std::endl;
    std::cerr << "               output files will be saved in the 'D:\\tools' folder." << std::endl;
    std::cerr << "\n";
    std::cerr << "             This is useful when you want to manage output files in the same location as the executable." << std::endl;
    std::cerr << "\n\n";
    std::cerr << "   -o <output_directory>" << std::endl;
    std::cerr << "           : Save *.wav files in the user-specified directory." << std::endl;
    std::cerr << "\n";
    std::cerr << "             You need to enter the path of the folder where you want to save the *.wav files" << std::endl;
    std::cerr << "               in the <output_directory> place. (* Example: -o \"C:\\output\" or -o \"output_wav\")" << std::endl;
    std::cerr << "\n";
    std::cerr << "             The path can be an absolute path or a relative path based on the current execution location." << std::endl;
    std::cerr << "\n\n";
    std::cerr << "   -v      : Enable verbose logging to verify chunk processing." << std::endl;
    std::cerr << "\n";
    std::cerr << "             When this option is enabled, detailed information about each audio chunk" << std::endl;
    std::cerr << "               read from the FSB file will be logged to a file (*.log)." << std::endl;
    std::cerr << "\n";
    std::cerr << "             This is helpful for developers to verify if the audio data is being read and processed correctly." << std::endl;
    std::cerr << "\n\n";
    std::cerr << " Usage Examples:" << std::endl;
    std::cerr << "   program audio.fsb                           (Default option: same as -res)" << std::endl;
    std::cerr << "   program music.fsb -res                      (Save in the same folder as the *.fsb file)" << std::endl;
    std::cerr << "   program sounds.fsb -exe                     (Save in the same folder as the executable file)" << std::endl;
    std::cerr << "   program voices.fsb -o \"C:\\output\\audio\"     (Save in the absolute path folder)" << std::endl;
    std::cerr << "   program effects.fsb -o \"output_wav\"         (Save in the relative path folder)" << std::endl;
    std::cerr << "   program music.fsb -v                        (Enable verbose logging)" << std::endl;
}

/**
 * @brief Checks the result of an FMOD API call and throws an exception if it indicates an error.
 *
 * @param result The FMOD_RESULT value returned by an FMOD API function.
 * @param message A descriptive message to include in the exception if an error occurs.
 *
 * @throws std::runtime_error if the FMOD_RESULT is not FMOD_OK.
 *
 * This function simplifies error handling by centralizing the check for FMOD errors.
 * If an error is detected, it throws a `std::runtime_error` exception with a combined error message
 * that includes the provided message and the FMOD error string obtained from `FMOD_ErrorString`.
 */
void CheckFMODResult(FMOD_RESULT result, const std::string& message) {
    if (result != FMOD_OK) {
        throw std::runtime_error(message + ": " + FMOD_ErrorString(result));
    }
}

/**
 * @class FMODSystem
 * @brief Manages the FMOD system object lifecycle.
 *
 * This class is responsible for initializing and releasing the FMOD system.
 * It ensures that the FMOD system is properly created when an `FMODSystem` object is constructed
 * and released when the object is destroyed. This follows the RAII (Resource Acquisition Is Initialization) principle.
 */
class FMODSystem {
public:
    /**
     * @brief Constructor for FMODSystem.
     *
     * Initializes the FMOD system and checks for version compatibility.
     *
     * @throws std::runtime_error if FMOD system creation, version retrieval, or initialization fails.
     */
    FMODSystem() : system_(nullptr) {
        FMOD_RESULT result = FMOD::System_Create(&system_); // Create the main FMOD system object
        CheckFMODResult(result, "FMOD::System_Create failed"); // Check for errors during system creation

        unsigned int version;
        result = system_->getVersion(&version); // Get the version of the FMOD library
        CheckFMODResult(result, "FMOD::System::getVersion failed"); // Check for errors during version retrieval

        if (version < FMOD_VERSION) { // Check if the library version is older than the header version
            std::cerr << " FMOD lib version " << std::hex << version << std::dec
                << " is less than header version " << FMOD_VERSION << std::endl;
            throw std::runtime_error("FMOD version mismatch"); // Throw an error if versions mismatch
        }

        result = system_->init(32, FMOD_INIT_NORMAL, nullptr); // Initialize the FMOD system
        CheckFMODResult(result, "FMOD::System::init failed"); // Check for errors during initialization
    }

    /**
     * @brief Destructor for FMODSystem.
     *
     * Closes and releases the FMOD system to free resources.
     */
    ~FMODSystem() {
        if (system_) {
            FMOD_RESULT result = system_->close(); // Close the FMOD system
            if (result != FMOD_OK) {
                std::cerr << " FMOD::System::close failed: " << FMOD_ErrorString(result) << std::endl;
            }
            result = system_->release(); // Release the FMOD system object
            if (result != FMOD_OK) {
                std::cerr << " FMOD::System::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    /**
     * @brief Returns a pointer to the internal FMOD::System object.
     *
     * @return FMOD::System* Pointer to the FMOD system object.
     */
    FMOD::System* get() const { return system_; }

private:
    FMOD::System* system_; // Pointer to the FMOD system object
};


/**
 * @class FMODSound
 * @brief Manages the FMOD sound object lifecycle.
 *
 * This class is responsible for creating and releasing FMOD sound objects.
 * It ensures that sounds are properly loaded from files when an `FMODSound` object is constructed
 * and released when the object is destroyed. This follows the RAII principle.
 */
class FMODSound {
public:
    /**
     * @brief Constructor for FMODSound.
     *
     * Creates an FMOD sound object from the specified file path.
     *
     * @param system Pointer to the FMOD system object.
     * @param filePath Path to the audio file to load.
     *
     * @throws std::runtime_error if FMOD sound creation fails.
     */
    FMODSound(FMOD::System* system, const std::string& filePath) : sound_(nullptr) {
        FMOD_RESULT result = system->createSound(filePath.c_str(), FMOD_CREATESTREAM, nullptr, &sound_); // Create a sound object from file
        CheckFMODResult(result, "FMOD::System::createSound failed for " + filePath); // Check for errors during sound creation
    }

    /**
     * @brief Destructor for FMODSound.
     *
     * Releases the FMOD sound object to free resources.
     */
    ~FMODSound() {
        if (sound_) {
            FMOD_RESULT result = sound_->release(); // Release the FMOD sound object
            if (result != FMOD_OK) {
                std::cerr << " FMOD::Sound::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    /**
     * @brief Returns a pointer to the internal FMOD::Sound object.
     *
     * @return FMOD::Sound* Pointer to the FMOD sound object.
     */
    FMOD::Sound* get() const { return sound_; }

private:
    FMOD::Sound* sound_; // Pointer to the FMOD sound object
};

/**
 * @brief Sanitizes a file name by replacing characters that are problematic in file systems.
 *
 * @param fileName The original file name string.
 * @return std::string The sanitized file name string.
 *
 * This function replaces characters like `<`, `>`, `:`, `"`, `/`, `\`, `|`, `?`, `*` with safe alternatives
 * to ensure that the file name is valid and does not cause issues when creating files on different operating systems.
 * It uses a static unordered_map for efficient character replacement lookup.
 */
std::string SanitizeFileName(const std::string& fileName) {
    // Static map to store character replacements for sanitization.
    // Using a static map improves performance by initializing it only once.
    static const std::unordered_map<char, std::string> charMap = {
        {'<', "〈"}, {'>', "〉"}, {':', "："}, {'\"', "＂"}, {'/', "／"},
        {'\\', "￦"}, {'|', "｜"}, {'?', "？"}, {'*', "＊"}
    };
    std::string sanitized = fileName; // Create a copy of the input file name to modify
    for (size_t i = 0; i < sanitized.length(); ++i) {
        // Check if the current character is in the character map for replacement
        if (auto it = charMap.find(sanitized[i]); it != charMap.end()) {
            sanitized.replace(i, 1, it->second); // Replace the character with its sanitized version
            i += it->second.length() - 1; // Adjust index to account for replacement string length
        }
    }
    return sanitized; // Return the sanitized file name
}

/**
 * @brief Writes the WAV file header to the output file stream.
 *
 * @param file Reference to the output file stream (std::ofstream).
 * @param sampleRate Sample rate of the audio data in Hz.
 * @param channels Number of audio channels (1 for mono, 2 for stereo, etc.).
 * @param dataSize Size of the audio data in bytes.
 * @param bitsPerSample Number of bits per sample (e.g., 8, 16, 24, 32).
 * @param format FMOD_SOUND_FORMAT indicating the audio format (PCM, PCM Float).
 * @return bool True if the WAV header was written successfully, false otherwise.
 *
 * This function writes the standard WAV file header, including RIFF chunk, WAVE format, format chunk, and data chunk headers.
 * It calculates necessary header fields based on the provided audio parameters and writes them to the file stream in binary format.
 * Error handling is included using try-catch blocks for file write operations.
 */
bool WriteWAVHeader(std::ofstream& file, int sampleRate, int channels, size_t dataSize, int bitsPerSample, FMOD_SOUND_FORMAT format) {
    if (!file.is_open()) {
        std::cerr << " Error: Output file is not open." << std::endl;
        return false; // Return false if the file is not open
    }

    // Lambda function to write data to the file stream in binary format.
    // This encapsulates the file write operation and improves code readability.
    auto write_data = [&](const auto& data) {
        file.write(reinterpret_cast<const char*>(&data), sizeof(data));
    };

    try {
        file.write(Constants::RIFF_HEADER, 4); // Write RIFF header
        write_data(static_cast<uint32_t>(36 + dataSize)); // Write total file size (36 bytes for header + dataSize)
        file.write(Constants::WAVE_FORMAT, 4); // Write WAVE format identifier
        file.write(Constants::FMT_CHUNK, 4); // Write format chunk identifier
        write_data(static_cast<uint32_t>(16)); // Write format chunk size (always 16 for PCM)
        write_data(format == FMOD_SOUND_FORMAT_PCMFLOAT ? Constants::FORMAT_PCM_FLOAT : Constants::FORMAT_PCM); // Write audio format code (PCM or PCM Float)
        write_data(static_cast<uint16_t>(channels)); // Write number of channels
        write_data(static_cast<uint32_t>(sampleRate)); // Write sample rate
        write_data(static_cast<uint32_t>(static_cast<uint64_t>(sampleRate) * channels * bitsPerSample / Constants::BITS_IN_BYTE)); // Write byte rate (bytes per second)
        write_data(static_cast<uint16_t>(channels * bitsPerSample / Constants::BITS_IN_BYTE)); // Write block align (bytes per sample block)
        write_data(static_cast<uint16_t>(bitsPerSample)); // Write bits per sample
        file.write(Constants::DATA_CHUNK, 4); // Write data chunk identifier
        write_data(static_cast<uint32_t>(dataSize)); // Write data chunk size (audio data size)

    }
    catch (const std::ios_base::failure& e) {
        std::cerr << " Error writing WAV header: " << e.what() << std::endl;
        return false; // Return false if an error occurred during file write
    }
    catch (const std::exception& e) {
        std::cerr << " Error writing WAV header: " << e.what() << std::endl;
        return false; // Return false if a general exception occurred
    }
    return true; // Return true if WAV header was written successfully
}

/**
 * @brief Writes a log message to the log file if verbose logging is enabled.
 *
 * @param logFile Reference to the log file stream (std::ofstream).
 * @param level Log level string (e.g., "INFO", "WARNING", "ERROR").
 * @param functionName Name of the function where the log message originates.
 * @param message The log message string.
 * @param verboseLogEnabled Boolean flag indicating if verbose logging is enabled.
 * @param errorCode FMOD_RESULT error code to log (optional, defaults to FMOD_OK).
 *
 * This function handles writing log messages to the specified log file.
 * It includes a timestamp, log level, function name, and the message in each log entry.
 * If an FMOD error code is provided and not FMOD_OK, it also includes the error code in the log message.
 * Logging is only performed if verboseLogEnabled is true and the log file is open.
 */
void WriteLogMessage(std::ofstream& logFile, const std::string& level, const std::string& functionName, const std::string& message, bool verboseLogEnabled, FMOD_RESULT errorCode = FMOD_OK) {
    if (logFile.is_open() && verboseLogEnabled) { // Check if log file is open and verbose logging is enabled
        auto now = std::chrono::system_clock::now(); // Get current time

        std::time_t time_t_value = std::chrono::system_clock::to_time_t(now); // Convert to time_t for localtime_s

        std::tm time_components;
        localtime_s(&time_components, &time_t_value); // Convert time_t to local time components

        auto milliseconds = std::chrono::duration_cast<std::chrono::milliseconds>(now.time_since_epoch()) % 1000; // Get milliseconds

        std::stringstream timestampStream;
        timestampStream << std::put_time(&time_components, "%Y-%m-%d %H:%M:%S"); // Format timestamp as YYYY-MM-DD HH:MM:SS
        timestampStream << "." << std::setfill('0') << std::setw(3) << milliseconds.count(); // Append milliseconds with leading zeros

        logFile << "[" << timestampStream.str() << "] "; // Write timestamp to log
        logFile << "[" << level << "] "; // Write log level
        logFile << "[" << functionName << "] "; // Write function name
        logFile << message; // Write log message
        if (errorCode != FMOD_OK) { // If an error code is provided and not FMOD_OK
            logFile << " (Error code: " << errorCode << ")"; // Append error code to log message
        }
        logFile << std::endl; // End line in log file
    }
}

/**
 * @namespace AudioProcessor
 * @brief Namespace containing functions for processing audio data chunks.
 *
 * This namespace groups template functions responsible for reading audio data from FMOD sounds
 * and writing it to WAV files, handling different PCM formats (PCM8, PCM16, PCM24, PCM32, PCMFloat).
 * Using a namespace helps organize audio processing related functions.
 */
namespace AudioProcessor {
    /**
     * @brief Writes audio data chunks to a WAV file for PCM formats (8, 16, 32 bit).
     *
     * @tparam BufferType Data type of the audio buffer (e.g., unsigned char, short, int).
     * @param subSound Pointer to the FMOD sub-sound object.
     * @param wavFile Reference to the output WAV file stream.
     * @param soundLengthBytes Total length of the sub-sound in bytes.
     * @param subSoundIndex Index of the sub-sound being processed (for logging purposes).
     * @param chunkCount Reference to a chunk counter (for logging purposes).
     * @param verboseLogEnabled Boolean flag for verbose logging.
     * @param logFile Reference to the log file stream.
     * @return bool True if audio data chunks were written successfully, false otherwise.
     *
     * This template function reads audio data in chunks from the FMOD sub-sound and writes it to the WAV file.
     * It handles PCM8, PCM16, and PCM32 formats directly by using the BufferType template parameter.
     * Error handling and verbose logging are included for debugging and verification.
     */
    template <typename BufferType>
    bool WriteAudioDataChunk(FMOD::Sound* subSound, std::ofstream& wavFile, size_t soundLengthBytes, int subSoundIndex, int& chunkCount, bool verboseLogEnabled, std::ofstream& logFile) {
        std::vector<BufferType> buffer(Constants::CHUNK_SIZE / sizeof(BufferType)); // Create buffer to hold audio data chunk
        unsigned int totalBytesRead = 0; // Initialize total bytes read counter

        while (totalBytesRead < soundLengthBytes) { // Loop until all audio data is read
            unsigned int bytesToRead = std::min<unsigned int>(Constants::CHUNK_SIZE, soundLengthBytes - totalBytesRead); // Calculate bytes to read for current chunk

            unsigned int bytesRead = 0;
            FMOD_RESULT fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead); // Read audio data from FMOD sub-sound
            if (fmodSystemResult != FMOD_OK) { // Check for errors during data reading
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled); // Verbose log - chunk reading start (even on error for context)
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled); // Verbose log - FMOD error
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                return false; // Return false if data reading failed
            }

            try {
                wavFile.write(reinterpret_cast<const char*>(buffer.data()), bytesRead); // Write read audio data to WAV file
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(++chunkCount) + " data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled); // Verbose log - chunk write success
            }
            catch (const std::ios_base::failure& e) { // Catch file write errors
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount) + ": " + e.what(), verboseLogEnabled); // Verbose log - file write error
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                return false; // Return false if WAV data writing failed
            }
            totalBytesRead += bytesRead; // Update total bytes read counter
        }
        return true; // Return true if all audio data chunks were written successfully
    }

    /**
     * @brief Writes audio data chunks to a WAV file specifically for 24-bit PCM format.
     *
     * @param subSound Pointer to the FMOD sub-sound object.
     * @param wavFile Reference to the output WAV file stream.
     * @param soundLengthBytes Total length of the sub-sound in bytes.
     * @param subSoundIndex Index of the sub-sound being processed (for logging purposes).
     * @param chunkCount Reference to a chunk counter (for logging purposes).
     * @param verboseLogEnabled Boolean flag for verbose logging.
     * @param logFile Reference to the log file stream.
     * @return bool True if audio data chunks were written successfully, false otherwise.
     *
     * This function handles 24-bit PCM format, which is not directly supported by standard integer types of the same size.
     * It reads data in bytes and writes 3 bytes at a time to represent each 24-bit sample in the WAV file.
     * Error handling and verbose logging are included.
     */
    bool WritePCM24DataChunk(FMOD::Sound* subSound, std::ofstream& wavFile, size_t soundLengthBytes, int subSoundIndex, int& chunkCount, bool verboseLogEnabled, std::ofstream& logFile) {
        std::vector<unsigned char> buffer(Constants::CHUNK_SIZE); // Buffer to read raw byte data
        unsigned int totalBytesRead = 0; // Initialize total bytes read counter

        while (totalBytesRead < soundLengthBytes) { // Loop until all audio data is read
            unsigned int bytesToRead = std::min<unsigned int>(Constants::CHUNK_SIZE, soundLengthBytes - totalBytesRead); // Calculate bytes to read for current chunk

            unsigned int bytesRead = 0;
            FMOD_RESULT fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead); // Read raw byte data from FMOD sub-sound
            if (fmodSystemResult != FMOD_OK) { // Check for errors during data reading
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " (PCM24) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled); // Verbose log - chunk read start (PCM24) (even on error)
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount) + " (PCM24): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled); // Verbose log - FMOD error (PCM24)
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                return false; // Return false if data reading failed
            }

            try {
                for (unsigned int i = 0; i < bytesRead; i += 3) { // Iterate through read bytes, processing 3 bytes at a time for 24-bit PCM
                    if (i + 2 < bytesRead) { // Ensure there are enough bytes left to form a 24-bit sample
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i]), 1); // Write byte 1
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i + 1]), 1); // Write byte 2
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i + 2]), 1); // Write byte 3
                    }
                }
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(++chunkCount) + " (PCM24) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled); // Verbose log - chunk write success (PCM24)
            }
            catch (const std::ios_base::failure& e) { // Catch file write errors
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount) + " (PCM24): " + e.what(), verboseLogEnabled); // Verbose log - file write error (PCM24)
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                return false; // Return false if WAV data writing failed
            }
            totalBytesRead += bytesRead; // Update total bytes read counter
        }
        return true; // Return true if all audio data chunks were written successfully
    }

    /**
     * @brief Writes audio data chunks to a WAV file specifically for PCM Float format.
     *
     * @param subSound Pointer to the FMOD sub-sound object.
     * @param wavFile Reference to the output WAV file stream.
     * @param soundLengthBytes Total length of the sub-sound in bytes.
     * @param subSoundIndex Index of the sub-sound being processed (for logging purposes).
     * @param chunkCount Reference to a chunk counter (for logging purposes).
     * @param verboseLogEnabled Boolean flag for verbose logging.
     * @param logFile Reference to the log file stream.
     * @return bool True if audio data chunks were written successfully, false otherwise.
     *
     * This function handles PCM Float format, reading data as floats and writing them directly to the WAV file.
     * Error handling and verbose logging are included.
     */
    bool WritePCMFloatDataChunk(FMOD::Sound* subSound, std::ofstream& wavFile, size_t soundLengthBytes, int subSoundIndex, int& chunkCount, bool verboseLogEnabled, std::ofstream& logFile) {
        std::vector<float> floatBuffer(Constants::CHUNK_SIZE / sizeof(float)); // Buffer to read float audio data
        unsigned int totalBytesRead = 0; // Initialize total bytes read counter

        while (totalBytesRead < soundLengthBytes) { // Loop until all audio data is read
            unsigned int bytesToRead = std::min<unsigned int>(Constants::CHUNK_SIZE, soundLengthBytes - totalBytesRead); // Calculate bytes to read for current chunk

            unsigned int bytesRead = 0;
            FMOD_RESULT fmodSystemResult = subSound->readData(floatBuffer.data(), bytesToRead, &bytesRead); // Read float audio data from FMOD sub-sound
            if (fmodSystemResult != FMOD_OK) { // Check for errors during data reading
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " (PCMFLOAT) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled); // Verbose log - chunk read start (PCMFLOAT) (even on error)
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount) + " (PCMFLOAT): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled); // Verbose log - FMOD error (PCMFLOAT)
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                return false; // Return false if data reading failed
            }

            try {
                wavFile.write(reinterpret_cast<const char*>(floatBuffer.data()), bytesRead); // Write read float audio data to WAV file
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(++chunkCount) + " (PCMFLOAT) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled); // Verbose log - chunk write success (PCMFLOAT)
            }
            catch (const std::ios_base::failure& e) { // Catch file write errors
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount) + " (PCMFLOAT): " + e.what(), verboseLogEnabled); // Verbose log - file write error (PCMFLOAT)
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                return false; // Return false if WAV data writing failed
            }
            totalBytesRead += bytesRead; // Update total bytes read counter
        }
        return true; // Return true if all audio data chunks were written successfully
    }
}

/**
 * @struct SoundInfo
 * @brief Structure to hold information about a sound (sub-sound).
 *
 * This structure is used to collect and store various properties of an FMOD sound,
 * such as format, type, sample rate, bits per sample, channels, length, and name.
 * It simplifies passing sound information between functions and improves code organization.
 */
struct SoundInfo {
    FMOD_SOUND_FORMAT format;        // Audio format (PCM8, PCM16, PCM24, PCM32, PCMFLOAT, etc.)
    FMOD_SOUND_TYPE soundType;       // Sound type (WAV, FSB, OGGVORBIS, etc.)
    int sampleRate = 0;             // Sample rate in Hz
    int bitsPerSample = 0;          // Bits per sample
    int channels = 0;               // Number of channels (mono, stereo, etc.)
    unsigned int soundLengthBytes = 0; // Length of the sound in bytes
    unsigned int lengthMs = 0;         // Length of the sound in milliseconds
    char subSoundName[256] = { 0 };   // Name of the sub-sound (if available)
};

/**
 * @brief Retrieves detailed information about an FMOD sub-sound.
 *
 * @param subSound Pointer to the FMOD sub-sound object.
 * @param subSoundIndex Index of the sub-sound (for logging purposes).
 * @param verboseLogEnabled Boolean flag for verbose logging.
 * @param logFile Reference to the log file stream.
 * @return SoundInfo Structure containing the retrieved sound information.
 *
 * This function queries the FMOD sub-sound for its format, default parameters (frequency/sample rate, priority),
 * length in bytes and milliseconds, and name. It logs the retrieved information and any errors encountered
 * if verbose logging is enabled. Error handling is included using CheckFMODResult for critical FMOD API calls.
 */
SoundInfo GetSoundInfo(FMOD::Sound* subSound, int subSoundIndex, bool verboseLogEnabled, std::ofstream& logFile) {
    SoundInfo info; // Initialize SoundInfo structure to store sound properties
    FMOD_RESULT fmodSystemResult; // Variable to store FMOD API call results
    float defaultFrequency; // Variable to store default frequency
    int defaultPriority;    // Variable to store default priority

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound format...", verboseLogEnabled); // Verbose log - get format start
    fmodSystemResult = subSound->getFormat(&info.soundType, &info.format, &info.channels, &info.bitsPerSample); // Get sound format information
    if (fmodSystemResult != FMOD_OK) { // Check for errors during format retrieval
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled); // Verbose log - FMOD error - getFormat
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex)); // Throw exception on error
    }
    else { // If getFormat was successful, log format details
        std::string formatStr, soundTypeStr;
#define FORMAT_TO_STR(fmt) case fmt: formatStr = #fmt; break; // Macro to convert FMOD_SOUND_FORMAT enum to string
#define SOUND_TYPE_TO_STR(type) case type: soundTypeStr = #type; break; // Macro to convert FMOD_SOUND_TYPE enum to string

        switch (info.format) { // Switch case to get format string from enum value
            FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM8)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM16)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM24)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM32)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCMFLOAT)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_BITSTREAM)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_MAX)
        default: formatStr = "Unknown"; break; // Default case for unknown formats
        }
        switch (info.soundType) { // Switch case to get sound type string from enum value
            SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_UNKNOWN)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_AIFF)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_ASF)
                // SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_DPCM) // DPCM is commented out in original code
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_FLAC)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_FSB)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_IT)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_MIDI)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_MOD)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_MPEG)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_OGGVORBIS)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_PLAYLIST)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_RAW)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_S3M)
                // SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_STREAM) // STREAM is commented out in original code
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_USER)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_WAV)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_XM)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_XMA)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_AUDIOQUEUE)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_MAX)
        default: soundTypeStr = "Unknown"; break; // Default case for unknown sound types
        }
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getFormat successful - Sound Type: " + soundTypeStr + ", Format: " + formatStr + ", Channels: " + std::to_string(info.channels) + ", Bits Per Sample: " + std::to_string(info.bitsPerSample), verboseLogEnabled); // Verbose log - getFormat success details
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting default sound parameters...", verboseLogEnabled); // Verbose log - get defaults start
    fmodSystemResult = subSound->getDefaults(&defaultFrequency, &defaultPriority); // Get default frequency and priority
    if (fmodSystemResult != FMOD_OK) { // Check for errors during defaults retrieval
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled); // Verbose log - FMOD error - getDefaults
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex)); // Throw exception on error
    }
    else { // If getDefaults was successful, log default parameters
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getDefaults successful - Default Frequency: " + std::to_string(defaultFrequency) + ", Default Priority: " + std::to_string(defaultPriority), verboseLogEnabled); // Verbose log - getDefaults success details
    }

    info.sampleRate = (defaultFrequency > 0) ? static_cast<int>(defaultFrequency) : 44100; // Set sample rate, use default frequency if available, otherwise default to 44100 Hz
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Final Sample Rate for WAV header: " + std::to_string(info.sampleRate), verboseLogEnabled); // Verbose log - final sample rate

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound length in bytes...", verboseLogEnabled); // Verbose log - get length bytes start
    fmodSystemResult = subSound->getLength(&info.soundLengthBytes, FMOD_TIMEUNIT_PCMBYTES); // Get sound length in bytes
    if (fmodSystemResult != FMOD_OK) { // Check for errors during length retrieval (bytes)
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getLength (bytes) failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled); // Verbose log - FMOD error - getLength bytes
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (bytes) failed for sub-sound " + std::to_string(subSoundIndex)); // Throw exception on error
    }
    else { // If getLength (bytes) was successful, log length
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getLength (bytes) successful - Length: " + std::to_string(info.soundLengthBytes) + " bytes", verboseLogEnabled); // Verbose log - getLength bytes success details
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound length in milliseconds...", verboseLogEnabled); // Verbose log - get length ms start
    fmodSystemResult = subSound->getLength(&info.lengthMs, FMOD_TIMEUNIT_MS); // Get sound length in milliseconds
    if (fmodSystemResult != FMOD_OK) { // Check for errors during length retrieval (ms)
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getLength (ms) failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled); // Verbose log - FMOD error - getLength ms
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (ms) failed for sub-sound " + std::to_string(subSoundIndex)); // Throw exception on error
    }
    else { // If getLength (ms) was successful, log length
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getLength (ms) successful - Length: " + std::to_string(info.lengthMs) + " ms", verboseLogEnabled); // Verbose log - getLength ms success details
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sub-sound name...", verboseLogEnabled); // Verbose log - get name start
    fmodSystemResult = subSound->getName(info.subSoundName, sizeof(info.subSoundName) - 1); // Get sub-sound name
    if (fmodSystemResult != FMOD_OK && fmodSystemResult != FMOD_ERR_TAGNOTFOUND) { // Check for errors during name retrieval (ignore TAGNOTFOUND as name might not exist)
        WriteLogMessage(logFile, "WARNING", __FUNCTION__, "FMOD::Sound::getName failed or tag not found for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled); // Verbose log - FMOD warning - getName failed or tag not found
    }
    else { // If getName was successful (or tag not found, which is acceptable), log name
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getName successful - Name: " + std::string(info.subSoundName), verboseLogEnabled); // Verbose log - getName success details
    }
    return info; // Return the collected sound information
}

/**
 * @brief Processes a single sub-sound from an FSB file and saves it as a WAV file.
 *
 * @param fmodSystem Pointer to the FMOD system object.
 * @param subSound Pointer to the FMOD sub-sound object to process.
 * @param subSoundIndex Index of the sub-sound being processed (for naming and logging).
 * @param totalSubSounds Total number of sub-sounds in the FSB file (for progress display).
 * @param baseFileName Base file name (stem) of the input FSB file (for default output file name).
 * @param outputDirectoryPath Path to the directory where the WAV file should be saved.
 * @param verboseLogEnabled Boolean flag for verbose logging.
 * @param logFile Reference to the log file stream.
 *
 * This function orchestrates the process of extracting a single sub-sound:
 * 1. Seeks to the beginning of the sub-sound data.
 * 2. Retrieves sound information (format, sample rate, channels, etc.) using GetSoundInfo.
 * 3. Constructs the output WAV file name based on the sub-sound name or index.
 * 4. Opens the output WAV file in binary write mode.
 * 5. Writes the WAV file header using WriteWAVHeader.
 * 6. Writes the audio data chunks using appropriate AudioProcessor::Write...DataChunk function based on the sound format.
 * 7. Closes the WAV file and logs the processing status.
 * Error handling is implemented using try-catch blocks and CheckFMODResult.
 */
void ProcessSubSound(FMOD::System* fmodSystem, FMOD::Sound* subSound, int subSoundIndex, int totalSubSounds, const std::string& baseFileName, const std::filesystem::path& outputDirectoryPath, bool verboseLogEnabled, std::ofstream& logFile) {
    // Log file is passed from main, no need to open/close here

    logFile << std::endl; // Add an empty line in log for better readability between sub-sound processing logs
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing sub-sound " + std::to_string(subSoundIndex + 1) + "/" + std::to_string(totalSubSounds), verboseLogEnabled); // Verbose log - sub-sound processing start
    CheckFMODResult(subSound->seekData(0), "FMOD::Sound::seekData failed for sub-sound " + std::to_string(subSoundIndex)); // Seek to the beginning of sub-sound data
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::seekData successful", verboseLogEnabled); // Verbose log - seekData success

    SoundInfo soundInfo = GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile); // Get sound information

    std::string outputFileName = std::strlen(soundInfo.subSoundName) > 0 ? SanitizeFileName(soundInfo.subSoundName) : SanitizeFileName(baseFileName + "_" + std::to_string(subSoundIndex)); // Construct output file name, sanitize it, use sub-sound name if available, otherwise use base file name + index
    std::filesystem::path fullOutputPath = outputDirectoryPath / (outputFileName + ".wav"); // Construct full output path

    std::cout << " Processing sub-sound " << subSoundIndex + 1 << "/" << totalSubSounds << ":" << std::endl; // Console output - sub-sound processing start
    std::cout << " Name: " << (std::strlen(soundInfo.subSoundName) > 0 ? soundInfo.subSoundName : "") << std::endl; // Console output - sub-sound name
    std::cout << " Channels: " << soundInfo.channels << std::endl; // Console output - channels
    std::cout << " Sample Rate: " << soundInfo.sampleRate << " Hz" << std::endl; // Console output - sample rate
    std::cout << " Length: " << soundInfo.lengthMs << " ms" << std::endl; // Console output - length

    std::ofstream wavFile(fullOutputPath.wstring(), std::ios::binary | std::ios::trunc); // Open output WAV file in binary write mode, truncate if exists
    if (!wavFile.is_open()) { // Check if file opening was successful
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error opening output WAV file: " + fullOutputPath.u8string(), verboseLogEnabled); // Verbose log - file open error
        std::cerr << " Error opening output WAV file: " << fullOutputPath.u8string() << std::endl;
        throw std::runtime_error("Failed to open output WAV file"); // Throw exception if file open fails
    }
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "WAV file opened successfully: " + fullOutputPath.u8string(), verboseLogEnabled); // Verbose log - file open success

    if (!WriteWAVHeader(wavFile, soundInfo.sampleRate, soundInfo.channels, soundInfo.soundLengthBytes, soundInfo.bitsPerSample, soundInfo.format)) { // Write WAV header to file
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV header to file: " + fullOutputPath.u8string(), verboseLogEnabled); // Verbose log - WAV header write error
        std::cerr << " Error writing WAV header to file: " << fullOutputPath.u8string() << std::endl;
        throw std::runtime_error("Failed to write WAV header"); // Throw exception if header write fails
    }
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "WAV header written successfully", verboseLogEnabled); // Verbose log - WAV header write success

    int chunkCount = 0; // Initialize chunk counter for logging
    bool writeSuccess = false; // Flag to track audio data writing success

    switch (soundInfo.format) { // Switch case to select appropriate data writing function based on audio format
    case FMOD_SOUND_FORMAT_PCM8: writeSuccess = AudioProcessor::WriteAudioDataChunk<unsigned char>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break; // PCM8 format
    case FMOD_SOUND_FORMAT_PCM16: writeSuccess = AudioProcessor::WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break; // PCM16 format
    case FMOD_SOUND_FORMAT_PCM24: writeSuccess = AudioProcessor::WritePCM24DataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break; // PCM24 format
    case FMOD_SOUND_FORMAT_PCM32: writeSuccess = AudioProcessor::WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break; // PCM32 format
    case FMOD_SOUND_FORMAT_PCMFLOAT: writeSuccess = AudioProcessor::WritePCMFloatDataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break; // PCM Float format
    default: // Default case for unsupported formats - process as PCM16 with warning
        WriteLogMessage(logFile, "WARNING", __FUNCTION__, "Unsupported format detected: " + std::to_string(soundInfo.format) + ". Processing as PCM16 (potentially incorrect).", verboseLogEnabled); // Verbose log - unsupported format warning
        writeSuccess = AudioProcessor::WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); // Process as PCM16 (fallback)
        break;
    }

    if (!writeSuccess) { // Check if audio data writing was successful
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing audio data to WAV file for sub-sound " + std::to_string(subSoundIndex), verboseLogEnabled); // Verbose log - audio data write error
        std::cerr << " Error writing audio data to WAV file for sub-sound " << subSoundIndex << std::endl;
        throw std::runtime_error("Failed to write audio data to WAV file"); // Throw exception if data write fails
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Sub-sound processing finished successfully", verboseLogEnabled); // Verbose log - sub-sound processing success
    std::cout << " Status: Success" << std::endl << std::endl; // Console output - processing status: success
}

/**
 * @brief Main function of the FSB Extractor program.
 *
 * @param argc Argument count.
 * @param argv Argument vector.
 * @return int Program exit code (0 for success, 1 for error).
 *
 * This function is the entry point of the program. It handles command-line arguments,
 * initializes the FMOD system, loads the FSB file, processes sub-sounds, and manages logging.
 * It parses command-line options to determine the output directory and verbose logging setting.
 * Error handling is implemented using try-catch blocks to catch exceptions and display error messages.
 */
int main(int argc, const char** argv) {
#ifdef _WIN32
    SetConsoleOutputCP(CP_UTF8); // Set console output code page to UTF-8 on Windows for proper Unicode display
#endif
    std::locale::global(std::locale(".UTF-8")); // Set global locale to UTF-8 for proper character handling
    std::cout.imbue(std::locale()); // Imbue standard output stream with UTF-8 locale

    if (argc < 2) { // Check if audio file path is provided as argument
        Usage_Simple(); // Display simple usage instructions if no file path is provided
        return 1; // Return error code 1
    }

    if (std::string(argv[1]) == "-h" || std::string(argv[1]) == "-help") { // Check for help options
        Usage_Detail(); // Display detailed usage instructions if help option is used
        return 0; // Return success code 0 after displaying help
    }

    std::filesystem::path inputFilePath; // Path to the input FSB file
    std::filesystem::path outputDirectoryPath; // Path to the output directory for WAV files
    bool verboseLogEnabled = false; // Flag to enable/disable verbose logging (default: disabled)
    std::string outputOption; // String to store output option (not directly used, but kept from original code structure)
    std::ofstream logFile; // Log file stream object

    try {
        FMODSystem fmodSystem; // Initialize FMOD system using RAII class
        inputFilePath = std::filesystem::u8path(argv[1]); // Get input file path from command line argument (UTF-8 encoded)
        outputDirectoryPath = inputFilePath.parent_path(); // Default output directory is the same directory as the input FSB file

        for (int i = 2; i < argc; ++i) { // Parse command line options starting from the second argument
            std::string arg = argv[i];
            if (arg == "-res") outputDirectoryPath = inputFilePath.parent_path(); // -res option: output to resource directory (same as FSB file)
            else if (arg == "-exe") outputDirectoryPath = std::filesystem::current_path(); // -exe option: output to executable directory
            else if (arg == "-o") { // -o option: output to user-specified directory
                if (i + 1 < argc) outputDirectoryPath = std::filesystem::u8path(argv[++i]); // Get output directory path from next argument
                else { std::cerr << " Error: -o option requires an output directory path." << std::endl; return 1; } // Error if -o is used without a directory path
            }
            else if (arg == "-v") verboseLogEnabled = true; // -v option: enable verbose logging
            else { std::cerr << " Error: Invalid option: " << arg << std::endl; Usage_Simple(); return 1; } // Error for invalid option
        }

        FMODSound soundWrapper(fmodSystem.get(), inputFilePath.string()); // Load FSB file as FMOD sound using RAII class
        FMOD::Sound* sound = soundWrapper.get(); // Get raw FMOD::Sound pointer from wrapper

        int numSubSounds = 0;
        CheckFMODResult(sound->getNumSubSounds(&numSubSounds), "FMOD::Sound::getNumSubSounds failed"); // Get number of sub-sounds in FSB file

        if (numSubSounds > 0) { // Process sub-sounds if any are found
            std::cout << std::endl << " ===== '" << inputFilePath.filename().u8string() << "' Processing Start =====" << std::endl << std::endl; // Console output - processing start

            std::filesystem::path outputDirectory; // Integrated output directory path
            std::filesystem::path logFilePath; // Path to the log file

            outputDirectory = outputDirectoryPath / inputFilePath.stem(); // Create a subdirectory named after the FSB file (without extension) in the output directory
            std::error_code ec;
            if (!std::filesystem::create_directory(outputDirectory, ec) && ec) { // Try to create the output directory, ignore if already exists
                std::cerr << "Error creating directory: " << outputDirectory << " - " << ec.message() << std::endl; // Error message if directory creation fails
                outputDirectory = outputDirectoryPath; // If directory creation fails, fallback to the base output directory
            }
            else if (ec) { /* directory already exists or other non-error */ } // Ignore if directory already exists or other non-error condition
            else { std::cout << " Created directory: " << outputDirectory << std::endl; } // Console output - directory created

            if (verboseLogEnabled) { // If verbose logging is enabled
                logFilePath = outputDirectory / ("_" + inputFilePath.stem().string() + ".log"); // Log file path is in the output directory, named after FSB file with "_".log suffix
                std::cout << " Log file path: " << logFilePath << std::endl; // Console output - log file path
                std::cerr << "\n";
                logFile.open(logFilePath, std::ios::trunc); // Open log file in truncate mode (overwrite if exists)
                if (!logFile.is_open()) { // Check if log file opening was successful
                    std::cerr << "Error creating log file: " << logFilePath << std::endl; // Error message if log file creation fails
                    verboseLogEnabled = false; // Disable verbose logging if log file creation failed
                }
                else { // If log file opened successfully
                    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Log file opened: " + logFilePath.u8string(), verboseLogEnabled); // Verbose log - log file open success
                    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing FSB file: " + inputFilePath.u8string(), verboseLogEnabled); // Verbose log - FSB file processing start
                }
            }

            for (int i = 0; i < numSubSounds; ++i) { // Loop through each sub-sound
                FMOD::Sound* subSound = nullptr;
                FMOD_RESULT result = sound->getSubSound(i, &subSound); // Get sub-sound at index i
                if (result != FMOD_OK) { // Check for errors during sub-sound retrieval
                    std::cerr << " FMOD::Sound::getSubSound failed for sub-sound " << i << ": " << FMOD_ErrorString(result) << std::endl; // Error message if sub-sound retrieval fails
                    continue; // Continue to the next sub-sound if retrieval fails
                }
                ProcessSubSound(fmodSystem.get(), subSound, i, numSubSounds, inputFilePath.stem().string(), outputDirectory, verboseLogEnabled, std::ref(logFile)); // Process the sub-sound, pass outputDirectory for saving WAV files in the created subdirectory
                subSound->release(); // Release sub-sound object after processing
            }
        }
        else { // If no sub-sounds found in FSB file
            std::cout << " No sub-sounds found in the audio file." << std::endl; // Console output - no sub-sounds found
        }

    }
    catch (const std::exception& e) { // Catch any exceptions during program execution
        std::cerr << "\n\n\n";
        std::cerr << " ===== ERROR ===== " << std::endl;
        std::cerr << " Exception caught: " << e.what() << std::endl; // Display exception message
        std::cerr << "\n";
        std::cerr << " Press any key to continue..." << std::endl; // Prompt to press any key before exiting (for console readability)
        std::cin.get();
        return 1; // Return error code 1
    }

    if (logFile.is_open()) { // If log file is open
        logFile << std::endl; // Add an empty line at the end of the log file
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing finished for FSB file: " + inputFilePath.filename().u8string(), verboseLogEnabled); // More specific log message - includes FSB file name
        logFile.close(); // Close log file
    }
    std::cout << " ===== '" << inputFilePath.filename().u8string() << "' Processing End =====" << std::endl << std::endl; // Console output - processing end
    return 0; // Return success code 0
}