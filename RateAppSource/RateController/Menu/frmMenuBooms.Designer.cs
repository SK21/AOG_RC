namespace RateController.Menu
{
    partial class frmMenuBooms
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
            System.Windows.Forms.DataGridViewCellStyle dataGridViewCellStyle1 = new System.Windows.Forms.DataGridViewCellStyle();
            System.Windows.Forms.DataGridViewCellStyle dataGridViewCellStyle2 = new System.Windows.Forms.DataGridViewCellStyle();
            this.btnCancel = new System.Windows.Forms.Button();
            this.btnOK = new System.Windows.Forms.Button();
            this.DGVProducts = new System.Windows.Forms.DataGridView();
            this.ColProduct = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.ColProductBoom = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.pnlBooms = new RateController.Menu.BoomPanel();
            this.hsBooms = new System.Windows.Forms.HScrollBar();
            this.lbHint = new System.Windows.Forms.Label();
            ((System.ComponentModel.ISupportInitialize)(this.DGVProducts)).BeginInit();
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
            // DGVProducts
            //
            this.DGVProducts.AllowUserToAddRows = false;
            this.DGVProducts.AllowUserToDeleteRows = false;
            this.DGVProducts.AllowUserToResizeColumns = false;
            this.DGVProducts.AllowUserToResizeRows = false;
            this.DGVProducts.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.DGVProducts.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.ColProduct,
            this.ColProductBoom});
            dataGridViewCellStyle1.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleLeft;
            dataGridViewCellStyle1.BackColor = System.Drawing.SystemColors.Window;
            dataGridViewCellStyle1.Font = new System.Drawing.Font("Microsoft Sans Serif", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            dataGridViewCellStyle1.ForeColor = System.Drawing.SystemColors.ControlText;
            dataGridViewCellStyle1.SelectionBackColor = System.Drawing.SystemColors.Window;
            dataGridViewCellStyle1.SelectionForeColor = System.Drawing.SystemColors.ControlText;
            dataGridViewCellStyle1.WrapMode = System.Windows.Forms.DataGridViewTriState.False;
            this.DGVProducts.DefaultCellStyle = dataGridViewCellStyle1;
            this.DGVProducts.Location = new System.Drawing.Point(29, 12);
            this.DGVProducts.MultiSelect = false;
            this.DGVProducts.Name = "DGVProducts";
            this.DGVProducts.ReadOnly = true;
            this.DGVProducts.RowHeadersVisible = false;
            this.DGVProducts.RowTemplate.Height = 28;
            this.DGVProducts.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.DGVProducts.Size = new System.Drawing.Size(482, 176);
            this.DGVProducts.TabIndex = 0;
            this.DGVProducts.CellClick += new System.Windows.Forms.DataGridViewCellEventHandler(this.DGVProducts_CellClick);
            //
            // ColProduct
            //
            this.ColProduct.AutoSizeMode = System.Windows.Forms.DataGridViewAutoSizeColumnMode.Fill;
            this.ColProduct.HeaderText = "Product";
            this.ColProduct.Name = "ColProduct";
            this.ColProduct.ReadOnly = true;
            this.ColProduct.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            //
            // ColProductBoom
            //
            dataGridViewCellStyle2.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleCenter;
            this.ColProductBoom.DefaultCellStyle = dataGridViewCellStyle2;
            this.ColProductBoom.HeaderText = "Boom";
            this.ColProductBoom.Name = "ColProductBoom";
            this.ColProductBoom.ReadOnly = true;
            this.ColProductBoom.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.ColProductBoom.Width = 110;
            //
            // pnlBooms
            //
            this.pnlBooms.BackColor = System.Drawing.SystemColors.Window;
            this.pnlBooms.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.pnlBooms.Location = new System.Drawing.Point(29, 194);
            this.pnlBooms.Name = "pnlBooms";
            this.pnlBooms.Size = new System.Drawing.Size(482, 372);
            this.pnlBooms.TabIndex = 1;
            this.pnlBooms.Paint += new System.Windows.Forms.PaintEventHandler(this.pnlBooms_Paint);
            this.pnlBooms.MouseClick += new System.Windows.Forms.MouseEventHandler(this.pnlBooms_MouseClick);
            //
            // hsBooms
            //
            this.hsBooms.Location = new System.Drawing.Point(29, 568);
            this.hsBooms.Name = "hsBooms";
            this.hsBooms.Size = new System.Drawing.Size(482, 24);
            this.hsBooms.TabIndex = 2;
            this.hsBooms.Visible = false;
            this.hsBooms.Scroll += new System.Windows.Forms.ScrollEventHandler(this.hsBooms_Scroll);
            //
            // frmMenuBooms
            //
            // lbHint
            this.lbHint.Font = new System.Drawing.Font("Microsoft Sans Serif", 11.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lbHint.Location = new System.Drawing.Point(29, 603);
            this.lbHint.Name = "lbHint";
            this.lbHint.Size = new System.Drawing.Size(340, 63);
            this.lbHint.TabIndex = 5;
            this.lbHint.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // frmMenuBooms
            this.AutoScaleDimensions = new System.Drawing.SizeF(11F, 24F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(540, 678);
            this.Controls.Add(this.lbHint);
            this.Controls.Add(this.hsBooms);
            this.Controls.Add(this.pnlBooms);
            this.Controls.Add(this.DGVProducts);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOK);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 14.25F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.Margin = new System.Windows.Forms.Padding(6);
            this.Name = "frmMenuBooms";
            this.ShowInTaskbar = false;
            this.Text = "frmMenuBooms";
            this.Activated += new System.EventHandler(this.frmMenuBooms_Activated);
            this.FormClosed += new System.Windows.Forms.FormClosedEventHandler(this.frmMenuBooms_FormClosed);
            this.Load += new System.EventHandler(this.frmMenuBooms_Load);
            ((System.ComponentModel.ISupportInitialize)(this.DGVProducts)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Button btnCancel;
        private System.Windows.Forms.Button btnOK;
        private System.Windows.Forms.DataGridView DGVProducts;
        private System.Windows.Forms.DataGridViewTextBoxColumn ColProduct;
        private System.Windows.Forms.DataGridViewTextBoxColumn ColProductBoom;
        private RateController.Menu.BoomPanel pnlBooms;
        private System.Windows.Forms.HScrollBar hsBooms;
        private System.Windows.Forms.Label lbHint;
    }
}
