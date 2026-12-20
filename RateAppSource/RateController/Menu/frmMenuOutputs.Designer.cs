namespace RateController.Menu
{
    partial class frmMenuOutputs
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.btnCancel = new System.Windows.Forms.Button();
            this.btnOK = new System.Windows.Forms.Button();
            this.pnlOutputs = new RateController.Menu.OutputsPanel();
            this.hsOutputs = new System.Windows.Forms.HScrollBar();
            this.lbHint = new System.Windows.Forms.Label();
            this.SuspendLayout();
            //
            // btnCancel
            //
            this.btnCancel.BackColor = System.Drawing.Color.Transparent;
            this.btnCancel.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.btnCancel.Enabled = false;
            this.btnCancel.FlatAppearance.BorderSize = 0;
            this.btnCancel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnCancel.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.btnCancel.Image = global::RateController.Properties.Resources.Cancel64;
            this.btnCancel.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.btnCancel.Location = new System.Drawing.Point(380, 603);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(70, 63);
            this.btnCancel.TabIndex = 4;
            this.btnCancel.TextAlign = System.Drawing.ContentAlignment.TopLeft;
            this.btnCancel.UseVisualStyleBackColor = false;
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            //
            // btnOK
            //
            this.btnOK.BackColor = System.Drawing.Color.Transparent;
            this.btnOK.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.btnOK.Enabled = false;
            this.btnOK.FlatAppearance.BorderSize = 0;
            this.btnOK.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnOK.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.btnOK.Image = global::RateController.Properties.Resources.Save;
            this.btnOK.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.btnOK.Location = new System.Drawing.Point(458, 603);
            this.btnOK.Name = "btnOK";
            this.btnOK.Size = new System.Drawing.Size(70, 63);
            this.btnOK.TabIndex = 3;
            this.btnOK.TextAlign = System.Drawing.ContentAlignment.TopLeft;
            this.btnOK.UseVisualStyleBackColor = false;
            this.btnOK.Click += new System.EventHandler(this.btnOK_Click);
            //
            // pnlOutputs
            //
            this.pnlOutputs.BackColor = System.Drawing.SystemColors.Window;
            this.pnlOutputs.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.pnlOutputs.Location = new System.Drawing.Point(29, 12);
            this.pnlOutputs.Name = "pnlOutputs";
            this.pnlOutputs.Size = new System.Drawing.Size(492, 554);
            this.pnlOutputs.TabIndex = 1;
            this.pnlOutputs.Paint += new System.Windows.Forms.PaintEventHandler(this.pnlOutputs_Paint);
            this.pnlOutputs.MouseClick += new System.Windows.Forms.MouseEventHandler(this.pnlOutputs_MouseClick);
            //
            // hsOutputs
            //
            this.hsOutputs.Location = new System.Drawing.Point(29, 568);
            this.hsOutputs.Name = "hsOutputs";
            this.hsOutputs.Size = new System.Drawing.Size(492, 24);
            this.hsOutputs.TabIndex = 2;
            this.hsOutputs.Visible = false;
            this.hsOutputs.Scroll += new System.Windows.Forms.ScrollEventHandler(this.hsOutputs_Scroll);
            //
            // lbHint
            //
            this.lbHint.Font = new System.Drawing.Font("Microsoft Sans Serif", 11.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbHint.Location = new System.Drawing.Point(29, 603);
            this.lbHint.Name = "lbHint";
            this.lbHint.Size = new System.Drawing.Size(340, 63);
            this.lbHint.TabIndex = 5;
            this.lbHint.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // frmMenuOutputs
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(11F, 24F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(540, 678);
            this.Controls.Add(this.lbHint);
            this.Controls.Add(this.hsOutputs);
            this.Controls.Add(this.pnlOutputs);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOK);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.Margin = new System.Windows.Forms.Padding(6);
            this.Name = "frmMenuOutputs";
            this.ShowInTaskbar = false;
            this.Text = "frmMenuOutputs";
            this.Activated += new System.EventHandler(this.frmMenuOutputs_Activated);
            this.FormClosed += new System.Windows.Forms.FormClosedEventHandler(this.frmMenuOutputs_FormClosed);
            this.Load += new System.EventHandler(this.frmMenuOutputs_Load);
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Button btnCancel;
        private System.Windows.Forms.Button btnOK;
        private RateController.Menu.OutputsPanel pnlOutputs;
        private System.Windows.Forms.HScrollBar hsOutputs;
        private System.Windows.Forms.Label lbHint;
    }
}
