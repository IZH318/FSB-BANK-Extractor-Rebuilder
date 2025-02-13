// FSBDetailsForm.cs (수정된 코드)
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

        public void LoadFSBInfo(string fsbFilePath)
        {
            FMOD.System system = default(FMOD.System);
            FMOD.Sound sound = default(FMOD.Sound);

            try
            {
                // FMOD 시스템 초기화
                FMOD.Factory.System_Create(out system);
                Form1.CheckFMODResult(system.init(32, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "FMOD::System::init failed in FSBDetailsForm");

                // FSB 파일 로드
                FMOD.CREATESOUNDEXINFO exinfo = new FMOD.CREATESOUNDEXINFO();
                exinfo.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(exinfo);
                FMOD.RESULT result = system.createSound(fsbFilePath, FMOD.MODE.CREATESTREAM | MODE._3D_HEADRELATIVE, ref exinfo, out sound);
                Form1.CheckFMODResult(result, $"FMOD::System::createSound failed for {fsbFilePath} in FSBDetailsForm");

                // ListView 초기화
                listViewDetails.Items.Clear();

                // 1. FSB 파일 정보 (파일 크기, 생성/수정 날짜) - ListView 맨 위에 추가
                FileInfo fileInfo = new FileInfo(fsbFilePath);
                ListViewItem fileInfoItem = new ListViewItem("FSB 파일 정보");
                fileInfoItem.Font = new Font(listViewDetails.Font, FontStyle.Bold);
                listViewDetails.Items.Insert(0, fileInfoItem);

                ListViewItem fileSizeItem = new ListViewItem("파일 크기");
                fileSizeItem.SubItems.Add($"{fileInfo.Length} bytes");
                listViewDetails.Items.Insert(1, fileSizeItem);

                ListViewItem fileCreationTimeItem = new ListViewItem("생성 날짜");
                fileCreationTimeItem.SubItems.Add(fileInfo.CreationTime.ToString());
                listViewDetails.Items.Insert(2, fileCreationTimeItem);

                ListViewItem fileLastWriteTimeItem = new ListViewItem("수정 날짜");
                fileLastWriteTimeItem.SubItems.Add(fileInfo.LastWriteTime.ToString());
                listViewDetails.Items.Insert(3, fileLastWriteTimeItem);


                // 2. 서브 사운드 개수 (첫 번째 행에 표시)
                sound.getNumSubSounds(out int numSubSounds); // numSubSounds 변수 선언 및 값 할당 (수정됨 - if 문 밖으로 이동)
                ListViewItem subSoundCountItem = new ListViewItem("서브 사운드 개수");
                subSoundCountItem.SubItems.Add(numSubSounds.ToString());
                listViewDetails.Items.Insert(4, subSoundCountItem);


                if (numSubSounds > 0)
                {
                    for (int i = 0; i < numSubSounds; i++)
                    {
                        FMOD.Sound subSound;
                        result = sound.getSubSound(i, out subSound);
                        if (result == RESULT.OK)
                        {
                            Form1.SoundInfo soundInfo = Form1.GetSoundInfo(subSound, i, false, null);

                            ListViewItem subSoundItem = new ListViewItem($"서브 사운드 {i + 1}"); // "서브 사운드" 열
                            subSoundItem.SubItems.Add(soundInfo.subSoundName); // "이름" 열
                            subSoundItem.SubItems.Add(soundInfo.format.ToString()); // "포맷" 열
                            subSoundItem.SubItems.Add(soundInfo.channels.ToString()); // "채널" 열
                            subSoundItem.SubItems.Add($"{soundInfo.sampleRate} Hz"); // "샘플레이트" 열
                            subSoundItem.SubItems.Add($"{soundInfo.lengthMs} ms"); // "길이 (ms)" 열
                            subSoundItem.SubItems.Add($"{soundInfo.soundLengthBytes} bytes"); // "길이 (bytes)" 열
                            subSoundItem.SubItems.Add(soundInfo.bitsPerSample.ToString()); // "비트/샘플" 열
                            subSoundItem.SubItems.Add(soundInfo.soundType.ToString()); // "사운드 타입" 열

                            // 3D 속성
                            float minDistance, maxDistance;
                            subSound.get3DMinMaxDistance(out minDistance, out maxDistance);
                            subSoundItem.SubItems.Add(minDistance.ToString()); // "3D 최소 거리" 열
                            subSoundItem.SubItems.Add(maxDistance.ToString()); // "3D 최대 거리" 열

                            // Loop 속성
                            MODE loopMode;
                            subSound.getMode(out loopMode);
                            int loopCount;
                            subSound.getLoopCount(out loopCount);
                            subSoundItem.SubItems.Add(loopMode.ToString()); // "Loop 모드" 열
                            subSoundItem.SubItems.Add(loopCount.ToString()); // "Loop 횟수" 열

                            // 음악 포맷 속성
                            int musicChannels;
                            subSound.getMusicNumChannels(out musicChannels);
                            subSoundItem.SubItems.Add(musicChannels > 0 ? musicChannels.ToString() : ""); // "음악 채널 수" 열
                            float musicSpeed;
                            subSound.getMusicSpeed(out musicSpeed);
                            subSoundItem.SubItems.Add(musicSpeed != 1.0f ? musicSpeed.ToString() : ""); // "음악 속도" 열

                            // 우선 순위
                            subSoundItem.SubItems.Add(soundInfo.defaultPriority.ToString()); // "우선 순위" 열

                            // Tag 정보 (첫 번째 태그만 표시)
                            int numTags, updatedTags;
                            subSound.getNumTags(out numTags, out updatedTags);
                            if (numTags > 0)
                            {
                                TAG tag = new TAG();
                                subSound.getTag(null, 0, out tag);
                                subSoundItem.SubItems.Add(tag.type.ToString()); // "Tag 유형" 열
                                subSoundItem.SubItems.Add(tag.name); // "Tag 이름" 열
                                subSoundItem.SubItems.Add(tag.datatype.ToString()); // "Tag 데이터 유형" 열
                                subSoundItem.SubItems.Add(tag.datalen.ToString()); // "Tag 데이터 길이" 열
                            }
                            else
                            {
                                subSoundItem.SubItems.Add("없음"); // "Tag 유형" 열 (Tag 없는 경우 "없음" 표시)
                                subSoundItem.SubItems.Add(""); // "Tag 이름" 열
                                subSoundItem.SubItems.Add(""); // "Tag 데이터 유형" 열
                                subSoundItem.SubItems.Add(""); // "Tag 데이터 길이" 열
                            }


                            listViewDetails.Items.Add(subSoundItem);

                            subSound.clearHandle();
                        }
                    }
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
            }
        }


        // ListView에 아이템 추가하는 헬퍼 함수
        private void AddListViewItem(ListView listView, string itemText, string subItemText)
        {
            ListViewItem item = new ListViewItem(itemText);
            item.SubItems.Add(subItemText);
            listView.Items.Add(item);
        }
    }
}