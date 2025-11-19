using System;
using System.Windows.Forms;

namespace FmodAnalyzer
{
    internal static class Program
    {
        /// <summary>
        /// 애플리케이션의 주 진입점입니다.
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // Form1 대신 MainForm을 실행합니다.
            Application.Run(new MainForm());
        }
    }
}