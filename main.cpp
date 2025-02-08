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
    constexpr uint16_t FORMAT_PCM_FLOAT = 3; // PCMFLOAT Format Tag 추가 (32-bit float)
    constexpr int BITS_IN_BYTE = 8;
    constexpr unsigned int CHUNK_SIZE = 4096;
    constexpr float MAX_SAMPLE_VALUE = 32767.0f; // PCM16 MAX 값 (더 이상 PCMFLOAT에 직접 사용되지 않음)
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

bool WriteWAVHeader(std::ofstream& file, int sampleRate, int channels, size_t dataSize, int bitsPerSample, FMOD_SOUND_FORMAT format) { // format 매개변수 추가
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
        uint16_t formatTag;
        if (format == FMOD_SOUND_FORMAT_PCMFLOAT) { // PCMFLOAT 포맷 태그 사용
            formatTag = Constants::FORMAT_PCM_FLOAT;
        }
        else { // 다른 포맷은 PCM 사용 (PCM8, PCM16, PCM24, PCM32)
            formatTag = Constants::FORMAT_PCM;
        }
        file.write(reinterpret_cast<const char*>(&formatTag), 2);
        uint16_t numChannels = static_cast<uint16_t>(channels);
        file.write(reinterpret_cast<const char*>(&numChannels), 2);
        uint32_t sampleRate32 = static_cast<uint32_t>(sampleRate);
        file.write(reinterpret_cast<const char*>(&sampleRate32), 4);

        uint32_t byteRate = static_cast<uint32_t>(static_cast<uint64_t>(sampleRate) * static_cast<uint64_t>(channels) * bitsPerSample / Constants::BITS_IN_BYTE);
        file.write(reinterpret_cast<const char*>(&byteRate), 4);
        uint16_t blockAlign = static_cast<uint16_t>(channels * bitsPerSample / Constants::BITS_IN_BYTE);
        file.write(reinterpret_cast<const char*>(&blockAlign), 2);
        uint16_t bps = static_cast<uint16_t>(bitsPerSample);
        file.write(reinterpret_cast<const char*>(&bps), 2);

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
    float defaultFrequency;
    int defaultPriority;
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


    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Getting default sound parameters...", verboseLogEnabled);
    fmodSystemResult = subSound->getDefaults(&defaultFrequency, &defaultPriority);
    if (fmodSystemResult != FMOD_OK) {
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex) + ": " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex));
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::getDefaults successful - Default Frequency: " + std::to_string(defaultFrequency) + ", Default Priority: " + std::to_string(defaultPriority), verboseLogEnabled);
    }

    // getDefaults 로 샘플레이트 설정 (우선 순위 낮춤)
    if (defaultFrequency > 0) {
        sampleRate = static_cast<int>(defaultFrequency);
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Using sample rate from FMOD::Sound::getDefaults: " + std::to_string(sampleRate), verboseLogEnabled); // 로그 추가
    }
    else {
        sampleRate = 44100; // 여전히 샘플레이트를 얻어오지 못했다면 44100Hz 폴백 (최후의 수단)
        WriteLogMessage(logFile, "WARNING", __FUNCTION__, "FMOD::Sound::getDefaults returned 0 frequency, using fallback sample rate: " + std::to_string(sampleRate), verboseLogEnabled);
    }

    // 로그 추가: 최종 샘플레이트 값
    WriteLogMessage(logFile, "INFO", __FUNCTION__, "Final Sample Rate for WAV header: " + std::to_string(sampleRate), verboseLogEnabled);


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
    std::cout << " Sample Rate: " << sampleRate << " Hz" << std::endl; // sampleRate 변수 값으로 출력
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


    if (!WriteWAVHeader(wavFile, sampleRate, channels, soundLengthBytes, bitsPerSample, format)) { // bitsPerSample 추가
        WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV header to file: " + std::filesystem::path(wOutputFileName).u8string(), verboseLogEnabled);
        std::cerr << " Error writing WAV header to file: " << std::filesystem::path(wOutputFileName).u8string() << std::endl;
        throw std::runtime_error("Failed to write WAV header");
    }
    else {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "WAV header written successfully", verboseLogEnabled);
    }


    switch (format) {
    case FMOD_SOUND_FORMAT_PCM8: {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Detected PCM8 format. Processing as PCM8...", verboseLogEnabled);
        std::vector<unsigned char> buffer(Constants::CHUNK_SIZE); // unsigned char 버퍼 사용
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;
        bitsPerSample = 8; // bitsPerSample 설정 (WAV 헤더에 사용)

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }
            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (PCM8) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (PCM8): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }


            try {
                wavFile.write(reinterpret_cast<const char*>(buffer.data()), bytesRead); // unsigned char 버퍼 데이터 쓰기
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(chunkCount + 1) + " (PCM8) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount + 1) + " (PCM8): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                throw;
            }
            totalBytesRead += bytesRead;
            chunkCount++;
        }
        break;
    }
    case FMOD_SOUND_FORMAT_PCM16: {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Detected PCM16 format. Processing as PCM16...", verboseLogEnabled);
        std::vector<short> buffer(Constants::CHUNK_SIZE / sizeof(short)); // short 버퍼 사용
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;
        bitsPerSample = 16; // bitsPerSample 설정 (WAV 헤더에 사용)

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }
            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (PCM16) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (PCM16): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }


            try {
                wavFile.write(reinterpret_cast<const char*>(buffer.data()), bytesRead); // short 버퍼 데이터 쓰기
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
        break;
    }
    case FMOD_SOUND_FORMAT_PCM24: {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Detected PCM24 format. Processing as PCM24...", verboseLogEnabled);
        std::vector<unsigned char> buffer(Constants::CHUNK_SIZE); // unsigned char 버퍼 사용
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;
        bitsPerSample = 24; // bitsPerSample 설정 (WAV 헤더에 사용)

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }
            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (PCM24) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (PCM24): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }


            try {
                // PCM24 데이터를 24비트 little-endian으로 WAV 파일에 직접 쓰기
                for (unsigned int i = 0; i < bytesRead; i += 3) {
                    if (i + 2 < bytesRead) { // bytesRead가 3의 배수가 아닐 경우 처리 필요 (마지막 chunk)
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i]), 1);       // LSB
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i + 1]), 1);   // MSB 중간 바이트
                        wavFile.write(reinterpret_cast<const char*>(&buffer[i + 2]), 1);   // MSB
                    }
                }
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(chunkCount + 1) + " (PCM24) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount + 1) + " (PCM24): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                throw;
            }
            totalBytesRead += bytesRead;
            chunkCount++;
        }
        break;
    }
    case FMOD_SOUND_FORMAT_PCM32: {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Detected PCM32 format. Processing as PCM32...", verboseLogEnabled);
        std::vector<int> buffer(Constants::CHUNK_SIZE / sizeof(int)); // int 버퍼 사용
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;
        bitsPerSample = 32; // bitsPerSample 설정 (WAV 헤더에 사용)

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }
            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (PCM32) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (PCM32): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }


            try {
                wavFile.write(reinterpret_cast<const char*>(buffer.data()), bytesRead); // int 버퍼 데이터 쓰기
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(chunkCount + 1) + " (PCM32) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount + 1) + " (PCM32): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                throw;
            }
            totalBytesRead += bytesRead;
            chunkCount++;
        }
        break;
    }
    case FMOD_SOUND_FORMAT_PCMFLOAT: {
        WriteLogMessage(logFile, "INFO", __FUNCTION__, "Detected PCMFLOAT format. Processing as PCMFLOAT (32-bit float WAV)...", verboseLogEnabled); // 로그 메시지 변경
        std::vector<float> floatBuffer(Constants::CHUNK_SIZE / sizeof(float)); // float 버퍼 그대로 사용
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;
        bitsPerSample = 32; // bitsPerSample 을 32로 설정 (32-bit float)

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }
            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (PCMFLOAT) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(floatBuffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (PCMFLOAT): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }

            try {
                wavFile.write(reinterpret_cast<const char*>(floatBuffer.data()), bytesRead); // floatBuffer 데이터를 그대로 WAV 파일에 쓰기
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(chunkCount + 1) + " (PCMFLOAT) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount + 1) + " (PCMFLOAT): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                throw;
            }

            totalBytesRead += bytesRead;
            chunkCount++;
        }
        break;
    }
    default: {
        WriteLogMessage(logFile, "WARNING", __FUNCTION__, "Unsupported format detected: " + std::to_string(format) + ". Processing as PCM16 (potentially incorrect).", verboseLogEnabled);
        // 지원하지 않는 포맷의 경우 PCM16으로 처리 (최악의 경우를 대비, 하지만 정확하지 않을 수 있음)
        std::vector<short> buffer(Constants::CHUNK_SIZE / sizeof(short));
        unsigned int totalBytesRead = 0;
        unsigned int chunkCount = 0;
        bitsPerSample = 16; // bitsPerSample 설정 (WAV 헤더에 사용)

        while (totalBytesRead < soundLengthBytes) {
            unsigned int bytesToRead = Constants::CHUNK_SIZE;
            if (totalBytesRead + bytesToRead > soundLengthBytes) {
                bytesToRead = soundLengthBytes - totalBytesRead;
            }
            WriteLogMessage(logFile, "INFO", __FUNCTION__, "Reading chunk " + std::to_string(chunkCount + 1) + " (Fallback PCM16) - Bytes to read: " + std::to_string(bytesToRead), verboseLogEnabled);

            unsigned int bytesRead = 0;
            fmodSystemResult = subSound->readData(buffer.data(), bytesToRead, &bytesRead);
            if (fmodSystemResult != FMOD_OK) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "FMOD::Sound::readData failed for sub-sound " + std::to_string(subSoundIndex) + ", chunk " + std::to_string(chunkCount + 1) + " (Fallback PCM16): " + FMOD_ErrorString(fmodSystemResult) + " (Result code: " + std::to_string(fmodSystemResult) + ")", verboseLogEnabled);
                std::cerr << " FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                throw std::runtime_error("Failed to read sub-sound data");
            }
            else {
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "FMOD::Sound::readData successful - Bytes read: " + std::to_string(bytesRead), verboseLogEnabled);
            }


            try {
                wavFile.write(reinterpret_cast<const char*>(buffer.data()), bytesRead);
                WriteLogMessage(logFile, "INFO", __FUNCTION__, "Chunk " + std::to_string(chunkCount + 1) + " (Fallback PCM16) data written to WAV file - Bytes: " + std::to_string(bytesRead), verboseLogEnabled);
            }
            catch (const std::ios_base::failure& e) {
                WriteLogMessage(logFile, "ERROR", __FUNCTION__, "Error writing WAV data for chunk " + std::to_string(chunkCount + 1) + " (Fallback PCM16): " + e.what(), verboseLogEnabled);
                std::cerr << " Error writing WAV data: " << e.what() << std::endl;
                throw;
            }
            totalBytesRead += bytesRead;
            chunkCount++;
        }
        break;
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
                // 로그 추가: 서브 사운드 처리 시작 로그 (인덱스 포함)
                std::cout << "Processing sub-sound " << i + 1 << "/" << numSubSounds << ":" << std::endl; // ProcessSubSound 내부에서도 출력하지만 main 에서도 시작 로그 추가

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