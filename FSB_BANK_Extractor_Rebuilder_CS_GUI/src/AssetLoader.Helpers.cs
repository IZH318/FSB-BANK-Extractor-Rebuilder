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
 *  - Last Update: 2026-12-03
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
        /// <param name="openedAsSingleStream">
        /// Set when FMOD opened the container but it declares no sub-sounds. Such a container is valid (it is a single
        /// stream) and the caller must not treat the missing name as "unopenable".
        /// </param>
        /// <returns>The internal name of the FSB container, or null if it cannot be determined or is empty.</returns>
        private string GetFsbInternalName(string path, long offset, out bool openedAsSingleStream)
        {
            openedAsSingleStream = false;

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
                        // Both results are checked: a failed call leaves the out value untouched, so an unchecked
                        // failure would read as "zero sub-sounds" and promote an unenumerable handle to a valid
                        // single-stream container.
                        if (sound.getNumSubSounds(out int numSubSounds) != RESULT.OK
                            || sound.getLength(out uint length, TIMEUNIT.MS) != RESULT.OK)
                        {
                            // Nothing can be said about this container; leave the name and the flag unset.
                        }
                        else if (numSubSounds == 0)
                        {
                            // A container that opened but reports no sub-sounds is a single stream: it has no name to
                            // read (getName needs numSubSounds > 0) yet is parseable, so the caller is told about it.
                            // The length test keeps a zero-duration region from being promoted, because a stream that
                            // FMOD reports as zero milliseconds carries no audio to publish. The same test also gates
                            // the name probe in the branch below, so a container that declares sub-sounds but reports
                            // zero milliseconds is left unnamed as well.
                            openedAsSingleStream = length > 0;
                        }
                        else if (length > 0)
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