namespace ControllerMagic
{
    partial class SettingsForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            if (disposing)
            {
                _statusTimer.Dispose();
                _toolTip.Dispose();
                _operations.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        // Everything visible is built at runtime by SettingsForm.BuildLayout() and its helpers -
        // titlebar, status row, navigation and page cards are all custom-drawn, so there's nothing left for the
        // designer to lay out ahead of time.
        private void InitializeComponent()
        {
            this.SuspendLayout();
            //
            // SettingsForm
            //
            // The window scales itself (SettingsForm.ScaleTo).
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.BackColor = Palette.Bg;
            this.ClientSize = new System.Drawing.Size(684, 400);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Name = "SettingsForm";
            this.Text = "Controller Magic Settings";
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ResumeLayout(false);
        }

        #endregion
    }
}
