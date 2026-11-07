/**
 * @file Utilities.FsbLoops.cs
 * @brief Partial of the Utilities helper class: legacy FSB3/4 loop injection.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. fsbankcl does not carry the loop points of the source WAV files
 * into a rebuilt FSB3/4 container, so a rebuilt bank would lose every loop the source had. This patches the loop
 * fields of the freshly built sample headers in place: the start/end pair and the LOOP_NORMAL flag. The file size is
 * never changed, so the caller's size accounting stays valid.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-07
 */

using System;
using System.IO;
using System.Text;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Legacy FSB Loop Injection

        /// <summary>
        /// Per-sample mode bit (FSOUND_LOOP_NORMAL) marking a forward loop.
        /// </summary>
        private const uint LEGACY_MODE_LOOP_NORMAL = 0x00000002;

        /// <summary>
        /// Per-sample mode bit (FSOUND_LOOP_OFF) marking a non-looping sample.
        /// </summary>
        private const uint LEGACY_MODE_LOOP_OFF = 0x00000001;

        /// <summary>
        /// Writes the requested loop points into the sample headers of a rebuilt FSB3/4 container.
        /// </summary>
        /// <param name="fsbPath">The rebuilt container to patch in place. Must not be <c>null</c>.</param>
        /// <param name="loops">The per-sub-sound loop state, indexed by sub-sound. Can be <c>null</c>.</param>
        /// <returns>The number of sub-sounds whose loop state was updated.</returns>
        /// <remarks>
        /// A loop end that reaches past the sample count is clamped to the last sample, and a loop whose start is not
        /// before its end is dropped, so the container never carries a loop outside its own audio. The declared
        /// sample-header stride is honoured for every entry, which keeps the walk correct for both 0x40 (FSB2/3.0)
        /// and 0x50 (FSB3.1/4) layouts.
        /// </remarks>
        public static int InjectLegacyLoops(string fsbPath, Fsb5LoopInfo[] loops)
        {
            if (string.IsNullOrEmpty(fsbPath) || loops == null || loops.Length == 0 || !File.Exists(fsbPath))
            {
                return 0;
            }

            int patched = 0;
            try
            {
                using (FileStream fs = new FileStream(fsbPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                using (BinaryReader reader = new BinaryReader(fs, Encoding.ASCII, true))
                using (BinaryWriter writer = new BinaryWriter(fs, Encoding.ASCII, true))
                {
                    if (fs.Length < 8)
                    {
                        return 0;
                    }

                    byte[] probe = reader.ReadBytes(4);
                    if (probe.Length < 4
                        || probe[0] != 'F' || probe[1] != 'S' || probe[2] != 'B'
                        || (probe[3] != '3' && probe[3] != '4'))
                    {
                        return 0;
                    }

                    char version = (char)probe[3];
                    int baseHeaderSize = version == '3' ? FsbSpecs.HeaderSize_FSB3 : FsbSpecs.HeaderSize_FSB4;

                    fs.Seek(0x04, SeekOrigin.Begin);
                    int numSamples = reader.ReadInt32();
                    int sampleHeadersSize = reader.ReadInt32();

                    if (numSamples <= 0 || numSamples > (1 << 20) || sampleHeadersSize < 0x40)
                    {
                        return 0;
                    }

                    long tableStart = baseHeaderSize;
                    long tableEnd = tableStart + sampleHeadersSize;
                    if (tableEnd > fs.Length)
                    {
                        return 0;
                    }

                    long entry = tableStart;
                    for (int i = 0; i < numSamples; i++)
                    {
                        if (entry + 0x40 > tableEnd)
                        {
                            break;
                        }

                        fs.Seek(entry, SeekOrigin.Begin);
                        ushort stride = reader.ReadUInt16();
                        if (stride < 0x40 || entry + stride > tableEnd)
                        {
                            break;
                        }

                        if (i < loops.Length && loops[i].HasLoop)
                        {
                            fs.Seek(entry + 0x20, SeekOrigin.Begin);
                            uint lengthSamples = reader.ReadUInt32();

                            uint start = loops[i].LoopStartSample;
                            uint end = loops[i].LoopEndSample;
                            if (lengthSamples > 0 && end >= lengthSamples)
                            {
                                end = lengthSamples - 1;
                            }

                            if (start < end)
                            {
                                fs.Seek(entry + 0x28, SeekOrigin.Begin);
                                writer.Write(start);
                                writer.Write(end);

                                fs.Seek(entry + 0x30, SeekOrigin.Begin);
                                uint mode = reader.ReadUInt32();
                                mode |= LEGACY_MODE_LOOP_NORMAL;
                                mode &= ~LEGACY_MODE_LOOP_OFF;
                                fs.Seek(entry + 0x30, SeekOrigin.Begin);
                                writer.Write(mode);
                                writer.Flush();
                                patched++;
                            }
                        }

                        entry += stride;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"InjectLegacyLoops: failed to patch '{fsbPath}': {ex.Message}");
                return patched;
            }

            return patched;
        }

        #endregion
    }
}
