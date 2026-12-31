namespace DH1RK
{
    partial class PlutoForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.tabControlMain = new DH1RK.DarkTabControl();
            this.tabPagePrograms = new System.Windows.Forms.TabPage();
            this.tabPageProfile = new System.Windows.Forms.TabPage();
            this.tabPageControl = new System.Windows.Forms.TabPage();
            this.tabPagePluto = new System.Windows.Forms.TabPage();
            this.panelPrograms = new System.Windows.Forms.Panel();
            this.panelProfile = new System.Windows.Forms.Panel();
            this.panelControl = new System.Windows.Forms.Panel();
            this.panelPluto = new System.Windows.Forms.Panel();
            this.timerOnAir = new System.Windows.Forms.Timer(this.components);
            this.timerLocalHw = new System.Windows.Forms.Timer(this.components);
            this.tabControlMain.SuspendLayout();
            this.tabPagePrograms.SuspendLayout();
            this.tabPageProfile.SuspendLayout();
            this.tabPageControl.SuspendLayout();
            this.tabPagePluto.SuspendLayout();
            this.SuspendLayout();
            //
            // tabControlMain
            //
            this.tabControlMain.Controls.Add(this.tabPagePrograms);
            this.tabControlMain.Controls.Add(this.tabPageProfile);
            this.tabControlMain.Controls.Add(this.tabPageControl);
            this.tabControlMain.Controls.Add(this.tabPagePluto);
            this.tabControlMain.Dock = System.Windows.Forms.DockStyle.Fill;
            this.tabControlMain.Location = new System.Drawing.Point(0, 0);
            this.tabControlMain.Name = "tabControlMain";
            this.tabControlMain.SelectedIndex = 0;
            this.tabControlMain.Size = new System.Drawing.Size(700, 780);
            this.tabControlMain.TabIndex = 0;
            //
            // tabPagePrograms
            //
            this.tabPagePrograms.Controls.Add(this.panelPrograms);
            this.tabPagePrograms.Location = new System.Drawing.Point(4, 24);
            this.tabPagePrograms.Name = "tabPagePrograms";
            this.tabPagePrograms.Size = new System.Drawing.Size(892, 752);
            this.tabPagePrograms.TabIndex = 0;
            this.tabPagePrograms.Text = "Programs";
            this.tabPagePrograms.UseVisualStyleBackColor = true;
            //
            // tabPageProfile
            //
            this.tabPageProfile.Controls.Add(this.panelProfile);
            this.tabPageProfile.Location = new System.Drawing.Point(4, 24);
            this.tabPageProfile.Name = "tabPageProfile";
            this.tabPageProfile.Size = new System.Drawing.Size(892, 752);
            this.tabPageProfile.TabIndex = 1;
            this.tabPageProfile.Text = "Profile";
            this.tabPageProfile.UseVisualStyleBackColor = true;
            //
            // tabPageControl
            //
            this.tabPageControl.Controls.Add(this.panelControl);
            this.tabPageControl.Location = new System.Drawing.Point(4, 24);
            this.tabPageControl.Name = "tabPageControl";
            this.tabPageControl.Size = new System.Drawing.Size(892, 752);
            this.tabPageControl.TabIndex = 2;
            this.tabPageControl.Text = "Control";
            this.tabPageControl.UseVisualStyleBackColor = true;
            //
            // tabPagePluto
            //
            this.tabPagePluto.Controls.Add(this.panelPluto);
            this.tabPagePluto.Location = new System.Drawing.Point(4, 24);
            this.tabPagePluto.Name = "tabPagePluto";
            this.tabPagePluto.Size = new System.Drawing.Size(892, 752);
            this.tabPagePluto.TabIndex = 5;
            this.tabPagePluto.Text = "Monitor";
            this.tabPagePluto.UseVisualStyleBackColor = true;
            //
            // panelPrograms
            //
            this.panelPrograms.AutoScroll = true;
            this.panelPrograms.Dock = System.Windows.Forms.DockStyle.Fill;
            this.panelPrograms.Location = new System.Drawing.Point(0, 0);
            this.panelPrograms.Name = "panelPrograms";
            this.panelPrograms.Size = new System.Drawing.Size(892, 752);
            this.panelPrograms.TabIndex = 0;
            //
            // panelProfile
            //
            this.panelProfile.AutoScroll = true;
            this.panelProfile.Dock = System.Windows.Forms.DockStyle.Fill;
            this.panelProfile.Location = new System.Drawing.Point(0, 0);
            this.panelProfile.Name = "panelProfile";
            this.panelProfile.Size = new System.Drawing.Size(892, 752);
            this.panelProfile.TabIndex = 0;
            //
            // panelControl
            //
            this.panelControl.AutoScroll = true;
            this.panelControl.Dock = System.Windows.Forms.DockStyle.Fill;
            this.panelControl.Location = new System.Drawing.Point(0, 0);
            this.panelControl.Name = "panelControl";
            this.panelControl.Size = new System.Drawing.Size(892, 752);
            this.panelControl.TabIndex = 0;
            //
            // panelPluto
            //
            this.panelPluto.AutoScroll = true;
            this.panelPluto.Dock = System.Windows.Forms.DockStyle.Fill;
            this.panelPluto.Location = new System.Drawing.Point(0, 0);
            this.panelPluto.Name = "panelPluto";
            this.panelPluto.Size = new System.Drawing.Size(892, 752);
            this.panelPluto.TabIndex = 0;
            //
            // timerOnAir
            //
            this.timerOnAir.Interval = 1000;
            this.timerOnAir.Tick += new System.EventHandler(this.TimerOnAir_Tick);
            //
            // timerLocalHw
            //
            this.timerLocalHw.Interval = 2000;
            this.timerLocalHw.Tick += new System.EventHandler(this.TimerLocalHw_Tick);
            //
            // PlutoForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(700, 1225);
            this.Controls.Add(this.tabControlMain);
            this.MinimumSize = new System.Drawing.Size(600, 500);
            this.Name = "PlutoForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "OpenTransmitter";
            // Taskleiste + Fenster-Titelleiste - ApplicationIcon (csproj) deckt nur das exe-Icon im
            // Explorer ab, waehrend die App laeuft zeigt Windows das hier gesetzte Form.Icon. ExtractAssociatedIcon liefert nur
            // 32x32, ein Dock zeigt das unscharf (#20): deshalb die 128er Groesse aus der eingebetteten Icon-Datei.
            using (var stream = typeof(PlutoForm).Assembly.GetManifestResourceStream("WindowIcon.ico"))
                this.Icon = new System.Drawing.Icon(stream, 128, 128);
            this.Load += new System.EventHandler(this.PlutoForm_Load);
            this.tabControlMain.ResumeLayout(false);
            this.tabPagePrograms.ResumeLayout(false);
            this.tabPageProfile.ResumeLayout(false);
            this.tabPageControl.ResumeLayout(false);
            this.tabPagePluto.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        private DH1RK.DarkTabControl tabControlMain;
        private System.Windows.Forms.TabPage tabPagePrograms;
        private System.Windows.Forms.TabPage tabPageProfile;
        private System.Windows.Forms.TabPage tabPageControl;
        private System.Windows.Forms.TabPage tabPagePluto;
        private System.Windows.Forms.Panel panelPrograms;
        private System.Windows.Forms.Panel panelProfile;
        private System.Windows.Forms.Panel panelControl;
        private System.Windows.Forms.Panel panelPluto;
        private System.Windows.Forms.Timer timerOnAir;
        private System.Windows.Forms.Timer timerLocalHw;
    }
}
