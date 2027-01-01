namespace RateController.Menu
{
    partial class frmMenuHelp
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
            this.tbEthernet = new System.Windows.Forms.TextBox();
            this.timer1 = new System.Windows.Forms.Timer(this.components);
            this.PCBsLink = new System.Windows.Forms.LinkLabel();
            this.lbTime = new System.Windows.Forms.Label();
            this.label4 = new System.Windows.Forms.Label();
            this.lbModID = new System.Windows.Forms.Label();
            this.label2 = new System.Windows.Forms.Label();
            this.lbInoID = new System.Windows.Forms.Label();
            this.label6 = new System.Windows.Forms.Label();
            this.lbIP = new System.Windows.Forms.Label();
            this.label27 = new System.Windows.Forms.Label();
            this.label3 = new System.Windows.Forms.Label();
            this.lbFile = new System.Windows.Forms.Label();
            this.label11 = new System.Windows.Forms.Label();
            this.lbDate = new System.Windows.Forms.Label();
            this.lbVersion = new System.Windows.Forms.Label();
            this.lbAppVersion = new System.Windows.Forms.Label();
            this.label13 = new System.Windows.Forms.Label();
            this.PCBsetupLink = new System.Windows.Forms.LinkLabel();
            this.AppLink = new System.Windows.Forms.LinkLabel();
            this.btnUserManual = new System.Windows.Forms.Button();
            this.btnRight = new System.Windows.Forms.Button();
            this.btnLeft = new System.Windows.Forms.Button();
            this.butVersion = new System.Windows.Forms.Button();
            this.ModuleIndicator = new System.Windows.Forms.Label();
            this.butNet = new System.Windows.Forms.Button();
            this.butGraph = new System.Windows.Forms.Button();
            this.butErrors = new System.Windows.Forms.Button();
            this.butActivity = new System.Windows.Forms.Button();
            this.btnResetLogs = new System.Windows.Forms.Button();
            this.btnPidLogs = new System.Windows.Forms.Button();
            this.btnBoardManual = new System.Windows.Forms.Button();
            this.btnQuickStart = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // tbEthernet
            // 
            this.tbEthernet.Font = new System.Drawing.Font("Consolas", 10F);
            this.tbEthernet.Location = new System.Drawing.Point(9, 15);
            this.tbEthernet.Margin = new System.Windows.Forms.Padding(6);
            this.tbEthernet.Multiline = true;
            this.tbEthernet.Name = "tbEthernet";
            this.tbEthernet.ReadOnly = true;
            this.tbEthernet.ScrollBars = System.Windows.Forms.ScrollBars.Both;
            this.tbEthernet.Size = new System.Drawing.Size(521, 265);
            this.tbEthernet.TabIndex = 253;
            this.tbEthernet.WordWrap = false;
            // 
            // timer1
            // 
            this.timer1.Interval = 1000;
            this.timer1.Tick += new System.EventHandler(this.timer1_Tick);
            // 
            // PCBsLink
            // 
            this.PCBsLink.AutoSize = true;
            this.PCBsLink.Location = new System.Drawing.Point(380, 428);
            this.PCBsLink.Name = "PCBsLink";
            this.PCBsLink.Size = new System.Drawing.Size(125, 24);
            this.PCBsLink.TabIndex = 262;
            this.PCBsLink.TabStop = true;
            this.PCBsLink.Text = "Module PCBs";
            this.PCBsLink.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.PCBsLink_Clicked);
            // 
            // lbTime
            // 
            this.lbTime.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbTime.Location = new System.Drawing.Point(220, 346);
            this.lbTime.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.lbTime.Name = "lbTime";
            this.lbTime.Size = new System.Drawing.Size(96, 23);
            this.lbTime.TabIndex = 274;
            this.lbTime.Text = "0";
            this.lbTime.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label4.Location = new System.Drawing.Point(9, 346);
            this.label4.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(93, 23);
            this.label4.TabIndex = 273;
            this.label4.Text = "PGN Time";
            // 
            // lbModID
            // 
            this.lbModID.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbModID.Location = new System.Drawing.Point(220, 288);
            this.lbModID.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.lbModID.Name = "lbModID";
            this.lbModID.Size = new System.Drawing.Size(96, 23);
            this.lbModID.TabIndex = 272;
            this.lbModID.Text = "0";
            this.lbModID.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label2.Location = new System.Drawing.Point(9, 288);
            this.label2.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(71, 23);
            this.label2.TabIndex = 271;
            this.label2.Text = "Module";
            // 
            // lbInoID
            // 
            this.lbInoID.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbInoID.Location = new System.Drawing.Point(153, 317);
            this.lbInoID.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.lbInoID.Name = "lbInoID";
            this.lbInoID.Size = new System.Drawing.Size(163, 23);
            this.lbInoID.TabIndex = 270;
            this.lbInoID.Text = "0";
            this.lbInoID.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // label6
            // 
            this.label6.AutoSize = true;
            this.label6.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label6.Location = new System.Drawing.Point(9, 317);
            this.label6.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label6.Name = "label6";
            this.label6.Size = new System.Drawing.Size(138, 23);
            this.label6.TabIndex = 269;
            this.label6.Text = "Module Version";
            // 
            // lbIP
            // 
            this.lbIP.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbIP.Location = new System.Drawing.Point(166, 375);
            this.lbIP.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.lbIP.Name = "lbIP";
            this.lbIP.Size = new System.Drawing.Size(150, 23);
            this.lbIP.TabIndex = 268;
            this.lbIP.Text = "---.---.---";
            this.lbIP.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // label27
            // 
            this.label27.AutoSize = true;
            this.label27.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label27.Location = new System.Drawing.Point(9, 375);
            this.label27.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label27.Name = "label27";
            this.label27.Size = new System.Drawing.Size(145, 23);
            this.label27.TabIndex = 267;
            this.label27.Text = "Network Subnet";
            // 
            // label3
            // 
            this.label3.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label3.Location = new System.Drawing.Point(9, 462);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(87, 23);
            this.label3.TabIndex = 280;
            this.label3.Text = "File";
            this.label3.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // lbFile
            // 
            this.lbFile.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbFile.Location = new System.Drawing.Point(160, 462);
            this.lbFile.Name = "lbFile";
            this.lbFile.Size = new System.Drawing.Size(156, 23);
            this.lbFile.TabIndex = 279;
            this.lbFile.Text = "-";
            this.lbFile.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // label11
            // 
            this.label11.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label11.Location = new System.Drawing.Point(9, 433);
            this.label11.Name = "label11";
            this.label11.Size = new System.Drawing.Size(138, 23);
            this.label11.TabIndex = 278;
            this.label11.Text = "RC Date";
            this.label11.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // lbDate
            // 
            this.lbDate.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbDate.Location = new System.Drawing.Point(160, 433);
            this.lbDate.Name = "lbDate";
            this.lbDate.Size = new System.Drawing.Size(156, 23);
            this.lbDate.TabIndex = 277;
            this.lbDate.Text = "01 Jan 01";
            this.lbDate.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // lbVersion
            // 
            this.lbVersion.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbVersion.Location = new System.Drawing.Point(9, 404);
            this.lbVersion.Name = "lbVersion";
            this.lbVersion.Size = new System.Drawing.Size(138, 23);
            this.lbVersion.TabIndex = 276;
            this.lbVersion.Text = "RC Version";
            this.lbVersion.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // lbAppVersion
            // 
            this.lbAppVersion.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbAppVersion.Location = new System.Drawing.Point(153, 404);
            this.lbAppVersion.Name = "lbAppVersion";
            this.lbAppVersion.Size = new System.Drawing.Size(163, 23);
            this.lbAppVersion.TabIndex = 275;
            this.lbAppVersion.Text = "3.9.0-beta.1";
            this.lbAppVersion.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // label13
            // 
            this.label13.AutoSize = true;
            this.label13.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label13.Location = new System.Drawing.Point(9, 491);
            this.label13.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label13.Name = "label13";
            this.label13.Size = new System.Drawing.Size(95, 23);
            this.label13.TabIndex = 282;
            this.label13.Text = "SwitchBox";
            // 
            // PCBsetupLink
            // 
            this.PCBsetupLink.AutoSize = true;
            this.PCBsetupLink.Location = new System.Drawing.Point(380, 397);
            this.PCBsetupLink.Name = "PCBsetupLink";
            this.PCBsetupLink.Size = new System.Drawing.Size(93, 24);
            this.PCBsetupLink.TabIndex = 292;
            this.PCBsetupLink.TabStop = true;
            this.PCBsetupLink.Text = "PCBsetup";
            this.PCBsetupLink.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.PCBsetupLink_LinkClicked);
            // 
            // AppLink
            // 
            this.AppLink.AutoSize = true;
            this.AppLink.Location = new System.Drawing.Point(380, 366);
            this.AppLink.Name = "AppLink";
            this.AppLink.Size = new System.Drawing.Size(88, 24);
            this.AppLink.TabIndex = 294;
            this.AppLink.TabStop = true;
            this.AppLink.Text = "AOG_RC";
            this.AppLink.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.AppLink_LinkClicked);
            // 
            // btnUserManual
            // 
            this.btnUserManual.BackColor = System.Drawing.Color.Transparent;
            this.btnUserManual.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.btnUserManual.FlatAppearance.BorderSize = 0;
            this.btnUserManual.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnUserManual.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.btnUserManual.Image = global::RateController.Properties.Resources.book_open_text;
            this.btnUserManual.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.btnUserManual.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.btnUserManual.Location = new System.Drawing.Point(116, 522);
            this.btnUserManual.Margin = new System.Windows.Forms.Padding(6);
            this.btnUserManual.Name = "btnUserManual";
            this.btnUserManual.Size = new System.Drawing.Size(96, 72);
            this.btnUserManual.TabIndex = 343;
            this.btnUserManual.Text = "Manual";
            this.btnUserManual.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.btnUserManual.UseVisualStyleBackColor = false;
            this.btnUserManual.Click += new System.EventHandler(this.btnUserManual_Click);
            // 
            // btnRight
            // 
            this.btnRight.BackColor = System.Drawing.Color.Transparent;
            this.btnRight.FlatAppearance.BorderSize = 0;
            this.btnRight.FlatAppearance.MouseDownBackColor = System.Drawing.Color.Transparent;
            this.btnRight.FlatAppearance.MouseOverBackColor = System.Drawing.Color.Transparent;
            this.btnRight.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnRight.Image = global::RateController.Properties.Resources.ArrowRight;
            this.btnRight.Location = new System.Drawing.Point(446, 288);
            this.btnRight.Name = "btnRight";
            this.btnRight.Size = new System.Drawing.Size(63, 62);
            this.btnRight.TabIndex = 291;
            this.btnRight.UseVisualStyleBackColor = false;
            this.btnRight.Click += new System.EventHandler(this.btnRight_Click);
            // 
            // btnLeft
            // 
            this.btnLeft.BackColor = System.Drawing.Color.Transparent;
            this.btnLeft.FlatAppearance.BorderSize = 0;
            this.btnLeft.FlatAppearance.MouseDownBackColor = System.Drawing.Color.Transparent;
            this.btnLeft.FlatAppearance.MouseOverBackColor = System.Drawing.Color.Transparent;
            this.btnLeft.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnLeft.Image = global::RateController.Properties.Resources.ArrowLeft;
            this.btnLeft.Location = new System.Drawing.Point(379, 288);
            this.btnLeft.Name = "btnLeft";
            this.btnLeft.Size = new System.Drawing.Size(60, 62);
            this.btnLeft.TabIndex = 290;
            this.btnLeft.UseVisualStyleBackColor = false;
            this.btnLeft.Click += new System.EventHandler(this.btnLeft_Click);
            // 
            // butVersion
            // 
            this.butVersion.BackColor = System.Drawing.Color.Transparent;
            this.butVersion.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.butVersion.FlatAppearance.BorderSize = 0;
            this.butVersion.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.butVersion.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.butVersion.Image = global::RateController.Properties.Resources.file_cloud;
            this.butVersion.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.butVersion.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.butVersion.Location = new System.Drawing.Point(324, 522);
            this.butVersion.Margin = new System.Windows.Forms.Padding(6);
            this.butVersion.Name = "butVersion";
            this.butVersion.Size = new System.Drawing.Size(104, 72);
            this.butVersion.TabIndex = 345;
            this.butVersion.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.butVersion.UseVisualStyleBackColor = false;
            this.butVersion.Click += new System.EventHandler(this.butVersion_Click);
            // 
            // ModuleIndicator
            // 
            this.ModuleIndicator.BackColor = System.Drawing.SystemColors.Control;
            this.ModuleIndicator.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.ModuleIndicator.Image = global::RateController.Properties.Resources.Off;
            this.ModuleIndicator.Location = new System.Drawing.Point(275, 484);
            this.ModuleIndicator.Name = "ModuleIndicator";
            this.ModuleIndicator.Size = new System.Drawing.Size(41, 37);
            this.ModuleIndicator.TabIndex = 283;
            this.ModuleIndicator.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            // 
            // butNet
            // 
            this.butNet.BackColor = System.Drawing.Color.Transparent;
            this.butNet.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.butNet.FlatAppearance.BorderSize = 0;
            this.butNet.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.butNet.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.butNet.Image = global::RateController.Properties.Resources.file_text;
            this.butNet.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.butNet.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.butNet.Location = new System.Drawing.Point(6, 598);
            this.butNet.Margin = new System.Windows.Forms.Padding(6);
            this.butNet.Name = "butNet";
            this.butNet.Size = new System.Drawing.Size(104, 72);
            this.butNet.TabIndex = 347;
            this.butNet.Text = "PGNs";
            this.butNet.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.butNet.UseVisualStyleBackColor = false;
            this.butNet.Click += new System.EventHandler(this.butNet_Click);
            // 
            // butGraph
            // 
            this.butGraph.BackColor = System.Drawing.Color.Transparent;
            this.butGraph.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.butGraph.FlatAppearance.BorderSize = 0;
            this.butGraph.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.butGraph.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.butGraph.Image = global::RateController.Properties.Resources.Chart;
            this.butGraph.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.butGraph.Location = new System.Drawing.Point(430, 522);
            this.butGraph.Margin = new System.Windows.Forms.Padding(6);
            this.butGraph.Name = "butGraph";
            this.butGraph.Size = new System.Drawing.Size(104, 72);
            this.butGraph.TabIndex = 346;
            this.butGraph.UseVisualStyleBackColor = false;
            this.butGraph.Click += new System.EventHandler(this.butGraph_Click);
            // 
            // butErrors
            // 
            this.butErrors.BackColor = System.Drawing.Color.Transparent;
            this.butErrors.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.butErrors.FlatAppearance.BorderSize = 0;
            this.butErrors.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.butErrors.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.butErrors.Image = global::RateController.Properties.Resources.file_text;
            this.butErrors.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.butErrors.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.butErrors.Location = new System.Drawing.Point(112, 598);
            this.butErrors.Margin = new System.Windows.Forms.Padding(6);
            this.butErrors.Name = "butErrors";
            this.butErrors.Size = new System.Drawing.Size(104, 72);
            this.butErrors.TabIndex = 348;
            this.butErrors.Text = "Errors";
            this.butErrors.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.butErrors.UseVisualStyleBackColor = false;
            this.butErrors.Click += new System.EventHandler(this.butErrors_Click);
            // 
            // butActivity
            // 
            this.butActivity.BackColor = System.Drawing.Color.Transparent;
            this.butActivity.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.butActivity.FlatAppearance.BorderSize = 0;
            this.butActivity.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.butActivity.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.butActivity.Image = global::RateController.Properties.Resources.file_text;
            this.butActivity.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.butActivity.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.butActivity.Location = new System.Drawing.Point(218, 598);
            this.butActivity.Margin = new System.Windows.Forms.Padding(6);
            this.butActivity.Name = "butActivity";
            this.butActivity.Size = new System.Drawing.Size(104, 72);
            this.butActivity.TabIndex = 349;
            this.butActivity.Text = "Activity";
            this.butActivity.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.butActivity.UseVisualStyleBackColor = false;
            this.butActivity.Click += new System.EventHandler(this.butActivity_Click);
            // 
            // btnResetLogs
            // 
            this.btnResetLogs.BackColor = System.Drawing.Color.Transparent;
            this.btnResetLogs.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.btnResetLogs.FlatAppearance.BorderSize = 0;
            this.btnResetLogs.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResetLogs.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.btnResetLogs.Image = global::RateController.Properties.Resources.file_text;
            this.btnResetLogs.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.btnResetLogs.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.btnResetLogs.Location = new System.Drawing.Point(430, 598);
            this.btnResetLogs.Margin = new System.Windows.Forms.Padding(6);
            this.btnResetLogs.Name = "btnResetLogs";
            this.btnResetLogs.Size = new System.Drawing.Size(104, 72);
            this.btnResetLogs.TabIndex = 351;
            this.btnResetLogs.Text = "Reset";
            this.btnResetLogs.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.btnResetLogs.UseVisualStyleBackColor = false;
            this.btnResetLogs.Click += new System.EventHandler(this.btnResetLogs_Click);
            // 
            // btnQuickStart
            // 
            this.btnQuickStart.BackColor = System.Drawing.Color.Transparent;
            this.btnQuickStart.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.btnQuickStart.FlatAppearance.BorderSize = 0;
            this.btnQuickStart.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnQuickStart.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.btnQuickStart.Image = global::RateController.Properties.Resources.book_open_text;
            this.btnQuickStart.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.btnQuickStart.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.btnQuickStart.Location = new System.Drawing.Point(0, 522);
            this.btnQuickStart.Margin = new System.Windows.Forms.Padding(6);
            this.btnQuickStart.Name = "btnQuickStart";
            this.btnQuickStart.Size = new System.Drawing.Size(116, 72);
            this.btnQuickStart.TabIndex = 342;
            this.btnQuickStart.Text = "Quick Start";
            this.btnQuickStart.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.btnQuickStart.UseVisualStyleBackColor = false;
            this.btnQuickStart.Click += new System.EventHandler(this.btnQuickStart_Click);
            // 
            // btnBoardManual
            // 
            this.btnBoardManual.BackColor = System.Drawing.Color.Transparent;
            this.btnBoardManual.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.btnBoardManual.FlatAppearance.BorderSize = 0;
            this.btnBoardManual.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnBoardManual.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.btnBoardManual.Image = global::RateController.Properties.Resources.book_open_text;
            this.btnBoardManual.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.btnBoardManual.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.btnBoardManual.Location = new System.Drawing.Point(218, 522);
            this.btnBoardManual.Margin = new System.Windows.Forms.Padding(6);
            this.btnBoardManual.Name = "btnBoardManual";
            this.btnBoardManual.Size = new System.Drawing.Size(104, 72);
            this.btnBoardManual.TabIndex = 344;
            this.btnBoardManual.Text = "ISOBUS";
            this.btnBoardManual.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.btnBoardManual.UseVisualStyleBackColor = false;
            this.btnBoardManual.Click += new System.EventHandler(this.btnBoardManual_Click);
            // 
            // btnPidLogs
            // 
            this.btnPidLogs.BackColor = System.Drawing.Color.Transparent;
            this.btnPidLogs.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Zoom;
            this.btnPidLogs.FlatAppearance.BorderSize = 0;
            this.btnPidLogs.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnPidLogs.Font = new System.Drawing.Font("Tahoma", 14.25F);
            this.btnPidLogs.Image = global::RateController.Properties.Resources.file_text;
            this.btnPidLogs.ImageAlign = System.Drawing.ContentAlignment.TopCenter;
            this.btnPidLogs.ImeMode = System.Windows.Forms.ImeMode.NoControl;
            this.btnPidLogs.Location = new System.Drawing.Point(324, 598);
            this.btnPidLogs.Margin = new System.Windows.Forms.Padding(6);
            this.btnPidLogs.Name = "btnPidLogs";
            this.btnPidLogs.Size = new System.Drawing.Size(104, 72);
            this.btnPidLogs.TabIndex = 350;
            this.btnPidLogs.Text = "PID";
            this.btnPidLogs.TextAlign = System.Drawing.ContentAlignment.BottomCenter;
            this.btnPidLogs.UseVisualStyleBackColor = false;
            this.btnPidLogs.Click += new System.EventHandler(this.btnPidLogs_Click);
            // 
            // frmMenuHelp
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(11F, 24F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(540, 678);
            this.Controls.Add(this.btnQuickStart);
            this.Controls.Add(this.btnBoardManual);
            this.Controls.Add(this.btnPidLogs);
            this.Controls.Add(this.btnResetLogs);
            this.Controls.Add(this.btnUserManual);
            this.Controls.Add(this.AppLink);
            this.Controls.Add(this.PCBsetupLink);
            this.Controls.Add(this.btnRight);
            this.Controls.Add(this.btnLeft);
            this.Controls.Add(this.butVersion);
            this.Controls.Add(this.ModuleIndicator);
            this.Controls.Add(this.label13);
            this.Controls.Add(this.butNet);
            this.Controls.Add(this.label3);
            this.Controls.Add(this.lbFile);
            this.Controls.Add(this.label11);
            this.Controls.Add(this.lbDate);
            this.Controls.Add(this.lbVersion);
            this.Controls.Add(this.lbAppVersion);
            this.Controls.Add(this.lbTime);
            this.Controls.Add(this.label4);
            this.Controls.Add(this.lbModID);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.lbInoID);
            this.Controls.Add(this.label6);
            this.Controls.Add(this.lbIP);
            this.Controls.Add(this.label27);
            this.Controls.Add(this.butGraph);
            this.Controls.Add(this.butErrors);
            this.Controls.Add(this.butActivity);
            this.Controls.Add(this.PCBsLink);
            this.Controls.Add(this.tbEthernet);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.Margin = new System.Windows.Forms.Padding(6);
            this.Name = "frmMenuHelp";
            this.ShowInTaskbar = false;
            this.Text = "frmMenuEthernet";
            this.FormClosed += new System.Windows.Forms.FormClosedEventHandler(this.frmMenuEthernet_FormClosed);
            this.Load += new System.EventHandler(this.frmMenuEthernet_Load);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion
        private System.Windows.Forms.TextBox tbEthernet;
        private System.Windows.Forms.Timer timer1;
        private System.Windows.Forms.LinkLabel PCBsLink;
        private System.Windows.Forms.Button butActivity;
        private System.Windows.Forms.Button butErrors;
        private System.Windows.Forms.Button butGraph;
        private System.Windows.Forms.Label lbTime;
        private System.Windows.Forms.Label label4;
        private System.Windows.Forms.Label lbModID;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.Label lbInoID;
        private System.Windows.Forms.Label label6;
        private System.Windows.Forms.Label lbIP;
        private System.Windows.Forms.Label label27;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.Label lbFile;
        private System.Windows.Forms.Label label11;
        private System.Windows.Forms.Label lbDate;
        private System.Windows.Forms.Label lbVersion;
        private System.Windows.Forms.Label lbAppVersion;
        private System.Windows.Forms.Button butNet;
        private System.Windows.Forms.Label ModuleIndicator;
        private System.Windows.Forms.Label label13;
        private System.Windows.Forms.Button butVersion;
        private System.Windows.Forms.Button btnRight;
        private System.Windows.Forms.Button btnLeft;
        private System.Windows.Forms.LinkLabel PCBsetupLink;
        private System.Windows.Forms.LinkLabel AppLink;
        private System.Windows.Forms.Button btnUserManual;
        private System.Windows.Forms.Button btnResetLogs;
        private System.Windows.Forms.Button btnPidLogs;
        private System.Windows.Forms.Button btnBoardManual;
        private System.Windows.Forms.Button btnQuickStart;
    }
}