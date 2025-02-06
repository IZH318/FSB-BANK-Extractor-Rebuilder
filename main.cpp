#include <fmod_studio.hpp>
#include <fmod.hpp>
#include <fmod_errors.h>
#include <iostream>
#include <string>
#include <sstream>
#include <algorithm>
#include <windows.h>
#include <cstdio>
#include <cstring>
#include <cmath> // std::round, std::clamp

// FMOD 오류 코드를 문자열로 변환 (이전과 동일)
const char* FMODErrorString(FMOD_RESULT result) {
    switch (result) {
    case FMOD_OK: return "No errors.";
    case FMOD_ERR_BADCOMMAND: return "Tried to call a function on a data type that does not allow this type of functionality (ie calling Sound::lock on a streaming sound).";
    case FMOD_ERR_CHANNEL_ALLOC: return "Error trying to allocate a channel.";
    case FMOD_ERR_CHANNEL_STOLEN: return "The specified channel has been reused to play another sound.";
    case FMOD_ERR_DMA: return "DMA Failure.  See debug output for more information.";
    case FMOD_ERR_DSP_CONNECTION: return "DSP connection error.  Connection possibly caused a cyclic dependency or connected dsps with incompatible buffer counts.";
    case FMOD_ERR_DSP_DONTPROCESS: return "DSP return code from a DSP process query callback.  Tells mixer not to call the process callback and therefore not consume CPU.  Use this to optimize the DSP graph.";
    case FMOD_ERR_DSP_FORMAT: return "DSP Format error.  A DSP unit may have attempted to connect to this network with the wrong format, or a matrix may have been set with the wrong size if the target unit has a specified channel map.";
    case FMOD_ERR_DSP_INUSE: return "DSP is already in the mixer's DSP network. It must be removed before being reinserted or released.";
    case FMOD_ERR_DSP_NOTFOUND: return "DSP connection error.  Couldn't find the DSP unit specified.";
    case FMOD_ERR_DSP_RESERVED: return "DSP operation error.  Cannot perform operation on this DSP as it is reserved by the system.";
    case FMOD_ERR_DSP_SILENCE: return "DSP return code from a DSP process query callback.  Tells mixer silence would be produced from read, so go idle and not consume CPU.  Use this to optimize the DSP graph.";
    case FMOD_ERR_DSP_TYPE: return "DSP operation cannot be performed on a DSP of this type.";
    case FMOD_ERR_FILE_BAD: return "Error loading file.";
    case FMOD_ERR_FILE_COULDNOTSEEK: return "Couldn't perform seek operation.  This is a limitation of the medium (ie netstreams) or the file format.";
    case FMOD_ERR_FILE_DISKEJECTED: return "Media was ejected while reading.";
    case FMOD_ERR_FILE_EOF: return "End of file unexpectedly reached while trying to read essential data (truncated?).";
    case FMOD_ERR_FILE_ENDOFDATA: return "End of current chunk reached while trying to read data.";
    case FMOD_ERR_FILE_NOTFOUND: return "File not found.";
    case FMOD_ERR_FORMAT: return "Unsupported file or audio format.";
    case FMOD_ERR_HEADER_MISMATCH: return "There is a version mismatch between the FMOD header and either the FMOD Studio library or the FMOD Low Level library.";
    case FMOD_ERR_HTTP: return "A HTTP error occurred. This is a catch-all for HTTP errors not listed elsewhere.";
    case FMOD_ERR_HTTP_ACCESS: return "The specified resource requires authentication or is forbidden.";
    case FMOD_ERR_HTTP_PROXY_AUTH: return "Proxy authentication is required to access the specified resource.";
    case FMOD_ERR_HTTP_SERVER_ERROR: return "A HTTP server error occurred.";
    case FMOD_ERR_HTTP_TIMEOUT: return "The HTTP request timed out.";
    case FMOD_ERR_INITIALIZATION: return "FMOD was not initialized correctly to support this function.";
    case FMOD_ERR_INITIALIZED: return "Cannot call this command after System::init.";
    case FMOD_ERR_INTERNAL: return "An error occurred that wasn't supposed to.  Contact support.";
    case FMOD_ERR_INVALID_FLOAT: return "Value passed in was a NaN, Inf or denormalized float.";
    case FMOD_ERR_INVALID_HANDLE: return "An invalid object handle was used.";
    case FMOD_ERR_INVALID_PARAM: return "An invalid parameter was passed to this function.";
    case FMOD_ERR_INVALID_POSITION: return "An invalid seek position was passed to this function.";
    case FMOD_ERR_INVALID_SPEAKER: return "An invalid speaker was passed to this function based on the current speaker mode.";
    case FMOD_ERR_INVALID_SYNCPOINT: return "The syncpoint did not come from this sound handle.";
    case FMOD_ERR_INVALID_THREAD: return "Tried to call a function on a thread that is not supported.";
    case FMOD_ERR_INVALID_VECTOR: return "The vectors passed in are not unit length, or perpendicular.";
    case FMOD_ERR_MAXAUDIBLE: return "Reached maximum audible playback count for this sound's soundgroup.";
    case FMOD_ERR_MEMORY: return "Not enough memory or resources.";
    case FMOD_ERR_MEMORY_CANTPOINT: return "Can't use FMOD_OPENMEMORY_POINT on non PCM source data, or non mp3/xma/adpcm data if FMOD_CREATECOMPRESSEDSAMPLE was used.";
    case FMOD_ERR_NEEDS3D: return "Tried to call a command on a 2d sound when the command was meant for 3d sound.";
    case FMOD_ERR_NEEDSHARDWARE: return "Tried to use a feature that requires hardware support.";
    case FMOD_ERR_NET_CONNECT: return "Couldn't connect to the specified host.";
    case FMOD_ERR_NET_SOCKET_ERROR: return "A socket error occurred.  This is a catch-all for socket-related errors not listed elsewhere.";
    case FMOD_ERR_NET_URL: return "The specified URL couldn't be resolved.";
    case FMOD_ERR_NET_WOULD_BLOCK: return "Operation on a non-blocking socket could not complete immediately.";
    case FMOD_ERR_NOTREADY: return "Operation could not be performed because specified sound/DSP connection is not ready.";
    case FMOD_ERR_OUTPUT_ALLOCATED: return "Error initializing output device, but more specifically, the output device is already in use and cannot be reused.";
    case FMOD_ERR_OUTPUT_CREATEBUFFER: return "Error creating hardware sound buffer.";
    case FMOD_ERR_OUTPUT_DRIVERCALL: return "A call to a standard soundcard driver failed, which could possibly mean a bug in the driver or resources were missing or exhausted.";
    case FMOD_ERR_OUTPUT_FORMAT: return "Soundcard does not support the specified format.";
    case FMOD_ERR_OUTPUT_INIT: return "Error initializing output device.";
    case FMOD_ERR_OUTPUT_NODRIVERS: return "The output device has no drivers installed.  If pre-init, FMOD_OUTPUT_NOSOUND is selected as the output mode.  If post-init, the function just fails.";
    case FMOD_ERR_PLUGIN: return "An unspecified error has been returned from a plugin.";
    case FMOD_ERR_PLUGIN_MISSING: return "A requested output, dsp unit type or codec was not available.";
    case FMOD_ERR_PLUGIN_RESOURCE: return "A resource that the plugin requires cannot be found. (ie the DLS file for MIDI playback)";
    case FMOD_ERR_PLUGIN_VERSION: return "A plugin was built with an unsupported SDK version.";
    case FMOD_ERR_RECORD: return "An error occurred trying to initialize the recording device.";
    case FMOD_ERR_REVERB_CHANNELGROUP: return "Reverb properties cannot be set on this channel because a parent channelgroup owns the reverb connection.";
    case FMOD_ERR_REVERB_INSTANCE: return "Specified instance in FMOD_REVERB_PROPERTIES couldn't be set. Most likely because it is an invalid instance number or the reverb doesn't exist.";
    case FMOD_ERR_SUBSOUNDS: return "The error occurred because the sound referenced contains subsounds when it shouldn't have, or it doesn't contain subsounds when it should have.  The operation may also not be able to be performed on a parent sound.";
    case FMOD_ERR_SUBSOUND_ALLOCATED: return "This subsound is already being used by another sound, you cannot have more than one parent to a sound.  Null out the other parent's entry first.";
    case FMOD_ERR_SUBSOUND_CANTMOVE: return "Shared subsounds cannot be replaced or moved from their parent stream, such as when the parent stream is an FSB file.";
    case FMOD_ERR_TAGNOTFOUND: return "The specified tag could not be found or there are no tags.";
    case FMOD_ERR_TOOMANYCHANNELS: return "The sound created exceeds the allowable input channel count.  This can be increased using the 'maxinputchannels' parameter in System::setSoftwareFormat.";
    case FMOD_ERR_TRUNCATED: return "The retrieved string is too long to fit in the supplied buffer and has been truncated.";
    case FMOD_ERR_UNIMPLEMENTED: return "Something in FMOD hasn't been implemented when it should be! contact support!";
    case FMOD_ERR_UNINITIALIZED: return "This command failed because System::init or System::setDriver was not called.";
    case FMOD_ERR_UNSUPPORTED: return "A command issued was not supported by this object.  Possibly a plugin without certain callbacks specified.";
    case FMOD_ERR_VERSION: return "The version number of this file format is not supported.";
    case FMOD_ERR_EVENT_ALREADY_LOADED: return "The specified bank has already been loaded.";
    case FMOD_ERR_EVENT_LIVEUPDATE_BUSY: return "The live update connection failed due to the game already being connected.";
    case FMOD_ERR_EVENT_LIVEUPDATE_MISMATCH: return "The live update connection failed due to the game data being out of sync with the tool.";
    case FMOD_ERR_EVENT_LIVEUPDATE_TIMEOUT: return "The live update connection timed out.";
    case FMOD_ERR_EVENT_NOTFOUND: return "The requested event, bus or vca could not be found.";
    case FMOD_ERR_STUDIO_UNINITIALIZED: return "The Studio::System object is not yet initialized.";
    case FMOD_ERR_STUDIO_NOT_LOADED: return "The specified resource is not loaded, so it can't be unloaded.";
    case FMOD_ERR_INVALID_STRING: return "An invalid string was passed to this function.";
    case FMOD_ERR_ALREADY_LOCKED: return "The specified resource is already locked.";
    case FMOD_ERR_NOT_LOCKED: return "The specified resource is not locked, so it can't be unlocked.";
    default: return "Unknown error.";
    }
}

// WAV 파일 헤더 (32비트 float PCM 지원하도록 수정)
void WriteWavHeader(FILE* file, int sampleRate, int bitsPerSample, int numChannels, int dataSize) {
    // RIFF chunk
    fwrite("RIFF", 4, 1, file);
    int fileSize = dataSize + 36;  // File size minus 8 bytes (RIFF + size)
    fwrite(&fileSize, 4, 1, file);
    fwrite("WAVE", 4, 1, file);

    // fmt chunk
    fwrite("fmt ", 4, 1, file);
    int fmtChunkSize = 16; // PCM = 16,  IEEE Float = 18
    fwrite(&fmtChunkSize, 4, 1, file);
    short audioFormat = (bitsPerSample == 32) ? 3 : 1; // PCM = 1, IEEE Float = 3
    fwrite(&audioFormat, 2, 1, file);
    fwrite(&numChannels, 2, 1, file);
    fwrite(&sampleRate, 4, 1, file);
    int byteRate = sampleRate * numChannels * (bitsPerSample / 8);
    fwrite(&byteRate, 4, 1, file);
    short blockAlign = numChannels * (bitsPerSample / 8);
    fwrite(&blockAlign, 2, 1, file);
    fwrite(&bitsPerSample, 2, 1, file);

    // "fact" chunk (IEEE Float인 경우, 필요할 수도 있음)
    if (bitsPerSample == 32) {
        // fwrite("fact", 4, 1, file);
        // int factChunkSize = 4;
        // fwrite(&factChunkSize, 4, 1, file);
        // int numSamples = dataSize / blockAlign;
        // fwrite(&numSamples, 4, 1, file);
    }

    // data chunk
    fwrite("data", 4, 1, file);
    fwrite(&dataSize, 4, 1, file);
}

// 파일 이름으로 사용할 수 없는 문자를 '_'로 대체 (이전과 동일)
std::string sanitizeFilename(const std::string& filename) {
    std::string result = filename;
    std::replace_if(result.begin(), result.end(), [](char c) {
        return c == '<' || c == '>' || c == ':' || c == '"' || c == '/' ||
            c == '\\' || c == '|' || c == '?' || c == '*';
        }, '_');
    return result;
}

// 32비트 float -> 16비트 int 변환 함수
void convertFloatToShort(const float* src, short* dst, int numSamples) {
    for (int i = 0; i < numSamples; ++i) {
        // -1.0 ~ 1.0 범위를 -32768 ~ 32767 범위로 스케일링
        float sample = src[i];

        // 클리핑: -1.0보다 작거나 1.0보다 큰 값은 제한
        sample = std::clamp(sample, -1.0f, 1.0f);

        // 스케일링 및 반올림
        int scaledSample = static_cast<int>(std::round(sample * 32767.0f));


        // short 타입으로 변환 (오버플로우/언더플로우 방지)
        dst[i] = static_cast<short>(scaledSample);
    }
}

int main(int argc, const char** argv) {
    // 콘솔 출력 코드 페이지를 UTF-8로 설정
    SetConsoleOutputCP(65001);

    if (argc < 2) {
        std::cerr << "Usage: " << argv[0] << " <input_file>" << std::endl;
        return 1;
    }

    // FMOD 로깅 활성화
    FMOD::Debug_Initialize(
        FMOD_DEBUG_LEVEL_WARNING | FMOD_DEBUG_TYPE_MEMORY | FMOD_DEBUG_TYPE_FILE | FMOD_DEBUG_DISPLAY_TIMESTAMPS,
        FMOD_DEBUG_MODE_TTY,
        nullptr,
        nullptr
    );

    FMOD::Studio::System* system = nullptr;
    FMOD_RESULT result = FMOD::Studio::System::create(&system);
    if (result != FMOD_OK) {
        std::cerr << "FMOD Studio system creation failed: " << FMODErrorString(result) << std::endl;
        return 1;
    }

    FMOD::System* lowLevelSystem = nullptr;
    FMOD_STUDIO_INITFLAGS studioInitFlags = FMOD_STUDIO_INIT_NORMAL;
    FMOD_INITFLAGS initFlags = FMOD_INIT_NORMAL;

    result = system->initialize(32, studioInitFlags, initFlags, nullptr);
    if (result != FMOD_OK) {
        std::cerr << "FMOD Studio system initialization failed: " << FMODErrorString(result) << std::endl;
        system->release();
        return 1;
    }

    result = system->getCoreSystem(&lowLevelSystem);
    if (result != FMOD_OK) {
        std::cerr << "getCoreSystem failed: " << FMODErrorString(result) << std::endl;
        system->release();
        return 1;
    }

    result = lowLevelSystem->setStreamBufferSize(64 * 1024, FMOD_TIMEUNIT_RAWBYTES);
    if (result != FMOD_OK) {
        std::cerr << "setStreamBufferSize failed: " << FMODErrorString(result) << std::endl;
    }

    unsigned int version;
    result = lowLevelSystem->getVersion(&version);
    if (result != FMOD_OK) {
        std::cerr << "FMOD version check failed: " << FMODErrorString(result) << std::endl;
        system->release();
        return 1;
    }
    if (version < FMOD_VERSION) {
        std::cerr << "FMOD lib version " << version << " is less than header version " << FMOD_VERSION << std::endl;
        system->release();
        return 1;
    }

    FMOD::Sound* sound = nullptr;
    result = lowLevelSystem->createSound(argv[1], FMOD_LOOP_OFF | FMOD_2D | FMOD_CREATESTREAM, 0, &sound);
    if (result != FMOD_OK) {
        std::cerr << "FMOD sound creation failed: " << FMODErrorString(result) << std::endl;
        system->release();
        return 1;
    }

    int numSubSounds;
    result = sound->getNumSubSounds(&numSubSounds);
    if (result != FMOD_OK) {
        std::cerr << "FMOD getNumSubSounds failed: " << FMODErrorString(result) << std::endl;
        sound->release();
        system->release();
        return 1;
    }

    if (numSubSounds > 0) {
        for (int i = 0; i < numSubSounds; ++i) {
            FMOD::Sound* subSound = nullptr;
            result = sound->getSubSound(i, &subSound);
            if (result != FMOD_OK) {
                std::cerr << "getSubSound failed: " << FMODErrorString(result) << std::endl;
                sound->release();
                system->release();
                return 1;
            }

            result = subSound->seekData(0);
            if (result != FMOD_OK) {
                std::cerr << "seekData failed: " << FMODErrorString(result) << std::endl;
                subSound->release();
                sound->release();
                system->release();
                return 1;
            }

            float frequency;
            int priority; // 더미 변수
            subSound->getDefaults(&frequency, &priority);

            FMOD_SOUND_TYPE soundType;
            FMOD_SOUND_FORMAT soundFormat;
            int numchannels;
            int bits;
            subSound->getFormat(&soundType, &soundFormat, &numchannels, &bits);


            unsigned int length;
            result = subSound->getLength(&length, FMOD_TIMEUNIT_PCMBYTES);
            if (result != FMOD_OK) {
                std::cerr << "getLength failed: " << FMODErrorString(result) << std::endl;
                subSound->release();
                sound->release();
                system->release();
                return 1;
            }

            char name[256] = { 0 };
            result = subSound->getName(name, sizeof(name) - 1);
            if (result != FMOD_OK)
            {
                std::cerr << "getName failed: " << FMODErrorString(result) << std::endl;
                subSound->release();  // Release Subsound.
                sound->release();
                system->release(); // system->close() 대신 system->release()
                return 1;
            }

            std::stringstream ss;
            std::string subSoundName(name);

            if (!subSoundName.empty()) {
                ss << sanitizeFilename(subSoundName);  // 유효하지 않은 문자 처리
            }
            else {
                std::string inputFile(argv[1]);
                size_t lastDot = inputFile.find_last_of(".");
                std::string baseName = (lastDot != std::string::npos) ? inputFile.substr(0, lastDot) : inputFile;
                ss << sanitizeFilename(baseName) << "_" << i;
            }
            ss << ".wav"; // WAV 확장자 명시적으로 지정
            std::string filename = ss.str();

            wchar_t wfilename[260];
            MultiByteToWideChar(CP_UTF8, 0, filename.c_str(), -1, wfilename, 260);

            std::wcout << wfilename << std::endl;

            const int CHUNK_SIZE = 4096;
            void* buffer = malloc(CHUNK_SIZE);
            if (!buffer) {
                std::cerr << "Memory allocation failed." << std::endl;
                subSound->release();
                sound->release();
                system->release();
                return 1;
            }

            // 16비트 PCM 데이터를 위한 버퍼 추가
            short* shortBuffer = static_cast<short*>(malloc(CHUNK_SIZE * sizeof(short)));
            if (!shortBuffer) {
                std::cerr << "Memory allocation for shortBuffer failed." << std::endl;
                free(buffer);
                subSound->release();
                sound->release();
                system->release();
                return 1;
            }
            unsigned int totalBytesRead = 0;
            FILE* outFile = nullptr;
            errno_t err = _wfopen_s(&outFile, wfilename, L"wb");
            if (err != 0 || outFile == nullptr)
            {
                std::wcerr << L"Failed to open output file: " << wfilename << std::endl;
                free(buffer);
                free(shortBuffer);
                subSound->release();
                sound->release();
                system->release();
                return 1;
            }

            // 올바른 bitsPerSample과 dataSize로 WAV 헤더 쓰기 (16비트로 저장할 것)
            WriteWavHeader(outFile, (int)frequency, 16, numchannels, length / (bits / 8) * 2);


            while (totalBytesRead < length) {
                unsigned int bytesToRead = CHUNK_SIZE;
                if (totalBytesRead + bytesToRead > length) {
                    bytesToRead = length - totalBytesRead;
                }

                unsigned int bytesRead;
                result = subSound->readData(buffer, bytesToRead, &bytesRead);
                if (result != FMOD_OK) {
                    std::cerr << "FMOD readData failed: " << FMODErrorString(result) << std::endl;
                    fclose(outFile);
                    free(buffer);
                    free(shortBuffer);
                    subSound->release();
                    sound->release();
                    system->release();
                    return 1;
                }

                // 32비트 float -> 16비트 int 변환
                int numSamples = bytesRead / sizeof(float); // 읽은 바이트 수를 float 샘플 수로
                convertFloatToShort(static_cast<float*>(buffer), shortBuffer, numSamples);

                // 16비트 PCM 데이터를 파일에 쓰기
                fwrite(shortBuffer, sizeof(short), numSamples, outFile);
                totalBytesRead += bytesRead;
            }
            fclose(outFile);
            free(buffer);
            free(shortBuffer); //short buffer 해제
            subSound->release();
        }
    }

    sound->release();
    system->release();

    return 0;
}