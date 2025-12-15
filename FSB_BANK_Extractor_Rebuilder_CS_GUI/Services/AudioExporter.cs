using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using FMOD;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        /// <summary>
        /// Determines the relative sub-path for an extracted file based on its position in the tree.
        /// </summary>
        /// <param name="audioNode">The TreeNode representing the audio file being extracted.</param>
        /// <returns>A relative path string for the extraction directory.</returns>
        private string GetExtractionSubPath(TreeNode audioNode)
        {
            if (audioNode?.Parent == null || !(audioNode.Tag is NodeData))
            {
                return "Uncategorized";
            }

            var parentNode = audioNode.Parent;
            var parentData = parentNode.Tag as NodeData;

            // This case handles a root node (e.g., a standalone .fsb).
            if (parentNode.Parent == null)
            {
                string rootFileName = parentData.ExtraInfo as string;
                return FileHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(rootFileName));
            }
            // This case handles an intermediate FSB node inside a .bank file.
            else
            {
                var grandparentNode = parentNode.Parent;
                var grandparentData = grandparentNode.Tag as NodeData;

                string bankFileName = grandparentData.ExtraInfo as string;
                string fsbNodeName = parentNode.Text;

                return Path.Combine(
                    FileHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(bankFileName)),
                    FileHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(fsbNodeName))
                );
            }
        }

        /// <summary>
        /// Reads audio data from FMOD and writes it to a standard WAV file.
        /// This method has been updated to use a stream-based copy to avoid loading the entire file into RAM,
        /// and it opens/closes FMOD Sound handles per file to prevent internal memory leaks.
        /// It now also includes special handling and clear progress reporting for legacy formats to ensure reliable extraction.
        /// The original, efficient FSB5 streaming logic is preserved without modification.
        /// </summary>
        private async Task<long> ExtractSingleWavAsync(AudioInfo info, string outputPath, Action<string, int> progressReporter = null)
        {
            // The caller (PerformExtraction or SetupWorkspace) is already running on a background thread.
            // Keeping this synchronous to the caller ensures strictly sequential processing for Rebuild, preventing RAM spikes.

            long bytesWritten = 0;
            Sound s = new Sound();
            Sound sub = new Sound();
            bool streamSuccess = false;

            // Determine if the audio format requires a fallback to in-memory decoding.
            // For certain legacy formats (like MPEG or IMA ADPCM in FSB3/4), FMOD's streaming from a file offset can be unreliable.
            // This check forces a more robust in-memory decoding path for these specific cases, bypassing the streaming attempt.
            bool useInMemoryFallback = false;
            if (info.Type == SOUND_TYPE.MPEG || ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                useInMemoryFallback = true;
            }

            // 1. Attempt to extract using standard streaming for best memory efficiency if the format is not a known legacy type.
            // This is the original, unmodified logic for FSB5 formats.
            if (!useInMemoryFallback)
            {
                try
                {
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };

                        // Use MODE.CREATESTREAM for low memory usage.
                        RESULT res = _coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);

                        if (res == RESULT.OK)
                        {
                            s.getNumSubSounds(out int num);
                            if (info.Index < num) s.getSubSound(info.Index, out sub);
                            else sub = s;

                            sub.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                            sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                            sub.getDefaults(out float rate, out _);

                            if (rate < 100) rate = info.Frequency;

                            using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
                            {
                                byte[] header = CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                                fs.Write(header, 0, header.Length);

                                sub.seekData(0);
                                byte[] buf = new byte[16384]; // Use a small 16KB buffer for streaming.
                                uint totalRead = 0;

                                while (totalRead < lenBytes)
                                {
                                    sub.readData(buf, out uint read);
                                    if (read == 0) break;
                                    fs.Write(buf, 0, (int)read);
                                    totalRead += read;
                                }
                                bytesWritten = fs.Length;
                            }
                            streamSuccess = true;
                        }
                    }
                }
                catch
                {
                    streamSuccess = false;
                }
                finally
                {
                    // Clean up FMOD handles immediately to free resources.
                    lock (_coreSystemLock)
                    {
                        if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                        SafeRelease(ref s);
                    }
                }
            }

            // 2. If streaming was not attempted (due to legacy format) or failed, use an in-memory decoding method.
            // This is necessary for compatibility with legacy formats (e.g., FSB3/4) but uses more RAM.
            if (!streamSuccess)
            {
                // Delegate to a helper method that handles GCHandle pinning and memory streams.
                await Task.Run(() =>
                {
                    try
                    {
                        // Report that in-memory decoding is starting for the legacy format, mimicking detailed progress.
                        progressReporter?.Invoke("Decoding legacy format...", 30);

                        // This loads the entire decoded file into RAM before writing to disk.
                        byte[] wavData = GetDecodedWavBytes(info);

                        // Report that decoding is complete and file writing is starting.
                        progressReporter?.Invoke($"Writing {wavData?.Length / 1024.0:F1} KB to disk...", 80);

                        if (wavData != null)
                        {
                            using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
                            {
                                fs.Write(wavData, 0, wavData.Length);
                                bytesWritten = fs.Length;
                            }
                        }
                    }
                    catch { bytesWritten = -1; }
                });
            }

            // Report final completion for this specific file.
            progressReporter?.Invoke("Complete", 100);

            // Throw an exception to log the failure if both methods fail to produce a file.
            if (bytesWritten <= 0 && !streamSuccess)
            {
                throw new Exception($"Failed to extract audio: {info.Name}");
            }

            return bytesWritten;
        }

        /// <summary>
        /// Decodes the audio data to a WAV format in memory using FMOD.
        /// This method uses a GCHandle to pin the source byte array in memory, preventing potential AccessViolationExceptions during garbage collection.
        /// </summary>
        private byte[] GetDecodedWavBytes(AudioInfo info)
        {
            Sound s = new Sound();
            Sound sub = new Sound();
            byte[] resultBytes = null;
            byte[] rawAudioData = null;
            // Define a handle to pin the byte array in memory.
            GCHandle pinnedArray = default(GCHandle);

            try
            {
                // 1. Read Raw Data.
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

                // 2. Pre-process Data (Header check).
                bool isImaAdpcm = ((uint)info.Mode & 0x00400000) != 0;
                if (isImaAdpcm)
                {
                    rawAudioData = AddImaAdpcmHeader(rawAudioData, info.Channels, info.Frequency);
                }

                // Pin the array in memory so GC doesn't move it while FMOD reads it.
                pinnedArray = GCHandle.Alloc(rawAudioData, GCHandleType.Pinned);
                IntPtr ptrRawData = pinnedArray.AddrOfPinnedObject();

                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                    {
                        cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                        length = (uint)rawAudioData.Length
                    };

                    // 3. Open as Memory File.
                    // Use OPENMEMORY_POINT to force FMOD to use our pinned buffer directly (safer with pinning).
                    RESULT res = _coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATESTREAM | MODE.IGNORETAGS, ref ex, out s);

                    if (res != RESULT.OK && info.Type == SOUND_TYPE.MPEG)
                    {
                        res = _coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.CREATECOMPRESSEDSAMPLE | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);
                    }

                    if (res != RESULT.OK)
                    {
                        ex.defaultfrequency = info.Frequency;
                        ex.numchannels = info.Channels;
                        ex.format = SOUND_FORMAT.PCM16;
                        res = _coreSystem.createSound(ptrRawData, MODE.OPENMEMORY_POINT | MODE.OPENRAW | MODE.CREATESAMPLE | MODE.IGNORETAGS, ref ex, out s);
                    }

                    if (res != RESULT.OK) return null; // Decoding failed

                    // 4. Decode to PCM WAV.
                    s.getSubSound(0, out sub);
                    if (!sub.hasHandle()) sub = s;

                    sub.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                    sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                    sub.getDefaults(out float rate, out _);

                    if (rate < 100) rate = info.Frequency;

                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] header = CreateWavHeader((int)lenBytes, (int)rate, ch, 16, false);
                        ms.Write(header, 0, header.Length);

                        sub.seekData(0);
                        byte[] buf = new byte[16384];
                        uint totalRead = 0;
                        int safety = 0;

                        // Loop reading data.
                        while (totalRead < lenBytes && safety++ < 10000)
                        {
                            sub.readData(buf, out uint read);
                            if (read == 0) break;
                            ms.Write(buf, 0, (int)read);
                            totalRead += read;
                        }
                        resultBytes = ms.ToArray();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"GetDecodedWavBytes Error: {ex.Message}");
                return null;
            }
            finally
            {
                lock (_coreSystemLock)
                {
                    if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                    SafeRelease(ref s);
                }

                // Always unpin the memory when done.
                if (pinnedArray.IsAllocated) pinnedArray.Free();
            }
            return resultBytes;
        }

        /// <summary>
        /// Wraps raw IMA ADPCM data with a valid RIFF WAV header (Xbox ADPCM style 0x0069).
        /// This creates a valid .wav file in memory.
        /// </summary>
        private byte[] AddImaAdpcmHeader(byte[] rawData, int channels, int frequency)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                // 1. RIFF Chunk
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + rawData.Length); // File Size - 8
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));

                // 2. fmt Chunk
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(20); // Chunk Size (Extra size 포함)

                // FormatTag: 0x0069 (Xbox ADPCM - most common in FSB), or 0x0011 (Standard IMA)
                // FMOD usually handles 0x0069 well for legacy game audio.
                bw.Write((ushort)0x0069);
                bw.Write((ushort)channels);
                bw.Write(frequency);

                // BlockAlign calculation for Xbox ADPCM: 36 * channels
                short blockAlign = (short)(36 * channels);
                int byteRate = (frequency * blockAlign) / 64; // Approximation

                bw.Write(byteRate);
                bw.Write(blockAlign);
                bw.Write((ushort)4); // BitsPerSample (ADPCM is 4-bit)
                bw.Write((ushort)2); // Extra Size
                bw.Write((ushort)0x0040); // SamplesPerBlock (64) for Xbox ADPCM

                // 3. data Chunk
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(rawData.Length);
                bw.Write(rawData);

                return ms.ToArray();
            }
        }

        /// <summary>
        /// Creates a valid WAV file header based on the provided audio format properties.
        /// </summary>
        /// <param name="length">The length of the raw audio data in bytes.</param>
        /// <param name="rate">The sample rate (e.g., 44100).</param>
        /// <param name="channels">The number of audio channels.</param>
        /// <param name="bits">The number of bits per sample.</param>
        /// <param name="isFloat">A boolean indicating if the audio format is floating-point.</param>
        /// <returns>A byte array containing the WAV header.</returns>
        private byte[] CreateWavHeader(int length, int rate, int channels, int bits, bool isFloat)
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
    }
}


