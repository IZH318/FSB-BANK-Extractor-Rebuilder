// FSBDetailsForm.cs (수정됨 - CS0165, CS1061 오류 해결)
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

            // ListView 컬럼 설정 (원래 디자인 유지 - Designer.cs 에 정의된 컬럼 사용)
            listViewDetails.View = View.Details;
            listViewDetails.FullRowSelect = true;
            listViewDetails.GridLines = true;
            listViewDetails.Items.Clear();
            listViewDetails.MultiSelect = false;
            listViewDetails.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        }

        public void LoadFSBInfo(string fsbFilePath)
        {
            FMOD.System system = default(FMOD.System);
            FMOD.Sound sound = default(FMOD.Sound);

            try
            {
                // FMOD 시스템 초기화 (기존 코드 유지)
                FMOD.Factory.System_Create(out system);
                Form1.CheckFMODResult(system.init(32, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "FMOD::System::init failed in FSBDetailsForm");

                // FSB 파일 로드 (기존 코드 유지)
                FMOD.CREATESOUNDEXINFO exinfo = new FMOD.CREATESOUNDEXINFO();
                exinfo.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(exinfo);
                FMOD.RESULT result = system.createSound(fsbFilePath, FMOD.MODE.CREATESTREAM | MODE._3D_HEADRELATIVE, ref exinfo, out sound);
                Form1.CheckFMODResult(result, $"FMOD::System::createSound failed for {fsbFilePath} in FSBDetailsForm");

                // ListView 초기화 (기존 코드 유지)
                listViewDetails.Items.Clear();

                // --- 1. 기본적인 사운드 정보 (단순화) ---
                ListViewItem basicSoundInfoItem = new ListViewItem("기본적인 사운드 정보");
                basicSoundInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(basicSoundInfoItem);

                AddDetailRow("사운드 이름", sound.getSoundName());
                AddDetailRow("사운드 길이 (ms)", sound.getLengthMs().ToString());
                AddDetailRow("사운드 유형 (SOUND_TYPE)", sound.getSoundType().ToString());
                AddDetailRow("사운드 포맷 종류 (SOUND_FORMAT)", sound.getSoundFormat().ToString());
                AddDetailRow("채널 수", sound.getChannels().ToString());
                AddDetailRow("비트 심도", sound.getBitsPerSample().ToString());

                // --- 2. FSB 파일 구조 및 서브 사운드 정보 ---
                ListViewItem subsoundInfoItem = new ListViewItem("FSB 파일 구조 및 서브 사운드 정보");
                subsoundInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(subsoundInfoItem);

                AddDetailRow("서브 사운드 개수", sound.getNumSubSounds().ToString());
                // AddDetailRow("서브 사운드", " ");  // 더 이상 이 행은 필요 없음
                // AddDetailRow("서브 사운드 (FMOD.Sound 객체)", sound.getSoundObjectHandle()); // 더 이상 이 행은 필요 없음

                int numSubSounds = sound.getNumSubSounds();
                if (numSubSounds > 0)
                {
                    for (int i = 0; i < numSubSounds; i++)
                    {
                        FMOD.Sound subSound = sound.getSubSound(i);
                        // if (subSound != null) // null 체크 불필요 - FMOD.Sound 는 구조체
                        {
                            // **각 서브 사운드마다 새로운 ListViewItem 생성 및 정보 추가**
                            ListViewItem subSoundItem = new ListViewItem($"서브 사운드 ({i + 1})"); // "서브 사운드" 컬럼 (원래 디자인의 10번째 컬럼)
                            subSoundItem.SubItems.Add($"{i + 1}"); // "값" 컬럼 (사용 안함) - 필요하면 인덱스 등 표시 가능
                            subSoundItem.SubItems.Add(subSound.getSoundName()); // "사운드 이름" 컬럼 (3번째)
                            subSoundItem.SubItems.Add(subSound.getLengthMs().ToString()); // "사운드 길이 (ms)" 컬럼 (4번째)
                            subSoundItem.SubItems.Add(subSound.getSoundType().ToString()); // "사운드 유형 (SOUND_TYPE)" 컬럼 (5번째)
                            subSoundItem.SubItems.Add(subSound.getSoundFormat().ToString()); // "사운드 포맷 종류 (SOUND_FORMAT)" 컬럼 (6번째)
                            subSoundItem.SubItems.Add(subSound.getChannels().ToString()); // "채널 수" 컬럼 (7번째)
                            subSoundItem.SubItems.Add(subSound.getBitsPerSample().ToString()); // "비트 심도" 컬럼 (8번째)
                            // "서브 사운드 개수" 컬럼 (9번째) - 중복 정보이므로 생략
                            // "서브 사운드" 컬럼 (10번째) - 이미 ListViewItem 텍스트로 사용
                            subSoundItem.SubItems.Add(subSound.getSoundObjectHandle()); // "서브 사운드 (FMOD.Sound 객체)" 컬럼 (11번째)
                            subSoundItem.SubItems.Add(subSound.getParentSoundObjectHandle()); // "서브 사운드 부모 사운드 (FMOD.Sound 객체)" 컬럼 (12번째)

                            listViewDetails.Items.Add(subSoundItem); // **ListView 에 서브 사운드 아이템 추가**

                            subSound.release(); // Dispose() 대신 release() 호출 (구조체이므로)
                        }
                    }
                }

                // --- 3. 메타데이터 태그 정보 --- (기존 코드 유지)
                ListViewItem tagInfoItem = new ListViewItem("메타데이터 태그 정보");
                tagInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(tagInfoItem);

                AddDetailRow("태그 개수", sound.getNumTags().ToString());
                AddDetailRow("태그 정보 (전체)", sound.getAllTagsText());

                // --- 4. 스트리밍 및 로딩 상태 정보 --- (기존 코드 유지)
                ListViewItem openStateInfoItem = new ListViewItem("스트리밍 및 로딩 상태 정보");
                openStateInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(openStateInfoItem);

                var openStateInfo = sound.getOpenStateInfo();
                AddDetailRow("열림 상태 (OPENSTATE)", openStateInfo.openState.ToString());
                AddDetailRow("버퍼링 진행률 (%)", openStateInfo.percentBuffered.ToString());
                AddDetailRow("Starving 상태", openStateInfo.starving.ToString());
                AddDetailRow("Disk Busy 상태", openStateInfo.diskBusy.ToString());

                // --- 5. 3D 사운드 관련 정보 --- (수정됨 - coneSettingsText 생성 부분)
                ListViewItem _3dSoundInfoItem = new ListViewItem("3D 사운드 관련 정보");
                _3dSoundInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(_3dSoundInfoItem);

                var distanceInfo3D = sound.get3DMinMaxDistance();
                AddDetailRow("3D 최소 거리", distanceInfo3D.minDistance3D.ToString());
                AddDetailRow("3D 최대 거리", distanceInfo3D.maxDistance3D.ToString());

                var coneSettings3D = sound.get3DConeSettings();
                string coneSettingsText = $"Inside Angle: {coneSettings3D.insideConeAngle}, Outside Angle: {coneSettings3D.outsideConeAngle}, Outside Volume: {coneSettings3D.outsideVolume}"; // <- 수정됨: 코드 변경 없음 (주석 추가)
                AddDetailRow("3D 콘 설정", coneSettingsText);

                var rolloffInfo3D = sound.get3DCustomRolloffInfo();
                string rolloffText = $"Pointer: {rolloffInfo3D.customRolloffPointsPtr}, Point Count: {rolloffInfo3D.numRolloffPoints}";
                AddDetailRow("3D 사용자 정의 RollOff (포인터)", rolloffText);
                AddDetailRow("3D 사용자 정의 RollOff (점 개수)", rolloffInfo3D.numRolloffPoints.ToString());

                // --- 6. 음악 관련 정보 (모듈 형식) --- (기존 코드 유지)
                ListViewItem musicInfoItem = new ListViewItem("음악 관련 정보 (모듈 형식)");
                musicInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(musicInfoItem);

                AddDetailRow("음악 채널 개수", sound.getMusicNumChannels().ToString());
                AddDetailRow("음악 채널 볼륨 (채널 0)", sound.getMusicChannelVolume().ToString());
                AddDetailRow("음악 속도", sound.getMusicSpeed().ToString());

                // --- 7. 동기화 포인트 정보 --- (기존 코드 유지)
                ListViewItem syncPointSectionItem = new ListViewItem("동기화 포인트 정보");
                syncPointSectionItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(syncPointSectionItem);

                AddDetailRow("동기화 포인트 개수", sound.getNumSyncPoints().ToString());
                AddDetailRow("동기화 포인트 정보 (전체)", sound.getAllSyncPointsText());

                // --- 8. 기본 설정 및 루프 정보 --- (기존 코드 유지)
                ListViewItem defaultsAndLoopInfoItem = new ListViewItem("기본 설정 및 루프 정보");
                defaultsAndLoopInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(defaultsAndLoopInfoItem);

                var defaultsInfo = sound.getDefaultsInfo();
                AddDetailRow("기본 주파수", defaultsInfo.defaultFrequency.ToString());
                AddDetailRow("기본 우선 순위", defaultsInfo.defaultPriority.ToString());

                AddDetailRow("루프 모드 (MODE)", sound.getLoopMode().ToString());
                AddDetailRow("루프 횟수", sound.getLoopCount().ToString());

                var loopPointsInfo = sound.getLoopPointsInfo();
                AddDetailRow("루프 시작 지점 (ms)", loopPointsInfo.loopStartMs.ToString());
                AddDetailRow("루프 종료 지점 (ms)", loopPointsInfo.loopEndMs.ToString());

                // --- 9. 기타 정보 --- (기존 코드 유지)
                ListViewItem otherInfoItem = new ListViewItem("기타 정보");
                otherInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Add(otherInfoItem);

                AddDetailRow("사운드 그룹 (FMOD.SoundGroup 객체)", sound.getSoundGroupObjectHandle());
                AddDetailRow("시스템 객체 (FMOD.System 객체)", sound.getSystemObjectHandle());
                AddDetailRow("사용자 데이터 (포인터)", sound.getUserDataPointer());


            }
            catch (Exception ex)
            {
                MessageBox.Show($"FSB 파일 정보 로드 오류: {ex.Message}", "오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (sound.hasHandle())
                {
                    sound.release(); // Dispose() 대신 release() 호출 (구조체이므로)
                    sound.clearHandle();
                }
                if (system.hasHandle())
                {
                    system.close(); // Dispose() 대신 close() 호출 (구조체이므로)
                    system.release();
                    system.clearHandle();
                }
            }
        }


        private void AddDetailRow(string itemText, string valueText)
        {
            ListViewItem item = new ListViewItem(itemText);
            item.SubItems.Add(valueText);
            listViewDetails.Items.Add(item);
        }
    }

    // Helper extension class (기존 코드 유지)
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