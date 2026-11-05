/**
 * @file Program.cs
 * @brief The main entry point for the application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This file configures the application environment and launches the main GUI form.
 * High DPI awareness is declared once in app.manifest (PerMonitorV2) and opted into by
 * App.config, so no runtime DPI call is made here.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    internal static class Program
    {
        /// <summary>
        /// 해당 애플리케이션의 주 진입점입니다.
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new FSB_BANK_Extractor_Rebuilder_CS_GUI());
        }
    }
}