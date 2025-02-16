// FSBDetailsForm.cs
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD;
using System.IO;

namespace fsbcsguitest
{
    public partial class FSBDetailsForm : Form
    {
        public FSBDetailsForm()
        {
            InitializeComponent();
        }

        public async void LoadFSBInfo(string fsbFilePath)
        {
            FMOD.System system = default(FMOD.System);
            FMOD.Sound sound = default(FMOD.Sound);

            try
            {
                treeViewDetails.Nodes.Clear();
                labelLoading.Visible = true;
                labelLoading.Text = "Loading file information...";
                await Task.Delay(1); // Delay for UI update

                TreeNode rootNode = await Task.Run(() => LoadFSBInfoAsync(fsbFilePath, out system, out sound));

                if (rootNode != null)
                {
                    treeViewDetails.Nodes.Add(rootNode);
                    treeViewDetails.BeginInvoke(new Action(() => treeViewDetails.TopNode = treeViewDetails.Nodes[0]));
                    treeViewDetails.ExpandAll();
                }

            }
            catch (Exception ex)
            {
                MessageBox.Show($"FSB file information load error: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (sound.hasHandle())
                {
                    sound.release();
                    sound.clearHandle();
                }
                if (system.hasHandle())
                {
                    system.close();
                    system.release();
                    system.clearHandle();
                }
                labelLoading.Visible = false;
            }
        }

        private TreeNode LoadFSBInfoAsync(string fsbFilePath, out FMOD.System outSystem, out FMOD.Sound outSound)
        {
            FMOD.System system = default(FMOD.System);
            FMOD.Sound sound = default(FMOD.Sound);
            TreeNode rootNode = new TreeNode(Path.GetFileName(fsbFilePath));

            try
            {
                FMOD.Factory.System_Create(out system);
                Form1.CheckFMODResult(system.init(32, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "FMOD::System::init failed in FSBDetailsForm");

                FMOD.CREATESOUNDEXINFO exinfo = new FMOD.CREATESOUNDEXINFO();
                exinfo.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(exinfo);
                FMOD.RESULT result = system.createSound(fsbFilePath, FMOD.MODE.CREATESTREAM | MODE._3D_HEADRELATIVE, ref exinfo, out sound);
                Form1.CheckFMODResult(result, $"FMOD::System::createSound failed for {fsbFilePath} in FSBDetailsForm");


                // --- 1. Basic Information (TreeView Node) ---
                TreeNode basicSoundInfoNode = new TreeNode("Basic Information");
                basicSoundInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(basicSoundInfoNode);

                AddDetailRow(basicSoundInfoNode, "Sound Name", sound.getSoundName());
                AddDetailRow(basicSoundInfoNode, "Sound Length (ms)", sound.getLengthMs().ToString());
                AddDetailRow(basicSoundInfoNode, "Sound Type (SOUND_TYPE)", sound.getSoundType().ToString());
                AddDetailRow(basicSoundInfoNode, "Sound Format (SOUND_FORMAT)", sound.getSoundFormat().ToString());
                AddDetailRow(basicSoundInfoNode, "Channel Count", sound.getChannels().ToString());
                AddDetailRow(basicSoundInfoNode, "Bits Per Sample", sound.getBitsPerSample().ToString());

                // --- 2. FSB File Structure and Sub Sound Information (TreeView Node) ---
                TreeNode subsoundInfoNode = new TreeNode("FSB File Structure and Sub Sound Information");
                subsoundInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(subsoundInfoNode);

                AddDetailRow(subsoundInfoNode, "Sub Sound Count", sound.getNumSubSounds().ToString());

                int numSubSounds = sound.getNumSubSounds();
                if (numSubSounds > 0)
                {
                    TreeNode subSoundsRootNode = new TreeNode("Sub Sound List");
                    subsoundInfoNode.Nodes.Add(subSoundsRootNode);

                    for (int i = 0; i < numSubSounds; i++)
                    {
                        FMOD.Sound subSound = sound.getSubSound(i);
                        {
                            TreeNode subSoundItemNode = new TreeNode($"Sub Sound {i + 1}");
                            subSoundsRootNode.Nodes.Add(subSoundItemNode);

                            AddDetailRow(subSoundItemNode, "Sound Name", subSound.getSoundName());
                            AddDetailRow(subSoundItemNode, "Sound Length (ms)", subSound.getLengthMs().ToString());
                            AddDetailRow(subSoundItemNode, "Sound Type (SOUND_TYPE)", subSound.getSoundType().ToString());
                            AddDetailRow(subSoundItemNode, "Sound Format (SOUND_FORMAT)", subSound.getSoundFormat().ToString());
                            AddDetailRow(subSoundItemNode, "Channel Count", subSound.getChannels().ToString());
                            AddDetailRow(subSoundItemNode, "Bits Per Sample", subSound.getBitsPerSample().ToString());
                            AddDetailRow(subSoundItemNode, "Sub Sound (FMOD.Sound Object)", subSound.getSoundObjectHandle());
                            AddDetailRow(subSoundItemNode, "Sub Sound Parent (FMOD.Sound Object)", subSound.getParentSoundObjectHandle());

                            subSound.release();
                        }
                    }
                }

                // --- 3. Metadata Tag Information (TreeView Node) ---
                TreeNode tagInfoNode = new TreeNode("Metadata Tag Information");
                tagInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(tagInfoNode);

                AddDetailRow(tagInfoNode, "Tag Count", sound.getNumTags().ToString());
                AddDetailRow(tagInfoNode, "Tag Information (All)", sound.getAllTagsText());

                // --- 4. Streaming and Loading Status Information (TreeView Node) ---
                TreeNode openStateInfoNode = new TreeNode("Streaming and Loading Status Information");
                openStateInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(openStateInfoNode);

                var openStateInfo = sound.getOpenStateInfo();
                AddDetailRow(openStateInfoNode, "Open State (OPENSTATE)", openStateInfo.openState.ToString());
                AddDetailRow(openStateInfoNode, "Buffering Progress (%)", openStateInfo.percentBuffered.ToString());
                AddDetailRow(openStateInfoNode, "Starving State", openStateInfo.starving.ToString());
                AddDetailRow(openStateInfoNode, "Disk Busy State", openStateInfo.diskBusy.ToString());

                // --- 5. 3D Sound Related Information (TreeView Node) ---
                TreeNode _3dSoundInfoNode = new TreeNode("3D Sound Related Information");
                _3dSoundInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(_3dSoundInfoNode);

                var distanceInfo3D = sound.get3DMinMaxDistance();
                AddDetailRow(_3dSoundInfoNode, "3D Minimum Distance", distanceInfo3D.minDistance3D.ToString());
                AddDetailRow(_3dSoundInfoNode, "3D Maximum Distance", distanceInfo3D.maxDistance3D.ToString());

                var coneSettings3D = sound.get3DConeSettings();
                string coneSettingsText = $"Inside Angle: {coneSettings3D.insideConeAngle}, Outside Angle: {coneSettings3D.outsideConeAngle}, Outside Volume: {coneSettings3D.outsideVolume}";
                AddDetailRow(_3dSoundInfoNode, "3D Cone Settings", coneSettingsText);

                var rolloffInfo3D = sound.get3DCustomRolloffInfo();
                string rolloffText = $"Pointer: {rolloffInfo3D.customRolloffPointsPtr}, Point Count: {rolloffInfo3D.numRolloffPoints}";
                AddDetailRow(_3dSoundInfoNode, "3D Custom RollOff (Pointer)", rolloffText);
                AddDetailRow(_3dSoundInfoNode, "3D Custom RollOff (Point Count)", rolloffInfo3D.numRolloffPoints.ToString());

                // --- 6. Music Related Information (Module Format) (TreeView Node) ---
                TreeNode musicInfoNode = new TreeNode("Music Related Information (Module Format)");
                musicInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(musicInfoNode);

                AddDetailRow(musicInfoNode, "Music Channel Count", sound.getMusicNumChannels().ToString());
                AddDetailRow(musicInfoNode, "Music Channel Volume (Channel 0)", sound.getMusicChannelVolume().ToString());
                AddDetailRow(musicInfoNode, "Music Speed", sound.getMusicSpeed().ToString());

                // --- 7. Sync Point Information (TreeView Node) ---
                TreeNode syncPointSectionNode = new TreeNode("Sync Point Information");
                syncPointSectionNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(syncPointSectionNode);

                AddDetailRow(syncPointSectionNode, "Sync Point Count", sound.getNumSyncPoints().ToString());
                AddDetailRow(syncPointSectionNode, "Sync Point Information (All)", sound.getAllSyncPointsText());

                // --- 8. Default Settings and Loop Information (TreeView Node) ---
                TreeNode defaultsAndLoopInfoNode = new TreeNode("Default Settings and Loop Information");
                defaultsAndLoopInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(defaultsAndLoopInfoNode);

                var defaultsInfo = sound.getDefaultsInfo();
                AddDetailRow(defaultsAndLoopInfoNode, "Default Frequency", defaultsInfo.defaultFrequency.ToString());
                AddDetailRow(defaultsAndLoopInfoNode, "Default Priority", defaultsInfo.defaultPriority.ToString());

                AddDetailRow(defaultsAndLoopInfoNode, "Loop Mode (MODE)", sound.getLoopMode().ToString());
                AddDetailRow(defaultsAndLoopInfoNode, "Loop Count", sound.getLoopCount().ToString());

                var loopPointsInfo = sound.getLoopPointsInfo();
                AddDetailRow(defaultsAndLoopInfoNode, "Loop Start Point (ms)", loopPointsInfo.loopStartMs.ToString());
                AddDetailRow(defaultsAndLoopInfoNode, "Loop End Point (ms)", loopPointsInfo.loopEndMs.ToString());

                // --- 9. Other Information (TreeView Node) ---
                TreeNode otherInfoNode = new TreeNode("Other Information");
                otherInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(otherInfoNode);

                AddDetailRow(otherInfoNode, "Sound Group (FMOD.SoundGroup Object)", sound.getSoundGroupObjectHandle());
                AddDetailRow(otherInfoNode, "System Object (FMOD.System Object)", sound.getSystemObjectHandle());
                AddDetailRow(otherInfoNode, "User Data (Pointer)", sound.getUserDataPointer());

                return rootNode;

            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                outSystem = system;
                outSound = sound;
            }
        }


        private void AddDetailRow(TreeNode parentNode, string itemText, string valueText)
        {
            TreeNode itemNode = new TreeNode($"{itemText}: {valueText}");
            parentNode.Nodes.Add(itemNode);
        }

        // ===> Added ShowLoadingLabel() method (below) <===
        public void ShowLoadingLabel()
        {
            labelLoading.Visible = true;
            labelLoading.Text = "Loading file information...";
        }
    }

    // Helper extension class
    public static class FMODSoundExtensions
    {
        public static string getSoundName(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getName(out string name, 256);
            return result == FMOD.RESULT.OK ? name : "No Information";
        }

        public static uint getLengthMs(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getLength(out uint lengthMs, FMOD.TIMEUNIT.MS);
            return result == FMOD.RESULT.OK ? lengthMs : 0;
        }

        public static FMOD.SOUND_TYPE getSoundType(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getFormat(out FMOD.SOUND_TYPE soundType, out _, out _, out _);
            return result == FMOD.RESULT.OK ? soundType : FMOD.SOUND_TYPE.UNKNOWN;
        }

        public static FMOD.SOUND_FORMAT getSoundFormat(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getFormat(out _, out FMOD.SOUND_FORMAT soundFormat, out _, out _);
            return result == FMOD.RESULT.OK ? soundFormat : FMOD.SOUND_FORMAT.NONE;
        }
        public static int getChannels(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getFormat(out _, out _, out int channels, out _);
            return result == FMOD.RESULT.OK ? channels : 0;
        }

        public static int getBitsPerSample(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getFormat(out _, out _, out _, out int bitsPerSample);
            return result == FMOD.RESULT.OK ? bitsPerSample : 0;
        }

        public static int getNumSubSounds(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getNumSubSounds(out int numSubSounds);
            return result == FMOD.RESULT.OK ? numSubSounds : 0;
        }

        public static FMOD.Sound getSubSound(this FMOD.Sound sound, int index)
        {
            FMOD.RESULT result = sound.getSubSound(index, out FMOD.Sound subSound);
            return result == FMOD.RESULT.OK ? subSound : default(FMOD.Sound);
        }

        public static string getSoundObjectHandle(this FMOD.Sound sound)
        {
            return sound.hasHandle() ? sound.handle.ToString() : "None";
        }

        public static string getParentSoundObjectHandle(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getSubSoundParent(out FMOD.Sound parentSound);
            return parentSound.hasHandle() ? parentSound.handle.ToString() : "None";
        }

        public static int getNumTags(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getNumTags(out int numTags, out _);
            return result == FMOD.RESULT.OK ? numTags : 0;
        }

        public static string getAllTagsText(this FMOD.Sound sound)
        {
            int numTags = sound.getNumTags();
            StringBuilder allTagsText = new StringBuilder();
            if (numTags > 0)
            {
                for (int tagIndex = 0; tagIndex < numTags; tagIndex++)
                {
                    FMOD.TAG tag = new FMOD.TAG();
                    FMOD.RESULT result = sound.getTag(null, tagIndex, out tag);
                    if (result == FMOD.RESULT.OK)
                    {
                        allTagsText.AppendLine($"[{tagIndex + 1}] Type: {tag.type}, Data Type: {tag.datatype}, Name: {tag.name}, Length: {tag.datalen}");
                    }
                }
            }
            else
            {
                allTagsText.AppendLine("None");
            }
            return allTagsText.ToString();
        }

        public static (FMOD.OPENSTATE openState, uint percentBuffered, bool starving, bool diskBusy) getOpenStateInfo(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getOpenState(out FMOD.OPENSTATE openState, out uint percentBuffered, out bool starving, out bool diskBusy);
            return (openState, percentBuffered, starving, diskBusy);
        }

        public static (float minDistance3D, float maxDistance3D) get3DMinMaxDistance(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.get3DMinMaxDistance(out float minDistance3D, out float maxDistance3D);
            return (minDistance3D, maxDistance3D);
        }


        public static (float insideConeAngle, float outsideConeAngle, float outsideVolume) get3DConeSettings(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.get3DConeSettings(out float insideConeAngle, out float outsideConeAngle, out float outsideVolume);
            return (insideConeAngle, outsideConeAngle, outsideVolume);
        }

        public static (IntPtr customRolloffPointsPtr, int numRolloffPoints) get3DCustomRolloffInfo(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.get3DCustomRolloff(out IntPtr customRolloffPointsPtr, out int numRolloffPoints);
            return (customRolloffPointsPtr, numRolloffPoints);
        }


        public static int getMusicNumChannels(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getMusicNumChannels(out int musicChannels);
            return result == FMOD.RESULT.OK ? musicChannels : 0;
        }


        public static float getMusicChannelVolume(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getMusicChannelVolume(0, out float volume);
            return result == FMOD.RESULT.OK ? volume : 0;
        }

        public static float getMusicSpeed(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getMusicSpeed(out float speed);
            return result == FMOD.RESULT.OK ? speed : 0;
        }

        public static int getNumSyncPoints(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getNumSyncPoints(out int numSyncPoints);
            return result == FMOD.RESULT.OK ? numSyncPoints : 0;
        }

        public static string getAllSyncPointsText(this FMOD.Sound sound)
        {
            int numSyncPoints = sound.getNumSyncPoints();
            StringBuilder allSyncPointsText = new StringBuilder();
            if (numSyncPoints > 0)
            {
                for (int syncPointIndex = 0; syncPointIndex < numSyncPoints; syncPointIndex++)
                {
                    IntPtr syncPointPtr;
                    FMOD.RESULT result = sound.getSyncPoint(syncPointIndex, out syncPointPtr);
                    if (result == FMOD.RESULT.OK)
                    {
                        string syncPointName = "";
                        uint syncPointOffset = 0;
                        sound.getSyncPointInfo(syncPointPtr, out syncPointName, 256, out syncPointOffset, FMOD.TIMEUNIT.MS);
                        allSyncPointsText.AppendLine($"[{syncPointIndex + 1}] Name: {syncPointName}, Offset (ms): {syncPointOffset}");
                    }
                }
            }
            else
            {
                allSyncPointsText.AppendLine("None");
            }
            return allSyncPointsText.ToString();
        }

        public static (float defaultFrequency, int defaultPriority) getDefaultsInfo(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getDefaults(out float defaultFrequency, out int defaultPriority);
            return (defaultFrequency, defaultPriority);
        }


        public static FMOD.MODE getLoopMode(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getMode(out FMOD.MODE loopMode);
            return result == FMOD.RESULT.OK ? loopMode : FMOD.MODE.DEFAULT;
        }

        public static int getLoopCount(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getLoopCount(out int loopCount);
            return result == FMOD.RESULT.OK ? loopCount : 0;
        }

        public static (uint loopStartMs, uint loopEndMs) getLoopPointsInfo(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getLoopPoints(out uint loopStartMs, FMOD.TIMEUNIT.MS, out uint loopEndMs, FMOD.TIMEUNIT.MS);
            return (loopStartMs, loopEndMs);
        }

        public static string getSoundGroupObjectHandle(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getSoundGroup(out FMOD.SoundGroup soundGroup);
            return soundGroup.hasHandle() ? soundGroup.handle.ToString() : "None";
        }

        public static string getSystemObjectHandle(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getSystemObject(out FMOD.System systemObject);
            return systemObject.hasHandle() ? systemObject.handle.ToString() : "None";
        }


        public static string getUserDataPointer(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getUserData(out IntPtr userDataPtr);
            return userDataPtr.ToString("X8");
        }
    }
}