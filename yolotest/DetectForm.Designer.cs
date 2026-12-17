namespace yolotest
{
    partial class DetectForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeExtraResources();
                if (components != null)
                {
                    components.Dispose();
                }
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
            this.btnLoadPending = new yolotest.UiButton();
            this.btnPickImage = new yolotest.UiButton();
            this.btnPickFolder = new yolotest.UiButton();
            this.lblLabelDir = new System.Windows.Forms.Label();
            this.txtLabelDir = new yolotest.UiTextBox();
            this.btnPickLabelDir = new yolotest.UiButton();
            this.btnMergeToTrain = new yolotest.UiButton();
            this.lblModel = new System.Windows.Forms.Label();
            this.cboModel = new System.Windows.Forms.ComboBox();
            this.btnPickModel = new yolotest.UiButton();
            this.btnSetRoi = new yolotest.UiButton();
            this.btnClearRoi = new yolotest.UiButton();
            this.lblDetectStatus = new System.Windows.Forms.Label();
            this.btnRedetectCurrent = new yolotest.UiButton();
            this.btnRedetectAll = new yolotest.UiButton();
            this.btnStop = new yolotest.UiButton();
            this.btnDetect = new yolotest.UiButton();
            this.cardView = new yolotest.UiCard();
            this.viewer = new yolotest.ImageViewer();
            this.pnlViewBar = new System.Windows.Forms.Panel();
            this.btnPrev = new yolotest.UiButton();
            this.lblPageIndex = new System.Windows.Forms.Label();
            this.btnNext = new yolotest.UiButton();
            this.lblCurrentFile = new System.Windows.Forms.Label();
            this.pnlAnnotBar = new System.Windows.Forms.Panel();
            this.lblEditClass = new System.Windows.Forms.Label();
            this.cboEditClass = new System.Windows.Forms.ComboBox();
            this.btnDeleteBox = new yolotest.UiButton();
            this.btnMarkNormal = new yolotest.UiButton();
            this.btnSaveAnnot = new yolotest.UiButton();
            this.btnToggleMode = new yolotest.UiButton();
            this.lblAnnotHint = new System.Windows.Forms.Label();
            this.cardList = new yolotest.UiCard();
            this.lblImagesTitle = new System.Windows.Forms.Label();
            this.chkHideAnnotated = new System.Windows.Forms.CheckBox();
            this.lblBatchSummary = new System.Windows.Forms.Label();
            this.pbBatch = new yolotest.UiProgressBar();
            this.lstImages = new System.Windows.Forms.ListBox();
            this.lblImagesEmpty = new System.Windows.Forms.Label();
            this.pnlListDivider = new System.Windows.Forms.Panel();
            this.lblListTitle = new System.Windows.Forms.Label();
            this.lstDetections = new System.Windows.Forms.ListBox();
            this.lblListEmpty = new System.Windows.Forms.Label();
            this.cardTop.SuspendLayout();
            this.cardView.SuspendLayout();
            this.pnlViewBar.SuspendLayout();
            this.pnlAnnotBar.SuspendLayout();
            this.cardList.SuspendLayout();
            this.SuspendLayout();
            //
            // lblTitle
            //
            this.lblTitle.AutoSize = true;
            this.lblTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblTitle.Font = yolotest.Ui.Font(15F, System.Drawing.FontStyle.Bold);
            this.lblTitle.ForeColor = yolotest.Ui.Text;
            this.lblTitle.Location = new System.Drawing.Point(24, 12);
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
            this.lblSubtitle.Location = new System.Drawing.Point(25, 40);
            this.lblSubtitle.Name = "lblSubtitle";
            this.lblSubtitle.Size = new System.Drawing.Size(1004, 20);
            this.lblSubtitle.Text = "这一步干什么：默认读取数据集「待检/」（也可导入任意图片），改框后自动写入数据集「标注/」，核对完一键「合并到训练集」拷入「图片/」。";
            //
            // cardTop
            //
            this.cardTop.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardTop.Controls.Add(this.lblImage);
            this.cardTop.Controls.Add(this.txtImagePath);
            this.cardTop.Controls.Add(this.btnLoadPending);
            this.cardTop.Controls.Add(this.btnPickImage);
            this.cardTop.Controls.Add(this.btnPickFolder);
            this.cardTop.Controls.Add(this.lblLabelDir);
            this.cardTop.Controls.Add(this.txtLabelDir);
            this.cardTop.Controls.Add(this.btnPickLabelDir);
            this.cardTop.Controls.Add(this.btnMergeToTrain);
            this.cardTop.Controls.Add(this.lblModel);
            this.cardTop.Controls.Add(this.cboModel);
            this.cardTop.Controls.Add(this.btnPickModel);
            this.cardTop.Controls.Add(this.btnSetRoi);
            this.cardTop.Controls.Add(this.btnClearRoi);
            this.cardTop.Controls.Add(this.lblDetectStatus);
            this.cardTop.Controls.Add(this.btnRedetectCurrent);
            this.cardTop.Controls.Add(this.btnRedetectAll);
            this.cardTop.Controls.Add(this.btnStop);
            this.cardTop.Controls.Add(this.btnDetect);
            this.cardTop.Location = new System.Drawing.Point(24, 66);
            this.cardTop.Name = "cardTop";
            this.cardTop.Size = new System.Drawing.Size(1004, 172);
            this.cardTop.TabIndex = 0;
            //
            // lblImage
            //
            this.lblImage.AutoSize = true;
            this.lblImage.BackColor = System.Drawing.Color.Transparent;
            this.lblImage.ForeColor = yolotest.Ui.Muted;
            this.lblImage.Location = new System.Drawing.Point(20, 20);
            this.lblImage.Name = "lblImage";
            this.lblImage.Text = "待检图片";
            //
            // txtImagePath
            //
            this.txtImagePath.Location = new System.Drawing.Point(84, 14);
            this.txtImagePath.Name = "txtImagePath";
            this.txtImagePath.ReadOnly = true;
            this.txtImagePath.Size = new System.Drawing.Size(574, 30);
            this.txtImagePath.TabIndex = 0;
            //
            // btnLoadPending
            //
            this.btnLoadPending.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnLoadPending.Kind = yolotest.UiButtonKind.Secondary;
            this.btnLoadPending.Location = new System.Drawing.Point(666, 14);
            this.btnLoadPending.Name = "btnLoadPending";
            this.btnLoadPending.Size = new System.Drawing.Size(82, 30);
            this.btnLoadPending.TabIndex = 14;
            this.btnLoadPending.Text = "载入待检";
            this.btnLoadPending.Click += new System.EventHandler(this.btnLoadPending_Click);
            //
            // btnPickImage
            //
            this.btnPickImage.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickImage.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickImage.Location = new System.Drawing.Point(756, 14);
            this.btnPickImage.Name = "btnPickImage";
            this.btnPickImage.Size = new System.Drawing.Size(116, 30);
            this.btnPickImage.TabIndex = 1;
            this.btnPickImage.Text = "选择待检图片";
            this.btnPickImage.Click += new System.EventHandler(this.btnPickImage_Click);
            //
            // btnPickFolder
            //
            this.btnPickFolder.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickFolder.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickFolder.Location = new System.Drawing.Point(880, 14);
            this.btnPickFolder.Name = "btnPickFolder";
            this.btnPickFolder.Size = new System.Drawing.Size(104, 30);
            this.btnPickFolder.TabIndex = 2;
            this.btnPickFolder.Text = "选择文件夹";
            this.btnPickFolder.Click += new System.EventHandler(this.btnPickFolder_Click);
            //
            // lblLabelDir
            //
            this.lblLabelDir.AutoSize = true;
            this.lblLabelDir.BackColor = System.Drawing.Color.Transparent;
            this.lblLabelDir.ForeColor = yolotest.Ui.Muted;
            this.lblLabelDir.Location = new System.Drawing.Point(20, 56);
            this.lblLabelDir.Name = "lblLabelDir";
            this.lblLabelDir.Text = "标注目录";
            //
            // txtLabelDir
            //
            this.txtLabelDir.Location = new System.Drawing.Point(84, 50);
            this.txtLabelDir.Name = "txtLabelDir";
            this.txtLabelDir.ReadOnly = true;
            this.txtLabelDir.Size = new System.Drawing.Size(652, 30);
            this.txtLabelDir.TabIndex = 3;
            //
            // btnPickLabelDir
            //
            this.btnPickLabelDir.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickLabelDir.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickLabelDir.Location = new System.Drawing.Point(744, 50);
            this.btnPickLabelDir.Name = "btnPickLabelDir";
            this.btnPickLabelDir.Size = new System.Drawing.Size(116, 30);
            this.btnPickLabelDir.TabIndex = 4;
            this.btnPickLabelDir.Text = "选择保存目录";
            this.btnPickLabelDir.Click += new System.EventHandler(this.btnPickLabelDir_Click);
            //
            // btnMergeToTrain
            //
            this.btnMergeToTrain.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnMergeToTrain.Enabled = false;
            this.btnMergeToTrain.Kind = yolotest.UiButtonKind.Secondary;
            this.btnMergeToTrain.Location = new System.Drawing.Point(868, 50);
            this.btnMergeToTrain.Name = "btnMergeToTrain";
            this.btnMergeToTrain.Size = new System.Drawing.Size(116, 30);
            this.btnMergeToTrain.TabIndex = 12;
            this.btnMergeToTrain.Text = "合并到训练集";
            this.btnMergeToTrain.Click += new System.EventHandler(this.btnMergeToTrain_Click);
            //
            // lblModel
            //
            this.lblModel.AutoSize = true;
            this.lblModel.BackColor = System.Drawing.Color.Transparent;
            this.lblModel.ForeColor = yolotest.Ui.Muted;
            this.lblModel.Location = new System.Drawing.Point(20, 92);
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
            this.cboModel.Location = new System.Drawing.Point(84, 88);
            this.cboModel.Name = "cboModel";
            this.cboModel.Size = new System.Drawing.Size(340, 25);
            this.cboModel.TabIndex = 5;
            this.cboModel.SelectedIndexChanged += new System.EventHandler(this.cboModel_SelectedIndexChanged);
            //
            // btnPickModel
            //
            this.btnPickModel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickModel.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickModel.Location = new System.Drawing.Point(432, 86);
            this.btnPickModel.Name = "btnPickModel";
            this.btnPickModel.Size = new System.Drawing.Size(112, 30);
            this.btnPickModel.TabIndex = 6;
            this.btnPickModel.Text = "导入模型目录";
            this.btnPickModel.Click += new System.EventHandler(this.btnPickModel_Click);
            //
            // btnSetRoi
            //
            this.btnSetRoi.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnSetRoi.Kind = yolotest.UiButtonKind.Secondary;
            this.btnSetRoi.Location = new System.Drawing.Point(552, 86);
            this.btnSetRoi.Name = "btnSetRoi";
            this.btnSetRoi.Size = new System.Drawing.Size(110, 30);
            this.btnSetRoi.TabIndex = 7;
            this.btnSetRoi.Text = "框选检测区域";
            this.btnSetRoi.Click += new System.EventHandler(this.btnSetRoi_Click);
            //
            // btnClearRoi
            //
            this.btnClearRoi.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnClearRoi.Enabled = false;
            this.btnClearRoi.Kind = yolotest.UiButtonKind.Secondary;
            this.btnClearRoi.Location = new System.Drawing.Point(670, 86);
            this.btnClearRoi.Name = "btnClearRoi";
            this.btnClearRoi.Size = new System.Drawing.Size(108, 30);
            this.btnClearRoi.TabIndex = 8;
            this.btnClearRoi.Text = "恢复全图检测";
            this.btnClearRoi.Click += new System.EventHandler(this.btnClearRoi_Click);
            //
            // lblDetectStatus
            //
            this.lblDetectStatus.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblDetectStatus.AutoEllipsis = true;
            this.lblDetectStatus.BackColor = System.Drawing.Color.Transparent;
            this.lblDetectStatus.Font = yolotest.Ui.Font(8.5F);
            this.lblDetectStatus.ForeColor = yolotest.Ui.Muted;
            this.lblDetectStatus.Location = new System.Drawing.Point(20, 124);
            this.lblDetectStatus.Name = "lblDetectStatus";
            this.lblDetectStatus.Size = new System.Drawing.Size(506, 36);
            this.lblDetectStatus.Text = "下一步：把新图放进数据集「待检/」点「载入待检」（或点右侧选择任意图片），确认模型后点「开始检测缺陷」";
            this.lblDetectStatus.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // btnRedetectCurrent
            //
            this.btnRedetectCurrent.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnRedetectCurrent.Enabled = false;
            this.btnRedetectCurrent.Kind = yolotest.UiButtonKind.Secondary;
            this.btnRedetectCurrent.Location = new System.Drawing.Point(538, 124);
            this.btnRedetectCurrent.Name = "btnRedetectCurrent";
            this.btnRedetectCurrent.Size = new System.Drawing.Size(98, 36);
            this.btnRedetectCurrent.TabIndex = 13;
            this.btnRedetectCurrent.Text = "重检当前图";
            this.btnRedetectCurrent.Click += new System.EventHandler(this.btnRedetectCurrent_Click);
            //
            // btnRedetectAll
            //
            this.btnRedetectAll.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnRedetectAll.Enabled = false;
            this.btnRedetectAll.Kind = yolotest.UiButtonKind.Secondary;
            this.btnRedetectAll.Location = new System.Drawing.Point(644, 124);
            this.btnRedetectAll.Name = "btnRedetectAll";
            this.btnRedetectAll.Size = new System.Drawing.Size(108, 36);
            this.btnRedetectAll.TabIndex = 9;
            this.btnRedetectAll.Text = "重新检测全部";
            this.btnRedetectAll.Click += new System.EventHandler(this.btnRedetectAll_Click);
            //
            // btnStop
            //
            this.btnStop.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnStop.Enabled = false;
            this.btnStop.Kind = yolotest.UiButtonKind.Danger;
            this.btnStop.Location = new System.Drawing.Point(760, 124);
            this.btnStop.Name = "btnStop";
            this.btnStop.Size = new System.Drawing.Size(92, 36);
            this.btnStop.TabIndex = 10;
            this.btnStop.Text = "停止检测";
            this.btnStop.Click += new System.EventHandler(this.btnStop_Click);
            //
            // btnDetect
            //
            this.btnDetect.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnDetect.Font = yolotest.Ui.Font(9F, System.Drawing.FontStyle.Bold);
            this.btnDetect.Kind = yolotest.UiButtonKind.Primary;
            this.btnDetect.Location = new System.Drawing.Point(860, 124);
            this.btnDetect.Name = "btnDetect";
            this.btnDetect.Size = new System.Drawing.Size(124, 36);
            this.btnDetect.TabIndex = 11;
            this.btnDetect.Text = "开始检测缺陷";
            this.btnDetect.Click += new System.EventHandler(this.btnDetect_Click);
            //
            // cardView
            //
            this.cardView.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardView.Controls.Add(this.viewer);
            this.cardView.Controls.Add(this.pnlViewBar);
            this.cardView.Controls.Add(this.pnlAnnotBar);
            this.cardView.Padding = new System.Windows.Forms.Padding(1);
            this.cardView.Location = new System.Drawing.Point(24, 248);
            this.cardView.Name = "cardView";
            this.cardView.Size = new System.Drawing.Size(656, 520);
            this.cardView.TabIndex = 1;
            //
            // viewer
            //
            this.viewer.BackColor = yolotest.Ui.ViewerBg;
            this.viewer.Dock = System.Windows.Forms.DockStyle.Fill;
            this.viewer.Location = new System.Drawing.Point(1, 43);
            this.viewer.Name = "viewer";
            this.viewer.RoiMode = false;
            this.viewer.RoiRect = null;
            this.viewer.Size = new System.Drawing.Size(654, 408);
            this.viewer.TabIndex = 1;
            //
            // pnlViewBar
            //
            this.pnlViewBar.BackColor = yolotest.Ui.Card;
            this.pnlViewBar.Controls.Add(this.btnPrev);
            this.pnlViewBar.Controls.Add(this.lblPageIndex);
            this.pnlViewBar.Controls.Add(this.btnNext);
            this.pnlViewBar.Controls.Add(this.lblCurrentFile);
            this.pnlViewBar.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlViewBar.Location = new System.Drawing.Point(1, 1);
            this.pnlViewBar.Name = "pnlViewBar";
            this.pnlViewBar.Size = new System.Drawing.Size(654, 42);
            this.pnlViewBar.TabIndex = 0;
            //
            // btnPrev
            //
            this.btnPrev.Enabled = false;
            this.btnPrev.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPrev.Location = new System.Drawing.Point(12, 7);
            this.btnPrev.Name = "btnPrev";
            this.btnPrev.Size = new System.Drawing.Size(86, 28);
            this.btnPrev.TabIndex = 0;
            this.btnPrev.Text = "◀ 上一张";
            this.btnPrev.Click += new System.EventHandler(this.btnPrev_Click);
            //
            // lblPageIndex
            //
            this.lblPageIndex.AutoSize = false;
            this.lblPageIndex.BackColor = System.Drawing.Color.Transparent;
            this.lblPageIndex.Font = yolotest.Ui.Font(9F, System.Drawing.FontStyle.Bold);
            this.lblPageIndex.ForeColor = yolotest.Ui.Text;
            this.lblPageIndex.Location = new System.Drawing.Point(102, 7);
            this.lblPageIndex.Name = "lblPageIndex";
            this.lblPageIndex.Size = new System.Drawing.Size(88, 28);
            this.lblPageIndex.Text = "未导入";
            this.lblPageIndex.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            //
            // btnNext
            //
            this.btnNext.Enabled = false;
            this.btnNext.Kind = yolotest.UiButtonKind.Secondary;
            this.btnNext.Location = new System.Drawing.Point(194, 7);
            this.btnNext.Name = "btnNext";
            this.btnNext.Size = new System.Drawing.Size(86, 28);
            this.btnNext.TabIndex = 1;
            this.btnNext.Text = "下一张 ▶";
            this.btnNext.Click += new System.EventHandler(this.btnNext_Click);
            //
            // lblCurrentFile
            //
            this.lblCurrentFile.AutoEllipsis = true;
            this.lblCurrentFile.AutoSize = false;
            this.lblCurrentFile.BackColor = System.Drawing.Color.Transparent;
            this.lblCurrentFile.Font = yolotest.Ui.Font(8.5F);
            this.lblCurrentFile.ForeColor = yolotest.Ui.Muted;
            this.lblCurrentFile.Location = new System.Drawing.Point(292, 7);
            this.lblCurrentFile.Name = "lblCurrentFile";
            this.lblCurrentFile.Size = new System.Drawing.Size(350, 28);
            this.lblCurrentFile.Text = "";
            this.lblCurrentFile.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // pnlAnnotBar
            //
            this.pnlAnnotBar.BackColor = yolotest.Ui.Card;
            this.pnlAnnotBar.Controls.Add(this.lblEditClass);
            this.pnlAnnotBar.Controls.Add(this.cboEditClass);
            this.pnlAnnotBar.Controls.Add(this.btnDeleteBox);
            this.pnlAnnotBar.Controls.Add(this.btnMarkNormal);
            this.pnlAnnotBar.Controls.Add(this.btnSaveAnnot);
            this.pnlAnnotBar.Controls.Add(this.btnToggleMode);
            this.pnlAnnotBar.Controls.Add(this.lblAnnotHint);
            this.pnlAnnotBar.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlAnnotBar.Location = new System.Drawing.Point(1, 451);
            this.pnlAnnotBar.Name = "pnlAnnotBar";
            this.pnlAnnotBar.Size = new System.Drawing.Size(654, 68);
            this.pnlAnnotBar.TabIndex = 2;
            //
            // lblEditClass
            //
            this.lblEditClass.AutoSize = true;
            this.lblEditClass.BackColor = System.Drawing.Color.Transparent;
            this.lblEditClass.Font = yolotest.Ui.Font(8.5F);
            this.lblEditClass.ForeColor = yolotest.Ui.Muted;
            this.lblEditClass.Location = new System.Drawing.Point(12, 12);
            this.lblEditClass.Name = "lblEditClass";
            this.lblEditClass.Text = "类别";
            //
            // cboEditClass
            //
            this.cboEditClass.BackColor = yolotest.Ui.InputBg;
            this.cboEditClass.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboEditClass.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboEditClass.Font = yolotest.Ui.Font(8.5F);
            this.cboEditClass.ForeColor = yolotest.Ui.Text;
            this.cboEditClass.FormattingEnabled = true;
            this.cboEditClass.Location = new System.Drawing.Point(48, 8);
            this.cboEditClass.Name = "cboEditClass";
            this.cboEditClass.Size = new System.Drawing.Size(130, 24);
            this.cboEditClass.TabIndex = 0;
            this.cboEditClass.SelectedIndexChanged += new System.EventHandler(this.cboEditClass_SelectedIndexChanged);
            //
            // btnDeleteBox
            //
            this.btnDeleteBox.Enabled = false;
            this.btnDeleteBox.Kind = yolotest.UiButtonKind.Secondary;
            this.btnDeleteBox.Location = new System.Drawing.Point(186, 7);
            this.btnDeleteBox.Name = "btnDeleteBox";
            this.btnDeleteBox.Size = new System.Drawing.Size(78, 28);
            this.btnDeleteBox.TabIndex = 1;
            this.btnDeleteBox.Text = "删选中框";
            this.btnDeleteBox.Click += new System.EventHandler(this.btnDeleteBox_Click);
            //
            // btnMarkNormal
            //
            this.btnMarkNormal.Enabled = false;
            this.btnMarkNormal.Kind = yolotest.UiButtonKind.Secondary;
            this.btnMarkNormal.Location = new System.Drawing.Point(272, 7);
            this.btnMarkNormal.Name = "btnMarkNormal";
            this.btnMarkNormal.Size = new System.Drawing.Size(78, 28);
            this.btnMarkNormal.TabIndex = 2;
            this.btnMarkNormal.Text = "标为正常";
            this.btnMarkNormal.Click += new System.EventHandler(this.btnMarkNormal_Click);
            //
            // btnSaveAnnot
            //
            this.btnSaveAnnot.Enabled = false;
            this.btnSaveAnnot.Kind = yolotest.UiButtonKind.Secondary;
            this.btnSaveAnnot.Location = new System.Drawing.Point(358, 7);
            this.btnSaveAnnot.Name = "btnSaveAnnot";
            this.btnSaveAnnot.Size = new System.Drawing.Size(78, 28);
            this.btnSaveAnnot.TabIndex = 3;
            this.btnSaveAnnot.Text = "保存标注";
            this.btnSaveAnnot.Click += new System.EventHandler(this.btnSaveAnnot_Click);
            //
            // btnToggleMode
            //
            this.btnToggleMode.Kind = yolotest.UiButtonKind.Secondary;
            this.btnToggleMode.Location = new System.Drawing.Point(554, 7);
            this.btnToggleMode.Name = "btnToggleMode";
            this.btnToggleMode.Size = new System.Drawing.Size(88, 28);
            this.btnToggleMode.TabIndex = 4;
            this.btnToggleMode.Text = "编辑框:开";
            this.btnToggleMode.Click += new System.EventHandler(this.btnToggleMode_Click);
            //
            // lblAnnotHint
            //
            this.lblAnnotHint.AutoEllipsis = true;
            this.lblAnnotHint.AutoSize = false;
            this.lblAnnotHint.BackColor = System.Drawing.Color.Transparent;
            this.lblAnnotHint.Font = yolotest.Ui.Font(8F);
            this.lblAnnotHint.ForeColor = yolotest.Ui.Muted;
            this.lblAnnotHint.Location = new System.Drawing.Point(12, 40);
            this.lblAnnotHint.Name = "lblAnnotHint";
            this.lblAnnotHint.Size = new System.Drawing.Size(630, 22);
            this.lblAnnotHint.Text = "空白处左键拖=画框 · 框内拖=移动 · 四角=缩放 · Delete=删框 · 右键拖=平移 · 滚轮=缩放 · 切图自动保存";
            this.lblAnnotHint.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // cardList
            //
            this.cardList.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardList.Controls.Add(this.lblImagesTitle);
            this.cardList.Controls.Add(this.chkHideAnnotated);
            this.cardList.Controls.Add(this.lblBatchSummary);
            this.cardList.Controls.Add(this.pbBatch);
            this.cardList.Controls.Add(this.lblImagesEmpty);
            this.cardList.Controls.Add(this.lstImages);
            this.cardList.Controls.Add(this.pnlListDivider);
            this.cardList.Controls.Add(this.lblListTitle);
            this.cardList.Controls.Add(this.lblListEmpty);
            this.cardList.Controls.Add(this.lstDetections);
            this.cardList.Location = new System.Drawing.Point(692, 248);
            this.cardList.Name = "cardList";
            this.cardList.Size = new System.Drawing.Size(336, 520);
            this.cardList.TabIndex = 2;
            //
            // lblImagesTitle
            //
            this.lblImagesTitle.AutoEllipsis = true;
            this.lblImagesTitle.AutoSize = false;
            this.lblImagesTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblImagesTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblImagesTitle.ForeColor = yolotest.Ui.Text;
            this.lblImagesTitle.Location = new System.Drawing.Point(16, 11);
            this.lblImagesTitle.Name = "lblImagesTitle";
            this.lblImagesTitle.Size = new System.Drawing.Size(304, 20);
            this.lblImagesTitle.Text = "图片结果清单（0 张）";
            //
            // chkHideAnnotated
            //
            this.chkHideAnnotated.AutoSize = true;
            this.chkHideAnnotated.BackColor = System.Drawing.Color.Transparent;
            this.chkHideAnnotated.Cursor = System.Windows.Forms.Cursors.Hand;
            this.chkHideAnnotated.Font = yolotest.Ui.Font(8.5F);
            this.chkHideAnnotated.ForeColor = yolotest.Ui.TextSecondary;
            this.chkHideAnnotated.Location = new System.Drawing.Point(16, 33);
            this.chkHideAnnotated.Name = "chkHideAnnotated";
            this.chkHideAnnotated.Size = new System.Drawing.Size(118, 20);
            this.chkHideAnnotated.TabIndex = 2;
            this.chkHideAnnotated.Text = "隐藏已标注图片";
            this.chkHideAnnotated.CheckedChanged += new System.EventHandler(this.chkHideAnnotated_CheckedChanged);
            //
            // lblBatchSummary
            //
            this.lblBatchSummary.AutoEllipsis = true;
            this.lblBatchSummary.AutoSize = false;
            this.lblBatchSummary.BackColor = System.Drawing.Color.Transparent;
            this.lblBatchSummary.Font = yolotest.Ui.Font(8F);
            this.lblBatchSummary.ForeColor = yolotest.Ui.Muted;
            this.lblBatchSummary.Location = new System.Drawing.Point(16, 56);
            this.lblBatchSummary.Name = "lblBatchSummary";
            this.lblBatchSummary.Size = new System.Drawing.Size(304, 18);
            this.lblBatchSummary.Text = "默认读取「数据集/待检」，也可手动选择图片";
            //
            // pbBatch
            //
            this.pbBatch.Location = new System.Drawing.Point(16, 77);
            this.pbBatch.Maximum = 100;
            this.pbBatch.Minimum = 0;
            this.pbBatch.Name = "pbBatch";
            this.pbBatch.Size = new System.Drawing.Size(304, 6);
            this.pbBatch.Value = 0;
            //
            // lstImages
            //
            this.lstImages.BackColor = yolotest.Ui.Card;
            this.lstImages.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.lstImages.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
            this.lstImages.Font = yolotest.Ui.Font(8.5F);
            this.lstImages.ForeColor = yolotest.Ui.Text;
            this.lstImages.FormattingEnabled = true;
            this.lstImages.IntegralHeight = false;
            this.lstImages.ItemHeight = 36;
            this.lstImages.Location = new System.Drawing.Point(12, 89);
            this.lstImages.Name = "lstImages";
            this.lstImages.Size = new System.Drawing.Size(312, 171);
            this.lstImages.TabIndex = 0;
            this.lstImages.DrawItem += new System.Windows.Forms.DrawItemEventHandler(this.lstImages_DrawItem);
            this.lstImages.SelectedIndexChanged += new System.EventHandler(this.lstImages_SelectedIndexChanged);
            //
            // lblImagesEmpty
            //
            this.lblImagesEmpty.BackColor = yolotest.Ui.Card;
            this.lblImagesEmpty.Font = yolotest.Ui.Font(8.5F);
            this.lblImagesEmpty.ForeColor = yolotest.Ui.Muted;
            this.lblImagesEmpty.Location = new System.Drawing.Point(16, 91);
            this.lblImagesEmpty.Name = "lblImagesEmpty";
            this.lblImagesEmpty.Size = new System.Drawing.Size(304, 167);
            this.lblImagesEmpty.Text = "还没有导入待检图片\r\n\r\n· 把新图放进「数据集/待检」后点「载入待检」\r\n· 或点「选择待检图片 / 选择文件夹」导入任意位置图片";
            this.lblImagesEmpty.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // pnlListDivider
            //
            this.pnlListDivider.BackColor = yolotest.Ui.Divider;
            this.pnlListDivider.Location = new System.Drawing.Point(12, 268);
            this.pnlListDivider.Name = "pnlListDivider";
            this.pnlListDivider.Size = new System.Drawing.Size(312, 1);
            //
            // lblListTitle
            //
            this.lblListTitle.AutoSize = true;
            this.lblListTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblListTitle.Font = yolotest.Ui.Font(9.5F, System.Drawing.FontStyle.Bold);
            this.lblListTitle.ForeColor = yolotest.Ui.Text;
            this.lblListTitle.Location = new System.Drawing.Point(16, 278);
            this.lblListTitle.Name = "lblListTitle";
            this.lblListTitle.Text = "当前图缺陷明细（点击定位）";
            //
            // lstDetections
            //
            this.lstDetections.BackColor = yolotest.Ui.Card;
            this.lstDetections.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.lstDetections.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
            this.lstDetections.Font = yolotest.Ui.Font(8.5F);
            this.lstDetections.ForeColor = yolotest.Ui.Text;
            this.lstDetections.FormattingEnabled = true;
            this.lstDetections.IntegralHeight = false;
            this.lstDetections.ItemHeight = 32;
            this.lstDetections.Location = new System.Drawing.Point(12, 304);
            this.lstDetections.Name = "lstDetections";
            this.lstDetections.Size = new System.Drawing.Size(312, 204);
            this.lstDetections.TabIndex = 1;
            this.lstDetections.DrawItem += new System.Windows.Forms.DrawItemEventHandler(this.lstDetections_DrawItem);
            this.lstDetections.SelectedIndexChanged += new System.EventHandler(this.lstDetections_SelectedIndexChanged);
            //
            // lblListEmpty
            //
            this.lblListEmpty.AutoEllipsis = true;
            this.lblListEmpty.BackColor = yolotest.Ui.Card;
            this.lblListEmpty.Font = yolotest.Ui.Font(8.5F);
            this.lblListEmpty.ForeColor = yolotest.Ui.Muted;
            this.lblListEmpty.Location = new System.Drawing.Point(16, 306);
            this.lblListEmpty.Name = "lblListEmpty";
            this.lblListEmpty.Size = new System.Drawing.Size(304, 200);
            this.lblListEmpty.Text = "导入并检测后，此处显示当前图片的缺陷列表。\r\n点击任意一条，左侧大图会自动放大定位到该缺陷处。";
            this.lblListEmpty.TextAlign = System.Drawing.ContentAlignment.TopLeft;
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
            this.Load += new System.EventHandler(this.DetectForm_MergeLoad);
            this.cardTop.ResumeLayout(false);
            this.cardTop.PerformLayout();
            this.cardView.ResumeLayout(false);
            this.pnlViewBar.ResumeLayout(false);
            this.pnlAnnotBar.ResumeLayout(false);
            this.pnlAnnotBar.PerformLayout();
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
        private yolotest.UiButton btnLoadPending;
        private yolotest.UiButton btnPickImage;
        private yolotest.UiButton btnPickFolder;
        private System.Windows.Forms.Label lblLabelDir;
        private yolotest.UiTextBox txtLabelDir;
        private yolotest.UiButton btnPickLabelDir;
        private yolotest.UiButton btnMergeToTrain;
        private System.Windows.Forms.Label lblModel;
        private System.Windows.Forms.ComboBox cboModel;
        private yolotest.UiButton btnPickModel;
        private yolotest.UiButton btnSetRoi;
        private yolotest.UiButton btnClearRoi;
        private System.Windows.Forms.Label lblDetectStatus;
        private yolotest.UiButton btnRedetectCurrent;
        private yolotest.UiButton btnRedetectAll;
        private yolotest.UiButton btnStop;
        private yolotest.UiButton btnDetect;
        private yolotest.UiCard cardView;
        private yolotest.ImageViewer viewer;
        private System.Windows.Forms.Panel pnlViewBar;
        private yolotest.UiButton btnPrev;
        private System.Windows.Forms.Label lblPageIndex;
        private yolotest.UiButton btnNext;
        private System.Windows.Forms.Label lblCurrentFile;
        private System.Windows.Forms.Panel pnlAnnotBar;
        private System.Windows.Forms.Label lblEditClass;
        private System.Windows.Forms.ComboBox cboEditClass;
        private yolotest.UiButton btnDeleteBox;
        private yolotest.UiButton btnMarkNormal;
        private yolotest.UiButton btnSaveAnnot;
        private yolotest.UiButton btnToggleMode;
        private System.Windows.Forms.Label lblAnnotHint;
        private yolotest.UiCard cardList;
        private System.Windows.Forms.Label lblImagesTitle;
        private System.Windows.Forms.CheckBox chkHideAnnotated;
        private System.Windows.Forms.Label lblBatchSummary;
        private yolotest.UiProgressBar pbBatch;
        private System.Windows.Forms.ListBox lstImages;
        private System.Windows.Forms.Label lblImagesEmpty;
        private System.Windows.Forms.Panel pnlListDivider;
        private System.Windows.Forms.Label lblListTitle;
        private System.Windows.Forms.Label lblListEmpty;
        private System.Windows.Forms.ListBox lstDetections;
    }
}
