namespace RateController.Forms
{
    partial class frmIsobusMain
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
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(frmIsobusMain));
            this.prod1 = new System.Windows.Forms.PictureBox();
            this.prod2 = new System.Windows.Forms.PictureBox();
            this.prod3 = new System.Windows.Forms.PictureBox();
            this.prod4 = new System.Windows.Forms.PictureBox();
            this.prod5 = new System.Windows.Forms.PictureBox();
            this.UL1 = new System.Windows.Forms.Panel();
            this.pbAOGstatus = new System.Windows.Forms.PictureBox();
            this.lbProductName = new System.Windows.Forms.Label();
            this.btAlarm = new System.Windows.Forms.Button();
            this.btnUnits = new RateController.Classes.RoundedButton();
            this.lbRateAmount = new System.Windows.Forms.Label();
            this.lbRateType = new System.Windows.Forms.Label();
            this.btnTarget = new RateController.Classes.RoundedButton();
            this.lbTargetAmount = new System.Windows.Forms.Label();
            this.lbTargetType = new System.Windows.Forms.Label();
            this.btnQuantity = new RateController.Classes.RoundedButton();
            this.lbQuantityAmount = new System.Windows.Forms.Label();
            this.lbQuantityType = new System.Windows.Forms.Label();
            this.btnResetQuantity = new RateController.Classes.RoundedButton();
            this.btnCoverage = new RateController.Classes.RoundedButton();
            this.lbCoverageAmount = new System.Windows.Forms.Label();
            this.lbCoverageType = new System.Windows.Forms.Label();
            this.btnResetAcres = new RateController.Classes.RoundedButton();
            this.barQuantity = new RateController.VerticalProgressBar();
            this.butPowerOff = new System.Windows.Forms.Button();
            this.btnMinimize = new System.Windows.Forms.Button();
            this.btnMenu = new System.Windows.Forms.Button();
            this.btnVR = new System.Windows.Forms.Button();
            this.btnMap = new System.Windows.Forms.Button();
            this.pbTCstatus = new System.Windows.Forms.PictureBox();
            this.FlashTimer = new System.Windows.Forms.Timer(this.components);
            ((System.ComponentModel.ISupportInitialize)(this.prod1)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod2)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod3)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod4)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod5)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.pbAOGstatus)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.pbTCstatus)).BeginInit();
            this.SuspendLayout();
            //
            // prod1
            //
            this.prod1.BackColor = System.Drawing.Color.Transparent;
            this.prod1.Image = global::RateController.Properties.Resources.Offp1;
            this.prod1.Location = new System.Drawing.Point(12, 8);
            this.prod1.Name = "prod1";
            this.prod1.Size = new System.Drawing.Size(61, 59);
            this.prod1.TabIndex = 1;
            this.prod1.TabStop = false;
            this.prod1.Click += new System.EventHandler(this.prod1_Click);
            this.prod1.MouseDown += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseDown);
            this.prod1.MouseMove += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseMove);
            //
            // prod2
            //
            this.prod2.BackColor = System.Drawing.Color.Transparent;
            this.prod2.Image = global::RateController.Properties.Resources.Offp2;
            this.prod2.Location = new System.Drawing.Point(88, 8);
            this.prod2.Name = "prod2";
            this.prod2.Size = new System.Drawing.Size(61, 59);
            this.prod2.TabIndex = 2;
            this.prod2.TabStop = false;
            this.prod2.Click += new System.EventHandler(this.prod2_Click);
            this.prod2.MouseDown += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseDown);
            this.prod2.MouseMove += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseMove);
            //
            // prod3
            //
            this.prod3.BackColor = System.Drawing.Color.Transparent;
            this.prod3.Image = global::RateController.Properties.Resources.Offp3;
            this.prod3.Location = new System.Drawing.Point(165, 8);
            this.prod3.Name = "prod3";
            this.prod3.Size = new System.Drawing.Size(61, 59);
            this.prod3.TabIndex = 3;
            this.prod3.TabStop = false;
            this.prod3.Click += new System.EventHandler(this.prod3_Click);
            this.prod3.MouseDown += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseDown);
            this.prod3.MouseMove += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseMove);
            //
            // prod4
            //
            this.prod4.BackColor = System.Drawing.Color.Transparent;
            this.prod4.Image = global::RateController.Properties.Resources.Offp4;
            this.prod4.Location = new System.Drawing.Point(241, 8);
            this.prod4.Name = "prod4";
            this.prod4.Size = new System.Drawing.Size(61, 59);
            this.prod4.TabIndex = 4;
            this.prod4.TabStop = false;
            this.prod4.Click += new System.EventHandler(this.prod4_Click);
            this.prod4.MouseDown += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseDown);
            this.prod4.MouseMove += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseMove);
            //
            // prod5
            //
            this.prod5.BackColor = System.Drawing.Color.Transparent;
            this.prod5.Image = global::RateController.Properties.Resources.Offp5;
            this.prod5.Location = new System.Drawing.Point(317, 8);
            this.prod5.Name = "prod5";
            this.prod5.Size = new System.Drawing.Size(61, 59);
            this.prod5.TabIndex = 5;
            this.prod5.TabStop = false;
            this.prod5.Click += new System.EventHandler(this.prod5_Click);
            this.prod5.MouseDown += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseDown);
            this.prod5.MouseMove += new System.Windows.Forms.MouseEventHandler(this.Icon_MouseMove);
            //
            // UL1
            //
            this.UL1.BackColor = System.Drawing.Color.Yellow;
            this.UL1.Location = new System.Drawing.Point(28, 66);
            this.UL1.Name = "UL1";
            this.UL1.Size = new System.Drawing.Size(30, 2);
            this.UL1.TabIndex = 6;
            //
            // pbAOGstatus
            //
            this.pbAOGstatus.Image = global::RateController.Properties.Resources.AOG_Off;
            this.pbAOGstatus.Location = new System.Drawing.Point(4, 73);
            this.pbAOGstatus.Name = "pbAOGstatus";
            this.pbAOGstatus.Size = new System.Drawing.Size(70, 29);
            this.pbAOGstatus.SizeMode = System.Windows.Forms.PictureBoxSizeMode.AutoSize;
            this.pbAOGstatus.TabIndex = 7;
            this.pbAOGstatus.TabStop = false;
            //
            // lbProductName
            //
            this.lbProductName.AutoEllipsis = true;
            this.lbProductName.Font = new System.Drawing.Font("Tahoma", 15.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbProductName.Location = new System.Drawing.Point(160, 75);
            this.lbProductName.Name = "lbProductName";
            this.lbProductName.Size = new System.Drawing.Size(169, 27);
            this.lbProductName.TabIndex = 8;
            this.lbProductName.Text = "Product";
            this.lbProductName.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            this.lbProductName.MouseDown += new System.Windows.Forms.MouseEventHandler(this.lbProductName_MouseDown);
            this.lbProductName.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            this.lbProductName.MouseUp += new System.Windows.Forms.MouseEventHandler(this.lbProductName_MouseUp);
            //
            // btAlarm
            //
            this.btAlarm.AutoEllipsis = true;
            this.btAlarm.BackColor = System.Drawing.Color.Red;
            this.btAlarm.Font = new System.Drawing.Font("Tahoma", 14.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.btAlarm.Location = new System.Drawing.Point(160, 71);
            this.btAlarm.Name = "btAlarm";
            this.btAlarm.Size = new System.Drawing.Size(169, 32);
            this.btAlarm.TabIndex = 9;
            this.btAlarm.Text = "Module Rate";
            this.btAlarm.TextAlign = System.Drawing.ContentAlignment.TopCenter;
            this.btAlarm.UseVisualStyleBackColor = false;
            this.btAlarm.Visible = false;
            this.btAlarm.Click += new System.EventHandler(this.btAlarm_Click);
            //
            // btnUnits
            //
            this.btnUnits.CornerRadius = 8;
            this.btnUnits.FlatAppearance.BorderSize = 0;
            this.btnUnits.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnUnits.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.btnUnits.Location = new System.Drawing.Point(4, 109);
            this.btnUnits.Name = "btnUnits";
            this.btnUnits.Size = new System.Drawing.Size(144, 40);
            this.btnUnits.TabIndex = 10;
            this.btnUnits.Text = "Current Rate";
            this.btnUnits.UseVisualStyleBackColor = true;
            this.btnUnits.Click += new System.EventHandler(this.btnUnits_Click);
            //
            // lbRateAmount
            //
            this.lbRateAmount.Font = new System.Drawing.Font("Tahoma", 15.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbRateAmount.Location = new System.Drawing.Point(150, 109);
            this.lbRateAmount.Margin = new System.Windows.Forms.Padding(5, 0, 5, 0);
            this.lbRateAmount.Name = "lbRateAmount";
            this.lbRateAmount.Size = new System.Drawing.Size(98, 40);
            this.lbRateAmount.TabIndex = 11;
            this.lbRateAmount.Text = "0.0";
            this.lbRateAmount.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            this.lbRateAmount.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.lbRateAmount.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            //
            // lbRateType
            //
            this.lbRateType.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbRateType.Location = new System.Drawing.Point(250, 109);
            this.lbRateType.Name = "lbRateType";
            this.lbRateType.Size = new System.Drawing.Size(82, 40);
            this.lbRateType.TabIndex = 12;
            this.lbRateType.Text = "L/ha";
            this.lbRateType.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.lbRateType.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.lbRateType.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            //
            // btnTarget
            //
            this.btnTarget.CornerRadius = 8;
            this.btnTarget.FlatAppearance.BorderSize = 0;
            this.btnTarget.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnTarget.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.btnTarget.Location = new System.Drawing.Point(4, 152);
            this.btnTarget.Name = "btnTarget";
            this.btnTarget.Size = new System.Drawing.Size(144, 40);
            this.btnTarget.TabIndex = 13;
            this.btnTarget.Text = "Rx Target";
            this.btnTarget.UseVisualStyleBackColor = true;
            //
            // lbTargetAmount
            //
            this.lbTargetAmount.Font = new System.Drawing.Font("Tahoma", 15.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbTargetAmount.Location = new System.Drawing.Point(150, 152);
            this.lbTargetAmount.Margin = new System.Windows.Forms.Padding(5, 0, 5, 0);
            this.lbTargetAmount.Name = "lbTargetAmount";
            this.lbTargetAmount.Size = new System.Drawing.Size(98, 40);
            this.lbTargetAmount.TabIndex = 14;
            this.lbTargetAmount.Text = "0.0";
            this.lbTargetAmount.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            this.lbTargetAmount.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.lbTargetAmount.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            //
            // lbTargetType
            //
            this.lbTargetType.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbTargetType.Location = new System.Drawing.Point(250, 152);
            this.lbTargetType.Name = "lbTargetType";
            this.lbTargetType.Size = new System.Drawing.Size(82, 40);
            this.lbTargetType.TabIndex = 15;
            this.lbTargetType.Text = "L/ha";
            this.lbTargetType.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.lbTargetType.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.lbTargetType.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            //
            // btnQuantity
            //
            this.btnQuantity.CornerRadius = 8;
            this.btnQuantity.FlatAppearance.BorderSize = 0;
            this.btnQuantity.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnQuantity.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.btnQuantity.Location = new System.Drawing.Point(4, 195);
            this.btnQuantity.Name = "btnQuantity";
            this.btnQuantity.Size = new System.Drawing.Size(144, 40);
            this.btnQuantity.TabIndex = 16;
            this.btnQuantity.Text = "Quantity";
            this.btnQuantity.UseVisualStyleBackColor = true;
            this.btnQuantity.Click += new System.EventHandler(this.btnQuantity_Click);
            //
            // lbQuantityAmount
            //
            this.lbQuantityAmount.Font = new System.Drawing.Font("Tahoma", 15.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbQuantityAmount.Location = new System.Drawing.Point(150, 195);
            this.lbQuantityAmount.Margin = new System.Windows.Forms.Padding(5, 0, 5, 0);
            this.lbQuantityAmount.Name = "lbQuantityAmount";
            this.lbQuantityAmount.Size = new System.Drawing.Size(98, 40);
            this.lbQuantityAmount.TabIndex = 17;
            this.lbQuantityAmount.Text = "0.0";
            this.lbQuantityAmount.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            this.lbQuantityAmount.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.lbQuantityAmount.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            //
            // lbQuantityType
            //
            this.lbQuantityType.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbQuantityType.Location = new System.Drawing.Point(250, 195);
            this.lbQuantityType.Name = "lbQuantityType";
            this.lbQuantityType.Size = new System.Drawing.Size(42, 40);
            this.lbQuantityType.TabIndex = 18;
            this.lbQuantityType.Text = "L";
            this.lbQuantityType.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // btnResetQuantity
            //
            this.btnResetQuantity.AutoSize = true;
            this.btnResetQuantity.CornerRadius = 8;
            this.btnResetQuantity.FlatAppearance.BorderSize = 0;
            this.btnResetQuantity.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResetQuantity.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.btnResetQuantity.Location = new System.Drawing.Point(285, 195);
            this.btnResetQuantity.Name = "btnResetQuantity";
            this.btnResetQuantity.Size = new System.Drawing.Size(41, 40);
            this.btnResetQuantity.TabIndex = 19;
            this.btnResetQuantity.Text = "R";
            this.btnResetQuantity.UseVisualStyleBackColor = true;
            this.btnResetQuantity.Click += new System.EventHandler(this.ResetQuantity_Click);
            //
            // btnCoverage
            //
            this.btnCoverage.CornerRadius = 8;
            this.btnCoverage.FlatAppearance.BorderSize = 0;
            this.btnCoverage.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnCoverage.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.btnCoverage.Location = new System.Drawing.Point(4, 238);
            this.btnCoverage.Name = "btnCoverage";
            this.btnCoverage.Size = new System.Drawing.Size(144, 40);
            this.btnCoverage.TabIndex = 20;
            this.btnCoverage.Text = "Applied";
            this.btnCoverage.UseVisualStyleBackColor = true;
            this.btnCoverage.Click += new System.EventHandler(this.btnCoverage_Click);
            //
            // lbCoverageAmount
            //
            this.lbCoverageAmount.Font = new System.Drawing.Font("Tahoma", 15.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbCoverageAmount.Location = new System.Drawing.Point(150, 238);
            this.lbCoverageAmount.Margin = new System.Windows.Forms.Padding(5, 0, 5, 0);
            this.lbCoverageAmount.Name = "lbCoverageAmount";
            this.lbCoverageAmount.Size = new System.Drawing.Size(98, 40);
            this.lbCoverageAmount.TabIndex = 21;
            this.lbCoverageAmount.Text = "0.0";
            this.lbCoverageAmount.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            this.lbCoverageAmount.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.lbCoverageAmount.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            //
            // lbCoverageType
            //
            this.lbCoverageType.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbCoverageType.Location = new System.Drawing.Point(250, 238);
            this.lbCoverageType.Name = "lbCoverageType";
            this.lbCoverageType.Size = new System.Drawing.Size(42, 40);
            this.lbCoverageType.TabIndex = 22;
            this.lbCoverageType.Text = "ha";
            this.lbCoverageType.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // btnResetAcres
            //
            this.btnResetAcres.AutoSize = true;
            this.btnResetAcres.CornerRadius = 8;
            this.btnResetAcres.FlatAppearance.BorderSize = 0;
            this.btnResetAcres.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResetAcres.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.btnResetAcres.Location = new System.Drawing.Point(285, 238);
            this.btnResetAcres.Name = "btnResetAcres";
            this.btnResetAcres.Size = new System.Drawing.Size(41, 40);
            this.btnResetAcres.TabIndex = 23;
            this.btnResetAcres.Text = "R";
            this.btnResetAcres.UseVisualStyleBackColor = true;
            this.btnResetAcres.Click += new System.EventHandler(this.btnResetAcres_Click);
            //
            // barQuantity
            //
            this.barQuantity.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(210)))), ((int)(((byte)(220)))), ((int)(((byte)(230)))));
            this.barQuantity.BorderColor = System.Drawing.Color.Gray;
            this.barQuantity.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(40)))), ((int)(((byte)(203)))), ((int)(((byte)(48)))));
            this.barQuantity.Location = new System.Drawing.Point(332, 75);
            this.barQuantity.Name = "barQuantity";
            this.barQuantity.Size = new System.Drawing.Size(50, 203);
            this.barQuantity.TabIndex = 24;
            this.barQuantity.Tag = "0";
            this.barQuantity.Value = 0;
            this.barQuantity.Click += new System.EventHandler(this.ResetQuantity_Click);
            this.barQuantity.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.barQuantity.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            //
            // butPowerOff
            //
            this.butPowerOff.BackColor = System.Drawing.Color.Transparent;
            this.butPowerOff.FlatAppearance.BorderSize = 0;
            this.butPowerOff.FlatAppearance.MouseDownBackColor = System.Drawing.Color.DarkSlateBlue;
            this.butPowerOff.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.butPowerOff.Image = global::RateController.Properties.Resources.SwitchOff;
            this.butPowerOff.Location = new System.Drawing.Point(5, 284);
            this.butPowerOff.Name = "butPowerOff";
            this.butPowerOff.Size = new System.Drawing.Size(60, 60);
            this.butPowerOff.TabIndex = 25;
            this.butPowerOff.UseVisualStyleBackColor = false;
            this.butPowerOff.Click += new System.EventHandler(this.butPowerOff_Click);
            //
            // btnMinimize
            //
            this.btnMinimize.BackColor = System.Drawing.Color.Transparent;
            this.btnMinimize.FlatAppearance.BorderSize = 0;
            this.btnMinimize.FlatAppearance.MouseDownBackColor = System.Drawing.Color.DarkSlateBlue;
            this.btnMinimize.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnMinimize.Image = global::RateController.Properties.Resources.arrow_circle_down_right;
            this.btnMinimize.Location = new System.Drawing.Point(85, 284);
            this.btnMinimize.Name = "btnMinimize";
            this.btnMinimize.Size = new System.Drawing.Size(60, 60);
            this.btnMinimize.TabIndex = 26;
            this.btnMinimize.UseVisualStyleBackColor = false;
            this.btnMinimize.Click += new System.EventHandler(this.btnMinimize_Click);
            //
            // btnMenu
            //
            this.btnMenu.BackColor = System.Drawing.Color.Transparent;
            this.btnMenu.FlatAppearance.BorderSize = 0;
            this.btnMenu.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnMenu.Image = global::RateController.Properties.Resources.article;
            this.btnMenu.Location = new System.Drawing.Point(164, 284);
            this.btnMenu.Name = "btnMenu";
            this.btnMenu.Size = new System.Drawing.Size(60, 60);
            this.btnMenu.TabIndex = 27;
            this.btnMenu.UseVisualStyleBackColor = false;
            this.btnMenu.Click += new System.EventHandler(this.btnMenu_Click);
            //
            // btnVR
            //
            this.btnVR.BackColor = System.Drawing.Color.Transparent;
            this.btnVR.FlatAppearance.BorderSize = 0;
            this.btnVR.FlatAppearance.MouseDownBackColor = System.Drawing.Color.DarkSlateBlue;
            this.btnVR.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnVR.Image = global::RateController.Properties.Resources.VRoff;
            this.btnVR.Location = new System.Drawing.Point(244, 284);
            this.btnVR.Name = "btnVR";
            this.btnVR.Size = new System.Drawing.Size(60, 60);
            this.btnVR.TabIndex = 28;
            this.btnVR.UseVisualStyleBackColor = false;
            this.btnVR.Click += new System.EventHandler(this.btnVR_Click);
            //
            // btnMap
            //
            this.btnMap.BackColor = System.Drawing.Color.Transparent;
            this.btnMap.FlatAppearance.BorderSize = 0;
            this.btnMap.FlatAppearance.MouseDownBackColor = System.Drawing.Color.DarkSlateBlue;
            this.btnMap.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnMap.Image = global::RateController.Properties.Resources.polygon;
            this.btnMap.Location = new System.Drawing.Point(324, 284);
            this.btnMap.Name = "btnMap";
            this.btnMap.Size = new System.Drawing.Size(60, 60);
            this.btnMap.TabIndex = 29;
            this.btnMap.UseVisualStyleBackColor = false;
            this.btnMap.Click += new System.EventHandler(this.btnMap_Click);
            //
            // pbTCstatus
            //
            this.pbTCstatus.Image = global::RateController.Properties.Resources.TC_Off;
            this.pbTCstatus.Location = new System.Drawing.Point(78, 73);
            this.pbTCstatus.Name = "pbTCstatus";
            this.pbTCstatus.Size = new System.Drawing.Size(70, 29);
            this.pbTCstatus.SizeMode = System.Windows.Forms.PictureBoxSizeMode.AutoSize;
            this.pbTCstatus.TabIndex = 30;
            this.pbTCstatus.TabStop = false;
            //
            // FlashTimer
            //
            this.FlashTimer.Interval = 500;
            this.FlashTimer.Tick += new System.EventHandler(this.FlashTimer_Tick);
            //
            // frmIsobusMain
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(11F, 24F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(242)))), ((int)(((byte)(237)))), ((int)(((byte)(197)))));
            this.ClientSize = new System.Drawing.Size(389, 356);
            this.Controls.Add(this.btAlarm);
            this.Controls.Add(this.btnResetQuantity);
            this.Controls.Add(this.btnResetAcres);
            this.Controls.Add(this.prod1);
            this.Controls.Add(this.prod2);
            this.Controls.Add(this.prod3);
            this.Controls.Add(this.prod4);
            this.Controls.Add(this.prod5);
            this.Controls.Add(this.UL1);
            this.Controls.Add(this.pbAOGstatus);
            this.Controls.Add(this.lbProductName);
            this.Controls.Add(this.btnUnits);
            this.Controls.Add(this.lbRateAmount);
            this.Controls.Add(this.lbRateType);
            this.Controls.Add(this.btnTarget);
            this.Controls.Add(this.lbTargetAmount);
            this.Controls.Add(this.lbTargetType);
            this.Controls.Add(this.btnQuantity);
            this.Controls.Add(this.lbQuantityAmount);
            this.Controls.Add(this.lbQuantityType);
            this.Controls.Add(this.btnCoverage);
            this.Controls.Add(this.lbCoverageAmount);
            this.Controls.Add(this.lbCoverageType);
            this.Controls.Add(this.barQuantity);
            this.Controls.Add(this.butPowerOff);
            this.Controls.Add(this.btnMinimize);
            this.Controls.Add(this.btnMenu);
            this.Controls.Add(this.btnVR);
            this.Controls.Add(this.btnMap);
            this.Controls.Add(this.pbTCstatus);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.Margin = new System.Windows.Forms.Padding(6);
            this.Name = "frmIsobusMain";
            this.Text = "Rate Controller";
            this.TopMost = true;
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.frmIsobusMain_FormClosing);
            this.Load += new System.EventHandler(this.frmIsobusMain_Load);
            this.MouseDown += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseDown);
            this.MouseMove += new System.Windows.Forms.MouseEventHandler(this.mouseMove_MouseMove);
            ((System.ComponentModel.ISupportInitialize)(this.prod1)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod2)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod3)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod4)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.prod5)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.pbAOGstatus)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.pbTCstatus)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.PictureBox prod1;
        private System.Windows.Forms.PictureBox prod2;
        private System.Windows.Forms.PictureBox prod3;
        private System.Windows.Forms.PictureBox prod4;
        private System.Windows.Forms.PictureBox prod5;
        private System.Windows.Forms.Panel UL1;
        private System.Windows.Forms.PictureBox pbAOGstatus;
        private System.Windows.Forms.Label lbProductName;
        private System.Windows.Forms.Button btAlarm;
        private Classes.RoundedButton btnUnits;
        private System.Windows.Forms.Label lbRateAmount;
        private System.Windows.Forms.Label lbRateType;
        private Classes.RoundedButton btnTarget;
        private System.Windows.Forms.Label lbTargetAmount;
        private System.Windows.Forms.Label lbTargetType;
        private Classes.RoundedButton btnQuantity;
        private System.Windows.Forms.Label lbQuantityAmount;
        private System.Windows.Forms.Label lbQuantityType;
        private Classes.RoundedButton btnResetQuantity;
        private Classes.RoundedButton btnCoverage;
        private System.Windows.Forms.Label lbCoverageAmount;
        private System.Windows.Forms.Label lbCoverageType;
        private Classes.RoundedButton btnResetAcres;
        private VerticalProgressBar barQuantity;
        private System.Windows.Forms.Button butPowerOff;
        private System.Windows.Forms.Button btnMinimize;
        private System.Windows.Forms.Button btnMenu;
        private System.Windows.Forms.Button btnVR;
        private System.Windows.Forms.Button btnMap;
        private System.Windows.Forms.PictureBox pbTCstatus;
        private System.Windows.Forms.Timer FlashTimer;
    }
}
