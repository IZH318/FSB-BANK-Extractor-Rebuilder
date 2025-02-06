#include <iostream>
#include <fstream>
#include <string>
#include <vector>
#include <cstring>
#include <cstdlib>
#include <filesystem>
#include <algorithm> // for std::clamp
#include <cmath>     // for std::round>

#include <windows.h>
#include <fmod.hpp>
#include <fmod_errors.h>


// Define constants
#define RIFF_HEADER "RIFF"
#define WAVE_FORMAT "WAVE"
#define FMT_CHUNK "fmt "
#define DATA_CHUNK "data"
#define FORMAT_PCM 1
#define BITS_IN_BYTE 8


// Function to write WAV file header (16-bit PCM)
bool WriteWAVHeader(std::ofstream& file, int sampleRate, int channels, size_t dataSize) {
    if (!file.is_open()) {
        std::cerr << "Error: Output file is not open." << std::endl;
        return false;
    }

    try {
        // RIFF chunk descriptor
        file.write(RIFF_HEADER, 4);
        uint32_t chunkSize = static_cast<uint32_t>(36 + dataSize);
        file.write(reinterpret_cast<const char*>(&chunkSize), 4);
        file.write(WAVE_FORMAT, 4);

        // fmt chunk
        file.write(FMT_CHUNK, 4);
        uint32_t fmtChunkSize = 16; // PCM
        file.write(reinterpret_cast<const char*>(&fmtChunkSize), 4);
        uint16_t formatTag = FORMAT_PCM; // PCM
        file.write(reinterpret_cast<const char*>(&formatTag), 2);
        uint16_t numChannels = static_cast<uint16_t>(channels);
        file.write(reinterpret_cast<const char*>(&numChannels), 2);
        uint32_t sampleRate32 = static_cast<uint32_t>(sampleRate);
        file.write(reinterpret_cast<const char*>(&sampleRate32), 4);
        uint32_t byteRate = static_cast<uint32_t>(sampleRate * channels * 16 / BITS_IN_BYTE); // 16 bits per sample
        file.write(reinterpret_cast<const char*>(&byteRate), 4);
        uint16_t blockAlign = static_cast<uint16_t>(channels * 16 / BITS_IN_BYTE); // 16 bits per sample
        file.write(reinterpret_cast<const char*>(&blockAlign), 2);
        uint16_t bitsPerSample16 = 16; // 16 bits per sample
        file.write(reinterpret_cast<const char*>(&bitsPerSample16), 2);


        // data chunk
        file.write(DATA_CHUNK, 4);
        uint32_t dataSize32 = static_cast<uint32_t>(dataSize);
        file.write(reinterpret_cast<const char*>(&dataSize32), 4);

        return true;

    }
    catch (const std::exception& e) {
        std::cerr << "Error writing WAV header: " << e.what() << std::endl;
        return false;
    }
}

// Converts float data to 16-bit PCM
void convertFloatToShort(const float* src, short* dst, int numSamples) {
    for (int i = 0; i < numSamples; ++i) {
        float sample = src[i];
        sample = std::clamp(sample, -1.0f, 1.0f);
        int scaledSample = static_cast<int>(std::round(sample * 32767.0f));
        dst[i] = static_cast<short>(scaledSample);
    }
}

int main(int argc, const char** argv, const char** envp) {
    if (argc < 2) {
        std::cerr << "Usage: program <audio_file_path>" << std::endl;
        return 1;
    }

    // Set console to UTF-8
    SetConsoleOutputCP(CP_UTF8);

    FMOD_RESULT fmodSystemResult;
    FMOD::System* fmodSystem = nullptr;
    FMOD::Sound* sound = nullptr;

    fmodSystemResult = FMOD::System_Create(&fmodSystem);
    if (fmodSystemResult != FMOD_OK) {
        std::cerr << "FMOD::System_Create failed: " << FMOD_ErrorString(fmodSystemResult) << std::endl;
        return 1;
    }

    unsigned int fmodVersion;
    fmodSystemResult = fmodSystem->getVersion(&fmodVersion);
    if (fmodSystemResult != FMOD_OK) {
        std::cerr << "FMOD::System::getVersion failed: " << FMOD_ErrorString(fmodSystemResult) << std::endl;
        fmodSystem->release();
        return 1;
    }
    if (fmodVersion < 0x00010600) {
        std::cerr << "FMOD lib version " << std::hex << fmodVersion << std::dec << " is less than header version 0x00010600" << std::endl;
        fmodSystem->release();
        return 1;
    }

    fmodSystemResult = fmodSystem->init(32, FMOD_INIT_NORMAL, nullptr);
    if (fmodSystemResult != FMOD_OK) {
        std::cerr << "FMOD::System::init failed: " << FMOD_ErrorString(fmodSystemResult) << std::endl;
        fmodSystem->release();
        return 1;
    }


    std::filesystem::path inputFilePath = std::filesystem::u8path(argv[1]);
    std::string narrowInputPath = inputFilePath.string();

    fmodSystemResult = fmodSystem->createSound(narrowInputPath.c_str(), FMOD_CREATESTREAM, nullptr, &sound);
    if (fmodSystemResult != FMOD_OK) {
        std::cerr << "FMOD::System::createSound failed for " << narrowInputPath << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
        fmodSystem->close();
        fmodSystem->release();
        return 1;
    }

    int numSubSounds = 0;
    fmodSystemResult = sound->getNumSubSounds(&numSubSounds);
    if (fmodSystemResult != FMOD_OK) {
        std::cerr << "FMOD::Sound::getNumSubSounds failed: " << FMOD_ErrorString(fmodSystemResult) << std::endl;
        sound->release();
        fmodSystem->close();
        fmodSystem->release();
        return 1;
    }


    if (numSubSounds > 0) {
        std::wcout << L"Processing FSB file: " << inputFilePath.filename().wstring() << std::endl << std::endl;
        for (int i = 0; i < numSubSounds; ++i)
        {
            FMOD::Sound* subSound = nullptr;
            fmodSystemResult = sound->getSubSound(i, &subSound);
            if (fmodSystemResult != FMOD_OK) {
                std::cerr << "FMOD::Sound::getSubSound failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                continue;
            }


            fmodSystemResult = subSound->seekData(0);
            if (fmodSystemResult != FMOD_OK) {
                std::cerr << "FMOD::Sound::seekData failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                subSound->release();
                continue;
            }

            float defaultFrequency = 0.0f;
            int defaultPriority = 0;
            fmodSystemResult = subSound->getDefaults(&defaultFrequency, &defaultPriority);
            if (fmodSystemResult != FMOD_OK)
            {
                std::cerr << "FMOD::Sound::getDefaults failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                subSound->release();
                continue;
            }

            FMOD_SOUND_FORMAT format;
            FMOD_SOUND_TYPE soundType;
            int sampleRate = 0;
            int bitsPerSample = 0;
            int channels = 0;

            fmodSystemResult = subSound->getFormat(&soundType, &format, &channels, &bitsPerSample);
            if (fmodSystemResult != FMOD_OK)
            {
                std::cerr << "FMOD::Sound::getFormat failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                subSound->release();
                continue;
            }


            if (defaultFrequency > 0) {
                sampleRate = static_cast<int>(defaultFrequency);
            }

            unsigned int soundLengthBytes = 0;
            fmodSystemResult = subSound->getLength(&soundLengthBytes, FMOD_TIMEUNIT_PCMBYTES);
            if (fmodSystemResult != FMOD_OK)
            {
                std::cerr << "FMOD::Sound::getLength failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                subSound->release();
                continue;
            }

            unsigned int lengthMs;
            fmodSystemResult = subSound->getLength(&lengthMs, FMOD_TIMEUNIT_MS);

            if (fmodSystemResult != FMOD_OK) {
                std::cerr << "FMOD::Sound::getLength failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                subSound->release();
                continue;
            }

            char subSoundName[256] = { 0 };
            fmodSystemResult = subSound->getName(subSoundName, sizeof(subSoundName) - 1);
            if (fmodSystemResult != FMOD_OK && fmodSystemResult != FMOD_ERR_TAGNOTFOUND)
            {
                std::cerr << "FMOD::Sound::getName failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                subSound->release();
                continue;
            }

            std::string outputFileName;
            if (std::strlen(subSoundName) > 0) {
                outputFileName = subSoundName;
            }
            else {
                std::string inputFile(argv[1]);
                size_t lastDot = inputFile.find_last_of(".");
                std::string baseName = (lastDot != std::string::npos) ? inputFile.substr(0, lastDot) : inputFile;
                outputFileName = baseName + "_" + std::to_string(i);
            }

            std::wcout << L"Processing sub-sound " << i << L"/" << numSubSounds << L":" << std::endl;

            std::wcout << L"Name: ";
            if (std::strlen(subSoundName) > 0) {
                std::wcout << subSoundName;
            }
            std::wcout << std::endl;


            std::wcout << L"Format: " << format << std::endl;
            std::wcout << L"Channels: " << channels << std::endl;
            std::wcout << L"Sample Rate: " << static_cast<int>(defaultFrequency) << L" Hz" << std::endl;
            std::wcout << L"Length: " << lengthMs << L" ms" << std::endl;



            const unsigned int CHUNK_SIZE = 4096;
            std::vector<float> floatBuffer(CHUNK_SIZE / sizeof(float));
            std::vector<short> shortBuffer(CHUNK_SIZE / sizeof(float));
            unsigned int totalBytesRead = 0;

            std::wstring wOutputFileName = std::filesystem::u8path(outputFileName + ".wav");

            // 파일 열기 모드를 std::ios::trunc로 변경
            std::ofstream wavFile(wOutputFileName, std::ios::binary | std::ios::trunc);

            if (!wavFile.is_open()) {
                std::wcerr << L"Error opening output WAV file: " << wOutputFileName << std::endl;
                subSound->release();
                continue;
            }


            if (!WriteWAVHeader(wavFile, sampleRate, channels, soundLengthBytes)) {
                std::wcerr << L"Error writing WAV header to file: " << wOutputFileName << std::endl;
                wavFile.close();
                subSound->release();
                continue;
            }

            while (totalBytesRead < soundLengthBytes)
            {
                unsigned int bytesToRead = CHUNK_SIZE;
                if (totalBytesRead + bytesToRead > soundLengthBytes) {
                    bytesToRead = soundLengthBytes - totalBytesRead;
                }

                unsigned int bytesRead = 0;
                fmodSystemResult = subSound->readData(floatBuffer.data(), bytesToRead, &bytesRead);

                if (fmodSystemResult != FMOD_OK) {
                    std::cerr << "FMOD::Sound::readData failed for sub-sound " << i << ": " << FMOD_ErrorString(fmodSystemResult) << std::endl;
                    wavFile.close();
                    subSound->release();
                    continue;
                }

                int numSamples = bytesRead / sizeof(float);
                convertFloatToShort(floatBuffer.data(), shortBuffer.data(), numSamples);
                wavFile.write(reinterpret_cast<const char*>(shortBuffer.data()), numSamples * sizeof(short));

                totalBytesRead += bytesRead;
            }

            wavFile.close();

            std::wcout << L"Status: Successfully" << std::endl << std::endl;

            subSound->release();
        }
    }
    else
    {
        std::cout << "No sub-sounds found in the audio file." << std::endl;
    }


    sound->release();
    fmodSystem->close();
    fmodSystem->release();

    std::cout << "Audio processing complete." << std::endl;
    std::cout << std::endl;
    std::cout << "Press Enter to exit..." << std::endl;
    std::cin.get();

    return 0;
}