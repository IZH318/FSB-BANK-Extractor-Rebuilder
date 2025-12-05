using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using FMOD; // FMOD 네임스페이스 추가

namespace FSB_BANK_Extractor_CS_GUI
{
    /// <summary>
    /// FMOD 사운드 재빌드 옵션을 설정하기 위한 GUI 폼입니다.
    /// </summary>
    public partial class RebuildOptionsForm : Form
    {
        public RebuildOptions Options { get; private set; }
        private readonly FSB_BANK_Extractor_CS_GUI.AudioInfo _originalAudio;
        private readonly string _replacementAudioPath;

        public RebuildOptionsForm(FSB_BANK_Extractor_CS_GUI.AudioInfo originalAudio, string replacementAudioPath)
        {
            _originalAudio = originalAudio;
            _replacementAudioPath = replacementAudioPath;
            Options = new RebuildOptions();

            // 이 메서드는 RebuildOptionsForm.Designer.cs 파일에 정의되어 있으며,
            // 폼의 모든 컨트롤을 초기화합니다.
            InitializeComponent();

            PopulateControls();
        }

        private void PopulateControls()
        {
            // 컨트롤 초기화
            lblOriginalSoundName.Text = $"Original Sound: {_originalAudio.Name}";
            lblReplacementSoundName.Text = $"Replacement Sound: {Path.GetFileName(_replacementAudioPath)}";

            // 인코딩 포맷 - 순서 및 기본값 조정
            comboFormat.Items.Add(SOUND_TYPE.VORBIS); // 가장 일반적인 선택지, 기본값
            comboFormat.Items.Add(SOUND_TYPE.FADPCM);
            comboFormat.Items.Add(SOUND_TYPE.USER);   // "PCM"을 대표하는 항목

            // ComboBox에 표시될 이름을 변경하기 위해 DrawItem 이벤트를 사용합니다.
            comboFormat.DrawMode = DrawMode.OwnerDrawFixed;
            comboFormat.DrawItem += (sender, e) =>
            {
                e.DrawBackground();
                if (e.Index >= 0)
                {
                    SOUND_TYPE type = (SOUND_TYPE)comboFormat.Items[e.Index];
                    string text = type.ToString();
                    if (type == SOUND_TYPE.USER)
                    {
                        text = "PCM"; // SOUND_TYPE.USER를 "PCM"으로 표시
                    }
                    e.Graphics.DrawString(text, e.Font, new SolidBrush(e.ForeColor), e.Bounds);
                }
                e.DrawFocusRectangle();
            };

            // 기본 선택값을 VORBIS로 설정
            comboFormat.SelectedItem = SOUND_TYPE.VORBIS;

            // 품질 슬라이더
            trackQuality.Value = 80; // 기본 품질
            lblQualityValue.Text = $"{trackQuality.Value}%";
            comboFormat_SelectedIndexChanged(null, null); // 초기 상태 업데이트
        }

        private void comboFormat_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboFormat.SelectedItem == null) return;
            SOUND_TYPE selectedFormat = (SOUND_TYPE)comboFormat.SelectedItem;

            // Vorbis 같은 손실 압축 포맷일 때만 품질 슬라이더 활성화
            bool isLossy = selectedFormat == SOUND_TYPE.VORBIS;
            trackQuality.Enabled = isLossy;
            lblQualityValue.Enabled = isLossy;
            lblQuality.Enabled = isLossy;
        }

        private void trackQuality_Scroll(object sender, EventArgs e)
        {
            lblQualityValue.Text = $"{trackQuality.Value}%";
        }

        private void btnRebuild_Click(object sender, EventArgs e)
        {
            // 옵션 객체에 값 저장
            Options.EncodingFormat = (SOUND_TYPE)comboFormat.SelectedItem;
            Options.Quality = trackQuality.Value;

            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.Cancel;
            this.Close();
        }
    }

    /// <summary>
    /// 재빌드 옵션을 담는 데이터 클래스입니다.
    /// </summary>
    public class RebuildOptions
    {
        public SOUND_TYPE EncodingFormat { get; set; }
        public int Quality { get; set; } // 1-100
    }
}