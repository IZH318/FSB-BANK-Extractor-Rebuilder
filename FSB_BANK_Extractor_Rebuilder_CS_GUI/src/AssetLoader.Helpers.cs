/**
 * @file AssetLoader.Helpers.cs
 * @brief Partial of the asset loader: FSB helpers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AssetLoader</c> class (the FMOD .bank/.fsb discovery and
 * analysis engine). It holds <c>GetFsbInternalName</c>, which briefly opens a container to
 * read its internal name.
 * The code is a verbatim move from the former single-file AssetLoader.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-18
 */

using System;
using System.Runtime.InteropServices;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AssetLoader
    {
        #region 7. Helpers

        /// <summary>
        /// Retrieves the internal name of an FSB container by briefly opening it to read metadata.
        /// </summary>
        /// <param name="path">The path to the file containing the FSB data.</param>
        /// <param name="offset">The offset of the FSB data within the file.</param>
        /// <returns>The internal name of the FSB container, or null if it cannot be determined or is empty.</returns>
        private string GetFsbInternalName(string path, long offset)
        {
            if (offset < 0 || offset > uint.MaxValue)
            {
                return null;
            }

            string name = null;
            Sound sound = new Sound();
            try
            {
                // The guarded window covers only the transient open, its metadata probes and the release
                // of the handle; nothing else runs under SyncLock. Every FMOD call on a handle must be
                // serialized, so the release is kept inside the same window that created the handle; the finally
                // block repeats it under the same lock, but only as the safety net for a locked block that threw.
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)offset };

                    // Attempt to open the stream just long enough to read the header metadata.
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSubSounds);
                        sound.getLength(out uint length, TIMEUNIT.MS);

                        // Only a container that reports both sub-sounds and a non-zero length is probed for a name;
                        // a container with no sub-sounds, or with a zero reported length, is left unnamed.
                        if (numSubSounds > 0 && length > 0)
                        {
                            sound.getName(out name, MAX_NAME_BUFFER);
                        }
                    }

                    Utilities.SafeRelease(ref sound);
                }
            }
            finally
            {
                // Safety net for the case where the locked block threw before its own release ran.
                // The sound handle is temporary and must be released immediately under the synchronization lock.
                lock (_fmodLock)
                {
                    Utilities.SafeRelease(ref sound);
                }
            }
            return name;
        }

        #endregion
    }
}