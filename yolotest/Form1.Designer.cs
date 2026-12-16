namespace yolotest
{
    partial class Form1
    {
        /// <summary>
        /// 必需的设计器变量。
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// 清理所有正在使用的资源。
        /// </summary>
        /// <param name="disposing">如果应释放托管资源，为 true；否则为 false。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows 窗体设计器生成的代码

        /// <summary>
        /// 设计器支持所需的方法 - 不要修改
        /// 使用代码编辑器修改此方法的内容。
        /// </summary>
        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.viewer = new yolotest.ImageViewer();
            this.lstDetections = new System.Windows.Forms.ListBox();
            this.panelDetectTop = new System.Windows.Forms.Panel();
            this.btnClearRoi = new System.Windows.Forms.Button();
            this.lblDetectStatus = new System.Windows.Forms.Label();
            this.btnDetect = new System.Windows.Forms.Button();
            this.btnSetRoi = new System.Windows.Forms.Button();
            this.txtImagePath = new System.Windows.Forms.TextBox();
            this.btnPickImage = new System.Windows.Forms.Button();
            this.btnPickModel = new System.Windows.Forms.Button();
            this.cboModel = new System.Windows.Forms.ComboBox();
            this.panelDetectTop.SuspendLayout();
            this.SuspendLayout();
            // 
            // viewer
            // 
            this.viewer.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(30)))), ((int)(((byte)(30)))), ((int)(((byte)(30)))));
            this.viewer.Dock = System.Windows.Forms.DockStyle.Fill;
            this.viewer.Location = new System.Drawing.Point(3, 67);
            this.viewer.Name = "viewer";
            this.viewer.RoiMode = false;
            this.viewer.RoiRect = null;
            this.viewer.Size = new System.Drawing.Size(526, 354);
            this.viewer.TabIndex = 4;
            // 
            // lstDetections
            // 
            this.lstDetections.Dock = System.Windows.Forms.DockStyle.Right;
            this.lstDetections.FormattingEnabled = true;
            this.lstDetections.ItemHeight = 12;
            this.lstDetections.Location = new System.Drawing.Point(529, 67);
            this.lstDetections.Name = "lstDetections";
            this.lstDetections.Size = new System.Drawing.Size(260, 354);
            this.lstDetections.TabIndex = 5;
            this.lstDetections.SelectedIndexChanged += new System.EventHandler(this.lstDetections_SelectedIndexChanged);
            // 
            // panelDetectTop
            // 
            this.panelDetectTop.Controls.Add(this.btnClearRoi);
            this.panelDetectTop.Controls.Add(this.lblDetectStatus);
            this.panelDetectTop.Controls.Add(this.btnDetect);
            this.panelDetectTop.Controls.Add(this.btnSetRoi);
            this.panelDetectTop.Controls.Add(this.txtImagePath);
            this.panelDetectTop.Controls.Add(this.btnPickImage);
            this.panelDetectTop.Controls.Add(this.btnPickModel);
            this.panelDetectTop.Controls.Add(this.cboModel);
            this.panelDetectTop.Dock = System.Windows.Forms.DockStyle.Top;
            this.panelDetectTop.Location = new System.Drawing.Point(3, 3);
            this.panelDetectTop.Name = "panelDetectTop";
            this.panelDetectTop.Size = new System.Drawing.Size(786, 94);
            this.panelDetectTop.TabIndex = 9;
            // 
            // btnPickModel
            // 
            this.btnPickModel.Location = new System.Drawing.Point(8, 64);
            this.btnPickModel.Name = "btnPickModel";
            this.btnPickModel.Size = new System.Drawing.Size(92, 22);
            this.btnPickModel.TabIndex = 10;
            this.btnPickModel.Text = "选择模型";
            this.btnPickModel.UseVisualStyleBackColor = true;
            this.btnPickModel.Click += new System.EventHandler(this.btnPickModel_Click);
            // 
            // cboModel
            // 
            this.cboModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboModel.FormattingEnabled = true;
            this.cboModel.Location = new System.Drawing.Point(104, 65);
            this.cboModel.Name = "cboModel";
            this.cboModel.Size = new System.Drawing.Size(460, 20);
            this.cboModel.TabIndex = 11;
            this.cboModel.SelectedIndexChanged += new System.EventHandler(this.cboModel_SelectedIndexChanged);
            // 
            // btnClearRoi
            // 
            this.btnClearRoi.Location = new System.Drawing.Point(8, 38);
            this.btnClearRoi.Name = "btnClearRoi";
            this.btnClearRoi.Size = new System.Drawing.Size(92, 22);
            this.btnClearRoi.TabIndex = 8;
            this.btnClearRoi.Text = "清除区域";
            this.btnClearRoi.UseVisualStyleBackColor = true;
            this.btnClearRoi.Click += new System.EventHandler(this.btnClearRoi_Click);
            // 
            // lblDetectStatus
            // 
            this.lblDetectStatus.AutoSize = true;
            this.lblDetectStatus.Location = new System.Drawing.Point(112, 44);
            this.lblDetectStatus.Name = "lblDetectStatus";
            this.lblDetectStatus.Size = new System.Drawing.Size(0, 12);
            this.lblDetectStatus.TabIndex = 3;
            // 
            // btnDetect
            // 
            this.btnDetect.Location = new System.Drawing.Point(672, 8);
            this.btnDetect.Name = "btnDetect";
            this.btnDetect.Size = new System.Drawing.Size(90, 25);
            this.btnDetect.TabIndex = 2;
            this.btnDetect.Text = "开始识别";
            this.btnDetect.UseVisualStyleBackColor = true;
            this.btnDetect.Click += new System.EventHandler(this.btnDetect_Click);
            // 
            // btnSetRoi
            // 
            this.btnSetRoi.Location = new System.Drawing.Point(572, 8);
            this.btnSetRoi.Name = "btnSetRoi";
            this.btnSetRoi.Size = new System.Drawing.Size(92, 25);
            this.btnSetRoi.TabIndex = 7;
            this.btnSetRoi.Text = "框检测区域";
            this.btnSetRoi.UseVisualStyleBackColor = true;
            this.btnSetRoi.Click += new System.EventHandler(this.btnSetRoi_Click);
            // 
            // txtImagePath
            // 
            this.txtImagePath.Location = new System.Drawing.Point(104, 10);
            this.txtImagePath.Name = "txtImagePath";
            this.txtImagePath.ReadOnly = true;
            this.txtImagePath.Size = new System.Drawing.Size(460, 21);
            this.txtImagePath.TabIndex = 1;
            // 
            // btnPickImage
            // 
            this.btnPickImage.Location = new System.Drawing.Point(8, 8);
            this.btnPickImage.Name = "btnPickImage";
            this.btnPickImage.Size = new System.Drawing.Size(90, 25);
            this.btnPickImage.TabIndex = 0;
            this.btnPickImage.Text = "选择图片";
            this.btnPickImage.UseVisualStyleBackColor = true;
            this.btnPickImage.Click += new System.EventHandler(this.btnPickImage_Click);
            // 
            // Form1
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1000, 600);
            this.Controls.Add(this.viewer);
            this.Controls.Add(this.lstDetections);
            this.Controls.Add(this.panelDetectTop);
            this.Name = "Form1";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "YOLO缺陷检测";
            this.panelDetectTop.ResumeLayout(false);
            this.panelDetectTop.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private yolotest.ImageViewer viewer;
        private System.Windows.Forms.ListBox lstDetections;
        private System.Windows.Forms.Button btnSetRoi;
        private System.Windows.Forms.Button btnClearRoi;
        private System.Windows.Forms.Panel panelDetectTop;
        private System.Windows.Forms.Button btnPickImage;
        private System.Windows.Forms.TextBox txtImagePath;
        private System.Windows.Forms.Button btnDetect;
        private System.Windows.Forms.Label lblDetectStatus;
        private System.Windows.Forms.Button btnPickModel;
        private System.Windows.Forms.ComboBox cboModel;
    }
}
