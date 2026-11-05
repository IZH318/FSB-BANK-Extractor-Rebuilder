/**
 * @file Utilities.cs
 * @brief Provides a collection of static helper methods used throughout the application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This static class centralizes common functionalities to avoid code duplication and improve maintainability.
 * It includes methods for FMOD API interaction, specialized file I/O operations, data parsing,
 * and string manipulation, ensuring consistent behavior across different parts of the application.
 *
 * Key Features:
 *  - FMOD Helpers: Simplifies common FMOD tasks such as result checking, safe resource release, and data extraction.
 *  - Legacy FSB Parsing: Contains logic to parse headers and sample information from older FSB file formats.
 *  - Audio Decoding: Provides methods for decoding various FMOD formats into standard WAV byte arrays.
 *  - Asynchronous File I/O: Implements async wrappers for file operations to maintain UI responsiveness.
 *  - Path Sanitization: Offers robust methods for cleaning file and path names to prevent filesystem errors.
 *  - Struct Marshaling: Provides a generic helper to read binary data into structs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Provides a collection of static utility methods for FMOD, file I/O, and string manipulation.
    /// </summary>
    /// <remarks>
    /// This class is static because its helpers do not need an instance: they operate on the parameters they are given.
    /// Centralizing these helpers here prevents code duplication and ensures consistent implementation of complex logic
    /// like FMOD interaction and binary parsing across the application.
    /// </remarks>
    public static class Utilities
    {
        #region Constants & Magic Numbers

        // Standard RIFF/WAVE header signatures.
        private const string RIFF_SIGNATURE = "RIFF";
        private const string WAVE_SIGNATURE = "WAVE";
        private const string FMT_SIGNATURE = "fmt ";
        private const string DATA_SIGNATURE = "data";

        // WAV format codes and sizes.
        private const ushort WAV_FORMAT_PCM = 0x0001;
        private const ushort WAV_FORMAT_FLOAT = 0x0003;
        private const ushort WAV_FORMAT_IMA_ADPCM = 0x0011;
        private const int PCM_CHUNK_SIZE = 16;
        private const int IMA_ADPCM_CHUNK_SIZE = 20;

        // FMOD specific constants.
        private const int MAX_NAME_LENGTH = 256;
        private const int MIN_VALID_SAMPLE_RATE = 100;
        private const int FSB_HEADER_SIGNATURE_SIZE = 4;
        private const char INVALID_FSB_VERSION_CHAR = '0';
        private const char SANITIZATION_REPLACEMENT_CHAR = '_';

        // GUID formatting constants.
        private const int GUID_DATA4_BYTE_SIZE = 8;
        private const int GUID_PART4_BYTE_SIZE = 2;
        private const int GUID_PART5_BYTE_SIZE = 6;
        private const string GUID_SEPARATOR = "-";

        // IMA ADPCM specific constants for header generation.
        private const int IMA_ADPCM_SAMPLES_PER_BLOCK = 64;
        private const int IMA_ADPCM_BLOCK_HEADER_SIZE = 4;
        private const int IMA_ADPCM_BLOCK_SIZE_MONO = 36;
        private const int IMA_ADPCM_EXTRA_FMT_BYTES = 2;
        private const ushort IMA_ADPCM_SAMPLES_PER_BLOCK_HINT = 0x0040;

        // FSB5 variable-length sample header table layout.
        private const int FSB5_SAMPLE_MODE_FIELD_SIZE = 8;
        private const ulong FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT = 0x00000001UL;
        private const int FSB5_SAMPLE_MODE_DATA_OFFSET_SHIFT = 7;
        private const ulong FSB5_SAMPLE_MODE_DATA_OFFSET_MASK = 0x07FFFFFFUL;
        private const int FSB5_EXTRA_FLAG_WORD_SIZE = 4;
        private const int FSB5_EXTRA_FLAG_SIZE_SHIFT = 1;
        private const uint FSB5_EXTRA_FLAG_SIZE_MASK = 0x00FFFFFF;
        private const uint FSB5_EXTRA_FLAG_CONTINUE_BIT = 0x00000001;

        // Granularity of the sample data offset stored in an FSB5 sample header: the 27-bit field counts
        // 32-byte units, so the byte offset is the raw value shifted left by 5.
        private const int FSB5_SAMPLE_DATA_OFFSET_UNIT = 32;

        // FSB5 sample-header extra flag word layout: type=(w>>25)&0x7F, size=(w>>1)&0xFFFFFF, cont=w&1.
        private const int FSB5_EXTRA_FLAG_TYPE_SHIFT = 25;
        private const uint FSB5_EXTRA_FLAG_TYPE_MASK = 0x0000007F;
        private const uint FSB5_EXTRA_FLAG_TYPE_LOOP = 3;
        private const int FSB5_LOOP_PAYLOAD_SIZE = 8;

        // RIFF 'smpl' chunk used to carry loop points into fsbankcl, which reads them from the source WAV and
        // re-emits them as an FSB5 type-3 (LOOP) sample-header flag. The tool exposes no loop option of its own.
        private const string SMPL_SIGNATURE = "smpl";
        private const int SMPL_FIXED_DATA_SIZE = 36;
        private const int SMPL_LOOP_SIZE = 24;
        private const int SMPL_CHUNK_DATA_SIZE = SMPL_FIXED_DATA_SIZE + SMPL_LOOP_SIZE; // 60
        private const int SMPL_CHUNK_TOTAL_SIZE = 8 + SMPL_CHUNK_DATA_SIZE;             // 68 (tag + size + data)
        private const int SMPL_NANOSECONDS_PER_SECOND = 1000000000;
        private const uint SMPL_MIDI_UNITY_NOTE = 60;
        private const uint SMPL_FORWARD_LOOP_TYPE = 0;
        private const uint SMPL_LOOP_COUNT = 1;

        // Bytes preceding the data section of a canonical 44-byte PCM WAV header (RIFF + fmt + data).
        private const int CANONICAL_WAV_HEADER_SIZE = 44;

        // Suffix of the scratch file used while patching loop flags into a built FSB5 container.
        private const string INJECT_TEMP_SUFFIX = ".loopinject.tmp";

        #endregion

        #region Struct Marshaling Helper

        /// <summary>
        /// Reads bytes from a BinaryReader and marshals them into a struct of type T.
        /// </summary>
        /// <typeparam name="T">The struct type to read from the stream.</typeparam>
        /// <param name="br">The binary reader to read bytes from. Must not be <c>null</c> and must have enough remaining data to fill the struct.</param>
        /// <returns>The marshaled struct read from the underlying stream.</returns>
        /// <exception cref="EndOfStreamException">Thrown if the stream does not contain enough bytes to populate the struct.</exception>
        public static T ReadStruct<T>(BinaryReader br) where T : struct
        {
            int size = Marshal.SizeOf(typeof(T));
            byte[] bytes = br.ReadBytes(size);

            // Check if we read enough bytes to populate the struct.
            if (bytes.Length < size)
            {
                throw new EndOfStreamException($"Could not read enough bytes for struct {typeof(T).Name}.");
            }

            GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                return (T)Marshal.PtrToStructure(handle.AddrOfPinnedObject(), typeof(T));
            }
            finally
            {
                handle.Free();
            }
        }

        #endregion

        #region FMOD General Helpers

        /// <summary>
        /// Checks an FMOD RESULT code and throws a detailed exception if it indicates an error.
        /// </summary>
        /// <param name="result">The FMOD RESULT code to check.</param>
        /// <exception cref="Exception">Thrown when the result is not RESULT.OK.</exception>
        public static void CheckFmodResult(RESULT result)
        {
            if (result != RESULT.OK)
            {
                throw new Exception($"FMOD Error [{result}]: {Error.String(result)}");
            }
        }

        /// <summary>
        /// Safely releases an FMOD <see cref="Sound"/> object if its handle is valid.
        /// </summary>
        /// <param name="sound">The Sound object to release. Passed by reference to allow clearing the handle on the caller's side.</param>
        public static void SafeRelease(ref Sound sound)
        {
            // FMOD structs are not nullable, so check for a valid handle instead of null.
            if (sound.hasHandle())
            {
                sound.release();
                sound.clearHandle();
            }
        }

        /// <summary>
        /// Clears a borrowed FMOD <see cref="Sound"/> wrapper handle without releasing the underlying object.
        /// </summary>
        /// <param name="sound">The borrowed Sound handle to clear. Passed by reference to allow clearing the handle on the caller's side.</param>
        /// <remarks>
        /// A handle obtained from <c>Sound.getSubSound</c> is a child of its parent sound; FMOD's <c>Sound.release</c>
        /// frees the sound "and its children if it is a multi-sound object", so a borrowed handle must never be
        /// released on its own. Only the wrapper handle is cleared to drop this caller's reference while the parent
        /// remains the owner.
        /// </remarks>
        public static void SafeClearHandle(ref Sound sound)
        {
            // FMOD structs are not nullable, so check for a valid handle instead of null.
            if (sound.hasHandle())
            {
                sound.clearHandle();
            }
        }

        /// <summary>
        /// Converts an FMOD <see cref="FMOD.GUID"/> structure to its standard string representation.
        /// </summary>
        /// <param name="g">The FMOD GUID to convert.</param>
        /// <returns>A string in the format "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx".</returns>
        /// <remarks>
        /// In this binding <see cref="FMOD.GUID"/> declares <c>Data4</c> as a 32-bit <c>int</c>, so
        /// <c>BitConverter.GetBytes</c> returns four bytes, which are copied into an 8-byte buffer whose tail stays
        /// zero. On little-endian the whole buffer is then reversed, moving the zeros to the front: the fourth group
        /// is always <c>0000</c> and the fifth is <c>0000</c> plus the reversed four bytes instead of the real
        /// six-byte tail. <c>Data2</c> and <c>Data3</c> are ints spanning the native ushorts, so their groups can
        /// print more than four hex digits.
        /// </remarks>
        public static string GuidToString(FMOD.GUID g)
        {
            // FMOD.GUID.Data4 is a 32-bit int in this binding, so GetBytes returns four bytes and the last
            // four bytes of this 8-byte buffer stay zero.
            byte[] rawBytes = BitConverter.GetBytes(g.Data4);
            byte[] data4Bytes = new byte[GUID_DATA4_BYTE_SIZE];
            Array.Copy(rawBytes, data4Bytes, Math.Min(rawBytes.Length, GUID_DATA4_BYTE_SIZE));

            // On little-endian the whole 8-byte buffer is reversed: the four zero bytes move to the front and
            // the four Data4 bytes are byte-swapped behind them.
            if (BitConverter.IsLittleEndian)
            {
                Array.Reverse(data4Bytes);
            }

            // Extract the two parts of the final GUID section from the 8-byte array.
            string part4 = BitConverter.ToString(data4Bytes, 0, GUID_PART4_BYTE_SIZE).Replace(GUID_SEPARATOR, "");
            string part5 = BitConverter.ToString(data4Bytes, GUID_PART4_BYTE_SIZE, GUID_PART5_BYTE_SIZE).Replace(GUID_SEPARATOR, "");

            return $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{part4}-{part5}";
        }

        /// <summary>
        /// Reads the FSB version character ('3', '4', '5', etc.) from a file at a specific offset.
        /// </summary>
        /// <param name="path">The full path to the file. Must be a valid and accessible path.</param>
        /// <param name="offset">The starting offset of the FSB header within the file. Must be non-negative.</param>
        /// <returns>The FSB version character if the 'FSB' signature is valid; otherwise, returns '0' to indicate an error or invalid header.</returns>
        public static char GetFsbVersion(string path, long offset)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // Verify that the file is large enough to contain the FSB header signature.
                    if (fs.Length < offset + FSB_HEADER_SIGNATURE_SIZE)
                    {
                        return INVALID_FSB_VERSION_CHAR;
                    }

                    fs.Seek(offset, SeekOrigin.Begin);
                    byte[] buffer = new byte[FSB_HEADER_SIGNATURE_SIZE];
                    if (fs.Read(buffer, 0, FSB_HEADER_SIGNATURE_SIZE) != FSB_HEADER_SIGNATURE_SIZE)
                    {
                        return INVALID_FSB_VERSION_CHAR;
                    }

                    // Validate the 'FSB' signature before returning the version character.
                    if (buffer[0] == 'F' && buffer[1] == 'S' && buffer[2] == 'B')
                    {
                        return (char)buffer[3];
                    }
                }
            }
            // Silently ignore I/O exceptions (e.g., file locked) and return a default value.
            // This prevents the application from crashing during scanning operations.
            catch (Exception)
            {
                return INVALID_FSB_VERSION_CHAR;
            }
            return INVALID_FSB_VERSION_CHAR;
        }

        #endregion

        #region Audio Info Extraction

        /// <summary>
        /// Extracts summary information for an entire FSB container <see cref="Sound"/> object.
        /// </summary>
        /// <param name="containerSound">The FMOD Sound object representing the FSB container. An invalid handle is gracefully handled.</param>
        /// <returns>A FsbContainerInfo struct populated with container-level details, or an empty struct if the sound handle is invalid.</returns>
        public static FsbContainerInfo GetFsbContainerInfo(Sound containerSound)
        {
            var info = new FsbContainerInfo();

            // Use hasHandle() to check for validity instead of a null check.
            if (!containerSound.hasHandle())
            {
                return info;
            }

            // Retrieve basic container properties including structure and format.
            containerSound.getNumSubSounds(out info.NumSubSounds);
            containerSound.getLength(out info.LengthMs, TIMEUNIT.MS);
            containerSound.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            containerSound.getMode(out info.Mode);

            // Retrieve default playback settings.
            containerSound.getDefaults(out float frequency, out int priority);
            info.Frequency = (int)frequency;
            info.Priority = priority;

            // Retrieve and parse metadata tags attached to the container.
            info.Tags = new List<string>();
            containerSound.getNumTags(out int numTags, out _);
            for (int i = 0; i < numTags; i++)
            {
                if (containerSound.getTag(null, i, out TAG tag) == RESULT.OK)
                {
                    string tagName = tag.name;
                    string tagVal = $"[{tag.type}] {tagName} ({tag.datatype}, {tag.datalen} bytes)";
                    if ((tag.datatype == TAGDATATYPE.STRING || tag.datatype == TAGDATATYPE.STRING_UTF8) && tag.data != IntPtr.Zero)
                    {
                        string content = Marshal.PtrToStringAnsi(tag.data);
                        tagVal = $"[{tagName}]: {content}";
                    }
                    info.Tags.Add(tagVal);
                }
            }

            // Retrieve synchronization points defined in the container.
            info.SyncPoints = new List<string>();
            containerSound.getNumSyncPoints(out int numSyncPoints);
            for (int i = 0; i < numSyncPoints; i++)
            {
                if (containerSound.getSyncPoint(i, out IntPtr pointPtr) == RESULT.OK)
                {
                    if (containerSound.getSyncPointInfo(pointPtr, out string syncName, MAX_NAME_LENGTH, out uint offset, TIMEUNIT.MS) == RESULT.OK)
                    {
                        info.SyncPoints.Add($"[{i}] {syncName} @ {offset}ms");
                    }
                }
            }

            return info;
        }

        /// <summary>
        /// Extracts detailed audio information from an FMOD <see cref="Sound"/> object.
        /// </summary>
        /// <param name="sub">The FMOD Sound object representing a sub-sound. Must have a valid handle.</param>
        /// <param name="index">The index of the sub-sound within its parent container.</param>
        /// <param name="path">The source file path of the parent container.</param>
        /// <param name="fsbChunkOffset">The offset of the FSB chunk within the source file.</param>
        /// <returns>An AudioInfo struct populated with details from the sound object.</returns>
        public static AudioInfo GetAudioInfo(Sound sub, int index, string path, long fsbChunkOffset)
        {
            var info = new AudioInfo { Index = index, SourcePath = path, FileOffset = fsbChunkOffset };

            // Retrieve basic audio properties.
            sub.getName(out info.Name, MAX_NAME_LENGTH);
            sub.getLength(out info.LengthMs, TIMEUNIT.MS);
            sub.getLength(out info.LengthPcm, TIMEUNIT.PCM);
            sub.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            sub.getMode(out info.Mode);

            // Retrieve default playback settings.
            sub.getDefaults(out float frequency, out int priority);
            info.Frequency = (int)frequency;
            info.Priority = priority;

            // Retrieve loop points if defined.
            sub.getLoopPoints(out info.LoopStart, TIMEUNIT.MS, out info.LoopEnd, TIMEUNIT.MS);

            // Retrieve 3D spatialization settings.
            sub.get3DMinMaxDistance(out info.MinDistance3D, out info.MaxDistance3D);
            sub.get3DConeSettings(out info.InsideConeAngle, out info.OutsideConeAngle, out info.OutsideVolume);

            // Retrieve music-specific information for tracker/module formats.
            sub.getMusicNumChannels(out info.MusicChannelCount);
            if (info.MusicChannelCount > 0)
            {
                sub.getMusicSpeed(out info.MusicSpeed);
            }

            // Retrieve metadata tags.
            info.Tags = new List<string>();
            sub.getNumTags(out int numTags, out _);
            for (int i = 0; i < numTags; i++)
            {
                if (sub.getTag(null, i, out TAG tag) == RESULT.OK)
                {
                    string tagName = tag.name;
                    string tagVal = $"[{tag.type}] {tagName} ({tag.datatype}, {tag.datalen} bytes)";
                    if ((tag.datatype == TAGDATATYPE.STRING || tag.datatype == TAGDATATYPE.STRING_UTF8) && tag.data != IntPtr.Zero)
                    {
                        string content = Marshal.PtrToStringAnsi(tag.data);
                        tagVal = $"[{tagName}]: {content}";
                    }
                    info.Tags.Add(tagVal);
                }
            }

            // Retrieve synchronization points.
            info.SyncPoints = new List<string>();
            sub.getNumSyncPoints(out int numSyncPoints);
            for (int i = 0; i < numSyncPoints; i++)
            {
                if (sub.getSyncPoint(i, out IntPtr pointPtr) == RESULT.OK)
                {
                    if (sub.getSyncPointInfo(pointPtr, out string syncName, MAX_NAME_LENGTH, out uint offset, TIMEUNIT.MS) == RESULT.OK)
                    {
                        info.SyncPoints.Add($"[{i}] {syncName} @ {offset}ms");
                    }
                }
            }

            // Determine data layout (offset and length) within the physical file.
            // This requires manual parsing as FMOD API does not always expose raw file offsets.
            sub.getLength(out info.DataLength, TIMEUNIT.RAWBYTES);

            var (dataOffset, dataLength) = ParseFsbHeaderAndGetSampleInfo(path, (uint)fsbChunkOffset, index);
            info.DataOffset = dataOffset;
            if (dataLength > 0)
            {
                info.DataLength = dataLength;
            }

            return info;
        }

        #endregion

        #region FSB5 Header Parsing

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB5Header
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;
            public uint Version;
            public int NumSamples;
            public uint SampleHeadersSize;
            public uint NameTableSize;
            public uint DataSize;
            public uint Mode;
        }

        /// <summary>
        /// Manually parses an FSB5 header to get the precise data offset and length for a specific sample.
        /// </summary>
        /// <param name="filePath">The path to the file containing the FSB data. Must not be <c>null</c>.</param>
        /// <param name="fsbChunkOffset">The starting offset of the FSB5 chunk.</param>
        /// <param name="sampleIndex">The index of the sample to retrieve information for. Must be non-negative.</param>
        /// <returns>A tuple containing the data offset within the FSB chunk and the data length. Returns (0, 0) on failure or if the index is out of bounds.</returns>
        /// <remarks>
        /// Processing steps:
        ///  1) Open the file and seek to the FSB chunk start.
        ///  2) Read and validate the FSB5 header signature.
        ///  3) Determine the base header size for the container sub-version (0x3C for version 1, 0x40 for version 0).
        ///  4) Walk the variable-length sample header table, skipping each entry's optional extra-flag chain, and
        ///     read the requested sample's data offset together with the next sample's data offset.
        ///  5) Compute the data section start (base header + sample headers + name table), derive the compressed
        ///     length from the gap to the next sample, and validate the boundaries.
        /// </remarks>
        private static (uint, uint) ParseFsbHeaderAndGetSampleInfo(string filePath, uint fsbChunkOffset, int sampleIndex)
        {
            try
            {
                // Step 1: Open the file and seek to the FSB chunk start.
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(fsbChunkOffset, SeekOrigin.Begin);

                    // Step 2: Read and validate the FSB5 header signature.
                    FSB5Header header = ReadStruct<FSB5Header>(br);

                    if (Encoding.ASCII.GetString(header.Signature) != FsbSpecs.SignatureFSB5)
                    {
                        return (0, 0);
                    }

                    if (sampleIndex >= header.NumSamples)
                    {
                        return (0, 0);
                    }

                    // Step 3: Determine the base header size for this sub-version.
                    // Version 0 keeps the 0x40-byte header while version 1 uses 0x3C; the previous code assumed a
                    // single fixed 0x40 size, which desynchronised the sample table and everything that followed it.
                    long sampleHeaderTableStart = fsbChunkOffset + FsbSpecs.GetFsb5HeaderSize(header.Version);
                    long sampleHeaderTableEnd = sampleHeaderTableStart + header.SampleHeadersSize;

                    // Step 4: Walk the variable-length sample header table.
                    // Every entry starts with an 8-byte sample-mode field; when its bit 0 is set, a chain of 4-byte
                    // extra-flag words follows, each carrying a 24-bit payload size (bits 24..1) and a 1-bit
                    // continuation flag (bit 0), followed by that many payload bytes. The data offset lives in
                    // bits 33..7 of the sample-mode field, measured in 32-byte units.
                    uint sampleOffsetUnits = 0;
                    uint nextSampleOffsetUnits = header.DataSize / FSB5_SAMPLE_DATA_OFFSET_UNIT;
                    bool sampleFound = false;

                    long entryOffset = sampleHeaderTableStart;
                    for (int i = 0; i < header.NumSamples && !sampleFound; i++)
                    {
                        // The 8-byte sample-mode field must lie inside the sample header table.
                        if (entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE > sampleHeaderTableEnd)
                        {
                            return (0, 0);
                        }

                        fs.Seek(entryOffset, SeekOrigin.Begin);
                        ulong sampleMode = br.ReadUInt64();
                        entryOffset += FSB5_SAMPLE_MODE_FIELD_SIZE;

                        // Skip the optional extra-flag chain so that the next entry is located at the right position.
                        if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                        {
                            uint extraFlagContinue;
                            do
                            {
                                if (entryOffset + FSB5_EXTRA_FLAG_WORD_SIZE > sampleHeaderTableEnd)
                                {
                                    return (0, 0);
                                }

                                fs.Seek(entryOffset, SeekOrigin.Begin);
                                uint extraFlag = br.ReadUInt32();
                                entryOffset += FSB5_EXTRA_FLAG_WORD_SIZE;

                                uint payloadSize = (extraFlag >> FSB5_EXTRA_FLAG_SIZE_SHIFT) & FSB5_EXTRA_FLAG_SIZE_MASK;
                                entryOffset += payloadSize;
                                extraFlagContinue = extraFlag & FSB5_EXTRA_FLAG_CONTINUE_BIT;
                            }
                            while (extraFlagContinue != 0);

                            if (entryOffset > sampleHeaderTableEnd)
                            {
                                return (0, 0);
                            }
                        }

                        uint dataOffsetUnits = (uint)((sampleMode >> FSB5_SAMPLE_MODE_DATA_OFFSET_SHIFT) & FSB5_SAMPLE_MODE_DATA_OFFSET_MASK);

                        if (i == sampleIndex)
                        {
                            sampleOffsetUnits = dataOffsetUnits;

                            // The last sample is bounded by the data-section end, so no successor is needed.
                            if (i + 1 >= header.NumSamples)
                            {
                                sampleFound = true;
                            }
                        }
                        else if (i == sampleIndex + 1)
                        {
                            nextSampleOffsetUnits = dataOffsetUnits;
                            sampleFound = true;
                        }
                    }

                    if (!sampleFound)
                    {
                        return (0, 0);
                    }

                    // Step 5: Compute the data section start and derive the compressed length, then validate boundaries.
                    // The data section begins after the base header, the sample header table and the name table.
                    uint dataSectionStart = (uint)FsbSpecs.GetFsb5HeaderSize(header.Version)
                        + header.SampleHeadersSize + header.NameTableSize;

                    // Convert the 32-byte-unit offsets into byte offsets relative to the data section start.
                    uint sampleDataOffset = sampleOffsetUnits * FSB5_SAMPLE_DATA_OFFSET_UNIT;
                    uint sampleDataEnd = (sampleIndex + 1 >= header.NumSamples)
                        ? header.DataSize
                        : nextSampleOffsetUnits * FSB5_SAMPLE_DATA_OFFSET_UNIT;

                    if (sampleDataEnd <= sampleDataOffset)
                    {
                        return (0, 0);
                    }

                    uint dataOffsetInFsb = dataSectionStart + sampleDataOffset;
                    uint dataLengthInFsb = sampleDataEnd - sampleDataOffset;

                    if ((long)fsbChunkOffset + dataOffsetInFsb + dataLengthInFsb > fs.Length)
                    {
                        return (0, 0);
                    }

                    return (dataOffsetInFsb, dataLengthInFsb);
                }
            }
            // Return a default value on any parsing or I/O error to avoid breaking the calling process.
            catch (Exception)
            {
                return (0, 0);
            }
        }

        /// <summary>
        /// Describes the loop state of a single FSB5 sub-sound as read from its sample header.
        /// </summary>
        public struct Fsb5LoopInfo
        {
            /// <summary>
            /// <c>true</c> when the sub-sound carries a type-3 (LOOP) extra flag; otherwise <c>false</c>.
            /// </summary>
            public bool HasLoop;

            /// <summary>
            /// The loop start point in PCM samples; valid only when <see cref="HasLoop"/> is <c>true</c>.
            /// </summary>
            public uint LoopStartSample;

            /// <summary>
            /// The loop end point in PCM samples; valid only when <see cref="HasLoop"/> is <c>true</c>.
            /// </summary>
            public uint LoopEndSample;
        }

        /// <summary>
        /// Reads the loop state of every sub-sound in an FSB5 container from its sample-header table.
        /// </summary>
        /// <param name="filePath">The path to the file containing the FSB5 container. Must not be <c>null</c>.</param>
        /// <param name="fsbChunkOffset">The starting offset of the FSB5 chunk.</param>
        /// <returns>An array indexed by sub-sound holding its <see cref="Fsb5LoopInfo"/>, or <c>null</c> on failure.</returns>
        /// <remarks>
        /// FMOD reports <c>LOOP_OFF</c> for FSB5 sub-sounds even when they loop, so loop presence cannot be derived
        /// from the sound mode. The authoritative source is the sample-header extra-flag chain: a flag of type 3
        /// (LOOP) carries the loop start and end as two little-endian 32-bit sample counts. This walks the
        /// variable-length chain exactly like <see cref="ParseFsbHeaderAndGetSampleInfo"/> so each entry's flags are
        /// located correctly regardless of how many extra flags a sub-sound holds.
        /// </remarks>
        public static Fsb5LoopInfo[] GetFsb5LoopInfos(string filePath, uint fsbChunkOffset)
        {
            try
            {
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(fsbChunkOffset, SeekOrigin.Begin);

                    FSB5Header header = ReadStruct<FSB5Header>(br);
                    if (Encoding.ASCII.GetString(header.Signature) != FsbSpecs.SignatureFSB5 || header.NumSamples <= 0)
                    {
                        return null;
                    }

                    var loopInfos = new Fsb5LoopInfo[header.NumSamples];

                    long sampleHeaderTableStart = fsbChunkOffset + FsbSpecs.GetFsb5HeaderSize(header.Version);
                    long sampleHeaderTableEnd = sampleHeaderTableStart + header.SampleHeadersSize;

                    // Walk every entry in the sample header table, recording the type-3 loop payload where present.
                    long entryOffset = sampleHeaderTableStart;
                    for (int i = 0; i < header.NumSamples; i++)
                    {
                        if (entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE > sampleHeaderTableEnd)
                        {
                            return null;
                        }

                        fs.Seek(entryOffset, SeekOrigin.Begin);
                        ulong sampleMode = br.ReadUInt64();
                        entryOffset += FSB5_SAMPLE_MODE_FIELD_SIZE;

                        if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                        {
                            uint extraFlagContinue;
                            do
                            {
                                if (entryOffset + FSB5_EXTRA_FLAG_WORD_SIZE > sampleHeaderTableEnd)
                                {
                                    return null;
                                }

                                fs.Seek(entryOffset, SeekOrigin.Begin);
                                uint extraFlag = br.ReadUInt32();
                                entryOffset += FSB5_EXTRA_FLAG_WORD_SIZE;

                                uint flagType = (extraFlag >> FSB5_EXTRA_FLAG_TYPE_SHIFT) & FSB5_EXTRA_FLAG_TYPE_MASK;
                                uint payloadSize = (extraFlag >> FSB5_EXTRA_FLAG_SIZE_SHIFT) & FSB5_EXTRA_FLAG_SIZE_MASK;

                                if (flagType == FSB5_EXTRA_FLAG_TYPE_LOOP && payloadSize >= FSB5_LOOP_PAYLOAD_SIZE)
                                {
                                    loopInfos[i].HasLoop = true;
                                    loopInfos[i].LoopStartSample = br.ReadUInt32();
                                    loopInfos[i].LoopEndSample = br.ReadUInt32();
                                }

                                entryOffset += payloadSize;
                                extraFlagContinue = extraFlag & FSB5_EXTRA_FLAG_CONTINUE_BIT;
                            }
                            while (extraFlagContinue != 0);

                            if (entryOffset > sampleHeaderTableEnd)
                            {
                                return null;
                            }
                        }
                    }

                    return loopInfos;
                }
            }
            // Return a default value on any parsing or I/O error to keep callers on their existing code path.
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Inserts type-3 (LOOP) sample-header flags into an FSB5 file for sub-sounds that should loop but do not.
        /// </summary>
        /// <param name="fsbPath">The FSB5 file to patch in place. Must not be <c>null</c>.</param>
        /// <param name="desiredLoops">The intended loop state per sub-sound (sample units). Can be <c>null</c>.</param>
        /// <returns>The number of sub-sounds that gained a new loop flag, or 0 when no flag had to be inserted.</returns>
        /// <remarks>
        /// fsbankcl derives the type-3 flag from the source WAV's <c>smpl</c> chunk but normalises a whole-file loop
        /// (start 0, end &gt;= numSamples-1) to "no loop" and drops the flag. This restores exactly those loops by
        /// inserting a 12-byte flag (4-byte flag word + 8-byte start/end payload) into each affected sample header
        /// and growing the sample header table by the same amount. The name table and data section are copied
        /// verbatim, so the audio data stays byte-identical; their internal offsets are measured from the
        /// data-section start and therefore need no adjustment.
        /// A loop flag fsbankcl did write is re-pointed to the source sample points in place, because its encoders
        /// re-map the loop points they emit (FADPCM pads the sound to a 256-sample granule and scales the loop with
        /// it). Both kinds of edit belong to the same patch, so a pass that only has to re-point existing flags is
        /// written out exactly like one that inserts flags. Only inserted flags are reported, because only they grow
        /// the sample header table and change the file size.
        /// </remarks>
        public static int InjectLoopFlags(string fsbPath, Fsb5LoopInfo[] desiredLoops)
        {
            if (string.IsNullOrEmpty(fsbPath) || desiredLoops == null || desiredLoops.Length == 0 || !File.Exists(fsbPath))
            {
                return 0;
            }

            // A type-3 flag is a 4-byte word (type=3, size=8, no continuation) plus an 8-byte (start, end) payload.
            const int LoopFlagBytes = FSB5_EXTRA_FLAG_WORD_SIZE + FSB5_LOOP_PAYLOAD_SIZE;
            uint loopFlagWord = (FSB5_EXTRA_FLAG_TYPE_LOOP << FSB5_EXTRA_FLAG_TYPE_SHIFT)
                | ((uint)FSB5_LOOP_PAYLOAD_SIZE << FSB5_EXTRA_FLAG_SIZE_SHIFT);

            string tempPath = fsbPath + INJECT_TEMP_SUFFIX;
            int injectedTotal = 0;
            try
            {
                byte[] baseHeader;
                byte[] newTable;
                bool[] appliedLoops;
                byte[] fileProbe = new byte[FsbSpecs.HeaderSize_FSB5];

                // Read the fixed header and the sample header table, then build a patched copy of the table.
                using (FileStream fs = new FileStream(fsbPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < FsbSpecs.HeaderSize_FSB5)
                    {
                        return 0;
                    }

                    int probeRead = fs.Read(fileProbe, 0, fileProbe.Length);
                    if (probeRead < FsbSpecs.HeaderSize_FSB5 || Encoding.ASCII.GetString(fileProbe, 0, 4) != FsbSpecs.SignatureFSB5)
                    {
                        return 0;
                    }

                    uint version = BitConverter.ToUInt32(fileProbe, 0x04);
                    int baseHeaderSize = FsbSpecs.GetFsb5HeaderSize(version);
                    int numSamples = BitConverter.ToInt32(fileProbe, FsbSpecs.Offset_0x08);
                    int sampleHeadersSize = (int)BitConverter.ToUInt32(fileProbe, FsbSpecs.Offset_0x0C);

                    if (numSamples <= 0 || sampleHeadersSize <= 0 || baseHeaderSize + (long)sampleHeadersSize > fs.Length)
                    {
                        return 0;
                    }

                    baseHeader = new byte[baseHeaderSize];
                    Array.Copy(fileProbe, baseHeader, baseHeaderSize);

                    byte[] table = new byte[sampleHeadersSize];
                    fs.Seek(baseHeaderSize, SeekOrigin.Begin);
                    int tableRead = 0;
                    while (tableRead < sampleHeadersSize)
                    {
                        int read = fs.Read(table, tableRead, sampleHeadersSize - tableRead);
                        if (read <= 0)
                        {
                            return 0;
                        }
                        tableRead += read;
                    }

                    // The number of inserted flags drives the table growth, while the number of patched entries tells
                    // whether the built table differs from the container at all: a pass that only re-points loop flags
                    // fsbankcl already wrote still has to be written out, so it must not be discarded as a no-op.
                    int inserted;
                    int patched = BuildPatchedSampleHeaderTable(
                        table, numSamples, desiredLoops, loopFlagWord, LoopFlagBytes, out newTable, out inserted, out appliedLoops);
                    if (patched <= 0 || newTable == null)
                    {
                        return 0;
                    }
                    injectedTotal = inserted;

                    // Grow the declared sample header table size and write base header + patched table + tail copy.
                    uint newSampleHeadersSize = (uint)(sampleHeadersSize + inserted * LoopFlagBytes);
                    Array.Copy(BitConverter.GetBytes(newSampleHeadersSize), 0, baseHeader, FsbSpecs.Offset_0x0C, 4);

                    using (FileStream dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        dst.Write(baseHeader, 0, baseHeader.Length);
                        dst.Write(newTable, 0, newTable.Length);
                        fs.Seek(baseHeaderSize + sampleHeadersSize, SeekOrigin.Begin);
                        fs.CopyTo(dst);
                    }

                    // Validate the patched container before it replaces the freshly built file.
                    if (!ValidateInjectedContainer(tempPath, newSampleHeadersSize, desiredLoops, appliedLoops, inserted))
                    {
                        TryDeleteFile(tempPath);
                        return 0;
                    }
                }

                File.Copy(tempPath, fsbPath, true);
                return injectedTotal;
            }
            // A failure here must never break the rebuild: the caller keeps the unpatched container instead.
            catch (Exception)
            {
                TryDeleteFile(tempPath);
                return 0;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        /// <summary>
        /// Builds a copy of the FSB5 sample header table that carries the desired loop points for every sub-sound.
        /// </summary>
        /// <param name="table">The original sample header table bytes. Must not be <c>null</c>.</param>
        /// <param name="numSamples">The number of sub-sounds declared by the header.</param>
        /// <param name="desiredLoops">The intended loop state per sub-sound.</param>
        /// <param name="loopFlagWord">The 4-byte type-3 flag word to insert.</param>
        /// <param name="loopFlagBytes">The total number of bytes inserted per loop flag (word + payload).</param>
        /// <param name="newTable">Receives the patched table, or <c>null</c> when the walk failed.</param>
        /// <param name="insertedFlags">Receives the number of loop flags that had to be inserted.</param>
        /// <param name="appliedLoops">Receives one flag per sub-sound telling whether the rebuilt table carries the
        /// exact requested loop points for it.</param>
        /// <returns>The number of sub-sounds whose header bytes were changed, or 0 when the table needed no change.</returns>
        private static int BuildPatchedSampleHeaderTable(byte[] table, int numSamples, Fsb5LoopInfo[] desiredLoops,
            uint loopFlagWord, int loopFlagBytes, out byte[] newTable, out int insertedFlags, out bool[] appliedLoops)
        {
            newTable = null;
            insertedFlags = 0;
            appliedLoops = new bool[numSamples];

            using (var outMs = new MemoryStream(table.Length + loopFlagBytes))
            {
                int patchedEntries = 0;
                int entryOffset = 0;

                for (int i = 0; i < numSamples; i++)
                {
                    if (entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE > table.Length)
                    {
                        return 0;
                    }

                    ulong sampleMode = BitConverter.ToUInt64(table, entryOffset);
                    int entryStart = entryOffset;
                    int cursor = entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE;
                    int lastFlagWordOffset = -1;
                    int loopPayloadOffset = -1;
                    bool hasLoopFlag = false;

                    // Walk this entry's optional extra-flag chain, remembering the last word so its continuation
                    // bit can be set when a new flag is appended.
                    if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                    {
                        uint continueBit;
                        do
                        {
                            if (cursor + FSB5_EXTRA_FLAG_WORD_SIZE > table.Length)
                            {
                                return 0;
                            }

                            uint flagWord = BitConverter.ToUInt32(table, cursor);
                            lastFlagWordOffset = cursor;
                            cursor += FSB5_EXTRA_FLAG_WORD_SIZE;

                            uint flagType = (flagWord >> FSB5_EXTRA_FLAG_TYPE_SHIFT) & FSB5_EXTRA_FLAG_TYPE_MASK;
                            uint payloadSize = (flagWord >> FSB5_EXTRA_FLAG_SIZE_SHIFT) & FSB5_EXTRA_FLAG_SIZE_MASK;
                            if (flagType == FSB5_EXTRA_FLAG_TYPE_LOOP)
                            {
                                hasLoopFlag = true;

                                // Remember where the (start, end) pair begins so it can be rewritten verbatim.
                                if (payloadSize >= FSB5_LOOP_PAYLOAD_SIZE)
                                {
                                    loopPayloadOffset = cursor;
                                }
                            }

                            cursor += (int)payloadSize;
                            if (cursor > table.Length)
                            {
                                return 0;
                            }

                            continueBit = flagWord & FSB5_EXTRA_FLAG_CONTINUE_BIT;
                        }
                        while (continueBit != 0);
                    }

                    int entryLength = cursor - entryStart;
                    int entryWriteStart = (int)outMs.Position;
                    outMs.Write(table, entryStart, entryLength);

                    // The source loop is restored verbatim, including a whole-file loop whose end was recorded against
                    // the original sound: fsbankcl is exactly the step that drops or re-maps those points, so the
                    // container is the only place where the recorded loop points can be preserved unchanged.
                    bool wantsLoop = i < desiredLoops.Length && desiredLoops[i].HasLoop;
                    if (wantsLoop && !hasLoopFlag)
                    {
                        if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                        {
                            // Chain already present: mark the previous last flag as continuing, then append.
                            uint patchedWord = BitConverter.ToUInt32(table, lastFlagWordOffset) | FSB5_EXTRA_FLAG_CONTINUE_BIT;
                            outMs.Position = entryWriteStart + (lastFlagWordOffset - entryStart);
                            outMs.Write(BitConverter.GetBytes(patchedWord), 0, FSB5_EXTRA_FLAG_WORD_SIZE);
                        }
                        else
                        {
                            // No chain yet: enable the extra-params bit on the 8-byte sample-mode field.
                            outMs.Position = entryWriteStart;
                            outMs.Write(BitConverter.GetBytes(sampleMode | FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT), 0, FSB5_SAMPLE_MODE_FIELD_SIZE);
                        }

                        // Restore the write position to the end of the entry and append the type-3 flag + payload.
                        outMs.Position = entryWriteStart + entryLength;
                        outMs.Write(BitConverter.GetBytes(loopFlagWord), 0, FSB5_EXTRA_FLAG_WORD_SIZE);
                        outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopStartSample), 0, 4);
                        outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopEndSample), 0, 4);
                        insertedFlags++;
                        patchedEntries++;
                        appliedLoops[i] = true;
                    }
                    else if (wantsLoop && hasLoopFlag
                        && loopPayloadOffset >= 0
                        && loopPayloadOffset - entryStart + FSB5_LOOP_PAYLOAD_SIZE <= entryLength)
                    {
                        // The encoder already emitted a loop flag but re-mapped its sample points (fsbankcl pads the
                        // sound and scales the loop with it). Rewrite the payload so the container carries the points
                        // recorded from the source file, which keeps every codec's loop identical to the original.
                        if (BitConverter.ToUInt32(table, loopPayloadOffset) != desiredLoops[i].LoopStartSample
                            || BitConverter.ToUInt32(table, loopPayloadOffset + 4) != desiredLoops[i].LoopEndSample)
                        {
                            outMs.Position = entryWriteStart + (loopPayloadOffset - entryStart);
                            outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopStartSample), 0, 4);
                            outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopEndSample), 0, 4);
                            patchedEntries++;
                        }

                        // The rewrite above left the write position inside the entry, so it must be moved back to the
                        // end of the entry; otherwise the next entry would be written over this one and shift the table.
                        outMs.Position = entryWriteStart + entryLength;
                        appliedLoops[i] = true;
                    }

                    entryOffset = cursor;
                }

                // Preserve any trailing bytes (e.g., alignment padding) that follow the last sample entry.
                if (entryOffset < table.Length)
                {
                    outMs.Write(table, entryOffset, table.Length - entryOffset);
                }

                newTable = outMs.ToArray();
                return patchedEntries;
            }
        }

        /// <summary>
        /// Verifies that a patched FSB5 container is internally consistent before it replaces the built file.
        /// </summary>
        /// <param name="path">The patched file to inspect.</param>
        /// <param name="expectedSampleHeadersSize">The sample header table size declared by the patch.</param>
        /// <param name="desiredLoops">The intended loop state that the patch was meant to apply.</param>
        /// <param name="appliedLoops">Flags per sub-sound telling which entries the patch wrote the exact points for.</param>
        /// <param name="expectedInjected">The number of sub-sounds that were expected to gain a flag.</param>
        /// <returns><c>true</c> when the declared length matches the file and the loop flags are readable.</returns>
        /// <remarks>
        /// The exact sample points are asserted for every entry the patch wrote, whether it inserted a flag or
        /// re-pointed one fsbankcl had already emitted. Only an entry whose flag the patch could not rewrite is
        /// accepted with the encoder's own points, so a container that ends up with re-mapped or missing loops is
        /// rejected instead of being delivered.
        /// </remarks>
        private static bool ValidateInjectedContainer(string path, uint expectedSampleHeadersSize, Fsb5LoopInfo[] desiredLoops, bool[] appliedLoops, int expectedInjected)
        {
            byte[] header = new byte[FsbSpecs.HeaderSize_FSB5];
            long fileLength;

            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fileLength = fs.Length;
                int read = fs.Read(header, 0, header.Length);
                if (read < FsbSpecs.HeaderSize_FSB5)
                {
                    return false;
                }
            }

            uint sampleHeadersSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x0C);
            if (sampleHeadersSize != expectedSampleHeadersSize)
            {
                return false;
            }

            // The freshly built (unpadded) container must tile exactly after the sample header table grew.
            uint version = BitConverter.ToUInt32(header, 0x04);
            uint nameTableSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x10);
            uint dataSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x14);
            long declaredLength = FsbSpecs.GetFsb5HeaderSize(version) + (long)sampleHeadersSize + nameTableSize + dataSize;
            if (declaredLength != fileLength)
            {
                return false;
            }

            // Re-read the loops to confirm every flag the patch wrote is parseable with the requested values.
            Fsb5LoopInfo[] verify = GetFsb5LoopInfos(path, 0);
            if (verify == null)
            {
                return false;
            }

            int verified = 0;
            for (int i = 0; i < desiredLoops.Length && i < verify.Length; i++)
            {
                if (!desiredLoops[i].HasLoop)
                {
                    continue;
                }

                if (!verify[i].HasLoop)
                {
                    return false;
                }

                // Every entry the patch wrote must carry the requested sample points exactly; only an entry whose flag
                // could not be rewritten keeps the points the encoder emitted.
                bool written = appliedLoops != null && i < appliedLoops.Length && appliedLoops[i];
                if (written
                    && (verify[i].LoopStartSample != desiredLoops[i].LoopStartSample
                        || verify[i].LoopEndSample != desiredLoops[i].LoopEndSample))
                {
                    return false;
                }

                verified++;
            }

            return verified >= expectedInjected;
        }

        /// <summary>
        /// Deletes a file if it exists, ignoring any I/O errors.
        /// </summary>
        /// <param name="path">The path of the file to delete. Can be <c>null</c> or empty.</param>
        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // A locked file is left in place; callers tolerate the leftover temporary.
            }
        }

        #endregion

        #region Audio Decoding & WAV Generation

        /// <summary>
        /// Determines whether a sound must be decoded entirely in memory instead of through FMOD's
        /// direct file or stream APIs.
        /// </summary>
        /// <param name="info">The <see cref="AudioInfo"/> describing the audio item to inspect.</param>
        /// <returns><c>true</c> when the item must be decoded in memory; <c>false</c> when FMOD can stream it directly from the container.</returns>
        /// <remarks>
        /// FMOD 2.x cannot open FSB3/FSB4 containers at all, so legacy items must be decoded in memory.
        /// IMA ADPCM needs it regardless of container version because the raw blocks only decode once a
        /// synthetic WAV header is prepended. MPEG and other bitstream codecs are the opposite case:
        /// handing FMOD the bare compressed chunk always fails, while the same content streams correctly
        /// when FMOD reads it through the FSB5 container, so those stay on the direct path.
        /// Extraction and playback share this single decision so that every code path agrees.
        /// </remarks>
        public static bool RequiresInMemoryDecoding(AudioInfo info)
        {
            if (((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                return true;
            }

            // Only FSB5 is streamed directly. An older (non-FSB5) container goes through the manual parser, while
            // a version character that cannot be read (INVALID_FSB_VERSION_CHAR) stays on the direct path.
            char fsbVersion = GetFsbVersion(info.SourcePath, info.FileOffset);
            return fsbVersion != '5' && fsbVersion != INVALID_FSB_VERSION_CHAR;
        }

        /// <summary>
        /// Decodes a compressed or raw FMOD sound into a standard WAV format byte array.
        /// </summary>
        /// <param name="coreSystem">The FMOD Core System instance. Must be initialized.</param>
        /// <param name="coreSystemLock">A lock object to ensure thread-safe access to the FMOD system, as FMOD is not inherently thread-safe for all operations.</param>
        /// <param name="info">The <see cref="AudioInfo"/> struct describing the audio to decode.</param>
        /// <returns>A byte array representing the complete WAV file, or <c>null</c> if decoding fails.</returns>
        /// <remarks>
        /// This method serves as a robust fallback for formats not easily handled by direct streaming.
        /// Processing steps:
        ///  1) Read the raw audio data chunk from the source file.
        ///  2) Prepend a temporary WAV/RIFF header if the format is IMA ADPCM (required for FMOD decoding).
        ///  3) Create an in-memory FMOD Sound from the raw data.
        ///  4) Decode the sound to PCM by reading it into a temporary buffer.
        ///  5) Construct the final WAV file (Header + PCM Data) and return it.
        /// </remarks>
        public static byte[] GetDecodedWavBytes(FMOD.System coreSystem, object coreSystemLock, AudioInfo info)
        {
            Sound s = new Sound();
            Sound sub = new Sound();
            byte[] resultBytes = null;
            byte[] rawAudioData = null;
            GCHandle pinnedArray = default(GCHandle);

            try
            {
                // Step 1: Read the raw audio data chunk from the source file.
                if (info.DataLength > 0)
                {
                    using (FileStream fs = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        fs.Seek(info.FileOffset + info.DataOffset, SeekOrigin.Begin);
                        rawAudioData = new byte[info.DataLength];
                        fs.Read(rawAudioData, 0, (int)info.DataLength);
                    }
                }
                else
                {
                    return null;
                }

                // Step 2: Prepend a temporary WAV/RIFF header if the format is IMA ADPCM.
                // FMOD's createSound requires a header hint for certain raw compressed formats.
                bool isImaAdpcm = ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0;
                if (isImaAdpcm)
                {
                    rawAudioData = AddImaAdpcmHeader(rawAudioData, info.Channels, info.Frequency);
                }

                // Step 3: Create an in-memory FMOD Sound from the raw data.
                // We pin the array to get a stable pointer for the native FMOD API.
                pinnedArray = GCHandle.Alloc(rawAudioData, GCHandleType.Pinned);
                IntPtr ptrRawData = pinnedArray.AddrOfPinnedObject();

                uint lenBytes = 0;

                // Every native FMOD call below is taken under the shared lock so concurrent FMOD users
                // stay serialized, but the lock is released between calls. The managed work (format
                // assembly, chunk copying, WAV header build, byte-array assembly) runs outside the lock
                // so other callers are not blocked for the whole decode.
                CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                {
                    cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                    length = (uint)rawAudioData.Length
                };

                // Provide format hints if it's raw PCM data.
                if (!isImaAdpcm && info.Type == SOUND_TYPE.RAW)
                {
                    ex.defaultfrequency = info.Frequency;
                    ex.numchannels = info.Channels;
                    ex.format = info.Format != SOUND_FORMAT.NONE ? info.Format : SOUND_FORMAT.PCM16;
                }

                // Attempt primary creation method.
                // MODE.OPENONLY is mandatory for this in-memory stream: without it FMOD's readData
                // stops early (measured 47-98% of the declared PCM) even though the reported sound
                // length is correct, which would yield a truncated WAV.
                RESULT res;
                lock (coreSystemLock)
                {
                    res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);
                }

                // Fallback strategy for MPEG formats which may require CREATECOMPRESSEDSAMPLE.
                if (res != RESULT.OK && info.Type == SOUND_TYPE.MPEG)
                {
                    lock (coreSystemLock)
                    {
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATECOMPRESSEDSAMPLE | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);
                    }
                }

                // Final fallback for raw data if standard methods fail.
                if (res != RESULT.OK)
                {
                    ex.defaultfrequency = info.Frequency;
                    ex.numchannels = info.Channels;
                    ex.format = SOUND_FORMAT.PCM16;
                    lock (coreSystemLock)
                    {
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.OPENRAW | MODE.CREATESAMPLE | MODE.IGNORETAGS, ref ex, out s);
                    }
                }

                if (res != RESULT.OK)
                {
                    return null;
                }

                // Step 4: Decode the sound to PCM by reading it into a temporary buffer.
                // We extract the sub-sound to ensure we are targeting the playable audio.
                lock (coreSystemLock)
                {
                    s.getSubSound(0, out sub);
                }
                if (!sub.hasHandle())
                {
                    sub = s;
                }

                // Get final properties after decoding setup.
                float rate;
                int ch;
                lock (coreSystemLock)
                {
                    sub.getLength(out lenBytes, TIMEUNIT.PCMBYTES);
                    sub.getFormat(out _, out SOUND_FORMAT fmt, out ch, out int bits);
                    sub.getDefaults(out rate, out _);
                }

                int finalRate = (int)(rate < MIN_VALID_SAMPLE_RATE ? info.Frequency : rate);

                // Step 5: Construct the final WAV file (Header + PCM Data) and return it.
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] header = CreateWavHeader((int)lenBytes, finalRate, ch, 16, false);
                    ms.Write(header, 0, header.Length);

                    // Read decoded data in chunks to handle large files efficiently.
                    byte[] buf = new byte[AppConstants.BufferSizeMedium];
                    uint totalRead = 0;
                    uint read;
                    while (totalRead < lenBytes)
                    {
                        // Clamp the request to the remaining declared PCM bytes: an oversized request
                        // makes FMOD end the stream early with ERR_FILE_EOF and truncates the tail.
                        uint remaining = (uint)(lenBytes - totalRead);
                        if (remaining < (uint)buf.Length)
                        {
                            buf = new byte[remaining];
                        }

                        lock (coreSystemLock)
                        {
                            sub.readData(buf, out read);
                        }
                        if (read == 0)
                        {
                            break;
                        }
                        ms.Write(buf, 0, (int)read);
                        totalRead += read;
                    }

                    // A short read means FMOD could not deliver the PCM length it declared, which
                    // would produce a WAV whose header overstates the data chunk. Report the failure
                    // instead of returning a silently truncated file.
                    if (totalRead < lenBytes)
                    {
                        System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes: incomplete decode ({totalRead} of {lenBytes} PCM bytes) for '{info.Name}'.");
                        return null;
                    }
                    resultBytes = ms.ToArray();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes Error: {ex.Message}");
                return null;
            }
            finally
            {
                // Ensure native resources are released and the pinned memory is freed.
                lock (coreSystemLock)
                {
                    if (sub.hasHandle() && s.hasHandle() && sub.handle != s.handle)
                    {
                        // 'sub' is a borrowed child of 's' (from getSubSound); releasing it would free the parent's
                        // child twice, so only the wrapper handle is cleared. The owning 's' is released just below.
                        sub.clearHandle();
                    }
                    SafeRelease(ref s);
                }
                if (pinnedArray.IsAllocated)
                {
                    pinnedArray.Free();
                }
            }
            return resultBytes;
        }

        /// <summary>
        /// Constructs a temporary RIFF header for IMA ADPCM data, which is required for FMOD to decode it from memory.
        /// </summary>
        /// <param name="rawData">The raw IMA ADPCM byte data. Must not be <c>null</c>.</param>
        /// <param name="channels">The number of audio channels. Must be greater than zero.</param>
        /// <param name="frequency">The sample rate of the audio. Must be greater than zero.</param>
        /// <returns>A new byte array containing the WAV header followed by the raw data.</returns>
        public static byte[] AddImaAdpcmHeader(byte[] rawData, int channels, int frequency)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes(RIFF_SIGNATURE));
                bw.Write(36 + rawData.Length);
                bw.Write(Encoding.ASCII.GetBytes(WAVE_SIGNATURE));
                bw.Write(Encoding.ASCII.GetBytes(FMT_SIGNATURE));

                // Write the size of the fmt chunk.
                bw.Write(IMA_ADPCM_CHUNK_SIZE);

                // Write the audio format code (IMA ADPCM).
                bw.Write(WAV_FORMAT_IMA_ADPCM);

                bw.Write((ushort)channels);
                bw.Write(frequency);

                // Calculate Block Align and Byte Rate, which are standard for IMA ADPCM format.
                short blockAlign = (short)(IMA_ADPCM_BLOCK_SIZE_MONO * channels);
                int byteRate = (frequency * blockAlign) / IMA_ADPCM_SAMPLES_PER_BLOCK;

                bw.Write(byteRate);
                bw.Write(blockAlign);

                // Write extra format bytes required for IMA ADPCM specification.
                bw.Write((ushort)(IMA_ADPCM_BLOCK_HEADER_SIZE * channels));
                bw.Write((ushort)IMA_ADPCM_EXTRA_FMT_BYTES);
                bw.Write(IMA_ADPCM_SAMPLES_PER_BLOCK_HINT);

                bw.Write(Encoding.ASCII.GetBytes(DATA_SIGNATURE));
                bw.Write(rawData.Length);
                bw.Write(rawData);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Creates a standard 44-byte WAV header for PCM audio data.
        /// </summary>
        /// <param name="length">The length of the raw PCM data in bytes.</param>
        /// <param name="rate">The sample rate (e.g., 44100).</param>
        /// <param name="channels">The number of channels (1 for mono, 2 for stereo).</param>
        /// <param name="bits">The number of bits per sample (e.g., 16).</param>
        /// <param name="isFloat"><c>true</c> if the data is 32-bit floating point; otherwise, <c>false</c>.</param>
        /// <returns>A byte array containing the complete WAV header.</returns>
        public static byte[] CreateWavHeader(int length, int rate, int channels, int bits, bool isFloat)
        {
            return CreateWavHeader(length, rate, channels, bits, isFloat, null, null);
        }

        /// <summary>
        /// Creates a WAV header for PCM audio data, optionally carrying a single forward loop.
        /// </summary>
        /// <param name="length">The length of the raw PCM data in bytes.</param>
        /// <param name="rate">The sample rate (e.g., 44100).</param>
        /// <param name="channels">The number of channels (1 for mono, 2 for stereo).</param>
        /// <param name="bits">The number of bits per sample (e.g., 16).</param>
        /// <param name="isFloat"><c>true</c> if the data is 32-bit floating point; otherwise, <c>false</c>.</param>
        /// <param name="loopStartSample">The loop start point in PCM samples, or <c>null</c> for no loop.</param>
        /// <param name="loopEndSample">The loop end point in PCM samples, or <c>null</c> for no loop.</param>
        /// <returns>A byte array containing the complete WAV header, including a <c>smpl</c> chunk when a loop is supplied.</returns>
        /// <remarks>
        /// When both loop points are supplied, a 68-byte <c>smpl</c> chunk describing one forward loop is written
        /// between the <c>fmt </c> and <c>data</c> chunks and the RIFF size is adjusted accordingly. fsbankcl reads
        /// that chunk and re-emits the loop as an FSB5 sample-header type-3 flag, which is the only way to preserve
        /// loops across a rebuild because the tool exposes no loop-point option of its own.
        /// </remarks>
        public static byte[] CreateWavHeader(int length, int rate, int channels, int bits, bool isFloat, uint? loopStartSample, uint? loopEndSample)
        {
            bool hasLoop = loopStartSample.HasValue && loopEndSample.HasValue;
            int smplSize = hasLoop ? SMPL_CHUNK_TOTAL_SIZE : 0;

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                // Write RIFF chunk descriptor.
                bw.Write(Encoding.ASCII.GetBytes(RIFF_SIGNATURE));
                bw.Write(36 + smplSize + length);
                bw.Write(Encoding.ASCII.GetBytes(WAVE_SIGNATURE));

                // Write "fmt " sub-chunk.
                bw.Write(Encoding.ASCII.GetBytes(FMT_SIGNATURE));

                // Write sub-chunk size (16 for PCM).
                bw.Write(PCM_CHUNK_SIZE);

                // Write audio format (1 for PCM, 3 for Float).
                bw.Write((ushort)(isFloat ? WAV_FORMAT_FLOAT : WAV_FORMAT_PCM));

                bw.Write((short)channels);
                bw.Write(rate);

                // Calculate and write Byte Rate.
                bw.Write(rate * channels * bits / 8);

                // Calculate and write Block Align.
                bw.Write((short)(channels * bits / 8));

                bw.Write((short)bits);

                // Write the optional "smpl" sub-chunk describing a single forward loop.
                if (hasLoop)
                {
                    WriteSmplChunk(bw, rate, loopStartSample.Value, loopEndSample.Value);
                }

                // Write "data" sub-chunk.
                bw.Write(Encoding.ASCII.GetBytes(DATA_SIGNATURE));
                bw.Write(length);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Writes a <c>smpl</c> chunk describing a single forward loop into a WAV stream.
        /// </summary>
        /// <param name="bw">The writer positioned where the chunk must start. Must not be <c>null</c>.</param>
        /// <param name="rate">The sample rate used to derive the sample period.</param>
        /// <param name="loopStartSample">The loop start point in PCM samples.</param>
        /// <param name="loopEndSample">The loop end point in PCM samples.</param>
        private static void WriteSmplChunk(BinaryWriter bw, int rate, uint loopStartSample, uint loopEndSample)
        {
            int safeRate = rate > 0 ? rate : 1;

            bw.Write(Encoding.ASCII.GetBytes(SMPL_SIGNATURE));
            bw.Write(SMPL_CHUNK_DATA_SIZE);

            bw.Write(0u);                                              // manufacturer
            bw.Write(0u);                                              // product
            bw.Write((uint)(SMPL_NANOSECONDS_PER_SECOND / safeRate));  // sample period in nanoseconds
            bw.Write(SMPL_MIDI_UNITY_NOTE);                            // MIDI unity note
            bw.Write(0u);                                              // MIDI pitch fraction
            bw.Write(0u);                                              // SMPTE format
            bw.Write(0u);                                              // SMPTE offset
            bw.Write(SMPL_LOOP_COUNT);                                 // number of sample loops
            bw.Write(0u);                                              // sampler data

            // Single forward loop: cue point id, type, start, end, fraction, play count.
            bw.Write(0u);
            bw.Write(SMPL_FORWARD_LOOP_TYPE);
            bw.Write(loopStartSample);
            bw.Write(loopEndSample);
            bw.Write(0u);
            bw.Write(0u);
        }

        /// <summary>
        /// Re-writes a canonical 44-byte-header PCM WAV file so that it carries a <c>smpl</c> chunk for one loop.
        /// </summary>
        /// <param name="wavPath">The WAV file to update in place. Must not be <c>null</c>.</param>
        /// <param name="loopStartSample">The loop start point in PCM samples.</param>
        /// <param name="loopEndSample">The loop end point in PCM samples.</param>
        /// <returns><c>true</c> when the loop was written; <c>false</c> when the file is not a canonical WAV.</returns>
        /// <remarks>
        /// Replacement audio is decoded to a plain 44-byte-header WAV by the extraction service, which is outside
        /// this file's scope to change. This prepends a loop-aware header to that file instead, streaming the audio
        /// data through untouched so loops survive a file replacement the same way they survive the initial build.
        /// </remarks>
        public static bool ApplyLoopToWavFile(string wavPath, uint loopStartSample, uint loopEndSample)
        {
            if (string.IsNullOrEmpty(wavPath) || !File.Exists(wavPath))
            {
                return false;
            }

            string tempPath = wavPath + INJECT_TEMP_SUFFIX;
            try
            {
                byte[] header = new byte[CANONICAL_WAV_HEADER_SIZE];
                long fileLength;
                using (FileStream fs = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    fileLength = fs.Length;
                    if (fileLength < CANONICAL_WAV_HEADER_SIZE)
                    {
                        return false;
                    }

                    int read = fs.Read(header, 0, header.Length);
                    if (read < CANONICAL_WAV_HEADER_SIZE)
                    {
                        return false;
                    }
                }

                // Only touch the exact canonical layout produced by CreateWavHeader, so an unexpected file is left alone.
                if (Encoding.ASCII.GetString(header, 0, 4) != RIFF_SIGNATURE
                    || Encoding.ASCII.GetString(header, 8, 4) != WAVE_SIGNATURE
                    || Encoding.ASCII.GetString(header, 12, 4) != FMT_SIGNATURE
                    || Encoding.ASCII.GetString(header, 36, 4) != DATA_SIGNATURE)
                {
                    return false;
                }

                ushort formatCode = BitConverter.ToUInt16(header, 20);
                short channels = BitConverter.ToInt16(header, 22);
                int rate = BitConverter.ToInt32(header, 24);
                short bits = BitConverter.ToInt16(header, 34);
                int dataLength = BitConverter.ToInt32(header, 40);

                long actualDataLength = fileLength - CANONICAL_WAV_HEADER_SIZE;
                if (dataLength <= 0 || dataLength != actualDataLength)
                {
                    return false;
                }

                byte[] newHeader = CreateWavHeader(dataLength, rate, channels, bits, formatCode == WAV_FORMAT_FLOAT, loopStartSample, loopEndSample);

                using (FileStream src = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    dst.Write(newHeader, 0, newHeader.Length);
                    src.Seek(CANONICAL_WAV_HEADER_SIZE, SeekOrigin.Begin);
                    src.CopyTo(dst);
                }

                File.Copy(tempPath, wavPath, true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        #endregion

        #region File I/O Helpers

        /// <summary>
        /// Asynchronously reads the entire contents of a file into a byte array.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <returns>A task that represents the asynchronous read operation. The task result contains the file's contents as a byte array.</returns>
        /// <remarks>
        /// This wrapper ensures that <see cref="FileOptions.Asynchronous"/> is used, which is critical for
        /// achieving true non-blocking I/O in .NET Framework and maintaining UI responsiveness.
        /// </remarks>
        public static async Task<byte[]> ReadAllBytesAsync(string path)
        {
            // Use FileOptions.Asynchronous for true non-blocking I/O in .NET Framework 4.8.
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, FileOptions.Asynchronous))
            using (MemoryStream ms = new MemoryStream())
            {
                await fs.CopyToAsync(ms);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Asynchronously reads the entire contents of a file into a string using UTF-8 encoding.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <returns>A task that represents the asynchronous read operation. The task result contains the file's contents as a string.</returns>
        public static async Task<string> ReadAllTextAsync(string path)
        {
            // Use FileOptions.Asynchronous to maintain UI responsiveness during large file reads.
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, FileOptions.Asynchronous))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                return await sr.ReadToEndAsync();
            }
        }

        /// <summary>
        /// Asynchronously writes a string to a file using UTF-8 encoding, overwriting the file if it already exists.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <param name="contents">The string to write to the file. Can be <c>null</c> or empty.</param>
        /// <returns>A task that represents the asynchronous write operation.</returns>
        public static Task WriteAllTextAsync(string path, string contents)
        {
            byte[] encodedText = Encoding.UTF8.GetBytes(contents ?? string.Empty);
            return WriteAllBytesAsync(path, encodedText);
        }

        /// <summary>
        /// Asynchronously writes a byte array to a file, overwriting the file if it already exists.
        /// </summary>
        /// <param name="path">The full path to the file. Must not be <c>null</c>.</param>
        /// <param name="data">The byte array to write to the file. Must not be <c>null</c>.</param>
        /// <returns>A task that represents the asynchronous write operation.</returns>
        public static async Task WriteAllBytesAsync(string path, byte[] data)
        {
            // Use FileOptions.Asynchronous to ensure the UI thread is not blocked during write operations.
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeSmall, FileOptions.Asynchronous))
            {
                await fs.WriteAsync(data, 0, data.Length);
            }
        }

        #endregion

        #region String & Path Helpers

        /// <summary>
        /// Sanitizes a string field for CSV output by enclosing it in quotes if it contains special characters.
        /// </summary>
        /// <param name="s">The input string. Can be <c>null</c>.</param>
        /// <returns>The sanitized string, suitable for a CSV field.</returns>
        public static string SanitizeCsvField(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }

            // Check for commas, double quotes, or newlines which require the field to be quoted according to CSV standards.
            if (s.Contains(",") || s.Contains("\"") || s.Contains("\n") || s.Contains("\r"))
            {
                // Escape existing double quotes by replacing them with two double quotes ("").
                string escaped = s.Replace("\"", "\"\"");
                return $"\"{escaped}\"";
            }

            return s;
        }

        /// <summary>
        /// Sanitizes a string to be used as a valid file name by replacing illegal characters.
        /// </summary>
        /// <param name="name">The proposed file name. Can be <c>null</c> or empty.</param>
        /// <returns>A sanitized string that is safe to use as a file name.</returns>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return SANITIZATION_REPLACEMENT_CHAR.ToString();
            }

            // Replace common but invalid characters with their full-width equivalents for readability.
            string sanitized = name
                .Replace(':', '：').Replace('*', '＊').Replace('?', '？')
                .Replace('"', '＂').Replace('<', '〈').Replace('>', '〉')
                .Replace('|', '｜').Replace('/', '／').Replace('\\', '＼');

            // Replace any remaining invalid characters as defined by the OS with the replacement character.
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(sanitized.Length);
            foreach (char c in sanitized)
            {
                sb.Append(Array.IndexOf(invalidChars, c) != -1 ? SANITIZATION_REPLACEMENT_CHAR : c);
            }
            sanitized = sb.ToString();

            // Check against reserved OS file names (e.g., CON, PRN, LPT1).
            // If matched, prepend an underscore to make it valid.
            string nameWithoutExtension = Path.GetFileNameWithoutExtension(sanitized);
            if (FileSystemDefs.ReservedFileNames.Contains(nameWithoutExtension))
            {
                sanitized = SANITIZATION_REPLACEMENT_CHAR + sanitized;
            }
            return sanitized;
        }

        /// <summary>
        /// Contains definitions related to filesystem constraints.
        /// </summary>
        public static class FileSystemDefs
        {
            /// <summary>
            /// A set of reserved Windows file names that cannot be used as file or directory names.
            /// </summary>
            public static readonly HashSet<string> ReservedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
            };
        }

        #endregion
    }
}