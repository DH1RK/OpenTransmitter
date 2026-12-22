using System.Drawing;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Sendestatus mit grosser LED (Grafiken wie die TX-LED in StationControl): rot bei "● ...", orange beim
    /// Warten (Schrift in der Akzentfarbe), sonst aus. Das Zeichen "○"/"●" am Textanfang wird durch die LED ersetzt.</summary>
    public sealed class LedLabel : Label
    {
        private const int Led = 30;   // 75 % der Grafik (40 px)
        private static readonly Image RedOn = Load("red_led_on_small"), RedOff = Load("red_led_off_small"), Orange = Load("orange_led_on_small");

        public LedLabel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        private static Image Load(string name)
        {
            using (var stream = typeof(LedLabel).Assembly.GetManifestResourceStream("DH1RK." + name + ".png"))
                return new Bitmap(stream);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            bool on = Text.StartsWith("●");
            string text = Text.TrimStart('●', '○', ' ');
            var led = on ? RedOn : ForeColor.ToArgb() == Color.Orange.ToArgb() ? Orange : RedOff;
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(led, 0, (Height - Led) / 2, Led, Led);
            TextRenderer.DrawText(e.Graphics, text, Font, new Rectangle(Led + 2, 0, Width - Led - 2, Height), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
