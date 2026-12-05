namespace RateController.Menu
{
    partial class frmMenuIsobusAssign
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
            this.components = new System.ComponentModel.Container();
            this.lvOutputs = new System.Windows.Forms.ListView();
            this.colOutput = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.colProduct = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.colState = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.colShare = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.tbShare = new System.Windows.Forms.TextBox();
            this.lbPercent = new System.Windows.Forms.Label();
            this.lbOutput = new System.Windows.Forms.Label();
            this.cbProduct = new System.Windows.Forms.ComboBox();
            this.btnAssign = new System.Windows.Forms.Button();
            this.btnUnassign = new System.Windows.Forms.Button();
            this.btnChecked = new System.Windows.Forms.Button();
            this.btnSwitchTank = new System.Windows.Forms.Button();
            this.lbMessage = new System.Windows.Forms.Label();
            this.timer1 = new System.Windows.Forms.Timer(this.components);
            this.btnCancel = new System.Windows.Forms.Button();
            this.btnOK = new System.Windows.Forms.Button();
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
            this.btnCancel.Location = new System.Drawing.Point(380, 603);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(70, 63);
            this.btnCancel.TabIndex = 8;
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
            this.btnOK.Location = new System.Drawing.Point(458, 603);
            this.btnOK.Name = "btnOK";
            this.btnOK.Size = new System.Drawing.Size(70, 63);
            this.btnOK.TabIndex = 7;
            this.btnOK.UseVisualStyleBackColor = false;
            this.btnOK.Click += new System.EventHandler(this.btnOK_Click);
            //
            // lvOutputs
            //
            this.lvOutputs.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.colOutput,
            this.colProduct,
            this.colShare,
            this.colState});
            this.lvOutputs.Font = new System.Drawing.Font("Tahoma", 11.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lvOutputs.FullRowSelect = true;
            this.lvOutputs.HeaderStyle = System.Windows.Forms.ColumnHeaderStyle.Nonclickable;
            this.lvOutputs.HideSelection = false;
            this.lvOutputs.Location = new System.Drawing.Point(10, 12);
            this.lvOutputs.MultiSelect = false;
            this.lvOutputs.Name = "lvOutputs";
            this.lvOutputs.Size = new System.Drawing.Size(520, 345);
            this.lvOutputs.TabIndex = 0;
            this.lvOutputs.UseCompatibleStateImageBehavior = false;
            this.lvOutputs.View = System.Windows.Forms.View.Details;
            this.lvOutputs.SelectedIndexChanged += new System.EventHandler(this.lvOutputs_SelectedIndexChanged);
            //
            // colOutput
            //
            this.colOutput.Text = "Module output";
            this.colOutput.Width = 150;
            //
            // colProduct
            //
            this.colProduct.Text = "Product Group";
            this.colProduct.Width = 155;
            //
            // colShare
            //
            this.colShare.Text = "Share";
            this.colShare.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            this.colShare.Width = 85;
            //
            // colState
            //
            this.colState.Text = "State";
            this.colState.Width = 125;
            //
            // lbOutput
            //
            this.lbOutput.AutoEllipsis = true;
            this.lbOutput.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbOutput.Location = new System.Drawing.Point(10, 365);
            this.lbOutput.Name = "lbOutput";
            this.lbOutput.Size = new System.Drawing.Size(520, 32);
            this.lbOutput.TabIndex = 1;
            this.lbOutput.Text = "Select a module output";
            this.lbOutput.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // cbProduct
            //
            this.cbProduct.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cbProduct.FormattingEnabled = true;
            this.cbProduct.Location = new System.Drawing.Point(10, 405);
            this.cbProduct.Name = "cbProduct";
            this.cbProduct.Size = new System.Drawing.Size(250, 32);
            this.cbProduct.TabIndex = 2;
            //
            // tbShare
            //
            this.tbShare.Location = new System.Drawing.Point(275, 405);
            this.tbShare.Name = "tbShare";
            this.tbShare.Size = new System.Drawing.Size(80, 30);
            this.tbShare.TabIndex = 10;
            this.tbShare.TabStop = false;
            this.tbShare.Text = "100";
            this.tbShare.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            this.tbShare.Click += new System.EventHandler(this.tbShare_Click);
            //
            // lbPercent
            //
            this.lbPercent.Location = new System.Drawing.Point(360, 405);
            this.lbPercent.Name = "lbPercent";
            this.lbPercent.Size = new System.Drawing.Size(30, 30);
            this.lbPercent.TabIndex = 11;
            this.lbPercent.Text = "%";
            this.lbPercent.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // btnAssign
            //
            this.btnAssign.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnAssign.Location = new System.Drawing.Point(10, 455);
            this.btnAssign.Name = "btnAssign";
            this.btnAssign.Size = new System.Drawing.Size(160, 50);
            this.btnAssign.TabIndex = 3;
            this.btnAssign.Text = "Assign";
            this.btnAssign.UseVisualStyleBackColor = false;
            this.btnAssign.Click += new System.EventHandler(this.btnAssign_Click);
            //
            // btnUnassign
            //
            this.btnUnassign.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnUnassign.Location = new System.Drawing.Point(190, 455);
            this.btnUnassign.Name = "btnUnassign";
            this.btnUnassign.Size = new System.Drawing.Size(160, 50);
            this.btnUnassign.TabIndex = 4;
            this.btnUnassign.Text = "Unassign";
            this.btnUnassign.UseVisualStyleBackColor = false;
            this.btnUnassign.Click += new System.EventHandler(this.btnUnassign_Click);
            //
            // btnChecked
            //
            this.btnChecked.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnChecked.Location = new System.Drawing.Point(370, 455);
            this.btnChecked.Name = "btnChecked";
            this.btnChecked.Size = new System.Drawing.Size(160, 50);
            this.btnChecked.TabIndex = 5;
            this.btnChecked.Text = "Checked";
            this.btnChecked.UseVisualStyleBackColor = false;
            this.btnChecked.Click += new System.EventHandler(this.btnChecked_Click);
            //
            // btnSwitchTank
            //
            this.btnSwitchTank.Enabled = false;
            this.btnSwitchTank.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnSwitchTank.Location = new System.Drawing.Point(395, 403);
            this.btnSwitchTank.Name = "btnSwitchTank";
            this.btnSwitchTank.Size = new System.Drawing.Size(135, 36);
            this.btnSwitchTank.TabIndex = 12;
            this.btnSwitchTank.Text = "Switch tank";
            this.btnSwitchTank.UseVisualStyleBackColor = false;
            this.btnSwitchTank.Click += new System.EventHandler(this.btnSwitchTank_Click);
            //
            // lbMessage
            //
            this.lbMessage.Location = new System.Drawing.Point(10, 520);
            this.lbMessage.Name = "lbMessage";
            this.lbMessage.Size = new System.Drawing.Size(520, 75);
            this.lbMessage.TabIndex = 6;
            this.lbMessage.Text = "Assign a module output to a product, or take it off.";
            //
            // timer1
            //
            this.timer1.Interval = 1000;
            this.timer1.Tick += new System.EventHandler(this.timer1_Tick);
            //
            // frmMenuIsobusAssign
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(11F, 24F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(540, 678);
            this.Controls.Add(this.lvOutputs);
            this.Controls.Add(this.lbOutput);
            this.Controls.Add(this.cbProduct);
            this.Controls.Add(this.tbShare);
            this.Controls.Add(this.lbPercent);
            this.Controls.Add(this.btnAssign);
            this.Controls.Add(this.btnUnassign);
            this.Controls.Add(this.btnChecked);
            this.Controls.Add(this.btnSwitchTank);
            this.Controls.Add(this.lbMessage);
            this.Controls.Add(this.btnOK);
            this.Controls.Add(this.btnCancel);
            this.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.Margin = new System.Windows.Forms.Padding(6);
            this.Name = "frmMenuIsobusAssign";
            this.ShowInTaskbar = false;
            this.Text = "frmMenuIsobusAssign";
            this.FormClosed += new System.Windows.Forms.FormClosedEventHandler(this.frmMenuIsobusAssign_FormClosed);
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.frmMenuIsobusAssign_FormClosing);
            this.Load += new System.EventHandler(this.frmMenuIsobusAssign_Load);
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ListView lvOutputs;
        private System.Windows.Forms.ColumnHeader colOutput;
        private System.Windows.Forms.ColumnHeader colProduct;
        private System.Windows.Forms.ColumnHeader colState;
        private System.Windows.Forms.ColumnHeader colShare;
        private System.Windows.Forms.TextBox tbShare;
        private System.Windows.Forms.Label lbPercent;
        private System.Windows.Forms.Label lbOutput;
        private System.Windows.Forms.ComboBox cbProduct;
        private System.Windows.Forms.Button btnAssign;
        private System.Windows.Forms.Button btnUnassign;
        private System.Windows.Forms.Button btnChecked;
        private System.Windows.Forms.Button btnSwitchTank;
        private System.Windows.Forms.Label lbMessage;
        private System.Windows.Forms.Timer timer1;
        private System.Windows.Forms.Button btnOK;
        private System.Windows.Forms.Button btnCancel;
    }
}
