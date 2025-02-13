using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // FMOD 네임스페이스 추가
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
                Form1.CheckFMODResult(system.init(32, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "FMOD::System::init failed in FSBDetailsForm"); // 수정: IntPtr.IntPtr.Zero -> IntPtr.Zero

                // FSB 파일 로드 (사운드 객체 생성)
                FMOD.CREATESOUNDEXINFO exinfo = new FMOD.CREATESOUNDEXINFO();
                exinfo.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(exinfo);
                FMOD.RESULT result = system.createSound(fsbFilePath, FMOD.MODE.CREATESTREAM, ref exinfo, out sound);
                Form1.CheckFMODResult(result, $"FMOD::System::createSound failed for {fsbFilePath} in FSBDetailsForm");

                // FSB 파일 정보 추출 및 ListView에 표시
                listViewDetails.Items.Clear();


                // 1. 서브 사운드 개수 (첫 번째 행에 표시)
                sound.getNumSubSounds(out int numSubSounds);
                ListViewItem headerItem = new ListViewItem("전체"); // "전체" 행 추가
                headerItem.SubItems.Add(""); // 이름
                headerItem.SubItems.Add(""); // 포맷
                headerItem.SubItems.Add(""); // 채널
                headerItem.SubItems.Add(""); // 샘플 레이트
                headerItem.SubItems.Add(""); // 길이 (ms)
                headerItem.SubItems.Add(numSubSounds.ToString()); // 길이 (bytes) - 서브 사운드 개수를 여기에 표시 (오해 방지를 위해)
                headerItem.SubItems.Add(""); // 비트/샘플
                headerItem.SubItems.Add(""); // 사운드 타입
                listViewDetails.Items.Add(headerItem);


                if (numSubSounds > 0)
                {
                    for (int i = 0; i < numSubSounds; i++)
                    {
                        FMOD.Sound subSound;
                        result = sound.getSubSound(i, out subSound);
                        if (result == FMOD.RESULT.OK)
                        {
                            Form1.SoundInfo soundInfo = Form1.GetSoundInfo(subSound, i, false, null);

                            // 각 서브 사운드 정보를 각 열에 맞게 ListViewItem 에 추가
                            ListViewItem subSoundItem = new ListViewItem($"서브 사운드 {i + 1}"); // "서브 사운드" 열
                            subSoundItem.SubItems.Add(soundInfo.subSoundName); // "이름" 열
                            subSoundItem.SubItems.Add(soundInfo.format.ToString()); // "포맷" 열
                            subSoundItem.SubItems.Add(soundInfo.channels.ToString()); // "채널" 열
                            subSoundItem.SubItems.Add($"{soundInfo.sampleRate} Hz"); // "샘플 레이트" 열
                            subSoundItem.SubItems.Add($"{soundInfo.lengthMs} ms"); // "길이 (ms)" 열
                            subSoundItem.SubItems.Add($"{soundInfo.soundLengthBytes} bytes"); // "길이 (bytes)" 열
                            subSoundItem.SubItems.Add(soundInfo.bitsPerSample.ToString()); // "비트/샘플" 열
                            subSoundItem.SubItems.Add(soundInfo.soundType.ToString()); // "사운드 타입" 열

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
    }
}