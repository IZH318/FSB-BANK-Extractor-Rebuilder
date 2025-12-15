using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using FMOD;
using FMOD.Studio;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 5. File Analysis (Core Logic)

        /// <summary>
        /// Loads a .strings.bank file manually to refresh asset names in the UI.
        /// </summary>
        private void LoadStringsBankManually()
        {
            OpenFileDialog ofd = new OpenFileDialog
            {
                Filter = "FMOD Strings Bank|*.strings.bank",
                Title = "Select Strings Bank (e.g. Master.strings.bank)"
            };

            if (ofd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    if (_studioSystem.isValid())
                    {
                        RESULT res = _studioSystem.loadBankFile(ofd.FileName, LOAD_BANK_FLAGS.NORMAL, out Bank sb);
                        if (res == RESULT.OK || res == RESULT.ERR_EVENT_ALREADY_LOADED)
                        {
                            treeViewInfo.BeginUpdate();
                            RefreshNodeNamesRecursive(treeViewInfo.Nodes);
                            treeViewInfo.EndUpdate();
                            MessageBox.Show("Strings Bank loaded. Node names have been refreshed.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            CheckFmodResult(res);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Failed to load strings bank: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        /// <summary>
        /// Recursively traverses the tree and updates node names based on loaded FMOD data.
        /// </summary>
        /// <param name="nodes">The collection of nodes to refresh.</param>
        private void RefreshNodeNamesRecursive(TreeNodeCollection nodes)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Tag is NodeData data)
                {
                    string newName = null;
                    if (data is EventNode eventNode && eventNode.EventObject.isValid())
                    {
                        eventNode.EventObject.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = p.Substring(p.LastIndexOf('/') + 1);
                    }
                    else if (data is BankNode bankNode && bankNode.BankObject.isValid())
                    {
                        bankNode.BankObject.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = Path.GetFileName(p);
                    }
                    else if (data is BusNode busNode && busNode.BusObject.isValid())
                    {
                        busNode.BusObject.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = p.Substring(p.LastIndexOf('/') + 1);
                    }

                    if (!string.IsNullOrEmpty(newName) && newName != node.Text)
                    {
                        node.Text = newName;
                    }
                }
                if (node.Nodes.Count > 0) RefreshNodeNamesRecursive(node.Nodes);
            }
        }

        /// <summary>
        /// Analyzes a .bank file to find and list embedded FSB audio containers.
        /// This method performs a definitive FMOD validation before creating any tree nodes to prevent artifacts.
        /// </summary>
        /// <param name="path">The file path of the .bank file.</param>
        /// <param name="root">The root TreeNode to populate with results.</param>
        /// <param name="progressReporter">A callback to report detailed progress updates.</param>
        private void AnalyzeBankFile(string path, TreeNode root, Action<string, int> progressReporter)
        {
            if (_isClosing) return;
            root.Tag = new BankNode(path);

            var fsbOffsets = new List<uint>();

            progressReporter("Scanning for embedded FSB chunks...", 10);
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < 64) return;
                    byte[] buffer = new byte[FILE_READ_BUFFER_SIZE];
                    int bytesRead;

                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        long bufferStartOffset = fs.Position - bytesRead;
                        for (int i = 0; i < bytesRead - 4; i++)
                        {
                            if (buffer[i] == 'F' && buffer[i + 1] == 'S' && buffer[i + 2] == 'B')
                            {
                                if (IsValidFsbHeader(buffer, i))
                                {
                                    fsbOffsets.Add((uint)(bufferStartOffset + i));
                                }
                            }
                        }
                        if (fs.Position < fs.Length) fs.Seek(-60, SeekOrigin.Current);
                    }
                }
            }
            catch (IOException) { return; }

            progressReporter($"Found {fsbOffsets.Count} potential FSB chunk(s). Validating...", 30);
            if (fsbOffsets.Count == 0) return;

            HashSet<string> usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int fsbCounter = 0;

            foreach (var offset in fsbOffsets)
            {
                fsbCounter++;
                int subProgress = 30 + (int)(((float)fsbCounter / fsbOffsets.Count) * 60);
                progressReporter($"Validating chunk {fsbCounter}/{fsbOffsets.Count}...", subProgress);

                // First, perform a deep validation via FMOD.
                // The GetFsbInternalName method includes checks like numSubSounds > 0 and length > 0.
                // If it returns a non-null string, the FSB is guaranteed to be valid.
                string rawName = GetFsbInternalName(path, offset);

                // Create the node only if the validation succeeds (rawName is not null).
                if (rawName != null)
                {
                    string baseName = !string.IsNullOrEmpty(rawName)
                        ? Path.GetFileNameWithoutExtension(rawName)
                        : $"{Path.GetFileNameWithoutExtension(path)}_{offset:X}";

                    string finalName = baseName + ".fsb";
                    int dupeCounter = 1;

                    while (usedNames.Contains(finalName))
                    {
                        finalName = $"{baseName}_{dupeCounter++}.fsb";
                    }
                    usedNames.Add(finalName);

                    // Create the node with confidence after successful validation.
                    TreeNode fsbNode = new TreeNode(finalName, ImageIndex.Folder, ImageIndex.Folder);
                    fsbNode.Tag = new FsbFileNode(path, offset);
                    root.Nodes.Add(fsbNode);

                    // Proceed with the actual parsing.
                    ParseFsbFromSource(path, offset, fsbNode, progressReporter);
                }
                // Otherwise, if GetFsbInternalName returns null, it is likely an FADPCM data artifact and should be ignored.
            }
        }

        /// <summary>
        /// Validates if the data at a given index within a buffer corresponds to a valid FSB header.
        /// This implementation supports FSB1 through FSB5 with stricter checks to prevent false positives.
        /// </summary>
        /// <param name="buffer">The byte array buffer containing the file chunk.</param>
        /// <param name="index">The starting index within the buffer where the potential header starts.</param>
        /// <returns>true if the header is valid; otherwise, false.</returns>
        private bool IsValidFsbHeader(byte[] buffer, int index)
        {
            try
            {
                // Check if there is enough data in the buffer for at least a 32-byte header (FSB4 standard).
                // Using FSBSpecs.LegacyAlignment as a safe minimum chunk check size.
                if (index + FsbSpecs.LegacyAlignment > buffer.Length)
                {
                    return false;
                }

                // Verify the 'FSB' signature.
                if (buffer[index] != 'F' || buffer[index + 1] != 'S' || buffer[index + 2] != 'B')
                {
                    return false;
                }

                byte versionChar = buffer[index + 3];

                if (versionChar == '5')
                {
                    // For FSB5, the number of samples must be a positive integer.
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_0x08);
                    if (numSamples <= 0) return false;

                    uint sampleHeadersSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x0C);
                    uint dataSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x10);

                    // Both the sample header size and data size must be non-zero for a valid FSB5 structure.
                    if (sampleHeadersSize == 0 || dataSize == 0) return false;

                    return true;
                }
                else if (versionChar >= '2' && versionChar <= '4') // FSB2, 3, 4.
                {
                    // Perform minimal structural validation for legacy FSB formats using explicit offsets.
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_NumSamples);
                    int shdrSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_SHdrSize);
                    int dataSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_DataSize);

                    // 1. All sizes (samples, header, data) must be greater than zero.
                    if (numSamples <= 0 || shdrSize <= 0 || dataSize <= 0) return false;

                    // 2. The total header size must be a multiple of the sample count, and each individual header size must be within a reasonable range.
                    if (shdrSize % numSamples != 0) return false;

                    int singleHeaderSize = shdrSize / numSamples;
                    if (singleHeaderSize < FsbSpecs.MinSampleHeaderSize || singleHeaderSize > FsbSpecs.MaxSampleHeaderSize) return false;

                    return true;
                }
                else if (versionChar == '1')
                {
                    // FSB1 has a simple structure, making it prone to false positives.
                    // Therefore, only perform a basic check on the sample count.
                    int numSamples = BitConverter.ToInt32(buffer, index + 4);
                    if (numSamples <= 0) return false;
                    return true;
                }

                return false;
            }
            catch
            {
                // An exception during data reading indicates an invalid structure.
                return false;
            }
        }


        /// <summary>
        /// Analyzes a standalone .fsb file and populates the given root node.
        /// </summary>
        /// <param name="path">The file path of the .fsb file.</param>
        /// <param name="root">The root TreeNode to populate with results.</param>
        /// <param name="progressReporter">A callback to report detailed progress updates.</param>
        private void AnalyzeFsbFile(string path, TreeNode root, Action<string, int> progressReporter)
        {
            if (_isClosing) return;
            root.Tag = new FsbFileNode(path, 0); // Standalone FSB has an offset of 0.
            ParseFsbFromSource(path, 0, root, progressReporter);
        }

        /// <summary>
        /// Parses the FSB container. 
        /// Uses FMOD API for FSB5, and fallback manual parsing for FSB1-4.
        /// </summary>
        /// <param name="path">The path to the source file (.bank or .fsb).</param>
        /// <param name="offset">The offset of the FSB data within the source file.</param>
        /// <param name="parentNode">The parent TreeNode to which sub-sound nodes will be added.</param>
        /// <param name="progressReporter">A callback to report detailed progress updates.</param>
        private void ParseFsbFromSource(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            if (_isClosing) return;

            // 1. Determine FSB Version first.
            char version = '0';
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    fs.Seek(offset + 3, SeekOrigin.Begin);
                    version = (char)fs.ReadByte();
                }
            }
            catch { return; }

            // 2. Dispatch based on version.
            // FMOD Studio API (v2.0+) is designed for FSB5. It often fails to load legacy FSB headers.
            if (version == '5')
            {
                ParseFsbViaFmod(path, offset, parentNode, progressReporter);
            }
            else
            {
                // Try manual parsing for Legacy versions (FSB 1, 2, 3, 4)
                bool manualSuccess = ParseLegacyFsb(path, offset, parentNode, version, progressReporter);

                // If manual parsing failed (or not fully supported), fall back to FMOD
                // (Though FMOD usually fails here too, it's a safety net).
                if (!manualSuccess)
                {
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                }
            }
        }

        /// <summary>
        /// Uses FMOD Core API to open stream and list sub-sounds.
        /// </summary>
        private void ParseFsbViaFmod(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            Sound sound = new Sound();
            Sound subSound = new Sound();

            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };

                    // Added MODE.IGNORETAGS to prevent FMOD from trying to parse ID3 tags which can cause issues in raw streams
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM | MODE.IGNORETAGS, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSub);

                        if (numSub > 0)
                        {
                            for (int i = 0; i < numSub; i++)
                            {
                                if (_isClosing) break;
                                int subSoundProgress = (int)((float)(i + 1) / numSub * 100);
                                progressReporter($"Processing sub-sound {i + 1}/{numSub}", subSoundProgress);

                                sound.getSubSound(i, out subSound);
                                AudioInfo info = GetAudioInfo(subSound, i, path, offset);

                                string displayName = string.IsNullOrEmpty(info.Name) ? $"Sub_{i}" : info.Name;
                                TreeNode node = new TreeNode(displayName, ImageIndex.Audio, ImageIndex.Audio)
                                {
                                    Tag = new AudioDataNode(info, offset, path)
                                };
                                parentNode.Nodes.Add(node);
                                SafeRelease(ref subSound);
                            }
                        }
                        else
                        {
                            // Single sound case
                            AudioInfo info = GetAudioInfo(sound, 0, path, offset);
                            if (info.LengthMs > 0)
                            {
                                string displayName = string.IsNullOrEmpty(info.Name) ? Path.GetFileNameWithoutExtension(path) : info.Name;
                                TreeNode node = new TreeNode(displayName, ImageIndex.Audio, ImageIndex.Audio)
                                {
                                    Tag = new AudioDataNode(info, offset, path)
                                };
                                parentNode.Nodes.Add(node);
                            }
                        }
                    }
                }
            }
            finally { SafeRelease(ref sound); }
        }

        /// <summary>
        /// Manually parses legacy FSB headers (FSB3, FSB4) to extract file info without relying on FMOD.
        /// This enables support for MP3, IMA ADPCM, etc. in legacy containers where FMOD fails to load the header.
        /// This version ensures all mode flags are correctly passed to the AudioInfo struct.
        /// </summary>
        /// <param name="path">The full path to the .bank/.fsb file.</param>
        /// <param name="offset">The byte offset where the FSB container starts.</param>
        /// <param name="parentNode">The TreeNode to attach found sounds to.</param>
        /// <param name="version">The FSB version char ('1', '2', '3', '4').</param>
        /// <param name="progressReporter">Callback for progress updates.</param>
        /// <returns>True if parsing was successful, otherwise false.</returns>
        private bool ParseLegacyFsb(string path, uint offset, TreeNode parentNode, char version, Action<string, int> progressReporter)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(offset, SeekOrigin.Begin);

                    int numSamples = 0;
                    int shdrSize = 0;
                    long sampleHeaderStart = 0;
                    long dataStartOffset = 0;
                    uint globalMode = 0;

                    // 1. Parse the main FSB header based on the version using defined specs.
                    if (version == '4')
                    {
                        // FSB4 Header Structure Check.
                        br.ReadBytes(4); // Skip Signature (FSB4).
                        numSamples = br.ReadInt32(); // Offset_FSB4_NumSamples (0x04).
                        shdrSize = br.ReadInt32();   // Offset_FSB4_SHdrSize   (0x08).
                        br.ReadInt32();              // Offset_FSB4_DataSize   (0x0C).
                        br.ReadUInt32();             // Offset_FSB4_Version    (0x10).
                        globalMode = br.ReadUInt32();// Offset_FSB4_Mode       (0x14).

                        // FSB4 has an additional 24 bytes (Zero/Hash) after the standard fields.
                        // 0x18 (24) + 24 bytes = 48 bytes (HeaderSize_FSB4).
                        fs.Seek(24, SeekOrigin.Current);

                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB4 + shdrSize;
                    }
                    else if (version == '3')
                    {
                        // FSB3 Header Structure Check.
                        br.ReadBytes(4); // Skip Signature (FSB3).
                        numSamples = br.ReadInt32(); // Offset_FSB3_NumSamples (0x04).
                        shdrSize = br.ReadInt32();   // Offset_FSB3_SHdrSize   (0x08).
                        br.ReadInt32();              // Offset_FSB3_DataSize   (0x0C).
                        br.ReadUInt32();             // Offset_FSB3_Version    (0x10).
                        globalMode = br.ReadUInt32();// Offset_FSB3_Mode       (0x14).

                        // FSB3 Header ends immediately after Mode (24 bytes total).
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB3 + shdrSize;
                    }
                    else
                    {
                        // Skip FSB1/2 as they are not fully implemented here.
                        return false;
                    }

                    long currentDataPointer = dataStartOffset;

                    // 2. Parse the individual sample headers.
                    for (int i = 0; i < numSamples; i++)
                    {
                        // Seek to the exact start of the current sample header.
                        fs.Seek(sampleHeaderStart, SeekOrigin.Begin);

                        // Use ushort for size to match struct definition.
                        ushort size = br.ReadUInt16();

                        // Pre-calculate the offset for the next header based on the current header size.
                        int nextHeaderOffset = (int)fs.Position - 2 + size;

                        byte[] nameBytes = br.ReadBytes(FsbSpecs.NameFieldLength);
                        string name = System.Text.Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');

                        uint lengthSamples = br.ReadUInt32();
                        uint lengthCompressedBytes = br.ReadUInt32();
                        uint loopStart = br.ReadUInt32();
                        uint loopEnd = br.ReadUInt32();
                        uint mode = br.ReadUInt32();
                        int defFreq = br.ReadInt32();
                        ushort defVol = br.ReadUInt16();
                        short defPan = br.ReadInt16();
                        ushort defPri = br.ReadUInt16();
                        ushort numChannels = br.ReadUInt16();

                        // 3. Construct the AudioInfo object from the parsed data.
                        AudioInfo info = new AudioInfo
                        {
                            Name = string.IsNullOrEmpty(name) ? $"Sample_{i}" : name,
                            Index = i,
                            SourcePath = path,
                            FileOffset = offset,
                            DataOffset = (uint)(currentDataPointer - offset),
                            DataLength = lengthCompressedBytes,
                            Channels = numChannels > 0 ? numChannels : 1, // Ensure at least one channel.
                            LengthPcm = lengthSamples,
                            Bits = 16, // Default to 16-bit.
                            Frequency = defFreq > 0 ? defFreq : 44100,
                            Type = SOUND_TYPE.RAW,
                            Format = SOUND_FORMAT.NONE,
                            Mode = (MODE)mode, // Assign the full mode flags to preserve all info.
                            LoopStart = loopStart,
                            LoopEnd = loopEnd > lengthSamples ? lengthSamples : loopEnd
                        };

                        // Parse mode flags using the enum bitmasks for clarity.
                        if ((mode & (uint)FsbModeFlags.Bits8) != 0) info.Bits = 8;
                        if ((mode & (uint)FsbModeFlags.Mono) != 0) info.Channels = 1;
                        if ((mode & (uint)FsbModeFlags.Stereo) != 0) info.Channels = 2;

                        // Convert loop points from samples to milliseconds for consistency.
                        if (info.Frequency > 0)
                        {
                            info.LoopStart = (uint)(info.LoopStart * 1000.0 / info.Frequency);
                            info.LoopEnd = (uint)(info.LoopEnd * 1000.0 / info.Frequency);
                        }
                        else
                        {
                            info.LoopStart = 0;
                            info.LoopEnd = 0;
                        }

                        // Parse format-specific flags.
                        if ((mode & (uint)FsbModeFlags.MpegPadded) != 0 || (mode & (uint)FsbModeFlags.Mpeg) != 0)
                        {
                            info.Type = SOUND_TYPE.MPEG;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
                        {
                            // Treat IMA ADPCM as a RAW container, but explicitly mark the format.
                            info.Type = SOUND_TYPE.RAW;
                            info.Format = SOUND_FORMAT.BITSTREAM; // Placeholder for non-FMOD standard type.
                        }
                        else if ((mode & (uint)FsbModeFlags.Xma) != 0)
                        {
                            info.Type = SOUND_TYPE.XMA;
                        }
                        else if ((mode & (uint)FsbModeFlags.Vag) != 0)
                        {
                            // VAG is typically PlayStation ADPCM.
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }

                        TreeNode node = new TreeNode(info.Name, ImageIndex.Audio, ImageIndex.Audio);
                        node.Tag = new AudioDataNode(info, offset, path);
                        parentNode.Nodes.Add(node);

                        // 4. Advance pointers to the next data and header locations.
                        // Move to the precisely calculated start of the next header.
                        sampleHeaderStart = nextHeaderOffset;
                        currentDataPointer += lengthCompressedBytes;

                        // Apply alignment for certain formats (FSB4 uses 32-byte alignment for data chunks).
                        // Reference: Luigi Auriemma's fsbext logic for data alignment.
                        if (version == '4' || (globalMode & (uint)FsbModeFlags.Stereo) != 0)
                        {
                            if ((currentDataPointer % FsbSpecs.LegacyAlignment) != 0)
                                currentDataPointer += FsbSpecs.LegacyAlignment - (currentDataPointer % FsbSpecs.LegacyAlignment);
                        }
                    }
                }
                progressReporter($"Manually parsed FSB{version}.", 100);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Uses the FMOD Studio API to load a bank and identify its logical events.
        /// </summary>
        /// <param name="path">The file path of the .bank file.</param>
        /// <param name="root">The root TreeNode representing the bank.</param>
        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing || !_studioSystem.isValid()) return;

            RESULT res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out Bank bank);

            // Handle the case where the bank is already loaded by the system.
            if (res == RESULT.ERR_EVENT_ALREADY_LOADED)
            {
                _studioSystem.getBankList(out Bank[] loaded);
                foreach (var b in loaded)
                {
                    b.getPath(out string p);
                    if (Path.GetFileName(p) == Path.GetFileName(path))
                    {
                        bank = b;
                        res = RESULT.OK;
                        break;
                    }
                }
            }

            if (res == RESULT.OK)
            {
                if (root.Tag is BankNode nd) nd.FmodObject = bank;

                bank.getEventCount(out int evtCount);
                if (evtCount > 0)
                {
                    TreeNode evtGroup = new TreeNode($"Events ({evtCount})", ImageIndex.Folder, ImageIndex.Folder);
                    root.Nodes.Insert(0, evtGroup);

                    bank.getEventList(out EventDescription[] events);
                    foreach (var evt in events)
                    {
                        evt.getPath(out string p);
                        evt.getID(out GUID id);
                        string name = string.IsNullOrEmpty(p) ? GuidToString(id) : p.Substring(p.LastIndexOf('/') + 1);

                        TreeNode node = new TreeNode(name, ImageIndex.Event, ImageIndex.Event)
                        {
                            Tag = new EventNode(evt)
                        };
                        evtGroup.Nodes.Add(node);
                    }
                }
            }
        }

        /// <summary>
        /// Gets the internal name of an FSB container.
        /// Also validates if the sound has actual content (SubSounds > 0).
        /// </summary>
        private string GetFsbInternalName(string path, uint offset)
        {
            string name = "";
            Sound sound = new Sound();
            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };

                    // OPENONLY | CREATESTREAM to read header without loading data
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        // Check if the container actually contains any sounds.
                        // FADPCM artifacts often appear as valid headers but contain 0 sub-sounds.
                        sound.getNumSubSounds(out int numSubSounds);

                        // If it has no sounds inside, it's garbage.
                        if (numSubSounds <= 0)
                        {
                            return null;
                        }

                        // Double-check duration as well.
                        sound.getLength(out uint length, TIMEUNIT.MS);
                        if (length == 0)
                        {
                            return null;
                        }

                        sound.getName(out name, 256);
                    }
                    else
                    {
                        return null; // FMOD couldn't parse it, so ignore it.
                    }
                }
            }
            catch
            {
                return null;
            }
            finally { SafeRelease(ref sound); }
            return name;
        }

        /// <summary>
        /// Parses the FSB5 header to find the exact offset and length of a specific sample's data.
        /// </summary>
        /// <param name="filePath">The path to the file containing the FSB data.</param>
        /// <param name="fsbChunkOffset">The starting offset of the FSB chunk within the file.</param>
        /// <param name="sampleIndex">The index of the sample to find.</param>
        /// <returns>A tuple containing the data offset (relative to FSB start) and data length.</returns>
        private (uint, uint) ParseFsbHeaderAndGetSampleInfo(string filePath, uint fsbChunkOffset, int sampleIndex)
        {
            try
            {
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(fsbChunkOffset, SeekOrigin.Begin);

                    // Read the main FSB5 header.
                    if (new string(br.ReadChars(4)) != FsbSpecs.SignatureFSB5) return (0, 0);

                    br.ReadInt32(); // Version
                    int numSamples = br.ReadInt32();
                    if (sampleIndex >= numSamples) return (0, 0);

                    uint sampleHeadersSize = br.ReadUInt32();
                    uint dataSize = br.ReadUInt32();
                    uint headerVersion = br.ReadUInt32();

                    // Determine the size of each sample header entry based on the header version.
                    uint sampleHeaderEntrySize;
                    uint sampleHeaderFieldsOffset;

                    if (headerVersion == 0)
                    {
                        sampleHeaderEntrySize = FsbSpecs.SampleHeaderSize_Ver0;
                        sampleHeaderFieldsOffset = FsbSpecs.SampleDataOffset_Ver0;
                    }
                    else
                    {
                        sampleHeaderEntrySize = FsbSpecs.SampleHeaderSize_Ver1;
                        sampleHeaderFieldsOffset = FsbSpecs.SampleDataOffset_Ver1;
                    }

                    long sampleHeaderTableStart = fsbChunkOffset + FsbSpecs.HeaderSize_FSB5;

                    // Read the sample header table to find the specific sample's header.
                    long sampleHeaderOffset = sampleHeaderTableStart + (sampleHeaderEntrySize * sampleIndex);
                    if (sampleHeaderOffset >= fs.Length) return (0, 0);

                    fs.Seek(sampleHeaderOffset, SeekOrigin.Begin);

                    // Parse the individual sample header to get the data offset and length.
                    fs.Seek(sampleHeaderFieldsOffset, SeekOrigin.Current);

                    uint sampleDataOffset = br.ReadUInt32();
                    uint sampleDataLength = br.ReadUInt32();

                    // Calculate where the main data section begins.
                    uint dataSectionStart = (uint)(sampleHeaderTableStart + sampleHeadersSize);

                    // Calculate the final data offset relative to the start of the FSB chunk.
                    uint dataOffsetInFsb = (dataSectionStart - (uint)fsbChunkOffset) + sampleDataOffset;

                    // Perform a final sanity check on the calculated offsets and lengths.
                    if (fsbChunkOffset + dataOffsetInFsb + sampleDataLength > fs.Length) return (0, 0);

                    return (dataOffsetInFsb, sampleDataLength);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FSB Header Parse Error: {ex.Message}");
                return (0, 0);
            }
        }

        /// <summary>
        /// Reads the version character of an FSB chunk from a file.
        /// </summary>
        /// <param name="path">The path to the file containing the FSB data.</param>
        /// <param name="offset">The starting offset of the FSB chunk within the file.</param>
        /// <returns>The FSB version character ('3', '4', '5', etc.), or '\0' if an error occurs.</returns>
        private char GetFsbVersion(string path, long offset)
        {
            try
            {
                // Open the file for reading.
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    // Seek to the version byte (4th byte of the 'FSB' signature).
                    fs.Seek(offset + 3, SeekOrigin.Begin);

                    // Read the single version byte.
                    int byteValue = fs.ReadByte();
                    if (byteValue == -1)
                    {
                        return '\0'; // Return null character if end of file is reached.
                    }

                    return (char)byteValue;
                }
            }
            catch (Exception)
            {
                // Return null character on any file I/O error.
                return '\0';
            }
        }

        #endregion
    }
}

