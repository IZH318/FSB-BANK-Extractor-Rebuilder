#include <iostream>
#include <fstream>
#include <string>
#include <vector>
#include <cstring>
#include <cstdlib>
#include <filesystem>
#include <algorithm>
#include <cmath>
#include <memory>
#include <unordered_map>
#include <locale>
#include <codecvt>
#include <chrono>
#include <sstream>
#include <iomanip>

#ifdef _WIN32
#include <windows.h>
#endif

#include <fmod.hpp>
#include <fmod_errors.h>

namespace Constants {
    constexpr const char* RIFF_HEADER = "RIFF";
    constexpr const char* WAVE_FORMAT = "WAVE";
    constexpr const char* FMT_CHUNK = "fmt ";
    constexpr const char* DATA_CHUNK = "data";
    constexpr uint16_t FORMAT_PCM = 1;
    constexpr uint16_t FORMAT_PCM_FLOAT = 3;
    constexpr int BITS_IN_BYTE = 8;
    constexpr unsigned int CHUNK_SIZE = 4096;
    constexpr float MAX_SAMPLE_VALUE = 32767.0f;
}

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

void CheckFMODResult(FMOD_RESULT result, const std::string& message) {
    if (result != FMOD_OK) {
        throw std::runtime_error(message + ": " + FMOD_ErrorString(result));
    }
}

class FMODSystem {
public:
    FMODSystem() {
        FMOD_RESULT result = FMOD::System_Create(&system_);
        CheckFMODResult(result, "FMOD::System_Create failed");

        unsigned int version;
        result = system_->getVersion(&version);
        CheckFMODResult(result, "FMOD::System::getVersion failed");

        if (version < FMOD_VERSION) {
            std::cerr << " FMOD lib version " << std::hex << version << std::dec
                << " is less than header version " << FMOD_VERSION << std::endl;
            throw std::runtime_error("FMOD version mismatch");
        }

        result = system_->init(32, FMOD_INIT_NORMAL, nullptr);
        CheckFMODResult(result, "FMOD::System::init failed");
    }

    ~FMODSystem() {
        if (system_) {
            FMOD_RESULT result = system_->close();
            if (result != FMOD_OK) {
                std::cerr << " FMOD::System::close failed: " << FMOD_ErrorString(result) << std::endl;
            }
            result = system_->release();
            if (result != FMOD_OK) {
                std::cerr << " FMOD::System::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    FMOD::System* get() const { return system_; }

private:
    FMOD::System* system_;
};


class FMODSound {
public:
    FMODSound(FMOD::System* system, const std::string& filePath) : sound_(nullptr) {
        FMOD_RESULT result = system->createSound(filePath.c_str(), FMOD_CREATESTREAM, nullptr, &sound_);
        CheckFMODResult(result, "FMOD::System::createSound failed for " + filePath);
    }

    ~FMODSound() {
        if (sound_) {
            FMOD_RESULT result = sound_->release();
            if (result != FMOD_OK) {
                std::cerr << " FMOD::Sound::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    FMOD::Sound* get() const { return sound_; }

private:
    FMOD::Sound* sound_;
};

std::string SanitizeFileName(const std::string& fileName) {
    static const std::unordered_map<char, std::string> charMap = {
        {'<', "〈"}, {'>', "〉"}, {':', "："}, {'\"', "＂"}, {'/', "／"},
        {'\\', "￦"}, {'|', "｜"}, {'?', "？"}, {'*', "＊"}
    };
    std::string sanitized = fileName;
    for (size_t i = 0; i < sanitized.length(); ++i) {
        if (auto it = charMap.find(sanitized[i]); it != charMap.end()) {
            sanitized.replace(i, 1, it->second);
            i += it->second.length() - 1;
        }
    }
    return sanitized;
}

bool WriteWAVHeader(std::ofstream& file, int sampleRate, int channels, size_t dataSize, int bitsPerSample, FMOD_SOUND_FORMAT format) {
    if (!file.is_open()) {
        std::cerr << " Error: Output file is not open." << std::endl;
        return false;
    }

    auto write_data = [&](const auto& data) {
        file.write(reinterpret_cast<const char*>(&data), sizeof(data));
    };

    try {
        file.write(Constants::RIFF_HEADER, 4);
        write_data(static_cast<uint32_t>(36 + dataSize));
        file.write(Constants::WAVE_FORMAT, 4);
        file.write(Constants::FMT_CHUNK, 4);
        write_data(static_cast<uint32_t>(16));
        write_data(format == FMOD_SOUND_FORMAT_PCMFLOAT ? Constants::FORMAT_PCM_FLOAT : Constants::FORMAT_PCM);
        write_data(static_cast<uint16_t>(channels));
        write_data(static_cast<uint32_t>(sampleRate));
        write_data(static_cast<uint32_t>(static_cast<uint64_t>(sampleRate) * channels * bitsPerSample / Constants::BITS_IN_BYTE));
        write_data(static_cast<uint16_t>(channels * bitsPerSample / Constants::BITS_IN_BYTE));
        write_data(static_cast<uint16_t>(bitsPerSample));
        file.write(Constants::DATA_CHUNK, 4);
        write_data(static_cast<uint32_t>(dataSize));

    }
    catch (const std::ios_base::failure& e) {
        std::cerr << " Error writing WAV header: " << e.what() << std::endl;
        return false;
    }
    catch (const std::exception& e) {
        std::cerr << " Error writing WAV header: " << e.what() << std::endl;
        return false;
    }
    return true;
}

void WriteLogMessage(std::ofstream& logFile, const std::string& level, const std::string& functionName, const std::string& message, bool verboseLogEnabled, FMOD_RESULT errorCode = FMOD_OK) {
    if (logFile.is_open() && verboseLogEnabled) {
        auto now = std::chrono::system_clock::now();

        std::time_t time_t_value = std::chrono::system_clock::to_time_t(now);

        std::tm time_components;
        localtime_s(&time_components, &time_t_value);

        auto milliseconds = std::chrono::duration_cast<std::chrono::milliseconds>(now.time_since_epoch()) % 1000;

        std::stringstream timestampStream;
        timestampStream << std::put_time(&time_components, "%Y-%m-%d %H:%M:%S");
        timestampStream << "." << std::setfill('0') << std::setw(3) << milliseconds.count();

        logFile << "[" << timestampStream.str() << "] ";
        logFile << "[" << level << "] ";
        logFile << "[" << functionName << "] ";
        logFile << message;
        if (errorCode != FMOD_OK) {
            logFile << " (Error code: " << errorCode << ")";
        }
        logFile << std::endl;
    }
}

namespace AudioProcessor {
    template <typename BufferType>
    bool WriteAudioDataChunk(FMOD::Sound* subSound, std::ofstream& wavFile, size_t soundLengthBytes, int subSoundIndex, int& chunkCount, bool verboseLogEnabled, std::ofstream& logFile) {
        std::vector<BufferType> buffer(Constants::CHUNK_SIZE / sizeof(BufferType));
        unsigned int totalBytesRead = 0;

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = std::min<unsigned int>(Constants::CHUNK_SIZE, soundLengthBytes - totalBytesRead);
            // WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            FMOD_RESULT fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                return false;
            }
            // WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);

            try {
                wavFile.write(reinterpret_cast<const char*>(buffer.data()), bytesRead);
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(++chunkCount) + " data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount) + ": " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                return false;
            }
            totalBytesRead += bytesRead;
        }
        return true;
    }

    bool WritePCM24DataChunk(FMOD::Sound* subSound, std::ofstream& wavFile, size_t soundLengthBytes, int subSoundIndex, int& chunkCount, bool verboseLogEnabled, std::ofstream& logFile) {
        std::vector<unsigned char> buffer(Constants::CHUNK_SIZE);
        unsigned int totalBytesRead = 0;

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = std::min<unsigned int>(Constants::CHUNK_SIZE, soundLengthBytes - totalBytesRead);
            // WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " (PCM24) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            FMOD_RESULT fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " (PCM24) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount) + " (PCM24): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                return false;
            }
            // WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);

            try {
                for (unsigned int i = 0; i < bytesRead; i += 3) {
                    if (i + 2 < bytesRead) {
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i]), 1);
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i + 1]), 1);
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i + 2]), 1);
                    }
                }
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(++chunkCount) + " (PCM24) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount) + " (PCM24): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                return false;
            }
            totalBytesRead += bytesRead;
        }
        return true;
    }

    bool WritePCMFloatDataChunk(FMOD::Sound* subSound, std::ofstream& wavFile, size_t soundLengthBytes, int subSoundIndex, int& chunkCount, bool verboseLogEnabled, std::ofstream& logFile) {
        std::vector<float> floatBuffer(Constants::CHUNK_SIZE / sizeof(float));
        unsigned int totalBytesRead = 0;

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = std::min<unsigned int>(Constants::CHUNK_SIZE, soundLengthBytes - totalBytesRead);
            // WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " (PCMFLOAT) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            FMOD_RESULT fmodSystemResult = subSound->readData(floatBuffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(++chunkCount) + " (PCMFLOAT) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount) + " (PCMFLOAT): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                return false;
            }
            // WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);

            try {
                wavFile.write(reinterpret_cast<const char*>(floatBuffer.data()), bytesRead);
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(++chunkCount) + " (PCMFLOAT) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount) + " (PCMFLOAT): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                return false;
            }
            totalBytesRead += bytesRead;
        }
        return true;
    }
}

struct SoundInfo {
    FMOD_SOUND_FORMAT format;
    FMOD_SOUND_TYPE soundType;
    int sampleRate = 0;
    int bitsPerSample = 0;
    int channels = 0;
    unsigned int soundLengthBytes = 0;
    unsigned int lengthMs = 0;
    char subSoundName[256] = { 0 };
};

SoundInfo GetSoundInfo(FMOD::Sound* subSound, int subSoundIndex, bool verboseLogEnabled, std::ofstream& logFile) {
    SoundInfo info;
    FMOD_RESULT fmodSystemResult;
    float defaultFrequency;
    int defaultPriority;

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound format...", verboseLogEnabled);
    fmodSystemResult = subSound->getFormat(&info.soundType, &info.format, &info.channels, &info.bitsPerSample);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        std::string formatStr, soundTypeStr;
#define FORMAT_TO_STR(fmt) case fmt: formatStr = #fmt; break;
#define SOUND_TYPE_TO_STR(type) case type: soundTypeStr = #type; break;

        switch (info.format) {
            FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM8)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM16)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM24)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCM32)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_PCMFLOAT)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_BITSTREAM)
                FORMAT_TO_STR(FMOD_SOUND_FORMAT_MAX)
        default: formatStr = "Unknown"; break;
        }
        switch (info.soundType) {
            SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_UNKNOWN)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_AIFF)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_ASF)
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
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_USER)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_WAV)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_XM)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_XMA)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_AUDIOQUEUE)
                SOUND_TYPE_TO_STR(FMOD_SOUND_TYPE_MAX)
        default: soundTypeStr = "Unknown"; break;
        }
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getFormat successful - Sound Type: " + soundTypeStr + ", Format: " + formatStr + ", Channels: " + std::to_string(info.channels) + ", Bits Per Sample: " + std::to_string(info.bitsPerSample), verboseLogEnabled);
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting default sound parameters...", verboseLogEnabled);
    fmodSystemResult = subSound->getDefaults(&defaultFrequency, &defaultPriority);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getDefaults successful - Default Frequency: " + std::to_string(defaultFrequency) + ", Default Priority: " + std::to_string(defaultPriority), verboseLogEnabled);
    }

    info.sampleRate = (defaultFrequency > 0) ? static_cast<int>(defaultFrequency) : 44100;
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Final Sample Rate for WAV header: " + std::to_string(info.sampleRate), verboseLogEnabled);

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound length in bytes...", verboseLogEnabled);
    fmodSystemResult = subSound->getLength(&info.soundLengthBytes, FMOD_TIMEUNIT_PCMBYTES);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getLength (bytes) failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (bytes) failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getLength (bytes) successful - Length: " + std::to_string(info.soundLengthBytes) + " bytes", verboseLogEnabled);
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound length in milliseconds...", verboseLogEnabled);
    fmodSystemResult = subSound->getLength(&info.lengthMs, FMOD_TIMEUNIT_MS);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getLength (ms) failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (ms) failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getLength (ms) successful - Length: " + std::to_string(info.lengthMs) + " ms", verboseLogEnabled);
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sub-sound name...", verboseLogEnabled);
    fmodSystemResult = subSound->getName(info.subSoundName, sizeof(info.subSoundName) - 1);
    if (fmodSystemResult != FMOD_OK && fmodSystemResult != FMOD_ERR_TAGNOTFOUND) {
        WriteLogMessage(logFile, "WARNING", __FUNCTION__, "FMOD::Sound::getName failed or tag not found for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult), verboseLogEnabled);
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getName successful - Name: " + std::string(info.subSoundName), verboseLogEnabled);
    }
    return info;
}

void ProcessSubSound(FMOD::System* fmodSystem, FMOD::Sound* subSound, int subSoundIndex, int totalSubSounds, const std::string& baseFileName, const std::filesystem::path& outputDirectoryPath, bool verboseLogEnabled, std::ofstream& logFile) {
    // Log file is passed from main, no need to open/close here

    logFile << std::endl;
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing sub-sound " + std::to_string(subSoundIndex + 1) + "/" + std::to_string(totalSubSounds), verboseLogEnabled);
    CheckFMODResult(subSound->seekData(0), "FMOD::Sound::seekData failed for sub-sound " + std::to_string(subSoundIndex));
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::seekData successful", verboseLogEnabled);

    SoundInfo soundInfo = GetSoundInfo(subSound, subSoundIndex, verboseLogEnabled, logFile);

    std::string outputFileName = std::strlen(soundInfo.subSoundName) > 0 ? SanitizeFileName(soundInfo.subSoundName) : SanitizeFileName(baseFileName + "_" + std::to_string(subSoundIndex));
    std::filesystem::path fullOutputPath = outputDirectoryPath / (outputFileName + ".wav");

    std::cout << " Processing sub-sound " << subSoundIndex + 1 << "/" << totalSubSounds << ":" << std::endl;
    std::cout << " Name: " << (std::strlen(soundInfo.subSoundName) > 0 ? soundInfo.subSoundName : "") << std::endl;
    std::cout << " Channels: " << soundInfo.channels << std::endl;
    std::cout << " Sample Rate: " << soundInfo.sampleRate << " Hz" << std::endl;
    std::cout << " Length: " << soundInfo.lengthMs << " ms" << std::endl;

    std::ofstream wavFile(fullOutputPath.wstring(), std::ios::binary | std::ios::trunc);
    if (!wavFile.is_open()) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error opening output WAV file: " + fullOutputPath.u8string(), verboseLogEnabled);
        std::cerr << " Error opening output WAV file: " << fullOutputPath.u8string() << std::endl;
        throw std::runtime_error("Failed to open output WAV file");
    }
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "WAV file opened successfully: " + fullOutputPath.u8string(), verboseLogEnabled);

    if (!WriteWAVHeader(wavFile, soundInfo.sampleRate, soundInfo.channels, soundInfo.soundLengthBytes, soundInfo.bitsPerSample, soundInfo.format)) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV header to file: " + fullOutputPath.u8string(), verboseLogEnabled);
        std::cerr << " Error writing WAV header to file: " << fullOutputPath.u8string() << std::endl;
        throw std::runtime_error("Failed to write WAV header");
    }
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "WAV header written successfully", verboseLogEnabled);

    int chunkCount = 0;
    bool writeSuccess = false;

    switch (soundInfo.format) {
    case FMOD_SOUND_FORMAT_PCM8: writeSuccess = AudioProcessor::WriteAudioDataChunk<unsigned char>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break;
    case FMOD_SOUND_FORMAT_PCM16: writeSuccess = AudioProcessor::WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break;
    case FMOD_SOUND_FORMAT_PCM24: writeSuccess = AudioProcessor::WritePCM24DataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break;
    case FMOD_SOUND_FORMAT_PCM32: writeSuccess = AudioProcessor::WriteAudioDataChunk<int>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break;
    case FMOD_SOUND_FORMAT_PCMFLOAT: writeSuccess = AudioProcessor::WritePCMFloatDataChunk(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile); break;
    default:
        WriteLogMessage(logFile, "WARNING", __FUNCTION__, "Unsupported format detected: " + std::to_string(soundInfo.format) + ". Processing as PCM16 (potentially incorrect).", verboseLogEnabled);
        writeSuccess = AudioProcessor::WriteAudioDataChunk<short>(subSound, wavFile, soundInfo.soundLengthBytes, subSoundIndex, chunkCount, verboseLogEnabled, logFile);
        break;
    }

    if (!writeSuccess) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing audio data to WAV file for sub-sound " + std::to_string(subSoundIndex), verboseLogEnabled);
        std::cerr << " Error writing audio data to WAV file for sub-sound " << subSoundIndex << std::endl;
        throw std::runtime_error("Failed to write audio data to WAV file");
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Sub-sound processing finished successfully", verboseLogEnabled);
    std::cout << " Status: Success" << std::endl << std::endl;
}

int main(int argc, const char** argv) {
#ifdef _WIN32
    SetConsoleOutputCP(CP_UTF8);
#endif
    std::locale::global(std::locale(".UTF-8"));
    std::cout.imbue(std::locale());

    if (argc < 2) {
        Usage_Simple();
        return 1;
    }

    if (std::string(argv[1]) == "-h" || std::string(argv[1]) == "-help") {
        Usage_Detail();
        return 0;
    }

    std::filesystem::path inputFilePath;
    std::filesystem::path outputDirectoryPath;
    bool verboseLogEnabled = false;
    std::string outputOption;
    std::ofstream logFile; // Log file stream

    try {
        FMODSystem fmodSystem;
        inputFilePath = std::filesystem::u8path(argv[1]);
        outputDirectoryPath = inputFilePath.parent_path();

        for (int i = 2; i < argc; ++i) {
            std::string arg = argv[i];
            if (arg == "-res") outputDirectoryPath = inputFilePath.parent_path();
            else if (arg == "-exe") outputDirectoryPath = std::filesystem::current_path();
            else if (arg == "-o") {
                if (i + 1 < argc) outputDirectoryPath = std::filesystem::u8path(argv[++i]);
                else { std::cerr << " Error: -o option requires an output directory path." << std::endl; return 1; }
            }
            else if (arg == "-v") verboseLogEnabled = true;
            else { std::cerr << " Error: Invalid option: " << arg << std::endl; Usage_Simple(); return 1; }
        }

        FMODSound soundWrapper(fmodSystem.get(), inputFilePath.string());
        FMOD::Sound* sound = soundWrapper.get();

        int numSubSounds = 0;
        CheckFMODResult(sound->getNumSubSounds(&numSubSounds), "FMOD::Sound::getNumSubSounds failed");

        if (numSubSounds > 0) {
            std::cout << std::endl << " ===== '" << inputFilePath.filename().u8string() << "' Processing Start =====" << std::endl << std::endl;

            std::filesystem::path outputDirectory; // 통합 출력 디렉토리 경로
            std::filesystem::path logFilePath;

            outputDirectory = outputDirectoryPath / inputFilePath.stem(); // WAV 파일과 로그 파일이 저장될 통합 디렉토리

            std::error_code ec;
            if (!std::filesystem::create_directory(outputDirectory, ec) && ec) {
                std::cerr << "Error creating directory: " << outputDirectory << " - " << ec.message() << std::endl;
                outputDirectory = outputDirectoryPath; // 디렉토리 생성 실패 시 기본 출력 경로 사용
            }
            else if (ec) { /* directory already exists or other non-error */ }
            else { std::cout << " Created directory: " << outputDirectory << std::endl; }


            if (verboseLogEnabled) {
                logFilePath = outputDirectory / ("_" + inputFilePath.stem().string() + ".log"); // 로그 파일을 WAV 파일과 같은 디렉토리에 저장
                std::cout << " Log file path: " << logFilePath << std::endl;
                std::cerr << "\n";
                logFile.open(logFilePath, std::ios::trunc);
                if (!logFile.is_open()) {
                    std::cerr << "Error creating log file: " << logFilePath << std::endl;
                    verboseLogEnabled = false; // 로그 파일 생성 실패 시 verbose log 비활성화
                }
                else {
                    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Log file opened: " + logFilePath.u8string(), verboseLogEnabled);
                    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing FSB file: " + inputFilePath.u8string(), verboseLogEnabled);
                }
            }


            for (int i = 0; i < numSubSounds; ++i) {
                FMOD::Sound* subSound = nullptr;
                FMOD_RESULT result = sound->getSubSound(i, &subSound);
                if (result != FMOD_OK) {
                    std::cerr << " FMOD::Sound::getSubSound failed for sub-sound " << i << ": " << FMOD_ErrorString(result) << std::endl;
                    continue;
                }
                ProcessSubSound(fmodSystem.get(), subSound, i, numSubSounds, inputFilePath.stem().string(), outputDirectory, verboseLogEnabled, std::ref(logFile)); // outputDirectory 사용
                subSound->release();
            }
        }
        else {
            std::cout << " No sub-sounds found in the audio file." << std::endl;
        }

    }
    catch (const std::exception& e) {
        std::cerr << "\n\n\n";
        std::cerr << " ===== ERROR ===== " << std::endl;
        std::cerr << " Exception caught: " << e.what() << std::endl;
        std::cerr << "\n";
        std::cerr << " Press any key to continue..." << std::endl;
        std::cin.get();
        return 1;
    }

    if (logFile.is_open()) {
        logFile << std::endl;
        // WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing finished.", verboseLogEnabled);
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing finished for FSB file: " + inputFilePath.filename().u8string(), verboseLogEnabled);
        logFile.close();
    }
    std::cout << " ===== '" << inputFilePath.filename().u8string() << "' Processing End =====" << std::endl << std::endl;
    return 0;
}