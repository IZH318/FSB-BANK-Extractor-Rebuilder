// FSBDetailsForm.cs (ShowLoadingLabel() 메서드 추가)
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
            // InitializeComponent() 에서 labelLoading.Visible = false; 가 이미 설정되어 있을 것이므로 여기서는 불필요
            // treeViewDetails.Nodes.Clear(); // LoadFSBInfo 에서 처리
        }

        public async void LoadFSBInfo(string fsbFilePath)
        {
            FMOD.System system = default(FMOD.System);
            FMOD.Sound sound = default(FMOD.Sound);

            try
            {
                treeViewDetails.Nodes.Clear();
                labelLoading.Visible = true;
                labelLoading.Text = "파일 정보를 불러오는 중...";
                await Task.Delay(1); // UI 업데이트를 위한 딜레이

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
                MessageBox.Show($"FSB 파일 정보 로드 오류: {ex.Message}", "오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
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


                // --- 1. 기본 정보 (트리뷰 노드) ---
                TreeNode basicSoundInfoNode = new TreeNode("기본 정보");
                basicSoundInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(basicSoundInfoNode);

                AddDetailRow(basicSoundInfoNode, "사운드 이름", sound.getSoundName());
                AddDetailRow(basicSoundInfoNode, "사운드 길이 (ms)", sound.getLengthMs().ToString());
                AddDetailRow(basicSoundInfoNode, "사운드 유형 (SOUND_TYPE)", sound.getSoundType().ToString());
                AddDetailRow(basicSoundInfoNode, "사운드 포맷 종류 (SOUND_FORMAT)", sound.getSoundFormat().ToString());
                AddDetailRow(basicSoundInfoNode, "채널 수", sound.getChannels().ToString());
                AddDetailRow(basicSoundInfoNode, "비트 심도", sound.getBitsPerSample().ToString());

                // --- 2. FSB 파일 구조 및 서브 사운드 정보 (트리뷰 노드) ---
                TreeNode subsoundInfoNode = new TreeNode("FSB 파일 구조 및 서브 사운드 정보");
                subsoundInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(subsoundInfoNode);

                AddDetailRow(subsoundInfoNode, "서브 사운드 개수", sound.getNumSubSounds().ToString());

                int numSubSounds = sound.getNumSubSounds();
                if (numSubSounds > 0)
                {
                    TreeNode subSoundsRootNode = new TreeNode("서브 사운드 목록");
                    subsoundInfoNode.Nodes.Add(subSoundsRootNode);

                    for (int i = 0; i < numSubSounds; i++)
                    {
                        FMOD.Sound subSound = sound.getSubSound(i);
                        {
                            TreeNode subSoundItemNode = new TreeNode($"서브 사운드 {i + 1}");
                            subSoundsRootNode.Nodes.Add(subSoundItemNode);

                            AddDetailRow(subSoundItemNode, "사운드 이름", subSound.getSoundName());
                            AddDetailRow(subSoundItemNode, "사운드 길이 (ms)", subSound.getLengthMs().ToString());
                            AddDetailRow(subSoundItemNode, "사운드 유형 (SOUND_TYPE)", subSound.getSoundType().ToString());
                            AddDetailRow(subSoundItemNode, "사운드 포맷 종류 (SOUND_FORMAT)", subSound.getSoundFormat().ToString());
                            AddDetailRow(subSoundItemNode, "채널 수", subSound.getChannels().ToString());
                            AddDetailRow(subSoundItemNode, "비트 심도", subSound.getBitsPerSample().ToString());
                            AddDetailRow(subSoundItemNode, "서브 사운드 (FMOD.Sound 객체)", subSound.getSoundObjectHandle());
                            AddDetailRow(subSoundItemNode, "서브 사운드 부모 사운드 (FMOD.Sound 객체)", subSound.getParentSoundObjectHandle());

                            subSound.release();
                        }
                    }
                }

                // --- 3. 메타데이터 태그 정보 (트리뷰 노드) ---
                TreeNode tagInfoNode = new TreeNode("메타데이터 태그 정보");
                tagInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(tagInfoNode);

                AddDetailRow(tagInfoNode, "태그 개수", sound.getNumTags().ToString());
                AddDetailRow(tagInfoNode, "태그 정보 (전체)", sound.getAllTagsText());

                // --- 4. 스트리밍 및 로딩 상태 정보 (트리뷰 노드) ---
                TreeNode openStateInfoNode = new TreeNode("스트리밍 및 로딩 상태 정보");
                openStateInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(openStateInfoNode);

                var openStateInfo = sound.getOpenStateInfo();
                AddDetailRow(openStateInfoNode, "열림 상태 (OPENSTATE)", openStateInfo.openState.ToString());
                AddDetailRow(openStateInfoNode, "버퍼링 진행률 (%)", openStateInfo.percentBuffered.ToString());
                AddDetailRow(openStateInfoNode, "Starving 상태", openStateInfo.starving.ToString());
                AddDetailRow(openStateInfoNode, "Disk Busy 상태", openStateInfo.diskBusy.ToString());

                // --- 5. 3D 사운드 관련 정보 (트리뷰 노드) ---
                TreeNode _3dSoundInfoNode = new TreeNode("3D 사운드 관련 정보");
                _3dSoundInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(_3dSoundInfoNode);

                var distanceInfo3D = sound.get3DMinMaxDistance();
                AddDetailRow(_3dSoundInfoNode, "3D 최소 거리", distanceInfo3D.minDistance3D.ToString());
                AddDetailRow(_3dSoundInfoNode, "3D 최대 거리", distanceInfo3D.maxDistance3D.ToString());

                var coneSettings3D = sound.get3DConeSettings();
                string coneSettingsText = $"Inside Angle: {coneSettings3D.insideConeAngle}, Outside Angle: {coneSettings3D.outsideConeAngle}, Outside Volume: {coneSettings3D.outsideVolume}";
                AddDetailRow(_3dSoundInfoNode, "3D 콘 설정", coneSettingsText);

                var rolloffInfo3D = sound.get3DCustomRolloffInfo();
                string rolloffText = $"Pointer: {rolloffInfo3D.customRolloffPointsPtr}, Point Count: {rolloffInfo3D.numRolloffPoints}";
                AddDetailRow(_3dSoundInfoNode, "3D 사용자 정의 RollOff (포인터)", rolloffText);
                AddDetailRow(_3dSoundInfoNode, "3D 사용자 정의 RollOff (점 개수)", rolloffInfo3D.numRolloffPoints.ToString());

                // --- 6. 음악 관련 정보 (모듈 형식) (트리뷰 노드) ---
                TreeNode musicInfoNode = new TreeNode("음악 관련 정보 (모듈 형식)");
                musicInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(musicInfoNode);

                AddDetailRow(musicInfoNode, "음악 채널 개수", sound.getMusicNumChannels().ToString());
                AddDetailRow(musicInfoNode, "음악 채널 볼륨 (채널 0)", sound.getMusicChannelVolume().ToString());
                AddDetailRow(musicInfoNode, "음악 속도", sound.getMusicSpeed().ToString());

                // --- 7. 동기화 포인트 정보 (트리뷰 노드) ---
                TreeNode syncPointSectionNode = new TreeNode("동기화 포인트 정보");
                syncPointSectionNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(syncPointSectionNode);

                AddDetailRow(syncPointSectionNode, "동기화 포인트 개수", sound.getNumSyncPoints().ToString());
                AddDetailRow(syncPointSectionNode, "동기화 포인트 정보 (전체)", sound.getAllSyncPointsText());

                // --- 8. 기본 설정 및 루프 정보 (트리뷰 노드) ---
                TreeNode defaultsAndLoopInfoNode = new TreeNode("기본 설정 및 루프 정보");
                defaultsAndLoopInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(defaultsAndLoopInfoNode);

                var defaultsInfo = sound.getDefaultsInfo();
                AddDetailRow(defaultsAndLoopInfoNode, "기본 주파수", defaultsInfo.defaultFrequency.ToString());
                AddDetailRow(defaultsAndLoopInfoNode, "기본 우선 순위", defaultsInfo.defaultPriority.ToString());

                AddDetailRow(defaultsAndLoopInfoNode, "루프 모드 (MODE)", sound.getLoopMode().ToString());
                AddDetailRow(defaultsAndLoopInfoNode, "루프 횟수", sound.getLoopCount().ToString());

                var loopPointsInfo = sound.getLoopPointsInfo();
                AddDetailRow(defaultsAndLoopInfoNode, "루프 시작 지점 (ms)", loopPointsInfo.loopStartMs.ToString());
                AddDetailRow(defaultsAndLoopInfoNode, "루프 종료 지점 (ms)", loopPointsInfo.loopEndMs.ToString());

                // --- 9. 기타 정보 (트리뷰 노드) ---
                TreeNode otherInfoNode = new TreeNode("기타 정보");
                otherInfoNode.NodeFont = new Font(treeViewDetails.Font.FontFamily, treeViewDetails.Font.Size, FontStyle.Bold);
                rootNode.Nodes.Add(otherInfoNode);

                AddDetailRow(otherInfoNode, "사운드 그룹 (FMOD.SoundGroup 객체)", sound.getSoundGroupObjectHandle());
                AddDetailRow(otherInfoNode, "시스템 객체 (FMOD.System 객체)", sound.getSystemObjectHandle());
                AddDetailRow(otherInfoNode, "사용자 데이터 (포인터)", sound.getUserDataPointer());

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

        // ===> ShowLoadingLabel() 메서드 추가 (아래) <===
        public void ShowLoadingLabel()
        {
            labelLoading.Visible = true;
            labelLoading.Text = "파일 정보를 불러오는 중...";
        }
    }

    // Helper extension class
    public static class FMODSoundExtensions
    {
        public static string getSoundName(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getName(out string name, 256);
            return result == FMOD.RESULT.OK ? name : "정보 없음";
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
            return sound.hasHandle() ? sound.handle.ToString() : "없음";
        }

        public static string getParentSoundObjectHandle(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getSubSoundParent(out FMOD.Sound parentSound);
            return parentSound.hasHandle() ? parentSound.handle.ToString() : "없음";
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
                allTagsText.AppendLine("없음");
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
                allSyncPointsText.AppendLine("없음");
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
            return soundGroup.hasHandle() ? soundGroup.handle.ToString() : "없음";
        }

        public static string getSystemObjectHandle(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getSystemObject(out FMOD.System systemObject);
            return systemObject.hasHandle() ? systemObject.handle.ToString() : "없음";
        }


        public static string getUserDataPointer(this FMOD.Sound sound)
        {
            FMOD.RESULT result = sound.getUserData(out IntPtr userDataPtr);
            return userDataPtr.ToString("X8");
        }
    }
}