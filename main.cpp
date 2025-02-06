// This code was developed and tested with FMOD Engine version 2.02.26.
// Compatibility with other FMOD versions is not guaranteed.
// It's recommended to use the same version of FMOD for development and deployment.
// If you are using a different version, you might encounter unexpected behavior or errors.
// Please refer to the FMOD documentation for your specific version if you encounter any issues.

#include <iostream> // For standard input/output operations (e.g., cout, cerr).
#include <fstream>  // For file input/output operations (e.g., ofstream).
#include <string>   // For string manipulation.
#include <vector>   // For dynamic arrays (e.g., buffering audio data).
#include <cstring>  // For C-style string functions (e.g., strlen).
#include <cstdlib>  // For general utilities (e.g., exit).
#include <filesystem> // For cross-platform file system operations.
#include <algorithm> // For algorithms like std::clamp.
#include <cmath>    // For mathematical functions like std::round.
#include <memory>   // For smart pointers (not directly used here, but good practice).
#include <unordered_map> // For hash tables (used for filename sanitization).

// Conditional inclusion of Windows-specific header.
#ifdef _WIN32
#include <windows.h> // For SetConsoleOutputCP (Windows-specific console code page).
#endif

#include <fmod.hpp>     // FMOD Studio API header.
#include <fmod_errors.h> // FMOD error codes.

// Define constants to avoid magic numbers and improve readability/maintainability.
namespace Constants {
    constexpr const char* RIFF_HEADER = "RIFF";   // FourCC identifier for RIFF chunks.
    constexpr const char* WAVE_FORMAT = "WAVE";   // FourCC identifier for the WAVE format.
    constexpr const char* FMT_CHUNK = "fmt ";    // FourCC identifier for the format chunk.
    constexpr const char* DATA_CHUNK = "data";   // FourCC identifier for the data chunk.
    constexpr uint16_t FORMAT_PCM = 1;          // WAVE file format type (1 = PCM).
    constexpr int BITS_IN_BYTE = 8;             // Number of bits in a byte.
    constexpr unsigned int CHUNK_SIZE = 4096;     // Size of the buffer used for reading/writing audio data.
    constexpr float MAX_SAMPLE_VALUE = 32767.0f; // Maximum positive value for a 16-bit signed integer.
}

// Helper function for FMOD error checking.  Throws an exception on error.
// This function greatly simplifies error handling throughout the code.
void CheckFMODResult(FMOD_RESULT result, const std::string& message) {
    if (result != FMOD_OK) {
        // Output the error message and the FMOD error string.
        std::cerr << message << ": " << FMOD_ErrorString(result) << std::endl;
        // Throw a runtime_error exception to halt execution and signal the error.
        throw std::runtime_error(message + ": " + FMOD_ErrorString(result));
    }
}

// RAII (Resource Acquisition Is Initialization) wrapper for FMOD::System.
// This class ensures that the FMOD system object is properly created,
// initialized, and, most importantly, *released* when the object goes out of scope.
// This prevents resource leaks and simplifies resource management.
class FMODSystemWrapper {
public:
    // Constructor: Creates and initializes the FMOD system object.
    FMODSystemWrapper() : system_(nullptr) {
        // Create the FMOD system object.
        FMOD_RESULT result = FMOD::System_Create(&system_);
        // Check for errors during creation.
        CheckFMODResult(result, "FMOD::System_Create failed");

        unsigned int version;
        // Get the FMOD version.
        result = system_->getVersion(&version);
        // Check for errors getting the version.
        CheckFMODResult(result, "FMOD::System::getVersion failed");

        // Verify that the FMOD library version matches the header version.
        if (version < FMOD_VERSION) {
            std::cerr << "FMOD lib version " << std::hex << version << std::dec
                << " is less than header version " << FMOD_VERSION << std::endl;
            throw std::runtime_error("FMOD version mismatch");
        }

        // Initialize the FMOD system (max 32 channels, normal initialization).
        result = system_->init(32, FMOD_INIT_NORMAL, nullptr);
        CheckFMODResult(result, "FMOD::System::init failed");
    }

    // Destructor: Closes and releases the FMOD system object.
    // This is automatically called when the FMODSystemWrapper object is destroyed.
    ~FMODSystemWrapper() {
        if (system_) {
            // Close the FMOD system.
            FMOD_RESULT result = system_->close();
            // Log any errors, but *continue* with the release process.
            // Destructors should generally not throw exceptions.
            if (result != FMOD_OK) {
                std::cerr << "FMOD::System::close failed: " << FMOD_ErrorString(result) << std::endl;
            }
            // Release the FMOD system object.
            result = system_->release();
            if (result != FMOD_OK) {
                std::cerr << "FMOD::System::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    // Returns the raw FMOD::System pointer. Use with caution.  This provides
    // access to the underlying FMOD system object, but the caller must be
    // careful not to misuse it (e.g., don't release it manually).
    FMOD::System* get() const { return system_; }

    // Prevent copy construction and assignment.  This is important for RAII
    // classes to ensure that resources are not accidentally duplicated or
    // released multiple times.
    FMODSystemWrapper(const FMODSystemWrapper&) = delete;
    FMODSystemWrapper& operator=(const FMODSystemWrapper&) = delete;

private:
    FMOD::System* system_; // The FMOD system object.
};


// RAII wrapper for FMOD::Sound.  Ensures proper cleanup of sound objects.
class FMODSoundWrapper {
public:
    // Constructor: Creates an FMOD sound object from a file.
    // The sound is created as a stream (FMOD_CREATESTREAM).
    FMODSoundWrapper(FMOD::System* system, const std::string& filePath) : sound_(nullptr) {
        FMOD_RESULT result = system->createSound(filePath.c_str(), FMOD_CREATESTREAM, nullptr, &sound_);
        CheckFMODResult(result, "FMOD::System::createSound failed for " + filePath);
    }

    // Destructor: Releases the FMOD sound object.
    // Automatically called when the FMODSoundWrapper object is destroyed.
    ~FMODSoundWrapper() {
        if (sound_) {
            FMOD_RESULT result = sound_->release();
            // Log any errors, but continue (destructors shouldn't throw).
            if (result != FMOD_OK) {
                std::cerr << "FMOD::Sound::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    // Returns the raw FMOD::Sound pointer. Use with caution.
    FMOD::Sound* get() const { return sound_; }

    // Prevent copy construction and assignment.
    FMODSoundWrapper(const FMODSoundWrapper&) = delete;
    FMODSoundWrapper& operator=(const FMODSoundWrapper&) = delete;

private:
    FMOD::Sound* sound_; // The FMOD sound object.
};

// Function to sanitize file names for Windows compatibility.
// Replaces characters that are invalid in Windows filenames with
// visually similar Unicode characters.
std::string SanitizeFileName(const std::string& fileName) {
    // Map of invalid Windows characters to their replacements.
    static const std::unordered_map<char, std::string> charMap = {
        {'<', "〈"},  //  Less-Than Sign -> LEFT-POINTING ANGLE BRACKET
        {'>', "〉"},  //  Greater-Than Sign -> RIGHT-POINTING ANGLE BRACKET
        {':', "："},  //  Colon -> FULLWIDTH COLON
        {'\"', "＂"},  //  Quotation Mark -> FULLWIDTH QUOTATION MARK
        {'/', "／"},  //  Slash -> FULLWIDTH SOLIDUS
        {'\\', "￦"}, //  Backslash -> FULLWIDTH REVERSE SOLIDUS
        {'|', "｜"},  //  Vertical Bar -> FULLWIDTH VERTICAL LINE
        {'?', "？"},  //  Question Mark -> FULLWIDTH QUESTION MARK
        {'*', "＊"}   //  Asterisk -> FULLWIDTH ASTERISK
    };

    std::string sanitized = fileName;

    for (size_t i = 0; i < sanitized.length(); ++i) {
        auto it = charMap.find(sanitized[i]);
        if (it != charMap.end()) {
            // Replace the invalid character with its replacement.
            sanitized.replace(i, 1, it->second);
            // Adjust index for replacement length.  The replacement might
            // be more than one character long.
            i += it->second.length() - 1;
        }
    }

    return sanitized;
}

// Writes a standard WAV header to the output file.
// This function creates a header that describes the audio data,
// including sample rate, number of channels, and data size.
bool WriteWAVHeader(std::ofstream& file, int sampleRate, int channels, size_t dataSize) {
    if (!file.is_open()) {
        std::cerr << "Error: Output file is not open." << std::endl;
        return false;
    }

    try {
        // Write the RIFF chunk descriptor.
        file.write(Constants::RIFF_HEADER, 4);
        // Calculate the total file size - 8 (the size of the RIFF header itself).
        uint32_t chunkSize = static_cast<uint32_t>(36 + dataSize);
        file.write(reinterpret_cast<const char*>(&chunkSize), 4);
        file.write(Constants::WAVE_FORMAT, 4);

        // Write the fmt chunk.
        file.write(Constants::FMT_CHUNK, 4);
        uint32_t fmtChunkSize = 16; // Size of the fmt chunk for PCM audio.
        file.write(reinterpret_cast<const char*>(&fmtChunkSize), 4);
        uint16_t formatTag = Constants::FORMAT_PCM; // PCM format.
        file.write(reinterpret_cast<const char*>(&formatTag), 2);
        uint16_t numChannels = static_cast<uint16_t>(channels); // Number of channels.
        file.write(reinterpret_cast<const char*>(&numChannels), 2);
        uint32_t sampleRate32 = static_cast<uint32_t>(sampleRate); // Sample rate.
        file.write(reinterpret_cast<const char*>(&sampleRate32), 4);
        // Calculate and write the byte rate.  Avoid arithmetic overflow
        // by using 64-bit integers for the intermediate calculation.
        uint64_t byteRate = static_cast<uint64_t>(sampleRate) * static_cast<uint64_t>(channels) * 16 / Constants::BITS_IN_BYTE;
        file.write(reinterpret_cast<const char*>(&byteRate), 4);
        // Calculate and write the block align.
        uint16_t blockAlign = static_cast<uint16_t>(channels * 16 / Constants::BITS_IN_BYTE);
        file.write(reinterpret_cast<const char*>(&blockAlign), 2);
        uint16_t bitsPerSample = 16; // Bits per sample (16 for this program).
        file.write(reinterpret_cast<const char*>(&bitsPerSample), 2);

        // Write the data chunk.
        file.write(Constants::DATA_CHUNK, 4);
        uint32_t dataSize32 = static_cast<uint32_t>(dataSize); // Size of the audio data.
        file.write(reinterpret_cast<const char*>(&dataSize32), 4);

    }
    catch (const std::ios_base::failure& e) {
        // Catch file writing errors.
        std::cerr << "Error writing WAV header: " << e.what() << std::endl;
        return false;
    }
    catch (const std::exception& e) {
        // Catch any other exceptions.
        std::cerr << "Error writing WAV header: " << e.what() << std::endl;
        return false;
    }
    return true;
}

// Converts float samples to 16-bit PCM samples.
// This function takes an array of floating-point audio samples (typically
// in the range -1.0 to 1.0) and converts them to 16-bit signed integer
// samples, suitable for writing to a WAV file.
void ConvertFloatToShort(const float* src, short* dst, int numSamples) {
    for (int i = 0; i < numSamples; ++i) {
        float sample = src[i];
        // Clamp the sample to the valid range (-1.0 to 1.0) to prevent
        // clipping distortion.
        sample = std::clamp(sample, -1.0f, 1.0f);
        // Scale the sample to the full range of a 16-bit integer and
        // convert it to an integer using rounding.
        int scaledSample = static_cast<int>(std::round(sample * Constants::MAX_SAMPLE_VALUE));
        // Store the result as a short (16-bit integer).
        dst[i] = static_cast<short>(scaledSample);
    }
}

// Processes a sub-sound, extracts its audio data, and writes it to a WAV file.
// This function takes an FMOD::Sound object representing a sub-sound,
// extracts its audio data, converts it to 16-bit PCM format, and writes
// the data to a new WAV file.
void ProcessSubSound(FMOD::System* fmodSystem, FMOD::Sound* subSound, int subSoundIndex, int totalSubSounds, const std::string& baseFileName, const std::filesystem::path& outputDirectoryPath) {

    // Reset the sub-sound data position to the beginning.  This ensures
    // that we always read from the start of the sub-sound, regardless of
    // any previous operations.
    FMOD_RESULT fmodSystemResult = subSound->seekData(0);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::seekData failed for sub-sound " + std::to_string(subSoundIndex));

    // Get the default frequency and priority of the sub-sound.
    float defaultFrequency = 0.0f;
    int defaultPriority = 0;
    fmodSystemResult = subSound->getDefaults(&defaultFrequency, &defaultPriority);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex));

    FMOD_SOUND_FORMAT format;
    FMOD_SOUND_TYPE soundType;
    int sampleRate = 0; // Store the sample rate of this sub-sound.
    int bitsPerSample = 0;
    int channels = 0;

    // Get the format information of the sub-sound (type, format, channels, bits).
    fmodSystemResult = subSound->getFormat(&soundType, &format, &channels, &bitsPerSample);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex));

    if (defaultFrequency > 0) {
        sampleRate = static_cast<int>(defaultFrequency);
    }

    // Get the length of the sub-sound in bytes (PCM bytes).
    unsigned int soundLengthBytes = 0;
    fmodSystemResult = subSound->getLength(&soundLengthBytes, FMOD_TIMEUNIT_PCMBYTES);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength failed for sub-sound " + std::to_string(subSoundIndex));

    // Get the length of the sub-sound in milliseconds.
    unsigned int lengthMs;
    fmodSystemResult = subSound->getLength(&lengthMs, FMOD_TIMEUNIT_MS);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength failed for sub-sound " + std::to_string(subSoundIndex));

    // Get the name of the sub-sound.
    char subSoundName[256] = { 0 };
    fmodSystemResult = subSound->getName(subSoundName, sizeof(subSoundName) - 1);
    // It is acceptable for a sub-sound to not have a name. Only check for errors other than tag not found.
    if (fmodSystemResult != FMOD_OK && fmodSystemResult != FMOD_ERR_TAGNOTFOUND)
    {
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getName failed for sub-sound " + std::to_string(subSoundIndex));
    }

    std::cout << "Raw subSoundName bytes (before sanitize): ";
    for (int j = 0; j < std::strlen(subSoundName); ++j) {
        std::cout << std::hex << (int)(unsigned char)subSoundName[j] << " ";
    }
    std::cout << std::dec << std::endl;

    std::string outputFileName;
    // Use the sub-sound name if available; otherwise, use a generated name
    // based on the base file name and sub-sound index.
    if (std::strlen(subSoundName) > 0) {
        outputFileName = SanitizeFileName(subSoundName); // Sanitize the file name for Windows.
    }
    else {
        outputFileName = SanitizeFileName(baseFileName + "_" + std::to_string(subSoundIndex));
    }

    std::cout << "Raw outputFileName bytes (after sanitize): ";
    for (int j = 0; j < outputFileName.length(); ++j) {
        std::cout << std::hex << (int)(unsigned char)outputFileName[j] << " ";
    }
    std::cout << std::dec << std::endl;


    // Construct full output path by combining directory and filename
    std::filesystem::path fullOutputPath = outputDirectoryPath / (outputFileName + ".wav");

    // Output sub-sound information to the console (using wide characters for Unicode).
    std::wcout << L"Processing sub-sound " << subSoundIndex + 1 << "/" << totalSubSounds << L":" << std::endl;

    std::wcout << L"Name: ";
    if (std::strlen(subSoundName) > 0) {
        std::wcout << subSoundName << std::endl;
    }
    else {
        std::wcout << std::endl;
    }

    // std::wcout << L"Format: " << format << std::endl;
    std::wcout << L"Channels: " << channels << std::endl;
    std::wcout << L"Sample Rate: " << static_cast<int>(defaultFrequency) << L" Hz" << std::endl;
    std::wcout << L"Length: " << lengthMs << L" ms" << std::endl;

    // Create buffers for float and short samples. The size is based on CHUNK_SIZE.
    std::vector<float> floatBuffer(Constants::CHUNK_SIZE / sizeof(float));
    std::vector<short> shortBuffer(Constants::CHUNK_SIZE / sizeof(float));
    unsigned int totalBytesRead = 0; // Total bytes read so far.

    // Open the output WAV file (using a wide character filename).
    std::wstring wOutputFileName = fullOutputPath.wstring();
    // Open in binary mode and truncate any existing file.
    std::ofstream wavFile(wOutputFileName, std::ios::binary | std::ios::trunc);

    if (!wavFile.is_open()) {
        std::wcerr << L"Error opening output WAV file: " << wOutputFileName << std::endl;
        throw std::runtime_error("Failed to open output WAV file");
    }

    // Write the WAV header to the file.
    if (!WriteWAVHeader(wavFile, sampleRate, channels, soundLengthBytes)) {
        std::wcerr << L"Error writing WAV header to file: " << wOutputFileName << std::endl;
        // wavFile will be closed automatically by RAII (its destructor).
        throw std::runtime_error("Failed to write WAV header");
    }

    // Read and process the sub-sound data in chunks.
    while (totalBytesRead < soundLengthBytes)
    {
        unsigned int bytesToRead = Constants::CHUNK_SIZE;
        // If the remaining data is less than CHUNK_SIZE, read only the
        // remaining data.
        if (totalBytesRead + bytesToRead > soundLengthBytes) {
            bytesToRead = soundLengthBytes - totalBytesRead;
        }

        unsigned int bytesRead = 0;
        // Read audio data from the sub-sound into the floatBuffer.
        fmodSystemResult = subSound->readData(floatBuffer.data(), bytesToRead, &bytesRead);
        if (fmodSystemResult != FMOD_OK) {
            std::cerr << "FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
            // wavFile will be closed automatically by RAII.
            throw std::runtime_error("Failed to read sub-sound data");
        }

        // Convert the float samples to short samples (16-bit PCM).
        int numSamples = bytesRead / sizeof(float);
        ConvertFloatToShort(floatBuffer.data(), shortBuffer.data(), numSamples);

        // Write the converted samples to the WAV file.
        try {
            wavFile.write(reinterpret_cast<const char*>(shortBuffer.data()), numSamples * sizeof(short));
        }
        catch (const std::ios_base::failure& e) {
            std::cerr << "Error writing WAV data: " << e.what() << std::endl;
            throw; // Re-throw the exception to signal the error.
        }

        totalBytesRead += bytesRead;
    }

    // The wavFile will be closed automatically when it goes out of scope (RAII).
    std::wcout << L"Status: Successfully" << std::endl << std::endl;
}

int main(int argc, const char** argv) {
    // Check for the correct number of command-line arguments.
    // The program expects the path to the audio file as an argument.
    if (argc < 2) {
        std::cerr << "Usage: program <audio_file_path>" << std::endl;
        return 1; // Return an error code.
    }

    // Set console output to UTF-8 (Windows-specific). This allows the
    // program to correctly display Unicode characters in the console.
#ifdef _WIN32
    SetConsoleOutputCP(CP_UTF8);
#endif
    std::locale::global(std::locale("ko_KR.UTF-8"));
    std::wcout.imbue(std::locale());


    // inputFilePath를 try 블록 밖, main 함수 시작 부분에 선언.
    std::filesystem::path inputFilePath;

    try {
        // Create the FMOD system object using the RAII wrapper.
        FMODSystemWrapper fmodSystemWrapper;
        // Get the raw FMOD system pointer.
        FMOD::System* fmodSystem = fmodSystemWrapper.get();

        // Get the input file path from the command-line arguments and convert it to a narrow string.
        inputFilePath = std::filesystem::u8path(argv[1]); // 여기서는 대입만.
        std::string narrowInputPath = inputFilePath.string();

        // Get the directory path for output files
        std::filesystem::path outputDirectoryPath = inputFilePath.parent_path();

        // Create the FMOD sound object using the RAII wrapper.
        FMODSoundWrapper soundWrapper(fmodSystem, narrowInputPath);
        // Get the raw FMOD sound pointer.
        FMOD::Sound* sound = soundWrapper.get();

        // Get the number of sub-sounds within the main sound.
        int numSubSounds = 0;
        FMOD_RESULT result = sound->getNumSubSounds(&numSubSounds);
        CheckFMODResult(result, "FMOD::Sound::getNumSubSounds failed");

        // Process each sub-sound if they exist.
        if (numSubSounds > 0) {
            // Output information about the FSB file being processed.
            std::cout << std::endl;
            std::wstring filename = inputFilePath.filename().wstring();
            std::wcout << L"===== '" << filename << L"' Processing Start =====" << std::endl << std::endl;
            // Get the file name without the extension.
            std::string baseFileName = inputFilePath.stem().string();

            for (int i = 0; i < numSubSounds; ++i) {
                FMOD::Sound* subSound = nullptr;
                // Get the i-th sub-sound.
                result = sound->getSubSound(i, &subSound);
                if (result != FMOD_OK) {
                    std::cerr << "FMOD::Sound::getSubSound failed for sub-sound " << i << ": " << FMOD_ErrorString(result) << std::endl;
                    continue; // Skip to the next sub-sound if there's an error.
                }
                // Process the sub-sound and write it to a WAV file.
                ProcessSubSound(fmodSystem, subSound, i, numSubSounds, baseFileName, outputDirectoryPath);
                // Release each sub-sound after processing.
                subSound->release();
            }
        }
        else {
            std::cout << "No sub-sounds found in the audio file." << std::endl;
        }

    }
    catch (const std::exception& e) {
        // Catch any exceptions that were thrown during the process.
        std::cerr << "Exception caught: " << e.what() << std::endl;
        return 1; // Return an error code.
    }

    // Indicate successful completion.
    std::wstring filename = inputFilePath.filename().wstring();
    std::wcout << L"===== '" << filename << L"' Processing End =====" << std::endl << std::endl;
    return 0; // Return success code.
}