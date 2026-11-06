/**
 * @file AudioAnalyzerForm.Processing.cs
 * @brief Partial of the audio analyzer form: core data processing.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AudioAnalyzerForm</c> class (the real-time audio visualization window).
 * It holds the render timer tick, the FMOD DSP data acquisition (FFT, loudness and metering), the
 * loudness statistics accumulation, the static waveform generation and the session liveness checks.
 * The code is a verbatim move from the former single-file AudioAnalyzerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-06
 */

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AudioAnalyzerForm
    {
        #region 6. Core Data Processing

        #region Render Tick & Analysis Update
        /// <summary>
        /// Handles the Tick event of the renderTimer control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void renderTimer_Tick(object sender, EventArgs e)
        {
            // Only perform updates if the analyzer is initialized and the form is not disposed.
            if (_isInitialized && !this.IsDisposed)
            {
                UpdateAnalysisData();
                panelDrawingSurface.Invalidate(); // Trigger a repaint.
            }
        }

        /// <summary>
        /// Fetches the latest metering, FFT, and loudness data from FMOD DSPs.
        /// </summary>
        private void UpdateAnalysisData()
        {
            try
            {
                // Ensure the active channel is still valid before attempting to read data.
                if (!_activeChannel.hasHandle())
                {
                    return;
                }

                // Monitor volume changes to ensure loudness measurements remain valid for the current gain level.
                // The read is taken under the shared lock; the reaction below stays outside it.
                float currentVolume;
                RESULT volumeResult;
                lock (_fmodLock ?? _fmodFallbackLock)
                {
                    volumeResult = _activeChannel.getVolume(out currentVolume);
                }
                if (volumeResult == RESULT.OK)
                {
                    // If the volume has changed significantly, reset the loudness analysis.
                    if (Math.Abs(currentVolume - _lastKnownVolume) > 0.001f)
                    {
                        _lastKnownVolume = currentVolume;
                        ResetLoudnessAnalysis();
                    }
                }

                // Retrieve RMS and Peak levels from the Metering DSP and apply smoothing.
                if (_meteringDsp.hasHandle())
                {
                    lock (_fmodLock ?? _fmodFallbackLock)
                    {
                        _meteringDsp.getMeteringInfo(IntPtr.Zero, out _meteringOutput);
                    }
                    if (_meteringOutput.numchannels > 0)
                    {
                        _lastChannelCount = _meteringOutput.numchannels;
                    }

                    int channels = Math.Min(_lastChannelCount, 32);
                    for (int i = 0; i < channels; i++)
                    {
                        if (i >= _meteringOutput.peaklevel.Length)
                        {
                            break;
                        }
                        float rawPeak = _meteringOutput.peaklevel[i];
                        float rawRms = _meteringOutput.rmslevel[i];

                        // Apply attack/decay smoothing logic for visual stability.
                        if (rawPeak >= _smoothedPeak[i])
                        {
                            _smoothedPeak[i] = rawPeak;
                        }
                        else
                        {
                            _smoothedPeak[i] = _smoothedPeak[i] * _smoothingFactor + rawPeak * (1.0f - _smoothingFactor);
                        }
                        if (rawRms >= _smoothedRMS[i])
                        {
                            _smoothedRMS[i] = rawRms;
                        }
                        else
                        {
                            _smoothedRMS[i] = _smoothedRMS[i] * _smoothingFactor + rawRms * (1.0f - _smoothingFactor);
                        }

                        // Track maximum peak and RMS values for session statistics.
                        if (rawPeak > _statMaxPeak[i])
                        {
                            _statMaxPeak[i] = rawPeak;
                        }
                        if (rawRms > _statMaxRMS[i])
                        {
                            _statMaxRMS[i] = rawRms;
                        }

                        // Update minimum RMS only if the signal is above the silence threshold.
                        if (20.0f * (float)Math.Log10(rawRms + 1e-5) > AnalysisSettings.SILENCE_THRESHOLD_DB)
                        {
                            if (_statMinRMS[i] == 0.0f || rawRms < _statMinRMS[i])
                            {
                                _statMinRMS[i] = rawRms;
                            }
                        }

                        // Detect digital clipping (0dBFS) and set the clip hold timer.
                        if (rawPeak >= 1.0f)
                        {
                            _statClipCount[i]++;
                            _clipResetTime[i] = DateTime.Now.Ticks + (_peakHoldTimeMs * 10000);
                        }
                    }
                }

                // Retrieve FFT spectrum data and update the history buffer for the spectrogram.
                if (_fftDsp.hasHandle())
                {
                    IntPtr dataPtr;
                    uint length;
                    lock (_fmodLock ?? _fmodFallbackLock)
                    {
                        _fftDsp.getParameterData((int)DSP_FFT.SPECTRUMDATA, out dataPtr, out length);
                    }
                    if (dataPtr != IntPtr.Zero && length > 0)
                    {
                        _fftData = (DSP_PARAMETER_FFT)Marshal.PtrToStructure(dataPtr, typeof(DSP_PARAMETER_FFT));
                        if (_fftData.numchannels > 0 && _fftData.length > 0)
                        {
                            // --- Frequency Data for Spectrum & Spectrogram ---
                            float[] currentSpectrum = new float[_fftData.length];
                            _fftData.getSpectrum(0, ref currentSpectrum);

                            // Add the latest spectrum data to the history for the spectrogram.
                            _spectrumHistory.Add(currentSpectrum);
                            if (_spectrumHistory.Count > AnalysisSettings.SPECTRUM_HISTORY_COUNT)
                            {
                                _spectrumHistory.RemoveAt(0);
                            }

                            // The DC (index 0) bin of the FFT spectrum is an unnormalised magnitude, not a signed DC offset.
                            _statDcOffset = currentSpectrum[0];

                            // --- Raw FFT spectrum data copied into the wave buffer ---
                            // The 'spectrum' field of the FFT structure holds per-channel frequency-domain values;
                            // getSpectrum() only copies them out, so this is not time-domain audio.
                            if (_waveData != null)
                            {
                                // Get a pointer to the start of the native spectrum data array.
                                IntPtr spectrumArrayPtr = Marshal.OffsetOf(typeof(DSP_PARAMETER_FFT), "spectrum_internal");
                                IntPtr firstChannelPtr = Marshal.ReadIntPtr(new IntPtr(dataPtr.ToInt64() + spectrumArrayPtr.ToInt64()));

                                // Copy the raw FFT spectrum floats starting at the first channel pointer into our wave buffer.
                                int samplesToCopy = Math.Min(_waveData.Length, _fftData.length * _fftData.numchannels);
                                Marshal.Copy(firstChannelPtr, _waveData, 0, samplesToCopy);
                            }
                        }
                    }
                }

                // Retrieve and track integrated loudness and true peak data.
                if (_loudnessDsp.hasHandle())
                {
                    IntPtr dataPtr;
                    uint length;
                    lock (_fmodLock ?? _fmodFallbackLock)
                    {
                        _loudnessDsp.getParameterData((int)DSP_LOUDNESS_METER.INFO, out dataPtr, out length);
                    }
                    if (dataPtr != IntPtr.Zero)
                    {
                        _loudnessInfo = (DSP_LOUDNESS_METER_INFO_TYPE)Marshal.PtrToStructure(dataPtr, typeof(DSP_LOUDNESS_METER_INFO_TYPE));

                        // Update session maximums for loudness metrics.
                        if (_loudnessInfo.momentaryloudness > _statMaxMomentaryLUFS)
                        {
                            _statMaxMomentaryLUFS = _loudnessInfo.momentaryloudness;
                        }
                        if (_loudnessInfo.shorttermloudness > _statMaxShortTermLUFS)
                        {
                            _statMaxShortTermLUFS = _loudnessInfo.shorttermloudness;
                        }
                        if (_loudnessInfo.maxtruepeak > _statMaxTruePeak)
                        {
                            _statMaxTruePeak = _loudnessInfo.maxtruepeak;
                        }
                    }
                }
            }
            catch
            {
                // Stop the render timer if an error occurs (e.g., channel released by main thread).
                // This prevents further exceptions and ensures application stability.
                renderTimer.Stop();
            }
        }

        #endregion
        #region Static Waveform Generation
        /// <summary>
        /// Reads the entire audio buffer to generate a static waveform image for the timeline view.
        /// </summary>
        /// <remarks>
        /// FMOD only guarantees the pointer returned by <c>Sound.lock</c> until the matching <c>Sound.unlock</c>,
        /// so the raw PCM bytes are copied into a managed buffer while the sound is locked and the sound is
        /// unlocked before any bitmap is allocated or drawn. The per-pixel decode and the GDI drawing then work
        /// on the managed copy, so no shared lock is ever held across an allocation, a loop or any drawing.
        /// </remarks>
        private void GenerateStaticWaveform()
        {
            if (!_activeSound.hasHandle())
            {
                return;
            }

            int width = 2048;
            int height = 200;

            // Query the length and format, then lock the sound and copy its bytes. Every FMOD call is
            // serialised on the shared lock; each hold only covers the individual native call.
            uint lengthBytes;
            SOUND_FORMAT format;
            int channels;
            int bits;
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                _activeSound.getLength(out lengthBytes, TIMEUNIT.PCMBYTES);
                _activeSound.getFormat(out _, out format, out channels, out bits);
            }

            int bytesPerSample = bits / 8;

            // Default to 16-bit resolution if the bit depth is reported as zero.
            if (bytesPerSample == 0)
            {
                bytesPerSample = 2;
            }

            int bytesPerFrame = bytesPerSample * channels;
            if (bytesPerFrame <= 0)
            {
                return;
            }

            // The managed copy that receives the locked bytes. It is allocated before the sound is locked,
            // so nothing is allocated while the lock is held.
            int pcmCapacity = lengthBytes > int.MaxValue ? int.MaxValue : (int)lengthBytes;
            byte[] pcm = new byte[pcmCapacity];

            uint len1 = 0;
            int samplesPerPixel = 1;
            long copiedBytes = 0;
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                RESULT res = _activeSound.@lock(0, lengthBytes, out IntPtr ptr1, out IntPtr ptr2, out len1, out uint len2);
                if (res != RESULT.OK)
                {
                    return;
                }

                long totalSamples = len1 / (uint)bytesPerFrame;
                samplesPerPixel = (int)Math.Max(1, totalSamples / width);

                // One sample per pixel plus the sample the last pixel reads, capped to what was locked and
                // to the copy's capacity.
                long neededBytes = (long)(width - 1) * samplesPerPixel * bytesPerFrame + bytesPerSample;
                if (neededBytes > len1)
                {
                    neededBytes = len1;
                }
                if (neededBytes > pcmCapacity)
                {
                    neededBytes = pcmCapacity;
                }

                // Copy the locked bytes into the managed buffer while the pointer is still valid. The
                // pointer is never touched again after the unlock below.
                if (neededBytes > 0)
                {
                    Marshal.Copy(ptr1, pcm, 0, (int)neededBytes);
                    copiedBytes = neededBytes;
                }

                _activeSound.unlock(ptr1, ptr2, len1, len2);
            }

            Bitmap bmp = new Bitmap(width, height);

            using (Graphics g = Graphics.FromImage(bmp))
            using (Pen pen = new Pen(AppTheme.WAVEFORM_STATIC, 1))
            {
                g.Clear(Color.Transparent);

                float yCenter = height / 2f;
                float yScale = height / 2f;

                // Iterate through each horizontal pixel of the bitmap, reading the managed copy only.
                for (int x = 0; x < width; x++)
                {
                    long offsetBytes = (long)x * samplesPerPixel * bytesPerFrame;
                    if (offsetBytes >= len1 || offsetBytes + bytesPerSample > copiedBytes)
                    {
                        break;
                    }

                    // Read a single sample value from the copied buffer.
                    float sampleVal = 0.0f;
                    int readOffset = (int)offsetBytes;

                    // Decode the sample based on its format.
                    try
                    {
                        switch (format)
                        {
                            case SOUND_FORMAT.PCM8:
                                sampleVal = (pcm[readOffset] - 128) / 128f;
                                break;
                            case SOUND_FORMAT.PCM16:
                                sampleVal = BitConverter.ToInt16(pcm, readOffset) / 32768f;
                                break;
                            case SOUND_FORMAT.PCM24:
                                int val24 = (pcm[readOffset] | (pcm[readOffset + 1] << 8) | (pcm[readOffset + 2] << 16));

                                // Sign extend the 24-bit value to a 32-bit integer.
                                if ((val24 & 0x800000) != 0)
                                {
                                    val24 |= unchecked((int)0xFF000000);
                                }
                                sampleVal = val24 / 8388608f;
                                break;
                            case SOUND_FORMAT.PCM32:
                                sampleVal = BitConverter.ToInt32(pcm, readOffset) / 2147483648f;
                                break;
                            case SOUND_FORMAT.PCMFLOAT:
                                sampleVal = BitConverter.ToSingle(pcm, readOffset);
                                break;
                        }
                    }
                    catch
                    {
                        // Break on any decoding error (e.g., end of the copied buffer).
                        break;
                    }

                    // Draw a vertical line representing the sample's amplitude.
                    g.DrawLine(pen, x, yCenter, x, yCenter + (sampleVal * yScale));
                }
            }

            // Dispose of the previous image before publishing the new one, so the render timer never draws
            // a bitmap that is being replaced.
            _staticWaveformBitmap?.Dispose();
            _staticWaveformBitmap = bmp;
        }

        #endregion
        #endregion

    }
}