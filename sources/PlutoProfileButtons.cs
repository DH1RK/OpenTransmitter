using NAudio.CoreAudioApi;
using Serilog;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace DH1RK
{
    /// <summary>Aus den Profilwerten abgeleitete Werte; die Buttons selbst: PlutoProfileList.cs.</summary>
    public partial class PlutoForm
    {
        private void Set_SR_FactorFromFEC(string c_Value)
        {
            switch (c_Value)
            {
                case "QPSK 1/4": SR_factor = 0.490243; break;
                case "QPSK 1/3": SR_factor = 0.656448; break;
                case "QPSK 2/5": SR_factor = 0.789412; break;
                case "QPSK 1/2": SR_factor = 0.988858; break;
                case "QPSK 3/5": SR_factor = 1.188304; break;
                case "QPSK 2/3": SR_factor = 1.322253; break;
                case "QPSK 3/4": SR_factor = 1.487473; break;
                case "QPSK 4/5": SR_factor = 1.587196; break;
                case "QPSK 5/6": SR_factor = 1.654663; break;
                case "QPSK 8/9": SR_factor = 1.766451; break;
                case "QPSK 9/10": SR_factor = 1.788612; break;
                case "8PSK 3/5": SR_factor = 1.779991; break;
                case "8PSK 2/3": SR_factor = 1.980636; break;
                case "8PSK 3/4": SR_factor = 2.228124; break;
                case "8PSK 5/6": SR_factor = 2.478562; break;
                case "8PSK 8/9": SR_factor = 2.646012; break;
                case "8PSK 9/10": SR_factor = 2.679207; break;
                case "16APSK 2/3": SR_factor = 2.637201; break;
                case "16APSK 3/4": SR_factor = 2.966728; break;
                case "16APSK 4/5": SR_factor = 3.165623; break;
                case "16APSK 5/6": SR_factor = 3.300184; break;
                case "16APSK 8/9": SR_factor = 3.523143; break;
                case "16APSK 9/10": SR_factor = 3.567342; break;
                case "32APSK 3/4": SR_factor = 3.703295; break;
                case "32APSK 4/5": SR_factor = 3.951571; break;
                case "32APSK 5/6": SR_factor = 4.119540; break;
                case "32APSK 8/9": SR_factor = 4.397854; break;
                case "32APSK 9/10": SR_factor = 4.453027; break;
            };
            SR_factor = SR_factor * 0.9775;     //reduce for overhead of 2.25%
        }

        private void Set_SR(string c_Value)
        {
            switch (c_Value)
            {
                case "2000":
                case "1500":
                case "1000":
                case "500":
                case "333":
                case "250":
                case "125":
                case "66":
                case "33":
                case "25":
                case "20":
                    SymbolRate = Convert.ToDouble(c_Value);
                    break;
            };
        }

        private void Set_AudioSampleRate(string c_Value)
        {
            switch (c_Value)
            {
                case "96000":
                case "88200":
                case "64000":
                case "48000":
                case "44100":
                case "32000":
                case "24000":
                case "22050":
                case "16000":
                case "12000":
                case "11025":
                case "8000":
                    AudioSampleRate = c_Value;
                    break;
            };
        }

        private void Set_AudioBitrate(string c_Value)
        {
            switch (c_Value)
            {
                case "320":
                case "256":
                case "16":
                case "12":
                case "8":
                case "192":
                case "128":
                case "64":
                case "32":
                    AudioBitRate = c_Value;
                    break;
            };
        }

        private void Set_VideoSize(string c_Value)
        {
            switch (c_Value)
            {
                case "3840x2160":
                case "2560x1440":
                case "1920x1080":
                case "1600x900":
                case "1280x720":
                case "1024x576":
                case "960x540":
                case "854x480":
                case "640x360":
                case "426x240":
                case "320x180":
                case "256x144":
                    VideoSize = c_Value;
                    break;
            };
        }

        private void Set_Rolloff(string c_Value)
        {
            switch (c_Value)
            {
                case "0.20":
                case "0.15":
                    Rolloff = c_Value;
                    break;
            };
        }
    }
}
