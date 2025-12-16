using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static class Utilities
    {
        #region FMOD Helpers

        public static void CheckFmodResult(RESULT result)
        {
            if (result != RESULT.OK) throw new Exception($"FMOD Error [{result}]: {Error.String(result)}");
        }

        public static void SafeRelease(ref Sound sound)
        {
            if (sound.hasHandle())
            {
                sound.release();
                sound.clearHandle();
            }
        }

        /// <summary>
        /// Converts an FMOD GUID to its string representation.
        /// [Fixed] Handles cases where Data4 is not 8 bytes (e.g., int type) to prevent crashes.
        /// </summary>
        /// <param name="g">The FMOD.GUID to convert.</param>
        /// <returns>A string representation of the GUID.</returns>
        public static string GuidToString(FMOD.GUID g)
        {
            // 1. Get raw bytes from Data4.
            // Depending on the FMOD wrapper version, this might be int (4 bytes) or ulong (8 bytes).
            byte[] rawBytes = BitConverter.GetBytes(g.Data4);

            // 2. Prepare a safe 8-byte buffer (Standard GUID tail size).
            byte[] data4Bytes = new byte[8];

            // 3. Copy available bytes. If rawBytes is 4 bytes, the rest remains 0 (Padding).
            // This prevents the ArgumentException "Destination array was not long enough".
            Array.Copy(rawBytes, data4Bytes, Math.Min(rawBytes.Length, 8));

            if (BitConverter.IsLittleEndian)
            {
                Array.Reverse(data4Bytes);
            }

            // 4. Safely convert to string parts.
            // Now data4Bytes is guaranteed to be 8 bytes long.
            string part4 = BitConverter.ToString(data4Bytes, 0, 2).Replace("-", "");
            string part5 = BitConverter.ToString(data4Bytes, 2, 6).Replace("-", "");

            return $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{part4}-{part5}";
        }

        public static char GetFsbVersion(string path, long offset)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    fs.Seek(offset + 3, SeekOrigin.Begin);
                    int byteValue = fs.ReadByte();
                    return byteValue == -1 ? '\0' : (char)byteValue;
                }
            }
            catch { return '\0'; }
        }

        public static AudioInfo GetAudioInfo(Sound sub, int index, string path, long fsbChunkOffset)
        {
            var info = new AudioInfo { Index = index, SourcePath = path, FileOffset = fsbChunkOffset };
            sub.getName(out info.Name, 256);
            sub.getLength(out info.LengthMs, TIMEUNIT.MS);
            sub.getLength(out info.LengthPcm, TIMEUNIT.PCM);
            sub.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            sub.getDefaults(out float frequency, out _);
            info.Frequency = (int)frequency;
            sub.getLoopPoints(out info.LoopStart, TIMEUNIT.MS, out info.LoopEnd, TIMEUNIT.MS);
            sub.getMode(out info.Mode);
            sub.getLength(out info.DataLength, TIMEUNIT.RAWBYTES);

            var (dataOffset, dataLength) = ParseFsbHeaderAndGetSampleInfo(path, (uint)fsbChunkOffset, index);
            info.DataOffset = dataOffset;
            if (dataLength > 0) info.DataLength = dataLength;

            return info;
        }

        private static (uint, uint) ParseFsbHeaderAndGetSampleInfo(string filePath, uint fsbChunkOffset, int sampleIndex)
        {
            try
            {
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(fsbChunkOffset, SeekOrigin.Begin);
                    if (new string(br.ReadChars(4)) != FsbSpecs.SignatureFSB5) return (0, 0);

                    br.ReadInt32(); // Version
                    int numSamples = br.ReadInt32();
                    if (sampleIndex >= numSamples) return (0, 0);

                    uint sampleHeadersSize = br.ReadUInt32();
                    br.ReadUInt32(); // dataSize
                    uint headerVersion = br.ReadUInt32();

                    uint sampleHeaderEntrySize = (headerVersion == 0) ? (uint)FsbSpecs.SampleHeaderSize_Ver0 : (uint)FsbSpecs.SampleHeaderSize_Ver1;
                    uint sampleHeaderFieldsOffset = (headerVersion == 0) ? (uint)FsbSpecs.SampleDataOffset_Ver0 : (uint)FsbSpecs.SampleDataOffset_Ver1;

                    long sampleHeaderTableStart = fsbChunkOffset + FsbSpecs.HeaderSize_FSB5;
                    long sampleHeaderOffset = sampleHeaderTableStart + (sampleHeaderEntrySize * sampleIndex);
                    if (sampleHeaderOffset >= fs.Length) return (0, 0);

                    fs.Seek(sampleHeaderOffset + sampleHeaderFieldsOffset, SeekOrigin.Begin);

                    uint sampleDataOffset = br.ReadUInt32();
                    uint sampleDataLength = br.ReadUInt32();

                    uint dataSectionStart = (uint)(sampleHeaderTableStart + sampleHeadersSize);
                    uint dataOffsetInFsb = (dataSectionStart - fsbChunkOffset) + sampleDataOffset;

                    if (fsbChunkOffset + dataOffsetInFsb + sampleDataLength > fs.Length) return (0, 0);

                    return (dataOffsetInFsb, sampleDataLength);
                }
            }
            catch { return (0, 0); }
        }

        // WavHeaderInfo 구조체는 GetDecodedWavBytes 내부에서만 사용되므로 private으로 유지합니다.
        private struct WavHeaderInfo
        {
            public int length, rate, channels, bits;
            public bool isFloat;
        }

        public static byte[] GetDecodedWavBytes(FMOD.System coreSystem, object coreSystemLock, AudioInfo info)
        {
            Sound s = new Sound();
            Sound sub = new Sound();
            byte[] resultBytes = null;
            byte[] rawAudioData = null;
            GCHandle pinnedArray = default(GCHandle);

            try
            {
                if (info.DataLength > 0)
                {
                    using (FileStream fs = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        fs.Seek(info.FileOffset + info.DataOffset, SeekOrigin.Begin);
                        rawAudioData = new byte[info.DataLength];
                        fs.Read(rawAudioData, 0, (int)info.DataLength);
                    }
                }
                else return null;

                bool isImaAdpcm = ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0;
                if (isImaAdpcm)
                {
                    rawAudioData = AddImaAdpcmHeader(rawAudioData, info.Channels, info.Frequency);
                }

                pinnedArray = GCHandle.Alloc(rawAudioData, GCHandleType.Pinned);
                IntPtr ptrRawData = pinnedArray.AddrOfPinnedObject();

                WavHeaderInfo headerInfo;
                uint lenBytes = 0;

                lock (coreSystemLock)
                {
                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                    {
                        cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                        length = (uint)rawAudioData.Length
                    };

                    if (!isImaAdpcm && info.Type == SOUND_TYPE.RAW)
                    {
                        ex.defaultfrequency = info.Frequency;
                        ex.numchannels = info.Channels;
                        ex.format = info.Format != SOUND_FORMAT.NONE ? info.Format : SOUND_FORMAT.PCM16;
                    }

                    RESULT res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATESTREAM | MODE.IGNORETAGS, ref ex, out s);

                    if (res != RESULT.OK && info.Type == SOUND_TYPE.MPEG)
                    {
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATECOMPRESSEDSAMPLE | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);
                    }

                    if (res != RESULT.OK)
                    {
                        ex.defaultfrequency = info.Frequency;
                        ex.numchannels = info.Channels;
                        ex.format = SOUND_FORMAT.PCM16;
                        res = coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.OPENRAW | MODE.CREATESAMPLE | MODE.IGNORETAGS, ref ex, out s);
                    }

                    if (res != RESULT.OK) return null;

                    s.getSubSound(0, out sub);
                    if (!sub.hasHandle()) sub = s;

                    sub.getLength(out lenBytes, TIMEUNIT.PCMBYTES);
                    sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                    sub.getDefaults(out float rate, out _);

                    headerInfo = new WavHeaderInfo { length = (int)lenBytes, rate = (int)(rate < 100 ? info.Frequency : rate), channels = ch, bits = 16, isFloat = false };
                }

                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] header = CreateWavHeader(headerInfo.length, headerInfo.rate, headerInfo.channels, headerInfo.bits, headerInfo.isFloat);
                    ms.Write(header, 0, header.Length);

                    byte[] buf = new byte[16384];
                    uint totalRead = 0;
                    uint read;

                    while (totalRead < lenBytes)
                    {
                        lock (coreSystemLock)
                        {
                            if (!sub.hasHandle()) { read = 0; break; }
                            sub.seekData(totalRead);
                            sub.readData(buf, out read);
                        }

                        if (read == 0) break;
                        ms.Write(buf, 0, (int)read);
                        totalRead += read;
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
                lock (coreSystemLock)
                {
                    if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                    SafeRelease(ref s);
                }
                if (pinnedArray.IsAllocated) pinnedArray.Free();
            }
            return resultBytes;
        }

        public static byte[] AddImaAdpcmHeader(byte[] rawData, int channels, int frequency)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + rawData.Length);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(20);
                bw.Write((ushort)0x0069);
                bw.Write((ushort)channels);
                bw.Write(frequency);
                short blockAlign = (short)(36 * channels);
                int byteRate = (frequency * blockAlign) / 64;
                bw.Write(byteRate);
                bw.Write(blockAlign);
                bw.Write((ushort)4);
                bw.Write((ushort)2);
                bw.Write((ushort)0x0040);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(rawData.Length);
                bw.Write(rawData);
                return ms.ToArray();
            }
        }

        public static byte[] CreateWavHeader(int length, int rate, int channels, int bits, bool isFloat)
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + length);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((ushort)(isFloat ? 3 : 1));
                bw.Write((short)channels);
                bw.Write(rate);
                bw.Write(rate * channels * bits / 8);
                bw.Write((short)(channels * bits / 8));
                bw.Write((short)bits);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(length);
                return ms.ToArray();
            }
        }

        #endregion

        #region Async File I/O Helpers

        public static async Task<byte[]> ReadAllBytesAsync(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            using (MemoryStream ms = new MemoryStream())
            {
                await fs.CopyToAsync(ms);
                return ms.ToArray();
            }
        }

        public static async Task<string> ReadAllTextAsync(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                return await sr.ReadToEndAsync();
            }
        }

        public static Task WriteAllTextAsync(string path, string contents)
        {
            byte[] encodedText = Encoding.UTF8.GetBytes(contents);
            return WriteAllBytesAsync(path, encodedText);
        }

        public static async Task WriteAllBytesAsync(string path, byte[] data)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
            {
                await fs.WriteAsync(data, 0, data.Length);
            }
        }

        #endregion

        #region String & File Manipulation

        public static string SanitizeCsvField(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Contains(",") ? $"\"{s}\"" : s;
        }

        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "_";

            string sanitized = name
                .Replace(':', '：')
                .Replace('*', '＊')
                .Replace('?', '？')
                .Replace('"', '＂')
                .Replace('<', '〈')
                .Replace('>', '〉')
                .Replace('|', '｜')
                .Replace('/', '／')
                .Replace('\\', '＼');

            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(sanitized.Length);

            foreach (char c in sanitized)
            {
                sb.Append(Array.IndexOf(invalidChars, c) != -1 ? '_' : c);
            }

            sanitized = sb.ToString();

            string nameWithoutExtension = Path.GetFileNameWithoutExtension(sanitized);
            if (FileSystemDefs.ReservedFileNames.Contains(nameWithoutExtension))
            {
                sanitized = "_" + sanitized;
            }
            return sanitized;
        }

        #endregion
    }

    public static class FileSystemDefs
    {
        public static readonly HashSet<string> ReservedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };
    }
}