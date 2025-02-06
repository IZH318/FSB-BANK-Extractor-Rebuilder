#include <iostream>
#include <fstream>
#include <string>
#include <vector>
#include <cstring>
#include <cstdlib>
#include <filesystem>
#include <algorithm> // for std::clamp
#include <cmath>     // for std::round>
#include <memory>    // for std::unique_ptr

// Windows.h는 필요한 경우에만 포함 (플랫폼 독립성을 위해)
#ifdef _WIN32
#include <windows.h>
#endif

#include <fmod.hpp>
#include <fmod_errors.h> // fmod_errors.hpp 대신 fmod_errors.h 사용


// 상수 정의 (매직 넘버 대신)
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

// FMOD 오류 처리를 위한 헬퍼 함수 (enum class 사용)
void CheckFMODResult(FMOD_RESULT result, const std::string& message) {
    if (result != FMOD_OK) {
        std::cerr << message << ": " << FMOD_ErrorString(result) << std::endl;
        throw std::runtime_error(message + ": " + FMOD_ErrorString(result)); // 더 구체적인 예외 사용
    }
}

// RAII를 위한 FMOD System Wrapper
class FMODSystemWrapper {
public:
    FMODSystemWrapper() : system(nullptr) {
        FMOD_RESULT result = FMOD::System_Create(&system);
        CheckFMODResult(result, "FMOD::System_Create failed");

        unsigned int version;
        result = system->getVersion(&version);
        CheckFMODResult(result, "FMOD::System::getVersion failed");

        if (version < FMOD_VERSION) {
            std::cerr << "FMOD lib version " << std::hex << version << std::dec
                << " is less than header version " << FMOD_VERSION << std::endl;
            throw std::runtime_error("FMOD version mismatch");
        }

        result = system->init(32, FMOD_INIT_NORMAL, nullptr);
        CheckFMODResult(result, "FMOD::System::init failed");
    }

    ~FMODSystemWrapper() {
        if (system) {
            FMOD_RESULT result = system->close();
            if (result != FMOD_OK) { // 에러 로깅, 해제는 계속 진행
                std::cerr << "FMOD::System::close failed: " << FMOD_ErrorString(result) << std::endl;
            }
            result = system->release();
            if (result != FMOD_OK) {
                std::cerr << "FMOD::System::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    FMOD::System* get() const { return system; }

private:
    FMOD::System* system;
};


// RAII를 위한 FMOD Sound Wrapper
class FMODSoundWrapper {
public:
    FMODSoundWrapper(FMOD::System* system, const std::string& filePath) : sound_(nullptr) {
        FMOD_RESULT result = system->createSound(filePath.c_str(), FMOD_CREATESTREAM, nullptr, &sound_);
        CheckFMODResult(result, "FMOD::System::createSound failed for " + filePath);
    }

    ~FMODSoundWrapper() {
        if (sound_) {
            FMOD_RESULT result = sound_->release();
            if (result != FMOD_OK) { // 에러 로깅, 해제는 계속 진행
                std::cerr << "FMOD::Sound::release failed: " << FMOD_ErrorString(result) << std::endl;
            }
        }
    }

    FMOD::Sound* get() const { return sound_; }

private:
    FMOD::Sound* sound_; // 멤버 변수 이름 변경
};


// WAV 헤더 작성 함수 (개선된 버전)
bool WriteWAVHeader(std::ofstream& file, int sampleRate, int channels, size_t dataSize) {
    if (!file.is_open()) {
        std::cerr << "Error: Output file is not open." << std::endl;
        return false;
    }

    try {
        // RIFF chunk descriptor
        file.write(Constants::RIFF_HEADER, 4);
        uint32_t chunkSize = static_cast<uint32_t>(36 + dataSize);
        file.write(reinterpret_cast<const char*>(&chunkSize), 4);
        file.write(Constants::WAVE_FORMAT, 4);

        // fmt chunk
        file.write(Constants::FMT_CHUNK, 4);
        uint32_t fmtChunkSize = 16; // PCM
        file.write(reinterpret_cast<const char*>(&fmtChunkSize), 4);
        uint16_t formatTag = Constants::FORMAT_PCM; // PCM
        file.write(reinterpret_cast<const char*>(&formatTag), 2);
        uint16_t numChannels = static_cast<uint16_t>(channels);
        file.write(reinterpret_cast<const char*>(&numChannels), 2);
        uint32_t sampleRate32 = static_cast<uint32_t>(sampleRate);
        file.write(reinterpret_cast<const char*>(&sampleRate32), 4);
        // 산술 오버플로 방지
        uint64_t byteRate = static_cast<uint64_t>(sampleRate) * static_cast<uint64_t>(channels) * 16 / Constants::BITS_IN_BYTE;
        file.write(reinterpret_cast<const char*>(&byteRate), 4);
        uint16_t blockAlign = static_cast<uint16_t>(channels * 16 / Constants::BITS_IN_BYTE);
        file.write(reinterpret_cast<const char*>(&blockAlign), 2);
        uint16_t bitsPerSample = 16;
        file.write(reinterpret_cast<const char*>(&bitsPerSample), 2);

        // data chunk
        file.write(Constants::DATA_CHUNK, 4);
        uint32_t dataSize32 = static_cast<uint32_t>(dataSize);
        file.write(reinterpret_cast<const char*>(&dataSize32), 4);

    }
    catch (const std::ios_base::failure& e) { // 더 구체적인 예외 타입
        std::cerr << "Error writing WAV header: " << e.what() << std::endl;
        return false;
    }
    catch (const std::exception& e) {
        std::cerr << "Error writing WAV header: " << e.what() << std::endl;
        return false;
    }
    return true;
}

// 부동 소수점 데이터를 16비트 PCM으로 변환하는 함수
void ConvertFloatToShort(const float* src, short* dst, int numSamples) {
    for (int i = 0; i < numSamples; ++i) {
        float sample = src[i];
        sample = std::clamp(sample, -1.0f, 1.0f);
        int scaledSample = static_cast<int>(std::round(sample * Constants::MAX_SAMPLE_VALUE));
        dst[i] = static_cast<short>(scaledSample);
    }
}

// 서브 사운드 처리 및 WAV 파일 생성 함수
void ProcessSubSound(FMOD::System* fmodSystem, FMOD::Sound* subSound, int subSoundIndex, int totalSubSounds, const std::string& baseFileName) {

    FMOD_RESULT fmodSystemResult;

    fmodSystemResult = subSound->seekData(0);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::seekData failed for sub-sound " + std::to_string(subSoundIndex));

    float defaultFrequency = 0.0f;
    int defaultPriority = 0;
    fmodSystemResult = subSound->getDefaults(&defaultFrequency, &defaultPriority);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getDefaults failed for sub-sound " + std::to_string(subSoundIndex));


    FMOD_SOUND_FORMAT format;
    FMOD_SOUND_TYPE soundType;
    int sampleRate = 0;
    int bitsPerSample = 0;
    int channels = 0;

    fmodSystemResult = subSound->getFormat(&soundType, &format, &channels, &bitsPerSample);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getFormat failed for sub-sound " + std::to_string(subSoundIndex));


    if (defaultFrequency > 0) {
        sampleRate = static_cast<int>(defaultFrequency);
    }

    unsigned int soundLengthBytes = 0;
    fmodSystemResult = subSound->getLength(&soundLengthBytes, FMOD_TIMEUNIT_PCMBYTES);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength failed for sub-sound " + std::to_string(subSoundIndex));


    unsigned int lengthMs;
    fmodSystemResult = subSound->getLength(&lengthMs, FMOD_TIMEUNIT_MS);
    CheckFMODResult(fmodSystemResult, "FMOD::Sound::getLength failed for sub-sound " + std::to_string(subSoundIndex));


    char subSoundName[256] = { 0 };
    fmodSystemResult = subSound->getName(subSoundName, sizeof(subSoundName) - 1);
    if (fmodSystemResult != FMOD_OK && fmodSystemResult != FMOD_ERR_TAGNOTFOUND)
    {
        CheckFMODResult(fmodSystemResult, "FMOD::Sound::getName failed for sub-sound " + std::to_string(subSoundIndex));
    }


    std::string outputFileName;
    if (std::strlen(subSoundName) > 0) {
        outputFileName = subSoundName;
    }
    else {
        outputFileName = baseFileName + "_" + std::to_string(subSoundIndex);
    }

    std::wcout << L"Processing sub-sound " << subSoundIndex + 1 << "/" << totalSubSounds << L":" << std::endl;

    std::wcout << L"Name: ";
    if (std::strlen(subSoundName) > 0) {
        std::wcout << subSoundName << std::endl;
    }
    else {
        std::wcout << std::endl;
    }

    std::wcout << L"Format: " << format << std::endl;
    std::wcout << L"Channels: " << channels << std::endl;
    std::wcout << L"Sample Rate: " << static_cast<int>(defaultFrequency) << L" Hz" << std::endl;
    std::wcout << L"Length: " << lengthMs << L" ms" << std::endl;

    std::vector<float> floatBuffer(Constants::CHUNK_SIZE / sizeof(float));
    std::vector<short> shortBuffer(Constants::CHUNK_SIZE / sizeof(float));
    unsigned int totalBytesRead = 0;

    std::wstring wOutputFileName = std::filesystem::u8path(outputFileName + ".wav");
    std::ofstream wavFile(wOutputFileName, std::ios::binary | std::ios::trunc);

    if (!wavFile.is_open()) {
        std::wcerr << L"Error opening output WAV file: " << wOutputFileName << std::endl;
        throw std::runtime_error("Failed to open output WAV file"); // 예외 처리
    }


    if (!WriteWAVHeader(wavFile, sampleRate, channels, soundLengthBytes)) {
        std::wcerr << L"Error writing WAV header to file: " << wOutputFileName << std::endl;
        // wavFile은 RAII에 의해 자동으로 닫힘.
        throw std::runtime_error("Failed to write WAV header");
    }

    while (totalBytesRead < soundLengthBytes)
    {
        unsigned int bytesToRead = Constants::CHUNK_SIZE;
        if (totalBytesRead + bytesToRead > soundLengthBytes) {
            bytesToRead = soundLengthBytes - totalBytesRead;
        }

        unsigned int bytesRead = 0;
        fmodSystemResult = subSound->readData(floatBuffer.data(), bytesToRead, &bytesRead);
        if (fmodSystemResult != FMOD_OK) {
            std::cerr << "FMOD::Sound::readData failed for sub-sound " << subSoundIndex << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
            // wavFile은 RAII에 의해 자동으로 닫힘.
            throw std::runtime_error("Failed to write WAV header");
        }

        int numSamples = bytesRead / sizeof(float);
        ConvertFloatToShort(floatBuffer.data(), shortBuffer.data(), numSamples);

        // 오류 발생 시, wavFile은 RAII에 의해 자동으로 닫힘
        try {
            wavFile.write(reinterpret_cast<const char*>(shortBuffer.data()), numSamples * sizeof(short));
        }
        catch (const std::ios_base::failure& e) {
            std::cerr << "Error writing WAV data: " << e.what() << std::endl;
            throw; // 예외 다시 던지기
        }


        totalBytesRead += bytesRead;
    }

    // wavFile은 RAII에 의해 자동으로 닫힘.
    std::wcout << L"Status: Successfully" << std::endl << std::endl;
}


int main(int argc, const char** argv) {
    if (argc < 2) {
        std::cerr << "Usage: program <audio_file_path>" << std::endl;
        return 1;
    }

    // 콘솔 UTF-8 설정 (플랫폼 독립적인 방법으로 변경)
#ifdef _WIN32
    SetConsoleOutputCP(CP_UTF8);
#endif

    try {
        FMODSystemWrapper fmodSystemWrapper; // RAII로 FMOD 시스템 관리
        FMOD::System* fmodSystem = fmodSystemWrapper.get();

        std::filesystem::path inputFilePath = std::filesystem::u8path(argv[1]);
        std::string narrowInputPath = inputFilePath.string();

        FMODSoundWrapper soundWrapper(fmodSystem, narrowInputPath);  // RAII로 FMOD 사운드 관리
        FMOD::Sound* sound = soundWrapper.get();

        int numSubSounds = 0;
        FMOD_RESULT result = sound->getNumSubSounds(&numSubSounds);
        CheckFMODResult(result, "FMOD::Sound::getNumSubSounds failed");


        if (numSubSounds > 0) {
            std::wcout << L"Processing FSB file: " << inputFilePath.filename().wstring() << std::endl << std::endl;
            std::string baseFileName = inputFilePath.stem().string(); // 확장자 제외한 파일 이름

            for (int i = 0; i < numSubSounds; ++i) {
                FMOD::Sound* subSound = nullptr;
                result = sound->getSubSound(i, &subSound);
                if (result != FMOD_OK) {
                    std::cerr << "FMOD::Sound::getSubSound failed for sub-sound " << i << ": " << FMOD_ErrorString(result) << std::endl;
                    continue; // 다음 서브 사운드 처리
                }
                ProcessSubSound(fmodSystem, subSound, i, numSubSounds, baseFileName);
                subSound->release(); // ProcessSubSound 내에서 해제하지 않고, 루프 끝에서 해제.
            }
        }
        else {
            std::cout << "No sub-sounds found in the audio file." << std::endl;
        }

    }
    catch (const std::exception& e) {
        std::cerr << "Exception caught: " << e.what() << std::endl;
        return 1;
    }

    std::cout << "Audio processing complete." << std::endl;
    std::cout << std::endl;
    std::cout << "Press Enter to exit..." << std::endl;
    std::cin.get();
    return 0;
}