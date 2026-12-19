/**
 * @file Utilities.Xma.cs
 * @brief Partial of the Utilities helper class: managed XMA1/XMA2 decoding.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. XMA is the Xbox 360 audio codec: a WMA Pro core
 * wrapped in 2048-byte packets. The bundled FMOD build on Windows cannot decode it, so the decoder is
 * ported here from FFmpeg's wmaprodec.c (LGPL-2.1-or-later, LICENSES\FFMPEG_XMA_LICENSE.txt) using
 * echo000's xma2-rs Rust port (LGPL-2.1, LICENSES\XMA2_RS_LICENSE.txt) as the reference. Only the
 * features XMA uses are implemented: 512 samples per frame, decode flags 0x10d6,
 * one or two channels per stream and the XMA packet header. XMA1 and XMA2 differ only in the first six
 * header bits; every other step is shared.
 *
 * The tables are in <c>Utilities.XmaTables.cs</c>.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-15
 */

using System;
using System.Collections.Generic;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region XMA Decoding

        #region Public WAV Decode Entry
        /// <summary>
        /// Decodes an XMA1/XMA2 sub-sound into a PCM16 WAV.
        /// </summary>
        /// <param name="info">The sub-sound to decode; supplies the payload window, channel count, rate
        /// and <see cref="AudioInfo.XmaVersion"/>.</param>
        /// <returns>The complete WAV file, or <c>null</c> when the payload cannot be decoded.</returns>
        public static byte[] TryDecodeXmaToWav(AudioInfo info)
        {
            byte[] payload = ReadContainerPayload(info);
            if (payload == null || payload.Length < 4)
            {
                return null;
            }

            int channels = info.Channels;
            if (channels < 1 || channels > 8)
            {
                return null;
            }

            int version = info.XmaVersion;
            if (version != 1 && version != 2)
            {
                version = 2;
            }

            try
            {
                var decoder = new XmaDecoder(version == 1, info.Frequency, channels, info.LengthPcm);
                float[][] planar = decoder.Decode(payload);
                if (planar == null || planar.Length == 0)
                {
                    return null;
                }

                int frames = planar[0].Length;
                for (int channel = 1; channel < planar.Length; channel++)
                {
                    frames = Math.Min(frames, planar[channel].Length);
                }

                if (info.LengthPcm > 0 && info.LengthPcm < frames)
                {
                    frames = (int)info.LengthPcm;
                }

                if (frames <= 0 || frames > int.MaxValue / (channels * 2L))
                {
                    return null;
                }

                int bytes = frames * channels * 2;
                int rate = info.Frequency > 0 ? info.Frequency : 48000;

                // Keep the container's loop points so a rebuilt XMA sound still loops.
                ResolveWavLoopSamples(info, frames, out uint? loopStart, out uint? loopEnd);
                byte[] header = CreateWavHeader(bytes, rate, channels, 16, false, loopStart, loopEnd);
                byte[] wav = new byte[header.Length + bytes];
                Buffer.BlockCopy(header, 0, wav, 0, header.Length);

                int offset = header.Length;
                for (int frame = 0; frame < frames; frame++)
                {
                    for (int channel = 0; channel < channels; channel++)
                    {
                        float value = planar[channel][frame] * 32768.0f;
                        int sample = (int)Math.Round(value);
                        if (sample > short.MaxValue) sample = short.MaxValue;
                        if (sample < short.MinValue) sample = short.MinValue;
                        wav[offset++] = (byte)(sample & 0xFF);
                        wav[offset++] = (byte)((sample >> 8) & 0xFF);
                    }
                }

                return wav;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"XMA: decode failed for '{info.Name}': {ex.Message}");
                return null;
            }
        }

        #endregion
        #region Bit Reader & Writer
        /// <summary>
        /// MSB-first bit reader matching FFmpeg's GetBitContext semantics.
        /// </summary>
        private sealed class XmaBitReader
        {
            private readonly byte[] _buffer;
            private readonly long _sizeBits;
            private long _position;

            /// <summary>
            /// Set by <c>ShowBits</c> when a read needs a byte at or past the end of the backing array, not the
            /// logical bit size the reader was constructed with. Only the packet-level readers are tested for it:
            /// <c>FinishPacketStep</c> marks the packet as lost when the flag is set. The frame-reservoir reader is
            /// built over the full 32 KB <c>XmaBitWriter</c> buffer, so a frame read past its saved bits stays inside
            /// the array and decodes the zero fill of the unused tail; its flag is never consulted.
            /// </summary>
            public bool Truncated { get; private set; }

            public XmaBitReader(byte[] buffer, long sizeBits)
            {
                _buffer = buffer;
                _sizeBits = sizeBits;
                _position = 0;
            }

            public long BitsCount => _position;

            public long BitsLeft => _sizeBits - _position;

            public void Skip(long bits)
            {
                _position += bits;
            }

            public uint ShowBits(int count)
            {
                if (count <= 0)
                {
                    return 0;
                }

                long bytePosition = _position >> 3;
                int bit = (int)(_position & 7);

                // Only the bytes this read actually needs are required to be present; ShowBits always loads eight so
                // one shift expression covers any count, which would otherwise flag a fully valid read within the last
                // few bytes of a packet as truncated.
                long lastNeededByte = bytePosition + ((bit + count - 1) >> 3);
                if (lastNeededByte >= _buffer.Length)
                {
                    Truncated = true;
                }

                ulong value = 0;
                for (int i = 0; i < 8; i++)
                {
                    long index = bytePosition + i;
                    value = (value << 8) | (index >= 0 && index < _buffer.Length ? _buffer[index] : (byte)0);
                }

                return (uint)((value << bit) >> (64 - count));
            }

            public uint GetBits(int count)
            {
                uint value = ShowBits(count);
                _position += count;
                return value;
            }

            public bool GetBits1()
            {
                return GetBits(1) != 0;
            }

            public int GetSignedBits(int count)
            {
                int value = (int)GetBits(count);
                return (value << (32 - count)) >> (32 - count);
            }
        }

        /// <summary>
        /// MSB-first bit writer used for the frame bit reservoir.
        /// </summary>
        private sealed class XmaBitWriter
        {
            private readonly byte[] _buffer = new byte[XmaStreamDecoder.MaxFrameSize];
            private int _bits;

            public int BitsCount => _bits;

            public byte[] Buffer => _buffer;

            public void Reset()
            {
                _bits = 0;
                Array.Clear(_buffer, 0, _buffer.Length);
            }

            public void PutBits(int count, uint value)
            {
                for (int i = count - 1; i >= 0; i--)
                {
                    int bit = (int)((value >> i) & 1);
                    int byteIndex = _bits >> 3;
                    if (byteIndex >= 0 && byteIndex < _buffer.Length)
                    {
                        _buffer[byteIndex] |= (byte)(bit << (7 - (_bits & 7)));
                    }

                    _bits++;
                }
            }

            public void CopyBits(byte[] source, long sourceBit, int count)
            {
                int remaining = count;
                long position = sourceBit;
                while (remaining > 0)
                {
                    int chunk = Math.Min(remaining, 24);
                    long byteIndex = position >> 3;
                    int bit = (int)(position & 7);
                    ulong value = 0;
                    for (int i = 0; i < 5; i++)
                    {
                        long index = byteIndex + i;
                        value = (value << 8) | (byte)(index >= 0 && index < source.Length ? source[index] : 0);
                    }

                    uint bits = (uint)((value << bit) >> (40 - chunk));
                    PutBits(chunk, bits);
                    position += chunk;
                    remaining -= chunk;
                }
            }
        }

        #endregion
        #region VLC Huffman Decoding
        /// <summary>
        /// Canonical prefix-code decoder matching FFmpeg's VLC tables.
        /// </summary>
        private sealed class XmaVlc
        {
            private const int LutBits = 10;

            private readonly uint[] _starts;
            private readonly byte[] _lengths;
            private readonly int[] _symbols;
            private readonly int[] _lutSymbols;
            private readonly byte[] _lutLengths;

            public XmaVlc(ushort[] symbols, byte[] lengths, int offset)
                : this(ToIntArray(symbols), lengths, offset)
            {
            }

            private static int[] ToIntArray(ushort[] values)
            {
                int[] result = new int[values.Length];
                for (int i = 0; i < values.Length; i++)
                {
                    result[i] = values[i];
                }

                return result;
            }

            public XmaVlc(int[] symbols, byte[] lengths, int offset)
            {
                int count = symbols.Length;
                _starts = new uint[count];
                _lengths = new byte[count];
                _symbols = new int[count];

                ulong code = 0;
                for (int i = 0; i < count; i++)
                {
                    int length = lengths[i];
                    _starts[i] = (uint)code;
                    _lengths[i] = lengths[i];
                    _symbols[i] = symbols[i] + offset;
                    code += 1UL << (32 - length);
                }

                _lutSymbols = new int[1 << LutBits];
                _lutLengths = new byte[1 << LutBits];
                for (int i = 0; i < count; i++)
                {
                    if (_lengths[i] <= LutBits)
                    {
                        uint start = _starts[i] >> (32 - LutBits);
                        int entries = 1 << (LutBits - _lengths[i]);
                        for (int j = 0; j < entries; j++)
                        {
                            int index = (int)(start + (uint)j);
                            if (index >= 0 && index < _lutSymbols.Length)
                            {
                                _lutSymbols[index] = _symbols[i];
                                _lutLengths[index] = _lengths[i];
                            }
                        }
                    }
                }
            }

            public int Get(XmaBitReader reader)
            {
                uint peek = reader.ShowBits(32);
                int lutIndex = (int)(peek >> (32 - LutBits));
                int symbol = _lutSymbols[lutIndex];
                int length = _lutLengths[lutIndex];
                if (length != 0)
                {
                    reader.Skip(length);
                    return symbol;
                }

                int index = FindInterval(peek);
                if (index < 0)
                {
                    reader.Skip(1);
                    return 0;
                }

                reader.Skip(_lengths[index]);
                return _symbols[index];
            }

            private int FindInterval(uint value)
            {
                int low = 0;
                int high = _starts.Length - 1;
                int result = -1;
                while (low <= high)
                {
                    int middle = (low + high) >> 1;
                    if (_starts[middle] <= value)
                    {
                        result = middle;
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle - 1;
                    }
                }

                return result;
            }
        }

        #endregion
        #region IMDCT Helper
        /// <summary>
        /// Naive half-length inverse MDCT matching FFmpeg's inverse transform.
        /// </summary>
        private sealed class XmaImdct
        {
            private readonly Dictionary<int, double[]> _cosines = new Dictionary<int, double[]>();

            private double[] GetTable(int n)
            {
                double[] table;
                if (!_cosines.TryGetValue(n, out table))
                {
                    table = new double[8 * n];
                    for (int k = 0; k < table.Length; k++)
                    {
                        table[k] = Math.Cos(k * Math.PI / (4.0 * n));
                    }

                    _cosines[n] = table;
                }

                return table;
            }

            public void ImdctHalf(float[] source, int sourceOffset, float[] destination, int destinationOffset, int n, double scale)
            {
                double[] table = GetTable(n);
                int period = 8 * n;
                int half = n / 2;
                for (int i = 0; i < half; i++)
                {
                    int iDown = 2 * n - 2 * i - 1;
                    int iUp = 3 * n + 2 * i + 1;
                    double sumDown = 0.0;
                    double sumUp = 0.0;
                    int kDown = iDown % period;
                    int kUp = iUp % period;
                    int stepDown = (2 * iDown) % period;
                    int stepUp = (2 * iUp) % period;
                    for (int j = 0; j < n; j++)
                    {
                        double value = source[sourceOffset + j];
                        sumDown += table[kDown] * value;
                        sumUp += table[kUp] * value;
                        kDown += stepDown;
                        if (kDown >= period) kDown -= period;
                        kUp += stepUp;
                        if (kUp >= period) kUp -= period;
                    }

                    destination[destinationOffset + i] = (float)(sumDown * scale);
                    destination[destinationOffset + i + half] = (float)(-sumUp * scale);
                }
            }
        }

        #endregion
        #region Channel State & Static Tables
        /// <summary>
        /// Per-channel decode state for one XMA stream.
        /// </summary>
        private sealed class XmaChannelContext
        {
            public int PrevBlockLen;
            public bool TransmitCoefs;
            public int NumSubframes;
            public readonly int[] SubframeLen = new int[XmaStreamDecoder.MaxSubframes];
            public readonly int[] SubframeOffset = new int[XmaStreamDecoder.MaxSubframes];
            public int CurSubframe;
            public int DecodedSamples;
            public bool Grouped;
            public int QuantStep;
            public bool ReuseScaleFactors;
            public int ScaleFactorStep;
            public int MaxScaleFactor;
            public readonly int[,] SavedScaleFactors = new int[2, XmaStreamDecoder.MaxBands];
            public int ScaleFactorIndex;
            public int TableIndex;
            public int NumVecCoeffs;
            public int ScaleFactorsActive;
            public int CoeffsOffset;
            public readonly float[] Out = new float[XmaStreamDecoder.BlockMaxSize + XmaStreamDecoder.BlockMaxSize / 2];
        }

        /// <summary>
        /// One channel group of a subframe.
        /// </summary>
        private sealed class XmaChannelGroup
        {
            public int NumChannels;
            public bool Transform;
            public readonly bool[] TransformBand = new bool[XmaStreamDecoder.MaxBands];
            public readonly float[] DecorrelationMatrix = new float[XmaStreamDecoder.MaxChannels * XmaStreamDecoder.MaxChannels];
            public readonly int[] Channels = new int[XmaStreamDecoder.MaxChannels];
        }

        /// <summary>
        /// Static VLC tables shared by every XMA stream.
        /// </summary>
        private sealed class XmaStaticTables
        {
            public XmaVlc ScaleFactor;
            public XmaVlc ScaleFactorRunLevel;
            public readonly XmaVlc[] Coefficients = new XmaVlc[2];
            public XmaVlc Vector4;
            public XmaVlc Vector2;
            public XmaVlc Vector1;
            public readonly List<float[]> Windows = new List<float[]>();

            public static readonly XmaStaticTables Instance = Build();

            private static XmaStaticTables Build()
            {
                var tables = new XmaStaticTables();
                tables.ScaleFactor = new XmaVlc(XmaScaleTableSyms, XmaScaleTableLens, -60);
                tables.ScaleFactorRunLevel = new XmaVlc(XmaScaleRlTableSyms, XmaScaleRlTableLens, 0);
                tables.Coefficients[0] = new XmaVlc(XmaCoef0Syms, XmaCoef0Lens, 0);
                tables.Coefficients[1] = new XmaVlc(XmaCoef1TableSyms, XmaCoef1TableLens, 0);
                tables.Vector4 = new XmaVlc(XmaVec4Syms, XmaVec4Lens, -1);
                tables.Vector2 = new XmaVlc(XmaVec2TableSyms, XmaVec2TableLens, -1);
                tables.Vector1 = new XmaVlc(XmaVec1TableSyms, XmaVec1TableLens, 0);

                for (int i = 0; i < XmaStreamDecoder.BlockSizes; i++)
                {
                    int n = 1 << (XmaStreamDecoder.BlockMinBits + i);
                    var window = new float[n];
                    for (int k = 0; k < n; k++)
                    {
                        double angle = (k + 0.5) * (Math.PI / (2.0 * n));
                        window[k] = (float)Math.Sin((float)angle);
                    }

                    tables.Windows.Add(window);
                }

                return tables;
            }
        }

        #endregion
        #region Stream Decoder State & Setup
        /// <summary>
        /// Single-stream XMA/WMA Pro decoder.
        /// </summary>
        private sealed class XmaStreamDecoder
        {
            public const int MaxChannels = 2;
            public const int MaxSubframes = 32;
            public const int MaxBands = 29;
            public const int MaxFrameSize = 32768;
            public const int BlockMinBits = 6;
            public const int BlockMaxBits = 13;
            public const int BlockMaxSize = 1 << BlockMaxBits;
            public const int BlockSizes = BlockMaxBits - BlockMinBits + 1;

            private const int SamplesPerFrame = 512;
            private const int BlockAlign = 2048;
            private const uint DecodeFlags = 0x10D6;

            private readonly bool _xma1;
            private readonly int _bitsPerSample;
            private readonly int _log2FrameSize;
            private readonly bool _lenPrefix;
            private readonly bool _dynamicRangeCompression;
            private readonly int _maxNumSubframes;
            private readonly int _subframeLenBits;
            private readonly bool _maxSubframeLenBit;
            private readonly int _minSamplesPerSubframe;
            private readonly int[] _numSfb = new int[BlockSizes];
            private readonly int[,] _sfbOffsets = new int[BlockSizes, MaxBands + 1];
            private readonly byte[,,] _sfOffsets = new byte[BlockSizes, BlockSizes, MaxBands];

            private int _nextPacketStart;
            private int _packetOffset;
            private int _numSavedBits;
            private int _frameOffset;
            public bool PacketLoss;
            public bool PacketDone;
            public bool EofDone;
            public int SkipPackets;
            private int _bufferBitSize;
            private readonly XmaBitWriter _bitWriter = new XmaBitWriter();

            private bool _skipFrame;
            private bool _parsedAllSubframes;
            public int TrimStart;
            public int TrimEnd;

            private int _subframeLen;
            private int _channelsForCurSubframe;
            private readonly int[] _channelIndexesForCurSubframe = new int[MaxChannels];
            private int _numBands;
            private bool _transmitNumVecCoeffs;
            private int _tableIndex;
            private int _escapeLength;
            private int _numChannelGroups;
            private readonly XmaChannelGroup[] _channelGroups = new XmaChannelGroup[MaxChannels];
            private readonly XmaChannelContext[] _channels;
            private readonly XmaImdct _imdct = new XmaImdct();
            private readonly float[] _temporary = new float[BlockMaxSize];
            // The decoder instance is created per decode call, so these are never shared across threads. They cover
            // the coefficient vector and one channel-transform sample; both are filled completely before use.
            private readonly float[] _coefVector = new float[4];
            private readonly float[] _transformSample = new float[MaxChannels];

            public int NbChannels { get; }

            public XmaStreamDecoder(bool xma1, int sampleRate, int streamIndex, int totalChannels)
            {
                _xma1 = xma1;
                NbChannels = (streamIndex + 1) * 2 > totalChannels ? 1 : 2;
                _bitsPerSample = 16;
                _log2FrameSize = AvLog2(BlockAlign) + 4;
                _lenPrefix = (DecodeFlags & 0x40) != 0;
                int log2MaxNumSubframes = (int)((DecodeFlags & 0x38) >> 3);
                _maxNumSubframes = 1 << log2MaxNumSubframes;
                _maxSubframeLenBit = _maxNumSubframes == 16 || _maxNumSubframes == 4;
                _subframeLenBits = AvLog2((uint)log2MaxNumSubframes) + 1;
                _minSamplesPerSubframe = SamplesPerFrame / _maxNumSubframes;
                _dynamicRangeCompression = (DecodeFlags & 0x80) != 0;

                int rate = sampleRate > 44100 ? 48000
                    : sampleRate > 32000 ? 44100
                    : sampleRate > 24000 ? 32000
                    : 24000;

                int numPossibleBlockSizes = log2MaxNumSubframes + 1;
                for (int i = 0; i < numPossibleBlockSizes; i++)
                {
                    int subframeLen = SamplesPerFrame >> i;
                    int band = 1;
                    _sfbOffsets[i, 0] = 0;
                    for (int c = 0; c < MaxBands - 1 && c < XmaCriticalFreq.Length; c++)
                    {
                        if (_sfbOffsets[i, band - 1] >= subframeLen)
                        {
                            break;
                        }

                        int offset = (subframeLen * 2 * XmaCriticalFreq[c]) / rate + 2;
                        offset &= ~3;
                        if (offset > _sfbOffsets[i, band - 1])
                        {
                            _sfbOffsets[i, band] = offset;
                            band++;
                        }

                        if (offset >= subframeLen)
                        {
                            break;
                        }
                    }

                    _sfbOffsets[i, band - 1] = subframeLen;
                    _numSfb[i] = band - 1;
                }

                for (int i = 0; i < numPossibleBlockSizes; i++)
                {
                    for (int b = 0; b < _numSfb[i]; b++)
                    {
                        int offset = ((_sfbOffsets[i, b] + _sfbOffsets[i, b + 1] - 1) << i) >> 1;
                        for (int x = 0; x < numPossibleBlockSizes; x++)
                        {
                            int v = 0;
                            while (v + 1 < MaxBands && (_sfbOffsets[x, v + 1] << x) < offset)
                            {
                                v++;
                            }

                            _sfOffsets[i, x, b] = (byte)v;
                        }
                    }
                }

                _channels = new XmaChannelContext[NbChannels];
                for (int c = 0; c < NbChannels; c++)
                {
                    _channels[c] = new XmaChannelContext { PrevBlockLen = SamplesPerFrame };
                }

                for (int c = 0; c < MaxChannels; c++)
                {
                    _channelGroups[c] = new XmaChannelGroup();
                }

                PacketLoss = true;
                _skipFrame = true;
            }

        #endregion
            #region Packet Decoding & Bit Reservoir
            /// <summary>
            /// Decodes one XMA packet (or the remainder of one). Empty input performs the EOF flush.
            /// </summary>
            public int DecodePacket(byte[] data, int offset, int count, out float[][] samples)
            {
                samples = null;
                if (count == 0)
                {
                    PacketDone = false;
                    if (EofDone)
                    {
                        return 0;
                    }

                    var channels = new float[NbChannels][];
                    for (int c = 0; c < NbChannels; c++)
                    {
                        var output = new float[SamplesPerFrame];
                        Array.Copy(_channels[c].Out, 0, output, 0, SamplesPerFrame / 2);
                        channels[c] = output;
                    }

                    EofDone = true;
                    PacketDone = true;
                    samples = channels;
                    return 0;
                }

                float[][] frame = null;

                if (PacketDone || PacketLoss)
                {
                    PacketDone = false;
                    _nextPacketStart = count - Math.Min(count, BlockAlign);
                    int bufferSize = Math.Min(count, BlockAlign);
                    _bufferBitSize = bufferSize * 8;

                    var reader = new XmaBitReader(Slice(data, offset, bufferSize), _bufferBitSize);

                    // XMA1 carries a 4-bit sequence number and two reserved bits; XMA2 carries a 6-bit
                    // frame count. Everything after these six bits is identical.
                    if (_xma1)
                    {
                        reader.GetBits(4);
                        reader.Skip(2);
                    }
                    else
                    {
                        reader.GetBits(6);
                    }

                    int bitsFromPreviousFrame = (int)reader.GetBits(_log2FrameSize);
                    reader.Skip(3);
                    SkipPackets = (int)reader.GetBits(8);

                    if (bitsFromPreviousFrame > 0)
                    {
                        int remainingBits = _bufferBitSize - (int)reader.BitsCount;
                        int bits = bitsFromPreviousFrame;
                        if (bits >= remainingBits)
                        {
                            bits = remainingBits;
                            PacketDone = true;
                        }

                        SaveBits(reader, Slice(data, offset, bufferSize), bits, true);
                        if (!PacketLoss)
                        {
                            bool more;
                            float[][] decoded;
                            RunDecodeFrame(out more, out decoded);
                            if (decoded != null)
                            {
                                frame = decoded;
                            }
                        }
                    }

                    if (PacketLoss)
                    {
                        _numSavedBits = 0;
                        PacketLoss = false;
                    }

                    int consumed = FinishPacketStep(reader, Slice(data, offset, bufferSize));
                    samples = frame;
                    return consumed;
                }
                else
                {
                    int size = count - Math.Min(_nextPacketStart, count);
                    _bufferBitSize = size * 8;
                    byte[] buffer = Slice(data, offset, size);
                    var reader = new XmaBitReader(buffer, _bufferBitSize);
                    reader.Skip(_packetOffset);

                    long remaining = _bufferBitSize - reader.BitsCount;
                    int frameSize = remaining > _log2FrameSize
                        ? (int)reader.ShowBits(_log2FrameSize)
                        : 0;

                    if (_lenPrefix && remaining > _log2FrameSize && frameSize != 0 && frameSize <= remaining)
                    {
                        SaveBits(reader, buffer, frameSize, false);
                        if (!PacketLoss)
                        {
                            bool more;
                            float[][] decoded;
                            RunDecodeFrame(out more, out decoded);
                            PacketDone = !more;
                            if (decoded != null)
                            {
                                frame = decoded;
                            }
                        }
                    }
                    else
                    {
                        PacketDone = true;
                    }

                    int consumed = FinishPacketStep(reader, buffer);
                    samples = frame;
                    return consumed;
                }
            }

            private int FinishPacketStep(XmaBitReader reader, byte[] buffer)
            {
                long remaining = _bufferBitSize - reader.BitsCount;
                if (remaining < 0 || reader.Truncated)
                {
                    // A read that ran past the packet means the frame was decoded from zero-padded bits; the same
                    // treatment as an underrun, so the frame is discarded instead of contributing garbage audio.
                    PacketLoss = true;
                }

                if (PacketDone && !PacketLoss && remaining > 0)
                {
                    SaveBits(reader, buffer, (int)remaining, false);
                }

                _packetOffset = (int)(reader.BitsCount & 7);
                return (int)(reader.BitsCount >> 3);
            }

            private static byte[] Slice(byte[] data, int offset, int count)
            {
                if (offset == 0 && count == data.Length)
                {
                    return data;
                }

                byte[] result = new byte[count];
                Buffer.BlockCopy(data, offset, result, 0, count);
                return result;
            }

            private void SaveBits(XmaBitReader reader, byte[] buffer, int bits, bool append)
            {
                int bufferLength;
                if (!append)
                {
                    _frameOffset = (int)(reader.BitsCount & 7);
                    _numSavedBits = _frameOffset;
                    _bitWriter.Reset();
                    bufferLength = (_numSavedBits + bits + 7) >> 3;
                }
                else
                {
                    bufferLength = (_bitWriter.BitsCount + bits + 7) >> 3;
                }

                if (bits == 0 || bufferLength > MaxFrameSize)
                {
                    PacketLoss = true;
                    return;
                }

                _numSavedBits += bits;
                if (!append)
                {
                    _bitWriter.CopyBits(buffer, reader.BitsCount & ~7L, _numSavedBits);
                    reader.Skip(bits);
                }
                else
                {
                    int align = 8 - (int)(reader.BitsCount & 7);
                    if (align > bits)
                    {
                        align = bits;
                    }

                    _bitWriter.PutBits(align, reader.GetBits(align));
                    int rest = bits - align;
                    _bitWriter.CopyBits(buffer, reader.BitsCount, rest);
                    reader.Skip(rest);
                }
            }

            #endregion
            #region Frame & Tile Decoding
            private void RunDecodeFrame(out bool moreFrames, out float[][] samples)
            {
                var reader = new XmaBitReader(_bitWriter.Buffer, _numSavedBits);
                reader.Skip(_frameOffset);
                DecodeFrame(reader, out moreFrames, out samples);
            }

            private void DecodeFrame(XmaBitReader reader, out bool moreFrames, out float[][] samples)
            {
                moreFrames = false;
                samples = null;

                int length = _lenPrefix ? (int)reader.GetBits(_log2FrameSize) : 0;

                if (!DecodeTileHeader(reader))
                {
                    PacketLoss = true;
                    return;
                }

                if (NbChannels > 1 && reader.GetBits1() && reader.GetBits1())
                {
                    for (int i = 0; i < NbChannels * NbChannels; i++)
                    {
                        reader.Skip(4);
                    }
                }

                if (_dynamicRangeCompression)
                {
                    reader.GetBits(8);
                }

                if (reader.GetBits1())
                {
                    if (reader.GetBits1())
                    {
                        TrimStart = (int)reader.GetBits(AvLog2((uint)(SamplesPerFrame * 2)));
                    }

                    if (reader.GetBits1())
                    {
                        TrimEnd = (int)reader.GetBits(AvLog2((uint)(SamplesPerFrame * 2)));
                    }
                }
                else
                {
                    TrimStart = 0;
                    TrimEnd = 0;
                }

                _parsedAllSubframes = false;
                for (int c = 0; c < NbChannels; c++)
                {
                    _channels[c].DecodedSamples = 0;
                    _channels[c].CurSubframe = 0;
                    _channels[c].ReuseScaleFactors = false;
                }

                while (!_parsedAllSubframes)
                {
                    if (!DecodeSubframe(reader))
                    {
                        PacketLoss = true;
                        return;
                    }
                }

                var result = new float[NbChannels][];
                for (int c = 0; c < NbChannels; c++)
                {
                    if (!_skipFrame)
                    {
                        var channel = new float[SamplesPerFrame];
                        Array.Copy(_channels[c].Out, 0, channel, 0, SamplesPerFrame);
                        result[c] = channel;
                    }
                }

                if (_skipFrame)
                {
                    _skipFrame = false;
                }
                else
                {
                    samples = result;
                }

                for (int c = 0; c < NbChannels; c++)
                {
                    Array.Copy(_channels[c].Out, SamplesPerFrame, _channels[c].Out, 0, SamplesPerFrame / 2);
                }

                if (_lenPrefix)
                {
                    int used = (int)(reader.BitsCount - _frameOffset);
                    if (length != used + 2)
                    {
                        PacketLoss = true;
                        return;
                    }

                    reader.Skip(length - used - 1);
                }
                else
                {
                    while (reader.BitsCount < _numSavedBits && !reader.GetBits1())
                    {
                    }
                }

                moreFrames = reader.GetBits1();
            }

            private bool DecodeTileHeader(XmaBitReader reader)
            {
                var numSamples = new int[MaxChannels];
                var containsSubframe = new bool[MaxChannels];
                int channelsForCurSubframe = NbChannels;
                int minChannelLen = 0;

                for (int c = 0; c < NbChannels; c++)
                {
                    _channels[c].NumSubframes = 0;
                }

                bool fixedChannelLayout = _maxNumSubframes == 1 || reader.GetBits1();
                while (true)
                {
                    for (int c = 0; c < NbChannels; c++)
                    {
                        if (numSamples[c] == minChannelLen)
                        {
                            containsSubframe[c] = fixedChannelLayout
                                || channelsForCurSubframe == 1
                                || minChannelLen == SamplesPerFrame - _minSamplesPerSubframe
                                || reader.GetBits1();
                        }
                        else
                        {
                            containsSubframe[c] = false;
                        }
                    }

                    int subframeLen = DecodeSubframeLength(reader, minChannelLen);
                    if (subframeLen <= 0)
                    {
                        return false;
                    }

                    minChannelLen += subframeLen;
                    for (int c = 0; c < NbChannels; c++)
                    {
                        if (containsSubframe[c])
                        {
                            XmaChannelContext channel = _channels[c];
                            if (channel.NumSubframes >= MaxSubframes)
                            {
                                return false;
                            }

                            channel.SubframeLen[channel.NumSubframes] = subframeLen;
                            numSamples[c] += subframeLen;
                            channel.NumSubframes++;
                            if (numSamples[c] > SamplesPerFrame)
                            {
                                return false;
                            }
                        }
                        else if (numSamples[c] <= minChannelLen)
                        {
                            if (numSamples[c] < minChannelLen)
                            {
                                channelsForCurSubframe = 0;
                                minChannelLen = numSamples[c];
                            }

                            channelsForCurSubframe++;
                        }
                    }

                    if (minChannelLen >= SamplesPerFrame)
                    {
                        break;
                    }
                }

                for (int c = 0; c < NbChannels; c++)
                {
                    int offset = 0;
                    for (int i = 0; i < _channels[c].NumSubframes; i++)
                    {
                        _channels[c].SubframeOffset[i] = offset;
                        offset += _channels[c].SubframeLen[i];
                    }
                }

                return true;
            }

            private int DecodeSubframeLength(XmaBitReader reader, int offset)
            {
                if (offset == SamplesPerFrame - _minSamplesPerSubframe)
                {
                    return _minSamplesPerSubframe;
                }

                if (reader.BitsLeft < 1)
                {
                    return 0;
                }

                int frameLenShift;
                if (_maxSubframeLenBit)
                {
                    frameLenShift = reader.GetBits1()
                        ? 1 + (int)reader.GetBits(_subframeLenBits - 1)
                        : 0;
                }
                else
                {
                    frameLenShift = (int)reader.GetBits(_subframeLenBits);
                }

                int subframeLen = SamplesPerFrame >> frameLenShift;
                if (subframeLen < _minSamplesPerSubframe || subframeLen > SamplesPerFrame)
                {
                    return 0;
                }

                return subframeLen;
            }

            private bool DecodeChannelTransform(XmaBitReader reader)
            {
                _numChannelGroups = 0;
                if (NbChannels <= 1)
                {
                    return true;
                }

                int remainingChannels = _channelsForCurSubframe;
                if (reader.GetBits1())
                {
                    return false;
                }

                while (remainingChannels > 0 && _numChannelGroups < _channelsForCurSubframe)
                {
                    int groupIndex = _numChannelGroups;
                    var channels = new int[MaxChannels];
                    bool transform = false;
                    var matrix = new float[MaxChannels * MaxChannels];
                    var transformBand = new bool[MaxBands];

                    int numChannels = remainingChannels;
                    int n = 0;
                    for (int i = 0; i < _channelsForCurSubframe; i++)
                    {
                        int channelIndex = _channelIndexesForCurSubframe[i];
                        if (!_channels[channelIndex].Grouped)
                        {
                            channels[n++] = channelIndex;
                        }

                        _channels[channelIndex].Grouped = true;
                    }

                    if (numChannels == 2)
                    {
                        if (reader.GetBits1())
                        {
                            if (reader.GetBits1())
                            {
                                return false;
                            }
                        }
                        else
                        {
                            transform = true;
                            if (NbChannels == 2)
                            {
                                matrix[0] = 1.0f;
                                matrix[1] = -1.0f;
                                matrix[2] = 1.0f;
                                matrix[3] = 1.0f;
                            }
                            else
                            {
                                matrix[0] = 0.70703125f;
                                matrix[1] = -0.70703125f;
                                matrix[2] = 0.70703125f;
                                matrix[3] = 0.70703125f;
                            }
                        }
                    }

                    if (transform)
                    {
                        if (!reader.GetBits1())
                        {
                            for (int b = 0; b < _numBands; b++)
                            {
                                transformBand[b] = reader.GetBits1();
                            }
                        }
                        else
                        {
                            for (int b = 0; b < _numBands; b++)
                            {
                                transformBand[b] = true;
                            }
                        }
                    }

                    XmaChannelGroup group = _channelGroups[groupIndex];
                    group.NumChannels = numChannels;
                    group.Transform = transform;
                    Array.Copy(transformBand, group.TransformBand, MaxBands);
                    Array.Copy(matrix, group.DecorrelationMatrix, matrix.Length);
                    Array.Copy(channels, group.Channels, MaxChannels);

                    remainingChannels -= numChannels;
                    _numChannelGroups++;
                }

                return true;
            }

            #endregion
            #region Subframe Decoding
            private bool DecodeSubframe(XmaBitReader reader)
            {
                int offset = SamplesPerFrame;
                int subframeLen = SamplesPerFrame;
                int totalSamples = SamplesPerFrame * NbChannels;
                bool transmitCoeffs = false;

                for (int i = 0; i < NbChannels; i++)
                {
                    _channels[i].Grouped = false;
                    if (offset > _channels[i].DecodedSamples)
                    {
                        offset = _channels[i].DecodedSamples;
                        int cur = _channels[i].CurSubframe;
                        if (cur >= _channels[i].NumSubframes)
                        {
                            return false;
                        }

                        subframeLen = _channels[i].SubframeLen[cur];
                    }
                }

                _channelsForCurSubframe = 0;
                for (int i = 0; i < NbChannels; i++)
                {
                    int curSubframe = _channels[i].CurSubframe;
                    if (curSubframe >= _channels[i].NumSubframes)
                    {
                        return false;
                    }

                    totalSamples -= _channels[i].DecodedSamples;
                    if (offset == _channels[i].DecodedSamples
                        && subframeLen == _channels[i].SubframeLen[curSubframe])
                    {
                        totalSamples -= _channels[i].SubframeLen[curSubframe];
                        _channels[i].DecodedSamples += _channels[i].SubframeLen[curSubframe];
                        _channelIndexesForCurSubframe[_channelsForCurSubframe++] = i;
                    }
                }

                if (totalSamples == 0)
                {
                    _parsedAllSubframes = true;
                }

                _tableIndex = AvLog2((uint)(SamplesPerFrame / subframeLen));
                _numBands = _numSfb[_tableIndex];
                offset += SamplesPerFrame >> 1;

                for (int i = 0; i < _channelsForCurSubframe; i++)
                {
                    _channels[_channelIndexesForCurSubframe[i]].CoeffsOffset = offset;
                }

                _subframeLen = subframeLen;
                _escapeLength = AvLog2((uint)(subframeLen - 1)) + 1;

                if (reader.GetBits1())
                {
                    int fillBits = (int)reader.GetBits(2);
                    if (fillBits == 0)
                    {
                        uint length = reader.GetBits(4);
                        fillBits = length == 0 ? 0 : (int)reader.GetBits((int)length) + 1;
                    }

                    if (reader.BitsCount + fillBits > _numSavedBits)
                    {
                        return false;
                    }

                    reader.Skip(fillBits);
                }

                if (reader.GetBits1())
                {
                    return false;
                }

                if (!DecodeChannelTransform(reader))
                {
                    return false;
                }

                for (int i = 0; i < _channelsForCurSubframe; i++)
                {
                    int c = _channelIndexesForCurSubframe[i];
                    _channels[c].TransmitCoefs = reader.GetBits1();
                    if (_channels[c].TransmitCoefs)
                    {
                        transmitCoeffs = true;
                    }
                }

                if (transmitCoeffs)
                {
                    int quantStep = (90 * _bitsPerSample) >> 4;
                    _transmitNumVecCoeffs = reader.GetBits1();
                    if (_transmitNumVecCoeffs)
                    {
                        int numBits = AvLog2((uint)((subframeLen + 3) / 4)) + 1;
                        for (int i = 0; i < _channelsForCurSubframe; i++)
                        {
                            int c = _channelIndexesForCurSubframe[i];
                            int numVecCoeffs = (int)reader.GetBits(numBits) << 2;
                            if (numVecCoeffs > subframeLen)
                            {
                                return false;
                            }

                            _channels[c].NumVecCoeffs = numVecCoeffs;
                        }
                    }
                    else
                    {
                        for (int i = 0; i < _channelsForCurSubframe; i++)
                        {
                            _channels[_channelIndexesForCurSubframe[i]].NumVecCoeffs = subframeLen;
                        }
                    }

                    int step = reader.GetSignedBits(6);
                    quantStep += step;
                    if (step == -32 || step == 31)
                    {
                        int sign = step == 31 ? 0 : -1;
                        int quant = 0;
                        while (reader.BitsCount + 5 < _numSavedBits)
                        {
                            step = (int)reader.GetBits(5);
                            if (step != 31)
                            {
                                break;
                            }

                            quant += 31;
                        }

                        quantStep += ((quant + step) ^ sign) - sign;
                    }

                    if (_channelsForCurSubframe == 1)
                    {
                        _channels[_channelIndexesForCurSubframe[0]].QuantStep = quantStep;
                    }
                    else
                    {
                        int modifierLength = (int)reader.GetBits(3);
                        for (int i = 0; i < _channelsForCurSubframe; i++)
                        {
                            int c = _channelIndexesForCurSubframe[i];
                            _channels[c].QuantStep = quantStep;
                            if (reader.GetBits1())
                            {
                                _channels[c].QuantStep += modifierLength != 0
                                    ? (int)reader.GetBits(modifierLength) + 1
                                    : 1;
                            }
                        }
                    }

                    if (!DecodeScaleFactors(reader))
                    {
                        return false;
                    }
                }

                for (int i = 0; i < _channelsForCurSubframe; i++)
                {
                    int c = _channelIndexesForCurSubframe[i];
                    if (_channels[c].TransmitCoefs && reader.BitsCount < _numSavedBits)
                    {
                        if (!DecodeCoefficients(reader, c))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        int start = _channels[c].CoeffsOffset;
                        Array.Clear(_channels[c].Out, start, subframeLen);
                    }
                }

                if (transmitCoeffs)
                {
                    InverseChannelTransform();
                    for (int i = 0; i < _channelsForCurSubframe; i++)
                    {
                        int c = _channelIndexesForCurSubframe[i];
                        XmaChannelContext channel = _channels[c];
                        int quantStep = channel.QuantStep;
                        int maxScaleFactor = channel.MaxScaleFactor;
                        int scaleFactorStep = channel.ScaleFactorStep;
                        int scaleFactorIndex = channel.ScaleFactorsActive;

                        for (int b = 0; b < _numBands; b++)
                        {
                            int start = _sfbOffsets[_tableIndex, b];
                            int end = Math.Min(_sfbOffsets[_tableIndex, b + 1], subframeLen);
                            int scaleFactor = channel.SavedScaleFactors[scaleFactorIndex, b];
                            int exponent = quantStep - (maxScaleFactor - scaleFactor) * scaleFactorStep;
                            float quant = (float)Math.Pow(10.0, exponent / 20.0);
                            for (int y = start; y < end; y++)
                            {
                                _temporary[y] = channel.Out[channel.CoeffsOffset + y] * quant;
                            }
                        }

                        double scale = 1.0
                            / (1u << (AvLog2((uint)subframeLen) - 1))
                            / (1u << (_bitsPerSample - 1));
                        _imdct.ImdctHalf(_temporary, 0, channel.Out, channel.CoeffsOffset, subframeLen, scale);
                    }
                }

                Window();

                for (int i = 0; i < _channelsForCurSubframe; i++)
                {
                    int c = _channelIndexesForCurSubframe[i];
                    if (_channels[c].CurSubframe >= _channels[c].NumSubframes)
                    {
                        return false;
                    }

                    _channels[c].CurSubframe++;
                }

                return true;
            }

            #endregion
            #region Scale Factors & Coefficients
            private bool DecodeScaleFactors(XmaBitReader reader)
            {
                XmaStaticTables tables = XmaStaticTables.Instance;
                for (int i = 0; i < _channelsForCurSubframe; i++)
                {
                    int c = _channelIndexesForCurSubframe[i];
                    XmaChannelContext channel = _channels[c];
                    int active = 1 - channel.ScaleFactorIndex;
                    channel.ScaleFactorsActive = active;

                    if (channel.ReuseScaleFactors)
                    {
                        for (int b = 0; b < _numBands; b++)
                        {
                            int off = _sfOffsets[_tableIndex, channel.TableIndex, b];
                            channel.SavedScaleFactors[active, b] = channel.SavedScaleFactors[channel.ScaleFactorIndex, off];
                        }
                    }

                    if (channel.CurSubframe == 0 || reader.GetBits1())
                    {
                        if (!channel.ReuseScaleFactors)
                        {
                            channel.ScaleFactorStep = (int)reader.GetBits(2) + 1;
                            int value = 45 / channel.ScaleFactorStep;
                            for (int b = 0; b < _numBands; b++)
                            {
                                value += tables.ScaleFactor.Get(reader);
                                channel.SavedScaleFactors[active, b] = value;
                            }
                        }
                        else
                        {
                            int b = 0;
                            while (b < _numBands)
                            {
                                int index = tables.ScaleFactorRunLevel.Get(reader);
                                int value;
                                bool signNegative;
                                int skip;
                                if (index == 0)
                                {
                                    int code = (int)reader.GetBits(14);
                                    value = code >> 6;
                                    signNegative = (code & 1) == 0;
                                    skip = (code & 0x3F) >> 1;
                                }
                                else if (index == 1)
                                {
                                    break;
                                }
                                else
                                {
                                    skip = XmaScaleRlRun[index];
                                    value = XmaScaleRlLevel[index];
                                    signNegative = !reader.GetBits1();
                                }

                                b += skip;
                                if (b >= _numBands)
                                {
                                    return false;
                                }

                                channel.SavedScaleFactors[active, b] += signNegative ? -value : value;
                                b++;
                            }
                        }

                        channel.ScaleFactorIndex = active;
                        channel.TableIndex = _tableIndex;
                        channel.ReuseScaleFactors = true;
                    }

                    channel.MaxScaleFactor = channel.SavedScaleFactors[active, 0];
                    for (int b = 1; b < _numBands; b++)
                    {
                        if (channel.SavedScaleFactors[active, b] > channel.MaxScaleFactor)
                        {
                            channel.MaxScaleFactor = channel.SavedScaleFactors[active, b];
                        }
                    }
                }

                return true;
            }

            private bool DecodeCoefficients(XmaBitReader reader, int channelIndex)
            {
                XmaStaticTables tables = XmaStaticTables.Instance;
                int vlcIndex = reader.GetBits1() ? 1 : 0;
                XmaVlc vlc = tables.Coefficients[vlcIndex];
                ushort[] run = vlcIndex == 1 ? XmaCoef1Run : XmaCoef0Run;
                float[] level = vlcIndex == 1 ? XmaCoef1Level : XmaCoef0Level;

                XmaChannelContext channel = _channels[channelIndex];
                int numVecCoeffs = channel.NumVecCoeffs;
                int coeffsOffset = channel.CoeffsOffset;
                int subframeLen = _subframeLen;

                bool runLevelMode = false;
                int currentCoeff = 0;
                int numZeros = 0;

                while ((_transmitNumVecCoeffs || !runLevelMode) && currentCoeff + 3 < numVecCoeffs)
                {
                    float[] values = _coefVector;
                    int index = tables.Vector4.Get(reader);
                    if (index < 0)
                    {
                        for (int i = 0; i < 4; i += 2)
                        {
                            int index2 = tables.Vector2.Get(reader);
                            if (index2 < 0)
                            {
                                uint v0 = (uint)tables.Vector1.Get(reader);
                                if (v0 == XmaVec1TableSyms.Length - 1)
                                {
                                    v0 += GetLargeValue(reader);
                                }

                                uint v1 = (uint)tables.Vector1.Get(reader);
                                if (v1 == XmaVec1TableSyms.Length - 1)
                                {
                                    v1 += GetLargeValue(reader);
                                }

                                values[i] = v0;
                                values[i + 1] = v1;
                            }
                            else
                            {
                                values[i] = (index2 >> 4) & 0xF;
                                values[i + 1] = index2 & 0xF;
                            }
                        }
                    }
                    else
                    {
                        values[0] = (index >> 12) & 0xF;
                        values[1] = (index >> 8) & 0xF;
                        values[2] = (index >> 4) & 0xF;
                        values[3] = index & 0xF;
                    }

                    for (int i = 0; i < 4; i++)
                    {
                        float value = values[i];
                        if (value != 0.0f)
                        {
                            bool positive = reader.GetBits1();
                            channel.Out[coeffsOffset + currentCoeff] = positive ? value : -value;
                            numZeros = 0;
                        }
                        else
                        {
                            channel.Out[coeffsOffset + currentCoeff] = 0.0f;
                            numZeros++;
                            runLevelMode |= numZeros > (subframeLen >> 8);
                        }

                        currentCoeff++;
                    }
                }

                if (currentCoeff < subframeLen)
                {
                    Array.Clear(channel.Out, coeffsOffset + currentCoeff, subframeLen - currentCoeff);
                    if (!RunLevelDecode(reader, vlc, level, run, channel.Out, coeffsOffset, currentCoeff,
                            subframeLen, subframeLen, _escapeLength))
                    {
                        return false;
                    }
                }

                return true;
            }

            private uint GetLargeValue(XmaBitReader reader)
            {
                int bits = 8;
                if (reader.GetBits1())
                {
                    bits += 8;
                    if (reader.GetBits1())
                    {
                        bits += 8;
                        if (reader.GetBits1())
                        {
                            bits += 7;
                        }
                    }
                }

                return reader.GetBits(bits);
            }

            private bool RunLevelDecode(XmaBitReader reader, XmaVlc vlc, float[] levelTable, ushort[] runTable,
                float[] output, int outputOffset, int offset, int numCoeffs, int blockLength, int frameLengthBits)
            {
                int coefficientMask = blockLength - 1;
                while (offset < numCoeffs)
                {
                    int code = vlc.Get(reader);
                    if (code > 1)
                    {
                        offset += runTable[code];
                        bool signNegative = !reader.GetBits1();
                        float level = levelTable[code];
                        output[outputOffset + (offset & coefficientMask)] = signNegative ? -level : level;
                    }
                    else if (code == 1)
                    {
                        break;
                    }
                    else
                    {
                        long level = GetLargeValue(reader);
                        if (reader.GetBits1())
                        {
                            if (reader.GetBits1())
                            {
                                if (reader.GetBits1())
                                {
                                    return false;
                                }

                                offset += (int)reader.GetBits(frameLengthBits) + 4;
                            }
                            else
                            {
                                offset += (int)reader.GetBits(2) + 1;
                            }
                        }

                        bool signNegative = !reader.GetBits1();
                        float value = signNegative ? -level : level;
                        output[outputOffset + (offset & coefficientMask)] = value;
                    }

                    offset++;
                }

                return offset <= numCoeffs;
            }

            #endregion
            #region Inverse Transform & Windowing
            private void InverseChannelTransform()
            {
                for (int groupIndex = 0; groupIndex < _numChannelGroups; groupIndex++)
                {
                    XmaChannelGroup group = _channelGroups[groupIndex];
                    if (!group.Transform)
                    {
                        continue;
                    }

                    int numChannels = group.NumChannels;
                    float[] data = _transformSample;
                    for (int b = 0; b < _numBands; b++)
                    {
                        if (group.TransformBand[b])
                        {
                            int start = _sfbOffsets[_tableIndex, b];
                            int end = Math.Min(_sfbOffsets[_tableIndex, b + 1], _subframeLen);
                            for (int y = start; y < end; y++)
                            {
                                for (int n = 0; n < numChannels; n++)
                                {
                                    int channelIndex = group.Channels[n];
                                    data[n] = _channels[channelIndex].Out[_channels[channelIndex].CoeffsOffset + y];
                                }

                                int matrixIndex = 0;
                                for (int n = 0; n < numChannels; n++)
                                {
                                    int channelIndex = group.Channels[n];
                                    float sum = 0.0f;
                                    for (int d = 0; d < numChannels; d++)
                                    {
                                        sum += data[d] * group.DecorrelationMatrix[matrixIndex];
                                        matrixIndex++;
                                    }

                                    _channels[channelIndex].Out[_channels[channelIndex].CoeffsOffset + y] = sum;
                                }
                            }
                        }
                        else if (NbChannels == 2)
                        {
                            int start = _sfbOffsets[_tableIndex, b];
                            int end = Math.Min(_sfbOffsets[_tableIndex, b + 1], _subframeLen);
                            if (end > start)
                            {
                                const float scale = 181.0f / 128.0f;
                                for (int k = 0; k < 2 && k < numChannels; k++)
                                {
                                    int channelIndex = group.Channels[k];
                                    int offset = _channels[channelIndex].CoeffsOffset;
                                    for (int y = start; y < end; y++)
                                    {
                                        _channels[channelIndex].Out[offset + y] *= scale;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            private void Window()
            {
                XmaStaticTables tables = XmaStaticTables.Instance;
                for (int i = 0; i < _channelsForCurSubframe; i++)
                {
                    int channelIndex = _channelIndexesForCurSubframe[i];
                    XmaChannelContext channel = _channels[channelIndex];
                    int windowLength = channel.PrevBlockLen;
                    int start = channel.CoeffsOffset - (windowLength >> 1);
                    if (_subframeLen < windowLength)
                    {
                        start += (windowLength - _subframeLen) >> 1;
                        windowLength = _subframeLen;
                    }

                    float[] window = tables.Windows[AvLog2((uint)windowLength) - BlockMinBits];
                    int half = windowLength >> 1;
                    for (int k = 0; k < half; k++)
                    {
                        float s0 = channel.Out[start + k];
                        float s1 = channel.Out[start + 2 * half - 1 - k];
                        float wi = window[k];
                        float wj = window[2 * half - 1 - k];
                        channel.Out[start + k] = s0 * wj - s1 * wi;
                        channel.Out[start + 2 * half - 1 - k] = s0 * wi + s1 * wj;
                    }

                    channel.PrevBlockLen = _subframeLen;
                }
            }
            #endregion
        }

        #region Multi-Stream Decoder & Helpers
        /// <summary>
        /// Multi-stream XMA packet scheduler, mirroring FFmpeg's xma_decode_packet.
        /// </summary>
        private sealed class XmaDecoder
        {
            private const int PacketSize = 2048;
            private const int MaxStreams = 8;

            /// <summary>
            /// PCM frames the XMA decoder emits before the first real sample and which are dropped from the front of
            /// every channel.
            /// </summary>
            /// <remarks>
            /// This is 64, not the 256-sample encoder lookahead: the reference decoder for this container
            /// (<c>xma2-rs</c>, <c>Xma2Decoder::decode</c>) drops exactly <c>64</c> samples per channel
            /// (<c>skip_samples = 64</c>) and the tail trim it applies is <c>trim_end + trim_start - 128 - 64</c>.
            /// The two constants therefore share this value.
            /// </remarks>
            private const int EncoderDelaySamples = 64;

            /// <summary>
            /// Fixed part of the tail trim, which the reference XMA scheduler writes as
            /// <c>trim_end + trim_start - 128 - 64</c>.
            /// </summary>
            private const int TrimFixedOffsetSamples = 128 + EncoderDelaySamples;

            /// <summary>
            /// Samples held back from every output block while the packet interleaver of the other streams catches
            /// up: eight 512-sample frames, one per stream.
            /// </summary>
            private const int InterleaveBufferSamples = 4096;

            private readonly XmaStreamDecoder[] _streams;
            private readonly int[] _startChannel;
            private readonly List<float>[][] _fifo;
            private readonly bool[] _started;
            private readonly int _channelCount;
            private readonly long _declaredFrames;
            private int _currentStream;
            private int _trimStart;
            private int _trimEnd;
            private bool _flushed;

            public XmaDecoder(bool xma1, int sampleRate, int totalChannels, long declaredFrames)
            {
                int streamCount = (totalChannels + 1) / 2;
                if (streamCount < 1 || streamCount > MaxStreams)
                {
                    throw new ArgumentException("unsupported XMA stream count");
                }

                _channelCount = totalChannels;
                _declaredFrames = declaredFrames > 0 ? declaredFrames : 0;
                _streams = new XmaStreamDecoder[streamCount];
                _startChannel = new int[streamCount];
                _fifo = new List<float>[streamCount][];
                _started = new bool[streamCount];

                int start = 0;
                for (int i = 0; i < streamCount; i++)
                {
                    _streams[i] = new XmaStreamDecoder(xma1, sampleRate, i, totalChannels);
                    _startChannel[i] = start;
                    _fifo[i] = new[] { new List<float>(), new List<float>() };
                    start += _streams[i].NbChannels;
                }

                if (start != totalChannels)
                {
                    throw new ArgumentException("XMA stream channels do not add up");
                }
            }

            public float[][] Decode(byte[] data)
            {
                var output = new List<float>[_channelCount];
                for (int i = 0; i < output.Length; i++)
                {
                    output[i] = new List<float>();
                }

                for (int packetStart = 0; packetStart < data.Length; packetStart += PacketSize)
                {
                    int packetLength = Math.Min(PacketSize, data.Length - packetStart);
                    int offset = 0;
                    while (offset < packetLength)
                    {
                        int consumed = Step(data, packetStart + offset, packetLength - offset, false, output);
                        if (consumed <= 0)
                        {
                            break;
                        }

                        offset += consumed;
                    }
                }

                int guard = 0;
                while (!_flushed && guard < 4 * MaxStreams)
                {
                    Step(data, 0, 0, true, output);
                    guard++;
                }

                // The first EncoderDelaySamples frames of every channel are the encoder's priming silence, so they are
                // dropped. The trim is gated on the channel holding more than the delay: a stream that decodes to
                // fewer frames has no real audio to protect, and clearing it would turn a decodable sample into a
                // failure because the caller rejects an empty decode.
                for (int channel = 0; channel < output.Length; channel++)
                {
                    if (output[channel].Count > EncoderDelaySamples)
                    {
                        output[channel].RemoveRange(0, EncoderDelaySamples);
                    }
                }

                var result = new float[_channelCount][];
                for (int channel = 0; channel < _channelCount; channel++)
                {
                    result[channel] = output[channel].ToArray();
                }

                return result;
            }

            private int Step(byte[] data, int offset, int count, bool eofInput, List<float>[] output)
            {
                int current = _currentStream;
                _started[current] = true;

                float[][] gotFrame = null;
                int consumed = 0;

                if (!_streams[current].EofDone)
                {
                    consumed = _streams[current].DecodePacket(data, offset, count, out gotFrame);
                }

                bool eof = false;
                if (eofInput)
                {
                    eof = true;
                    for (int i = 0; i < _streams.Length; i++)
                    {
                        if (!_streams[i].EofDone && _started[i])
                        {
                            float[][] frame;
                            _streams[i].DecodePacket(data, 0, 0, out frame);
                            if (i == current && frame != null)
                            {
                                gotFrame = frame;
                            }
                        }

                        eof &= _streams[i].EofDone;
                    }
                }

                if (_streams[0].TrimStart != 0)
                {
                    _trimStart = _streams[0].TrimStart;
                }

                if (_streams[0].TrimEnd != 0)
                {
                    _trimEnd = _streams[0].TrimEnd;
                }

                if (gotFrame != null)
                {
                    _fifo[current][0].AddRange(gotFrame[0]);
                    if (_streams[current].NbChannels > 1)
                    {
                        _fifo[current][1].AddRange(gotFrame[1]);
                    }
                }

                if (_streams[current].PacketDone || _streams[current].PacketLoss)
                {
                    if (_streams[current].SkipPackets != 0)
                    {
                        int minimumIndex = 0;
                        int minimum = _streams[0].SkipPackets;
                        for (int i = 1; i < _streams.Length; i++)
                        {
                            if (_streams[i].SkipPackets < minimum)
                            {
                                minimum = _streams[i].SkipPackets;
                                minimumIndex = i;
                            }
                        }

                        _currentStream = minimumIndex;
                    }

                    int sampleCount = int.MaxValue;
                    for (int i = 0; i < _streams.Length; i++)
                    {
                        _streams[i].SkipPackets = Math.Max(0, _streams[i].SkipPackets - 1);
                        sampleCount = Math.Min(sampleCount, _fifo[i][0].Count);
                    }

                    if (!eof && count > 0)
                    {
                        sampleCount -= Math.Min(sampleCount, InterleaveBufferSamples);
                    }

                    if ((sampleCount > 0 || eof || count == 0) && !_flushed)
                    {
                        if (eof)
                        {
                            int trim = Math.Max(0, _trimEnd + _trimStart - TrimFixedOffsetSamples);
                            sampleCount -= Math.Min(trim, sampleCount);
                            _flushed = true;
                        }

                        for (int i = 0; i < _streams.Length; i++)
                        {
                            int startChannel = _startChannel[i];
                            int available = Math.Min(sampleCount, _fifo[i][0].Count);
                            if (available > 0)
                            {
                                output[startChannel].AddRange(_fifo[i][0].GetRange(0, available));
                                _fifo[i][0].RemoveRange(0, available);
                            }

                            if (_streams[i].NbChannels > 1)
                            {
                                int rightCount = Math.Min(sampleCount, _fifo[i][1].Count);
                                if (rightCount > 0)
                                {
                                    output[startChannel + 1].AddRange(_fifo[i][1].GetRange(0, rightCount));
                                    _fifo[i][1].RemoveRange(0, rightCount);
                                }
                            }
                        }
                    }
                }

                return consumed;
            }
        }

        /// <summary>
        /// Returns floor(log2(value)), matching FFmpeg's av_log2 for the values used here.
        /// </summary>
        private static int AvLog2(uint value)
        {
            int result = 0;
            while (value > 1)
            {
                value >>= 1;
                result++;
            }

            return result;
        }

        #endregion
        #endregion
    }
}
