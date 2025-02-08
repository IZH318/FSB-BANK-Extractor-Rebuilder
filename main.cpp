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
#include <chrono> // 타임스탬프 사용을 위한 include
#include <iomanip> // 타임스탬프 포맷팅을 위한 include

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
    constexpr int BITS_IN_BYTE = 8;
    constexpr unsigned int CHUNK_SIZE = 4096;
    constexpr float MAX_SAMPLE_VALUE = 32767.0f;
}

// Forward declaration for logging function
void WriteLogMessage(std::ofstream& logFile, const std::string& level, const std::string& functionName, const std::string& message, bool verboseLogEnabled);


void Usage_Simple() {
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << " ===== Welcome to FSB Extractor =====" << std::endl;
    std::cerr << " This program extracts sounds from *.fsb files and saves them as *.wav files." << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << " Usage: program <audio_file_path> [Options]" << std::endl;
    std::cerr << "        (* If you omit the option, the '-res' option is applied by default.)" << std::endl;
    std::cerr << "        (** For detailed usage instructions, please refer to `program -h` or `program -help`.)" << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << "   <audio_file_path> : Path to the FSB audio file" << std::endl;
    std::cerr << std::endl;
    std::cerr << "   [Options]         : -res                  : Save wav files in the same folder as fsb file (default)" << std::endl;
    std::cerr << "                       -exe                  : Save wav files in the same folder as exe file" << std::endl;
    std::cerr << "                       -o <output_directory> : Save wav files in the user-specified folder" << std::endl;
    std::cerr << "                       -v                    : Enable verbose logging for chunk processing verification" << std::endl; // Verbose log option 추가
}

void Usage_Detail() {
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << " ===== Welcome to FSB Extractor =====" << std::endl;
    std::cerr << " This program extracts sounds from *.fsb files and saves them as *.wav files." << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << " Usage: program <audio_file_path> [Options]" << std::endl;
    std::cerr << "        (* If you omit the option, the '-res' option is applied by default.)" << std::endl;
    std::cerr << std::endl;
    std::cerr << " <audio_file_path> : This is the required path to the *.fsb audio file." << std::endl;
    std::cerr << "                     (* Example: \"C:\\sounds\\music.fsb\" or \"audio.fsb\")" << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << " [Options] : These are optional settings. You can choose one of the following options to specify the output folder." << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << "   -res    : Save *.wav files in the same folder as the *.fsb file. (Default option)" << std::endl;
    std::cerr << std::endl;
    std::cerr << "             If the *.fsb file path is 'C:\\sounds\\music.fsb', output files will be saved in the 'C:\\sounds' folder." << std::endl;
    std::cerr << std::endl;
    std::cerr << "             This is generally useful when you want to manage output files together within the resource folder." << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << "   -exe    : Save *.wav files in the folder where the executable (*.exe) file is located." << std::endl;
    std::cerr << std::endl;
    std::cerr << "             If the program is 'D:\\tools\\audio_extractor.exe' and you use the '-exe' option," << std::endl;
    std::cerr << "               output files will be saved in the 'D:\\tools' folder." << std::endl;
    std::cerr << std::endl;
    std::cerr << "             This is useful when you want to manage output files in the same location as the executable." << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << "   -o <output_directory>" << std::endl;
    std::cerr << "           : Save *.wav files in the user-specified directory." << std::endl;
    std::cerr << std::endl;
    std::cerr << "             You need to enter the path of the folder where you want to save the *.wav files" << std::endl;
    std::cerr << "               in the <output_directory> place. (* Example: -o \"C:\\output\" or -o \"output_wav\")" << std::endl;
    std::cerr << std::endl;
    std::cerr << "             The path can be an absolute path or a relative path based on the current execution location." << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << "   -v      : Enable verbose logging to verify chunk processing." << std::endl; // Verbose log option 상세 설명 추가
    std::cerr << std::endl;
    std::cerr << "             When this option is enabled, detailed information about each audio chunk" << std::endl;
    std::cerr << "               read from the FSB file will be logged to a file (*.log)." << std::endl;
    std::cerr << std::endl;
    std::cerr << "             This is helpful for developers to verify if the audio data is being read and processed correctly." << std::endl;
    std::cerr << std::endl;
    std::cerr << std::endl;
    std::cerr << " Usage Examples:" << std::endl;
    std::cerr << "   program audio.fsb                           (Default option: same as -res)" << std::endl;
    std::cerr << "   program music.fsb -res                      (Save in the same folder as the *.fsb file)" << std::endl;
    std::cerr << "   program sounds.fsb -exe                     (Save in the same folder as the executable file)" << std::endl;
    std::cerr << "   program voices.fsb -o \"C:\\output\\audio\"     (Save in the absolute path folder)" << std::endl;
    std::cerr << "   program effects.fsb -o \"output_wav\"         (Save in the relative path folder)" << std::endl;
    std::cerr << "   program music.fsb -v                       (Enable verbose logging)" << std::endl; // Verbose log example 추가
}

void CheckFMODResult(FMOD_RESULT result, const std::string& message) {
    if (result != FMOD_OK) {
        std::cerr << message.c_str() << ": " << FMOD_ErrorString(result) << std::endl;
        throw std::runtime_error(message + ": " + FMOD_ErrorString(result));
    }
}

class FMODSystemWrapper {
public:
    FMODSystemWrapper() : system_(nullptr) {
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

    ~FMODSystemWrapper() {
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

    FMODSystemWrapper(const FMODSystemWrapper&) = delete;
    FMODSystemWrapper& operator=(const FMODSystemWrapper&) = delete;

private:
    FMOD::System* system_;
};


class FMODSoundWrapper {
public:
    FMODSoundWrapper(FMOD::System* system, const std::string& filePath) : sound_(nullptr) {
        FMOD_RESULT result = system->createSound(filePath.c_str(), FMOD_CREATESTREAM, nullptr, &sound_);
        CheckFMODResult(result, "FMOD::System::createSound failed for " + filePath);
    }

    ~FMODSoundWrapper() {
        if (sound_) {
            FMOD_RESULT result = sound_->release();
            if (result != FMOD_OK) {
                std::cerr << " FMOD::Sound::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    FMOD::Sound* get() const { return sound_; }

    FMODSoundWrapper(const FMODSoundWrapper&) = delete;
    FMODSoundWrapper& operator=(const FMODSoundWrapper&) = delete;

private:
    FMOD::Sound* sound_;
};

std::string SanitizeFileName(const std::string& fileName) {
    static const std::unordered_map<char, std::string> charMap = {
        {'<', "〈"},
        {'>', "〉"},
        {':', "："},
        {'\"', "＂"},
        {'/', "／"},
        {'\\', "￦"},
        {'|', "｜"},
        {'?', "？"},
        {'*', "＊"}
    };

    std::string sanitized = fileName;

    for (size_t i = 0; i < sanitized.length(); ++i) {
        auto it = charMap.find(sanitized[i]);
        if (it != charMap.end()) {
            sanitized.replace(i, 1, it->second);
            i += it->second.length() - 1;
        }
    }

    return sanitized;
}

bool WriteWAVHeader(std::ofstream& file, int sampleRate, int channels, size_t dataSize) {
    if (!file.is_open()) {
        std::cerr << " Error: Output file is not open." << std::endl;
        return false;
    }

    try {
        file.write(Constants::RIFF_HEADER, 4);
        uint32_t chunkSize = static_cast<uint32_t>(36 + dataSize);
        file.write(reinterpret_cast<const char*>(&chunkSize), 4);
        file.write(Constants::WAVE_FORMAT, 4);

        file.write(Constants::FMT_CHUNK, 4);
        uint32_t fmtChunkSize = 16;
        file.write(reinterpret_cast<const char*>(&fmtChunkSize), 4);
        uint16_t formatTag = Constants::FORMAT_PCM;
        file.write(reinterpret_cast<const char*>(&formatTag), 2);
        uint16_t numChannels = static_cast<uint16_t>(channels);
        file.write(reinterpret_cast<const char*>(&numChannels), 2);
        uint32_t sampleRate32 = static_cast<uint32_t>(sampleRate);
        file.write(reinterpret_cast<const char*>(&sampleRate32), 4);
        uint64_t byteRate = static_cast<uint64_t>(sampleRate) * static_cast<uint64_t>(channels) * 16 / Constants::BITS_IN_BYTE;
        file.write(reinterpret_cast<const char*>(&byteRate), 4);
        uint16_t blockAlign = static_cast<uint16_t>(channels * 16 / Constants::BITS_IN_BYTE);
        file.write(reinterpret_cast<const char*>(&blockAlign), 2);
        uint16_t bitsPerSample = 16;
        file.write(reinterpret_cast<const char*>(&bitsPerSample), 2);

        file.write(Constants::DATA_CHUNK, 4);
        uint32_t dataSize32 = static_cast<uint32_t>(dataSize);
        file.write(reinterpret_cast<const char*>(&dataSize32), 4);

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

std::vector<std::string> ConvertFloatToShort(const float* src, short* dst, int numSamples, bool verboseLogEnabled) {
    std::vector<std::string> logMessages;
    for (int i = 0; i < numSamples; ++i) {
        float sample = src[i];
        if (verboseLogEnabled && (sample < -1.0f || sample > 1.0f)) {
            logMessages.push_back("Warning: Sample value out of range before clamp: " + std::to_string(sample) + " at index " + std::to_string(i) + ".");
        }
        sample = std::clamp(sample, -1.0f, 1.0f);
        int scaledSample = static_cast<int>(std::round(sample * Constants::MAX_SAMPLE_VALUE)); // PCM16 MAX 값 그대로 사용 (short는 16bit)
        dst[i] = static_cast<short>(scaledSample);
    }
    return logMessages;
}

void WriteLogMessage(std::ofstream& logFile, const std::string& level, const std::string& functionName, const std::string& message, bool verboseLogEnabled) {
    if (logFile.is_open()) {
        if (verboseLogEnabled) {
            auto now = std::chrono::system_clock::now();
            auto now_c = std::chrono::system_clock::to_time_t(now);
            std::tm now_tm;
            localtime_s(&now_tm, &now_c);
            char timestamp[20];
            std::strftime(timestamp, sizeof(timestamp), "%Y-%m-%d %H:%M:%S", &now_tm);

            logFile << "[" << timestamp << "] [" << level << "] [" << functionName << "] " << message << std::endl;
        }
    }
}

void ProcessSubSound(FMOD::System* fmodSystem, FMOD::Sound* subSound, int subSoundIndex, int totalSubSounds, const std::string& baseFileName, const std::filesystem::path& outputDirectoryPath, bool verboseLogEnabled) {

    std::filesystem::path logFilePath = outputDirectoryPath / (baseFileName + "_" + std::to_string(subSoundIndex) + "_verbose.log");
    std::ofstream logFile(logFilePath, std::ios::trunc);

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Processing sub-sound " + std::to_string(subSoundIndex + 1) + "/" + std::to_string(totalSubSounds), verboseLogEnabled);
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Seeking data to start...", verboseLogEnabled);
    FMOD_RESULT fmodSystemResult = subSound->seekData(0);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::seekData failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::seekData failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::seekData successful", verboseLogEnabled);
    }

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting default sound parameters...", verboseLogEnabled);
    float defaultFrequency = 0.0f;
    int defaultPriority = 0;
    fmodSystemResult = subSound->getDefaults(&defaultFrequency, &defaultPriority);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getDefaults successful - Default Frequency: " + std::to_string(defaultFrequency) + ", Default Priority: " + std::to_string(defaultPriority), verboseLogEnabled);
    }

    FMOD_SOUND_FORMAT format;
    FMOD_SOUND_TYPE soundType;
    int sampleRate = 0;
    int bitsPerSample = 0;
    int channels = 0;

    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound format...", verboseLogEnabled);
    fmodSystemResult = subSound->getFormat(&soundType, &format, &channels, &bitsPerSample);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        std::string formatStr;
        switch (format) {
        case FMOD_SOUND_FORMAT_PCM8: formatStr = "PCM8"; break;
        case FMOD_SOUND_FORMAT_PCM16: formatStr = "PCM16"; break;
        case FMOD_SOUND_FORMAT_PCM24: formatStr = "PCM24"; break;
        case FMOD_SOUND_FORMAT_PCM32: formatStr = "PCM32"; break;
        case FMOD_SOUND_FORMAT_PCMFLOAT: formatStr = "PCMFLOAT"; break;
        case FMOD_SOUND_FORMAT_BITSTREAM: formatStr = "BITSTREAM"; break;
        case FMOD_SOUND_FORMAT_MAX: formatStr = "MAX"; break;
        default: formatStr = "Unknown"; break;
        }
        std::string soundTypeStr;
        switch (soundType) {
        case FMOD_SOUND_TYPE_UNKNOWN: soundTypeStr = "UNKNOWN"; break;
        case FMOD_SOUND_TYPE_AIFF: soundTypeStr = "AIFF"; break;
        case FMOD_SOUND_TYPE_ASF: soundTypeStr = "ASF"; break;
        // case FMOD_SOUND_TYPE_DPCM: soundTypeStr = "DPCM"; break;
        case FMOD_SOUND_TYPE_FLAC: soundTypeStr = "FLAC"; break;
        case FMOD_SOUND_TYPE_FSB: soundTypeStr = "FSB"; break;
        case FMOD_SOUND_TYPE_IT: soundTypeStr = "IT"; break;
        case FMOD_SOUND_TYPE_MIDI: soundTypeStr = "MIDI"; break;
        case FMOD_SOUND_TYPE_MOD: soundTypeStr = "MOD"; break;
        case FMOD_SOUND_TYPE_MPEG: soundTypeStr = "MPEG"; break;
        case FMOD_SOUND_TYPE_OGGVORBIS: soundTypeStr = "OGGVORBIS"; break;
        case FMOD_SOUND_TYPE_PLAYLIST: soundTypeStr = "PLAYLIST"; break;
        case FMOD_SOUND_TYPE_RAW: soundTypeStr = "RAW"; break;
        case FMOD_SOUND_TYPE_S3M: soundTypeStr = "S3M"; break;
        // case FMOD_SOUND_TYPE_STREAM: soundTypeStr = "STREAM"; break;
        case FMOD_SOUND_TYPE_USER: soundTypeStr = "USER"; break;
        case FMOD_SOUND_TYPE_WAV: soundTypeStr = "WAV"; break;
        case FMOD_SOUND_TYPE_XM: soundTypeStr = "XM"; break;
        case FMOD_SOUND_TYPE_XMA: soundTypeStr = "XMA"; break;
        case FMOD_SOUND_TYPE_AUDIOQUEUE: soundTypeStr = "AUDIOQUEUE"; break;
        case FMOD_SOUND_TYPE_MAX: soundTypeStr = "MAX"; break;
        default: soundTypeStr = "Unknown"; break;
        }
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getFormat successful - Sound Type: " + soundTypeStr + ", Format: " + formatStr + ", Channels: " + std::to_string(channels) + ", Bits Per Sample: " + std::to_string(bitsPerSample), verboseLogEnabled);
    }


    if (defaultFrequency > 0) {
        sampleRate = static_cast<int>(defaultFrequency);
    }

    unsigned int soundLengthBytes = 0;
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound length in bytes...", verboseLogEnabled);
    fmodSystemResult = subSound->getLength(&soundLengthBytes, FMOD_TIMEUNIT_PCMBYTES);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getLength (bytes) failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (bytes) failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getLength (bytes) successful - Length: " + std::to_string(soundLengthBytes) + " bytes", verboseLogEnabled);
    }

    unsigned int lengthMs;
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sound length in milliseconds...", verboseLogEnabled);
    fmodSystemResult = subSound->getLength(&lengthMs, FMOD_TIMEUNIT_MS);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getLength (ms) failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength (ms) failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getLength (ms) successful - Length: " + std::to_string(lengthMs) + " ms", verboseLogEnabled);
    }

    char subSoundName[256] = { 0 };
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting sub-sound name...", verboseLogEnabled);
    fmodSystemResult = subSound->getName(subSoundName, sizeof(subSoundName) - 1);
    if (fmodSystemResult != FMOD_OK && fmodSystemResult != FMOD_ERR_TAGNOTFOUND)
    {
        WriteLogMessage(logFile, "WARNING", __FUNCTION__, "FMOD::Sound::getName failed or tag not found for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
        // CheckFMODResult(fmodSystemResult, "FMOD::Sound::getName failed for sub-sound " + std::to_string(subSoundIndex)); // TAGNOTFOUND 는 오류가 아니므로 주석 처리
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getName successful - Name: " + std::string(subSoundName), verboseLogEnabled);
    }


    std::string outputFileName;
    if (std::strlen(subSoundName) > 0) {
        outputFileName = SanitizeFileName(subSoundName);
    }
    else {
        outputFileName = SanitizeFileName(baseFileName + "_" + std::to_string(subSoundIndex));
    }

    std::filesystem::path fullOutputPath = outputDirectoryPath / (outputFileName + ".wav");

    std::cout << " Processing sub-sound " << subSoundIndex + 1 << "/" << totalSubSounds << ":" << std::endl;
    std::cout << " Name: ";
    if (std::strlen(subSoundName) > 0) {
        std::cout << subSoundName << std::endl;
    }
    else {
        std::cout << std::endl;
    }
    std::cout << " Channels: " << channels << std::endl;
    std::cout << " Sample Rate: " << static_cast<int>(defaultFrequency) << " Hz" << std::endl;
    std::cout << " Length: " << lengthMs << " ms" << std::endl;

    std::wstring wOutputFileName = fullOutputPath.wstring();
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Opening output WAV file: " + std::filesystem::path(wOutputFileName).u8string(), verboseLogEnabled);
    std::ofstream wavFile(wOutputFileName, std::ios::binary | std::ios::trunc);

    if (!wavFile.is_open()) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error opening output WAV file: " + std::filesystem::path(wOutputFileName).u8string(), verboseLogEnabled);
        std::cerr << " Error opening output WAV file: " << std::filesystem::path(wOutputFileName).u8string() << std::endl;
        throw std::runtime_error("Failed to open output WAV file");
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Output WAV file opened successfully: " + std::filesystem::path(wOutputFileName).u8string(), verboseLogEnabled);
    }


    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Writing WAV header...", verboseLogEnabled);
    if (!WriteWAVHeader(wavFile, sampleRate, channels, soundLengthBytes)) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV header to file: " + std::filesystem::path(wOutputFileName).u8string(), verboseLogEnabled);
        std::cerr << " Error writing WAV header to file: " << std::filesystem::path(wOutputFileName).u8string() << std::endl;
        throw std::runtime_error("Failed to write WAV header");
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "WAV header written successfully", verboseLogEnabled);
    }


    if (format == FMOD_SOUND_FORMAT_PCM16) { // PCM16 포맷 처리 분기
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Detected PCM16 format. Processing as PCM16...", verboseLogEnabled);
        std::vector<short> shortBuffer(Constants::CHUNK_SIZE / sizeof(short));
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }

            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (PCM16) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(shortBuffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (PCM16): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }


            try {
                wavFile.write(reinterpret_cast<const char*>(shortBuffer.data()), bytesRead);
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(chunkCount + 1) + " (PCM16) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount + 1) + " (PCM16): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                throw;
            }

            totalBytesRead += bytesRead;
            chunkCount++;
        }
    }
    else { // PCM16 외 다른 포맷 (기존 float 처리 방식)
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Detected non-PCM16 format. Processing as float...", verboseLogEnabled);
        std::vector<float> floatBuffer(Constants::CHUNK_SIZE / sizeof(float));
        std::vector<short> shortBuffer(Constants::CHUNK_SIZE / sizeof(float));
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }

            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (Float) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(floatBuffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (Float): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }


            int numSamples = bytesRead / sizeof(float);
            std::vector<std::string> clampLogMessages = ConvertFloatToShort(floatBuffer.data(), shortBuffer.data(), numSamples, verboseLogEnabled);
            for (const auto& logMsg : clampLogMessages) {
                WriteLogMessage(logFile, "WARNING", "ConvertFloatToShort", logMsg, verboseLogEnabled);
            }

            try {
                wavFile.write(reinterpret_cast<const char*>(shortBuffer.data()), numSamples * sizeof(short));
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(chunkCount + 1) + " (Float) data written to WAV file - Samples: " + std::to_string(numSamples), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount + 1) + " (Float): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                throw;
            }

            totalBytesRead += bytesRead;
            chunkCount++;
        }
    }


    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Sub-sound processing finished successfully", verboseLogEnabled);
    std::cout << " Status: Successfully" << std::endl << std::endl;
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

    if (argc == 2) {
        std::string arg = argv[1];
        if (arg == "-h" || arg == "-help") {
            Usage_Detail();
            return 0;
        }
    }
    if (argc > 2) {
        for (int i = 1; i < argc; ++i) {
            std::string arg = argv[i];
            if (arg == "-h" || arg == "-help") {
                std::cerr << " Error: Help option (-h, -help) must be used alone, e.g., `program -h` or `program -help`." << std::endl;
                Usage_Simple();
                return 1;
            }
        }
    }


    std::filesystem::path inputFilePath;
    std::filesystem::path outputDirectoryPath;
    std::string filename_start;
    std::string filename_end;
    int option_count = 0;
    bool help_option_used = false;
    bool verboseLogEnabled = false;

    try {
        FMODSystemWrapper fmodSystemWrapper;
        FMOD::System* fmodSystem = fmodSystemWrapper.get();

        inputFilePath = std::filesystem::u8path(argv[1]);
        std::string narrowInputPath = inputFilePath.string();

        outputDirectoryPath = inputFilePath.parent_path();

        for (int i = 2; i < argc; ++i) {
            std::string arg = argv[i];
            if (arg == "-res") {
                outputDirectoryPath = inputFilePath.parent_path();
                option_count++;
            }
            else if (arg == "-exe") {
                outputDirectoryPath = std::filesystem::current_path();
                option_count++;
            }
            else if (arg == "-o") {
                if (i + 1 < argc) {
                    outputDirectoryPath = std::filesystem::u8path(argv[i + 1]);
                    option_count++;
                    i++;
                }
                else {
                    std::cerr << " Error: -o option requires an output directory path." << std::endl;
                    return 1;
                }
            }
            else if (arg == "-v") {
                verboseLogEnabled = true;
            }
            else if (arg == "-h" || arg == "-help") {
                help_option_used = true;
            }
            else {
                std::cerr << " Error: Only one output directory option (-res, -exe, -o <output_directory>) can be used." << std::endl;
                Usage_Simple();
                return 1;
            }
        }

        if (option_count > 1 && !help_option_used) {
            std::cerr << " Error: Only one output directory option (-res, -exe, -o <output_directory>) can be used." << std::endl;
            Usage_Simple();
            return 1;
        }

        if (help_option_used) {
            if (option_count > 0) {
                std::cerr << " Error: Cannot use help option (-h, -help) with output directory options (-res, -exe, -o)." << std::endl;
                Usage_Simple();
                return 1;
            }
            else {
                Usage_Detail();
                return 0;
            }
        }


        FMODSoundWrapper soundWrapper(fmodSystem, narrowInputPath);
        FMOD::Sound* sound = soundWrapper.get();

        int numSubSounds = 0;
        FMOD_RESULT result = sound->getNumSubSounds(&numSubSounds);
        CheckFMODResult(result, "FMOD::Sound::getNumSubSounds failed");

        if (numSubSounds > 0) {
            std::cout << std::endl;
            filename_start = inputFilePath.filename().u8string();
            std::cout << " ===== '" << filename_start << "' Processing Start =====" << std::endl << std::endl;
            std::string baseFileName = inputFilePath.stem().string();

            std::filesystem::path finalOutputDirectoryPath = outputDirectoryPath;

            std::filesystem::path folderName = inputFilePath.stem();
            finalOutputDirectoryPath = outputDirectoryPath / folderName;
            std::error_code ec;
            std::filesystem::create_directory(finalOutputDirectoryPath, ec);
            if (ec) {
                std::cerr << "Error creating directory: " << finalOutputDirectoryPath << " - " << ec.message() << std::endl;
                finalOutputDirectoryPath = outputDirectoryPath; // 폴더 생성 실패 시 기본 출력 경로로 폴백
            }
            else {
                std::cout << "Created directory: " << finalOutputDirectoryPath << std::endl;
            }


            for (int i = 0; i < numSubSounds; ++i) {
                FMOD::Sound* subSound = nullptr;
                result = sound->getSubSound(i, &subSound);
                if (result != FMOD_OK) {
                    std::cerr << " FMOD::Sound::getSubSound failed for sub-sound " << i << ": " << FMOD_ErrorString(result) << std::endl;
                    continue;
                }
                ProcessSubSound(fmodSystem, subSound, i, numSubSounds, baseFileName, finalOutputDirectoryPath, verboseLogEnabled);
                subSound->release();
            }
        }
        else {
            std::cout << " No sub-sounds found in the audio file." << std::endl;
        }

    }
    catch (const std::exception& e) {
        std::cerr << " Exception caught: " << e.what() << std::endl;
        return 1;
    }

    filename_end = inputFilePath.filename().u8string();
    std::cout << " ===== '" << filename_end << "' Processing End =====" << std::endl << std::endl;
    return 0;
}