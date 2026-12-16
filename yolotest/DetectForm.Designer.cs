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
            this.lblListEmpty = new System.Windows.Forms.Label();
            this.cardTop.SuspendLayout();
            this.cardView.SuspendLayout();
            this.cardList.SuspendLayout();
            this.SuspendLayout();
            //
            // lblTitle
            //
            this.lblTitle.AutoSize = true;
            this.lblTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblTitle.Font = yolotest.Ui.Font(15F, System.Drawing.FontStyle.Bold);
            this.lblTitle.ForeColor = yolotest.Ui.Text;
            this.lblTitle.Location = new System.Drawing.Point(24, 16);
            this.lblTitle.Name = "lblTitle";
            this.lblTitle.Text = "步骤 4 · 缺陷检测（用模型查新图）";
            //
            // lblSubtitle
            //
            this.lblSubtitle.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblSubtitle.AutoEllipsis = true;
            this.lblSubtitle.AutoSize = false;
            this.lblSubtitle.BackColor = System.Drawing.Color.Transparent;
            this.lblSubtitle.Font = yolotest.Ui.Font(8.5F);
            this.lblSubtitle.ForeColor = yolotest.Ui.Muted;
            this.lblSubtitle.Location = new System.Drawing.Point(25, 45);
            this.lblSubtitle.Name = "lblSubtitle";
            this.lblSubtitle.Size = new System.Drawing.Size(1004, 20);
            this.lblSubtitle.Text = "这一步干什么：用训练好的模型权重（best.pt）自动标出新图中的缺陷；选待检图片 → 选权重 → 点「开始检测缺陷」。";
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
            this.cardTop.Location = new System.Drawing.Point(24, 72);
            this.cardTop.Name = "cardTop";
            this.cardTop.Size = new System.Drawing.Size(1004, 152);
            this.cardTop.TabIndex = 0;
            //
            // lblImage
            //
            this.lblImage.AutoSize = true;
            this.lblImage.BackColor = System.Drawing.Color.Transparent;
            this.lblImage.ForeColor = yolotest.Ui.Muted;
            this.lblImage.Location = new System.Drawing.Point(20, 25);
            this.lblImage.Name = "lblImage";
            this.lblImage.Text = "待检图片";
            //
            // txtImagePath
            //
            this.txtImagePath.Location = new System.Drawing.Point(84, 18);
            this.txtImagePath.Name = "txtImagePath";
            this.txtImagePath.ReadOnly = true;
            this.txtImagePath.Size = new System.Drawing.Size(776, 30);
            this.txtImagePath.TabIndex = 0;
            //
            // btnPickImage
            //
            this.btnPickImage.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickImage.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickImage.Location = new System.Drawing.Point(868, 18);
            this.btnPickImage.Name = "btnPickImage";
            this.btnPickImage.Size = new System.Drawing.Size(116, 30);
            this.btnPickImage.TabIndex = 1;
            this.btnPickImage.Text = "选择待检图片";
            this.btnPickImage.Click += new System.EventHandler(this.btnPickImage_Click);
            //
            // lblModel
            //
            this.lblModel.AutoSize = true;
            this.lblModel.BackColor = System.Drawing.Color.Transparent;
            this.lblModel.ForeColor = yolotest.Ui.Muted;
            this.lblModel.Location = new System.Drawing.Point(20, 65);
            this.lblModel.Name = "lblModel";
            this.lblModel.Text = "模型权重";
            //
            // cboModel
            //
            this.cboModel.BackColor = yolotest.Ui.InputBg;
            this.cboModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboModel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboModel.Font = yolotest.Ui.Font(9F);
            this.cboModel.ForeColor = yolotest.Ui.Text;
            this.cboModel.FormattingEnabled = true;
            this.cboModel.Location = new System.Drawing.Point(84, 60);
            this.cboModel.Name = "cboModel";
            this.cboModel.Size = new System.Drawing.Size(340, 25);
            this.cboModel.TabIndex = 2;
            this.cboModel.SelectedIndexChanged += new System.EventHandler(this.cboModel_SelectedIndexChanged);
            //
            // btnPickModel
            //
            this.btnPickModel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickModel.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickModel.Location = new System.Drawing.Point(432, 58);
            this.btnPickModel.Name = "btnPickModel";
            this.btnPickModel.Size = new System.Drawing.Size(112, 30);
            this.btnPickModel.TabIndex = 3;
            this.btnPickModel.Text = "导入模型目录";
            this.btnPickModel.Click += new System.EventHandler(this.btnPickModel_Click);
            //
            // btnSetRoi
            //
            this.btnSetRoi.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnSetRoi.Kind = yolotest.UiButtonKind.Secondary;
            this.btnSetRoi.Location = new System.Drawing.Point(552, 58);
            this.btnSetRoi.Name = "btnSetRoi";
            this.btnSetRoi.Size = new System.Drawing.Size(110, 30);
            this.btnSetRoi.TabIndex = 4;
            this.btnSetRoi.Text = "框选检测区域";
            this.btnSetRoi.Click += new System.EventHandler(this.btnSetRoi_Click);
            //
            // btnClearRoi
            //
            this.btnClearRoi.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnClearRoi.Enabled = false;
            this.btnClearRoi.Kind = yolotest.UiButtonKind.Secondary;
            this.btnClearRoi.Location = new System.Drawing.Point(670, 58);
            this.btnClearRoi.Name = "btnClearRoi";
            this.btnClearRoi.Size = new System.Drawing.Size(108, 30);
            this.btnClearRoi.TabIndex = 5;
            this.btnClearRoi.Text = "恢复全图检测";
            this.btnClearRoi.Click += new System.EventHandler(this.btnClearRoi_Click);
            //
            // btnDetect
            //
            this.btnDetect.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnDetect.Font = yolotest.Ui.Font(9F, System.Drawing.FontStyle.Bold);
            this.btnDetect.Kind = yolotest.UiButtonKind.Primary;
            this.btnDetect.Location = new System.Drawing.Point(852, 100);
            this.btnDetect.Name = "btnDetect";
            this.btnDetect.Size = new System.Drawing.Size(132, 36);
            this.btnDetect.TabIndex = 7;
            this.btnDetect.Text = "开始检测缺陷";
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
            this.lblDetectStatus.Location = new System.Drawing.Point(84, 109);
            this.lblDetectStatus.Name = "lblDetectStatus";
            this.lblDetectStatus.Size = new System.Drawing.Size(756, 20);
            this.lblDetectStatus.Text = "下一步：点「选择待检图片」打开一张图，确认选好权重 best.pt，再点「开始检测缺陷」";
            //
            // cardView
            //
            this.cardView.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardView.Controls.Add(this.viewer);
            this.cardView.Padding = new System.Windows.Forms.Padding(1);
            this.cardView.Location = new System.Drawing.Point(24, 236);
            this.cardView.Name = "cardView";
            this.cardView.Size = new System.Drawing.Size(664, 532);
            this.cardView.TabIndex = 1;
            //
            // viewer
            //
            this.viewer.BackColor = yolotest.Ui.ViewerBg;
            this.viewer.Dock = System.Windows.Forms.DockStyle.Fill;
            this.viewer.Location = new System.Drawing.Point(1, 1);
            this.viewer.Name = "viewer";
            this.viewer.RoiMode = false;
            this.viewer.RoiRect = null;
            this.viewer.Size = new System.Drawing.Size(662, 530);
            this.viewer.TabIndex = 0;
            //
            // cardList
            //
            this.cardList.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardList.Controls.Add(this.lblListEmpty);
            this.cardList.Controls.Add(this.lblListTitle);
            this.cardList.Controls.Add(this.lstDetections);
            this.cardList.Location = new System.Drawing.Point(700, 236);
            this.cardList.Name = "cardList";
            this.cardList.Size = new System.Drawing.Size(328, 532);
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
            this.lblListTitle.Text = "检出缺陷列表（点击定位）";
            //
            // lblListEmpty
            //
            this.lblListEmpty.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblListEmpty.BackColor = yolotest.Ui.Card;
            this.lblListEmpty.Font = yolotest.Ui.Font(8.5F);
            this.lblListEmpty.ForeColor = yolotest.Ui.Muted;
            this.lblListEmpty.Location = new System.Drawing.Point(18, 54);
            this.lblListEmpty.Name = "lblListEmpty";
            this.lblListEmpty.Size = new System.Drawing.Size(292, 456);
            this.lblListEmpty.Text = "还没有检测结果\r\n\r\n操作步骤：\r\n1. 点「选择待检图片」打开新图\r\n2. 确认「模型权重」选了自己训练的 best.pt\r\n3. 点「开始检测缺陷」\r\n\r\n检出缺陷后，点击此处条目可自动放大定位。";
            this.lblListEmpty.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // lstDetections
            //
            this.lstDetections.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lstDetections.BackColor = yolotest.Ui.Card;
            this.lstDetections.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.lstDetections.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
            this.lstDetections.Font = yolotest.Ui.Font(9F);
            this.lstDetections.ForeColor = yolotest.Ui.Text;
            this.lstDetections.FormattingEnabled = true;
            this.lstDetections.ItemHeight = 34;
            this.lstDetections.Location = new System.Drawing.Point(12, 44);
            this.lstDetections.Name = "lstDetections";
            this.lstDetections.Size = new System.Drawing.Size(304, 476);
            this.lstDetections.TabIndex = 0;
            this.lstDetections.DrawItem += new System.Windows.Forms.DrawItemEventHandler(this.lstDetections_DrawItem);
            this.lstDetections.SelectedIndexChanged += new System.EventHandler(this.lstDetections_SelectedIndexChanged);
            //
            // DetectForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = yolotest.Ui.Bg;
            this.ForeColor = yolotest.Ui.Text;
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
        private System.Windows.Forms.Label lblListEmpty;
        private System.Windows.Forms.ListBox lstDetections;
    }
}
