/**
 * @file NativeLibraryBitness.cs
 * @brief One PE-header bitness probe used by the FMOD, CELT, LAME and Vorbis loaders before a native library is loaded by path.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * FMOD, CELT, LAME, Vorbis (libogg/libvorbis), Opus and TwoLAME each ship an x86 and an x64 build in their own
 * per-architecture folder, and each loader picks the folder that matches the running process. When the matching
 * folder is absent the loader hands the other architecture's file to LoadLibraryW, which fails with Win32 error 193
 * (ERROR_BAD_EXE_FORMAT); that failure used to be discarded, so the caller reported the library as "not found" even
 * though a file of that name was present. Reading the image's machine field first turns the failure into a message
 * that names the real problem.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-15
 */

using System;
using System.IO;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Reads the target architecture out of a portable executable's header and compares it with the running process.
    /// </summary>
    internal static class NativeLibraryBitness
    {
        #region PE & CLI Header Constants
        private const ushort MachineI386 = 0x014C;
        private const ushort MachineAmd64 = 0x8664;
        private const ushort MachineArm = 0x01C0;
        private const ushort MachineThumb = 0x01C2;
        private const ushort MachineArmNt = 0x01C4;
        private const ushort MachineArm64 = 0xAA64;
        private const int DirectoryEntryComDescriptor = 14;
        private const uint CorFlag32BitRequired = 0x00000002;
        private const ushort OptionalHeaderMagicPe32 = 0x010B;
        private const ushort OptionalHeaderMagicPe32Plus = 0x020B;

        #endregion
        #region Architecture Enum
        /// <summary>
        /// Bitness a PE image declares, or <see cref="Architecture.Unknown"/> when the file is not a readable PE image.
        /// </summary>
        internal enum Architecture
        {
            /// <summary>Not a PE image, unreadable, or a machine this build does not name.</summary>
            Unknown,

            /// <summary>32-bit x86 (<c>IMAGE_FILE_MACHINE_I386</c>).</summary>
            X86,

            /// <summary>64-bit x86 (<c>IMAGE_FILE_MACHINE_AMD64</c>).</summary>
            X64,

            /// <summary>64-bit ARM (<c>IMAGE_FILE_MACHINE_ARM64</c>).</summary>
            Arm64,

            /// <summary>32-bit ARM (<c>IMAGE_FILE_MACHINE_ARM</c>, <c>THUMB</c> or <c>ARMNT</c>).</summary>
            Arm,

            /// <summary>IL-only managed image (no 32BITREQUIRED flag), loadable by either bitness.</summary>
            Managed,

            /// <summary>
            /// Managed image whose CLI header sets <c>COMIMAGE_FLAGS_32BITREQUIRED</c>: a 32-bit only assembly. It is
            /// not a native DLL, and unlike <see cref="Managed"/> it is loadable only by a 32-bit process.
            /// </summary>
            ManagedX86
        }

        #endregion
        #region Process Architecture Name
        /// <summary>
        /// Architecture folder name of the running process, either <c>x64</c> or <c>x86</c>.
        /// </summary>
        public static string ProcessArchitectureName
        {
            get { return Environment.Is64BitProcess ? "x64" : "x86"; }
        }

        #endregion
        #region PE & CLI Header Probing
        /// <summary>
        /// Reads the architecture an image declares in its PE header.
        /// </summary>
        /// <param name="path">Candidate library or executable.</param>
        /// <returns>
        /// The declared architecture, or <see cref="Architecture.Unknown"/> when the file cannot be read as a PE image.
        /// The caller treats <c>Unknown</c> as "let the loader decide": a managed assembly or wrapper file must not be
        /// rejected by this check.
        /// </returns>
        public static Architecture Read(string path)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    if (stream.Length < 0x40 || reader.ReadUInt16() != 0x5A4D)
                    {
                        return Architecture.Unknown;
                    }

                    stream.Position = 0x3C;
                    int peOffset = reader.ReadInt32();
                    if (peOffset <= 0 || peOffset + 6 > stream.Length)
                    {
                        return Architecture.Unknown;
                    }

                    stream.Position = peOffset;
                    if (reader.ReadUInt32() != 0x00004550)
                    {
                        return Architecture.Unknown;
                    }

                    ushort machine = reader.ReadUInt16();
                    // A managed AnyCPU assembly has machine 0x014C but loads in both bitnesses; a managed assembly that
                    // sets 32BITREQUIRED in its CLI header has machine 0x014C as well but loads only in a 32-bit
                    // process. A platform:x64 managed image has machine 0x8664, so it still follows the native x64
                    // path below.
                    if (machine == MachineI386)
                    {
                        Architecture managed = ReadManagedArchitecture(reader, stream, peOffset);
                        if (managed != Architecture.Unknown)
                        {
                            return managed;
                        }
                    }

                    switch (machine)
                    {
                        case MachineI386: return Architecture.X86;
                        case MachineAmd64: return Architecture.X64;
                        case MachineArm64: return Architecture.Arm64;
                        case MachineArm:
                        case MachineThumb:
                        case MachineArmNt: return Architecture.Arm;
                        default: return Architecture.Unknown;
                    }
                }
            }
            catch (Exception)
            {
                return Architecture.Unknown;
            }
        }

        /// <summary>
        /// Returns the managed architecture a PE32 image declares, or <see cref="Architecture.Unknown"/> when the image
        /// carries no CLI header.
        /// </summary>
        /// <param name="reader">Reader positioned in the image header.</param>
        /// <param name="stream">Image stream, used for length checks and RVA mapping.</param>
        /// <param name="peOffset">Offset of the PE signature.</param>
        /// <returns>
        /// <see cref="Architecture.Managed"/> for an IL-only assembly without the 32BITREQUIRED flag,
        /// <see cref="Architecture.ManagedX86"/> for one that sets it, and <see cref="Architecture.Unknown"/> when the
        /// image is native (its CLI directory is empty) so the caller falls back to the machine field.
        /// </returns>
        private static Architecture ReadManagedArchitecture(BinaryReader reader, FileStream stream, int peOffset)
        {
            long optional = peOffset + 24L;
            if (optional + 2 > stream.Length)
            {
                return Architecture.Unknown;
            }

            stream.Position = optional;
            ushort magic = reader.ReadUInt16();
            if (magic != OptionalHeaderMagicPe32 && magic != OptionalHeaderMagicPe32Plus)
            {
                return Architecture.Unknown;
            }

            long directories = optional + (magic == OptionalHeaderMagicPe32 ? 96 : 112);
            long cliDirectory = directories + DirectoryEntryComDescriptor * 8L;
            if (cliDirectory + 4 > stream.Length)
            {
                return Architecture.Unknown;
            }

            stream.Position = cliDirectory;
            uint cliRva = reader.ReadUInt32();
            if (cliRva == 0)
            {
                return Architecture.Unknown;
            }

            stream.Position = peOffset + 6;
            ushort sectionCount = reader.ReadUInt16();
            stream.Position = peOffset + 20;
            ushort optionalSize = reader.ReadUInt16();
            long section = optional + optionalSize;
            for (int i = 0; i < sectionCount; i++)
            {
                if (section + 24 > stream.Length)
                {
                    return Architecture.Unknown;
                }

                stream.Position = section + 8;
                uint virtualSize = reader.ReadUInt32();
                stream.Position = section + 12;
                uint virtualAddress = reader.ReadUInt32();
                stream.Position = section + 16;
                uint rawSize = reader.ReadUInt32();
                stream.Position = section + 20;
                uint rawPointer = reader.ReadUInt32();
                if (cliRva >= virtualAddress && cliRva < virtualAddress + Math.Max(virtualSize, rawSize))
                {
                    long cliHeader = rawPointer + (cliRva - virtualAddress);
                    if (cliHeader + 20 > stream.Length)
                    {
                        return Architecture.Unknown;
                    }

                    // A managed assembly that requires 32 bits is still managed - it is not a native x86 DLL - but it
                    // must be reported as loadable only by a 32-bit process, because loading it into a 64-bit one
                    // fails with ERROR_BAD_EXE_FORMAT exactly like the native mismatch this probe exists for.
                    stream.Position = cliHeader + 16;
                    uint corFlags = reader.ReadUInt32();
                    return (corFlags & CorFlag32BitRequired) != 0 ? Architecture.ManagedX86 : Architecture.Managed;
                }

                section += 40;
            }

            return Architecture.Unknown;
        }

        #endregion
        #region Bitness Compatibility Check
        /// <summary>
        /// Returns whether the running process can load the given image.
        /// </summary>
        /// <param name="path">Candidate library.</param>
        /// <returns>
        /// <c>false</c> only when the file is a PE image whose machine field, or whose managed 32BITREQUIRED flag, names
        /// an architecture this process cannot load; <c>true</c> for <see cref="Architecture.Unknown"/>, so an
        /// unreadable or non-image file is left to <c>LoadLibraryW</c>.
        /// </returns>
        public static bool IsCompatible(string path)
        {
            switch (Read(path))
            {
                case Architecture.Unknown:
                case Architecture.Managed:
                    return true;
                case Architecture.X86:
                case Architecture.ManagedX86:
                    // A 32-bit only managed assembly fails to load in a 64-bit process just like a native x86 DLL does.
                    return !Environment.Is64BitProcess;
                case Architecture.X64:
                    // A 64-bit process can load x64 images; on ARM64 Windows this runs under x64 emulation, so the
                    // architecture name alone must not reject the bundled x64 DLLs.
                    return Environment.Is64BitProcess;
                default:
                    return false;
            }
        }

        #endregion
        #region Describe & Process Architecture Helpers
        /// <summary>
        /// Describes a wrong-bitness image for an error message.
        /// </summary>
        /// <param name="path">The image that does not match the process.</param>
        /// <returns>For example <c>D:\...\libmp3lame.dll is a 64-bit (x64) DLL, while this process is 32-bit (x86)</c>.</returns>
        public static string Describe(string path)
        {
            return string.Format(
                "{0} is {1}, while this process is {2}",
                path,
                DescribeImage(Read(path)),
                DescribeProcess());
        }

        /// <summary>
        /// Describes this process for an error message, for example <c>32-bit (x86)</c>.
        /// </summary>
        /// <returns>The bitness and architecture of the running process.</returns>
        public static string DescribeProcess()
        {
            if (!Environment.Is64BitProcess)
            {
                return "32-bit (x86)";
            }

            return IsArm64Process() ? "64-bit (ARM64)" : "64-bit (x64)";
        }

        private static string DescribeImage(Architecture architecture)
        {
            switch (architecture)
            {
                case Architecture.X86: return "a 32-bit (x86) DLL";
                case Architecture.X64: return "a 64-bit (x64) DLL";
                case Architecture.Arm64: return "a 64-bit (ARM64) DLL";
                case Architecture.Arm: return "a 32-bit (ARM) DLL";
                case Architecture.Managed: return "a managed (AnyCPU) assembly";
                case Architecture.ManagedX86: return "a managed (x86) assembly";
                default: return "not a readable PE image";
            }
        }

        private static bool IsArm64Process()
        {
            string architecture = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432");
            if (string.IsNullOrEmpty(architecture))
            {
                architecture = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");
            }

            return string.Equals(architecture, "ARM64", StringComparison.OrdinalIgnoreCase);
        }
        #endregion
    }
}
