namespace yolotest
{
    partial class DetectForm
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

        #region Windows 窗体设计器生成的代码

        private void InitializeComponent()
        {
            this.lblTitle = new System.Windows.Forms.Label();
            this.lblSubtitle = new System.Windows.Forms.Label();
            this.cardTop = new yolotest.UiCard();
            this.lblImage = new System.Windows.Forms.Label();
            this.txtImagePath = new yolotest.UiTextBox();
            this.btnPickImage = new yolotest.UiButton();
            this.lblModel = new System.Windows.Forms.Label();
            this.cboModel = new System.Windows.Forms.ComboBox();
            this.btnPickModel = new yolotest.UiButton();
            this.btnSetRoi = new yolotest.UiButton();
            this.btnClearRoi = new yolotest.UiButton();
            this.lblDetectStatus = new System.Windows.Forms.Label();
            this.btnDetect = new yolotest.UiButton();
            this.cardView = new yolotest.UiCard();
            this.viewer = new yolotest.ImageViewer();
            this.cardList = new yolotest.UiCard();
            this.lblListTitle = new System.Windows.Forms.Label();
            this.lstDetections = new System.Windows.Forms.ListBox();
            this.cardTop.SuspendLayout();
            this.cardView.SuspendLayout();
            this.cardList.SuspendLayout();
            this.SuspendLayout();
            //
            // lblTitle
            //
            this.lblTitle.AutoSize = true;
            this.lblTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblTitle.Font = yolotest.Ui.Font(16F, System.Drawing.FontStyle.Bold);
            this.lblTitle.ForeColor = yolotest.Ui.Text;
            this.lblTitle.Location = new System.Drawing.Point(24, 16);
            this.lblTitle.Name = "lblTitle";
            this.lblTitle.Text = "缺陷检测";
            //
            // lblSubtitle
            //
            this.lblSubtitle.AutoSize = true;
            this.lblSubtitle.BackColor = System.Drawing.Color.Transparent;
            this.lblSubtitle.Font = yolotest.Ui.Font(9F);
            this.lblSubtitle.ForeColor = yolotest.Ui.Muted;
            this.lblSubtitle.Location = new System.Drawing.Point(25, 46);
            this.lblSubtitle.Name = "lblSubtitle";
            this.lblSubtitle.Text = "选择图片 →（可选）框检测区域 → 选择模型 → 开始识别；点右侧结果可放大定位";
            //
            // cardTop
            //
            this.cardTop.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardTop.Controls.Add(this.lblImage);
            this.cardTop.Controls.Add(this.txtImagePath);
            this.cardTop.Controls.Add(this.btnPickImage);
            this.cardTop.Controls.Add(this.lblModel);
            this.cardTop.Controls.Add(this.cboModel);
            this.cardTop.Controls.Add(this.btnPickModel);
            this.cardTop.Controls.Add(this.btnSetRoi);
            this.cardTop.Controls.Add(this.btnClearRoi);
            this.cardTop.Controls.Add(this.lblDetectStatus);
            this.cardTop.Controls.Add(this.btnDetect);
            this.cardTop.Location = new System.Drawing.Point(24, 74);
            this.cardTop.Name = "cardTop";
            this.cardTop.Size = new System.Drawing.Size(1004, 176);
            this.cardTop.TabIndex = 0;
            //
            // lblImage
            //
            this.lblImage.AutoSize = true;
            this.lblImage.BackColor = System.Drawing.Color.Transparent;
            this.lblImage.ForeColor = yolotest.Ui.Muted;
            this.lblImage.Location = new System.Drawing.Point(20, 46);
            this.lblImage.Name = "lblImage";
            this.lblImage.Text = "图片";
            //
            // txtImagePath
            //
            this.txtImagePath.Location = new System.Drawing.Point(72, 38);
            this.txtImagePath.Name = "txtImagePath";
            this.txtImagePath.ReadOnly = true;
            this.txtImagePath.Size = new System.Drawing.Size(780, 30);
            this.txtImagePath.TabIndex = 0;
            //
            // btnPickImage
            //
            this.btnPickImage.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickImage.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickImage.Location = new System.Drawing.Point(872, 38);
            this.btnPickImage.Name = "btnPickImage";
            this.btnPickImage.Size = new System.Drawing.Size(116, 30);
            this.btnPickImage.TabIndex = 1;
            this.btnPickImage.Text = "选择图片";
            this.btnPickImage.Click += new System.EventHandler(this.btnPickImage_Click);
            //
            // lblModel
            //
            this.lblModel.AutoSize = true;
            this.lblModel.BackColor = System.Drawing.Color.Transparent;
            this.lblModel.ForeColor = yolotest.Ui.Muted;
            this.lblModel.Location = new System.Drawing.Point(20, 92);
            this.lblModel.Name = "lblModel";
            this.lblModel.Text = "模型";
            //
            // cboModel
            //
            this.cboModel.BackColor = System.Drawing.Color.White;
            this.cboModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboModel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboModel.Font = yolotest.Ui.Font(9F);
            this.cboModel.ForeColor = yolotest.Ui.Text;
            this.cboModel.FormattingEnabled = true;
            this.cboModel.Location = new System.Drawing.Point(72, 86);
            this.cboModel.Name = "cboModel";
            this.cboModel.Size = new System.Drawing.Size(360, 25);
            this.cboModel.TabIndex = 2;
            this.cboModel.SelectedIndexChanged += new System.EventHandler(this.cboModel_SelectedIndexChanged);
            //
            // btnPickModel
            //
            this.btnPickModel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickModel.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickModel.Location = new System.Drawing.Point(448, 84);
            this.btnPickModel.Name = "btnPickModel";
            this.btnPickModel.Size = new System.Drawing.Size(112, 30);
            this.btnPickModel.TabIndex = 3;
            this.btnPickModel.Text = "选择模型";
            this.btnPickModel.Click += new System.EventHandler(this.btnPickModel_Click);
            //
            // btnSetRoi
            //
            this.btnSetRoi.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnSetRoi.Kind = yolotest.UiButtonKind.Secondary;
            this.btnSetRoi.Location = new System.Drawing.Point(568, 84);
            this.btnSetRoi.Name = "btnSetRoi";
            this.btnSetRoi.Size = new System.Drawing.Size(104, 30);
            this.btnSetRoi.TabIndex = 4;
            this.btnSetRoi.Text = "框检测区域";
            this.btnSetRoi.Click += new System.EventHandler(this.btnSetRoi_Click);
            //
            // btnClearRoi
            //
            this.btnClearRoi.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnClearRoi.Enabled = false;
            this.btnClearRoi.Kind = yolotest.UiButtonKind.Secondary;
            this.btnClearRoi.Location = new System.Drawing.Point(680, 84);
            this.btnClearRoi.Name = "btnClearRoi";
            this.btnClearRoi.Size = new System.Drawing.Size(96, 30);
            this.btnClearRoi.TabIndex = 5;
            this.btnClearRoi.Text = "清除区域";
            this.btnClearRoi.Click += new System.EventHandler(this.btnClearRoi_Click);
            //
            // btnDetect
            //
            this.btnDetect.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnDetect.Kind = yolotest.UiButtonKind.Primary;
            this.btnDetect.Location = new System.Drawing.Point(864, 126);
            this.btnDetect.Name = "btnDetect";
            this.btnDetect.Size = new System.Drawing.Size(124, 36);
            this.btnDetect.TabIndex = 7;
            this.btnDetect.Text = "开始识别";
            this.btnDetect.Click += new System.EventHandler(this.btnDetect_Click);
            //
            // lblDetectStatus
            //
            this.lblDetectStatus.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblDetectStatus.AutoEllipsis = true;
            this.lblDetectStatus.BackColor = System.Drawing.Color.Transparent;
            this.lblDetectStatus.Font = yolotest.Ui.Font(8.5F);
            this.lblDetectStatus.ForeColor = yolotest.Ui.Muted;
            this.lblDetectStatus.Location = new System.Drawing.Point(72, 134);
            this.lblDetectStatus.Name = "lblDetectStatus";
            this.lblDetectStatus.Size = new System.Drawing.Size(780, 20);
            this.lblDetectStatus.Text = "请选择待检测图片";
            //
            // cardView
            //
            this.cardView.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardView.Controls.Add(this.viewer);
            this.cardView.Padding = new System.Windows.Forms.Padding(1);
            this.cardView.Location = new System.Drawing.Point(24, 264);
            this.cardView.Name = "cardView";
            this.cardView.Size = new System.Drawing.Size(664, 504);
            this.cardView.TabIndex = 1;
            //
            // viewer
            //
            this.viewer.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(20)))), ((int)(((byte)(21)))), ((int)(((byte)(23)))));
            this.viewer.Dock = System.Windows.Forms.DockStyle.Fill;
            this.viewer.Location = new System.Drawing.Point(1, 1);
            this.viewer.Name = "viewer";
            this.viewer.RoiMode = false;
            this.viewer.RoiRect = null;
            this.viewer.Size = new System.Drawing.Size(662, 502);
            this.viewer.TabIndex = 0;
            //
            // cardList
            //
            this.cardList.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardList.Controls.Add(this.lblListTitle);
            this.cardList.Controls.Add(this.lstDetections);
            this.cardList.Location = new System.Drawing.Point(700, 264);
            this.cardList.Name = "cardList";
            this.cardList.Size = new System.Drawing.Size(328, 504);
            this.cardList.TabIndex = 2;
            //
            // lblListTitle
            //
            this.lblListTitle.AutoSize = true;
            this.lblListTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblListTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblListTitle.ForeColor = yolotest.Ui.Text;
            this.lblListTitle.Location = new System.Drawing.Point(18, 14);
            this.lblListTitle.Name = "lblListTitle";
            this.lblListTitle.Text = "检出结果";
            //
            // lstDetections
            //
            this.lstDetections.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lstDetections.BackColor = System.Drawing.Color.White;
            this.lstDetections.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.lstDetections.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
            this.lstDetections.Font = yolotest.Ui.Font(9F);
            this.lstDetections.ForeColor = yolotest.Ui.Text;
            this.lstDetections.FormattingEnabled = true;
            this.lstDetections.ItemHeight = 30;
            this.lstDetections.Location = new System.Drawing.Point(12, 46);
            this.lstDetections.Name = "lstDetections";
            this.lstDetections.Size = new System.Drawing.Size(304, 444);
            this.lstDetections.TabIndex = 0;
            this.lstDetections.DrawItem += new System.Windows.Forms.DrawItemEventHandler(this.lstDetections_DrawItem);
            this.lstDetections.SelectedIndexChanged += new System.EventHandler(this.lstDetections_SelectedIndexChanged);
            //
            // DetectForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = yolotest.Ui.Bg;
            this.ClientSize = new System.Drawing.Size(1052, 792);
            this.Controls.Add(this.cardList);
            this.Controls.Add(this.cardView);
            this.Controls.Add(this.cardTop);
            this.Controls.Add(this.lblSubtitle);
            this.Controls.Add(this.lblTitle);
            this.Font = yolotest.Ui.Font(9F);
            this.Name = "DetectForm";
            this.Text = "缺陷检测";
            this.cardTop.ResumeLayout(false);
            this.cardTop.PerformLayout();
            this.cardView.ResumeLayout(false);
            this.cardList.ResumeLayout(false);
            this.cardList.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Label lblTitle;
        private System.Windows.Forms.Label lblSubtitle;
        private yolotest.UiCard cardTop;
        private System.Windows.Forms.Label lblImage;
        private yolotest.UiTextBox txtImagePath;
        private yolotest.UiButton btnPickImage;
        private System.Windows.Forms.Label lblModel;
        private System.Windows.Forms.ComboBox cboModel;
        private yolotest.UiButton btnPickModel;
        private yolotest.UiButton btnSetRoi;
        private yolotest.UiButton btnClearRoi;
        private System.Windows.Forms.Label lblDetectStatus;
        private yolotest.UiButton btnDetect;
        private yolotest.UiCard cardView;
        private yolotest.ImageViewer viewer;
        private yolotest.UiCard cardList;
        private System.Windows.Forms.Label lblListTitle;
        private System.Windows.Forms.ListBox lstDetections;
    }
}
