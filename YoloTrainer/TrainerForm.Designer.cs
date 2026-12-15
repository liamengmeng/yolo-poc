namespace YoloTrainer
{
    partial class TrainerForm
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
            this.cardData = new YoloTrainer.UiCard();
            this.lblDataTitle = new System.Windows.Forms.Label();
            this.btnPickImages = new YoloTrainer.UiButton();
            this.btnEnv = new YoloTrainer.UiButton();
            this.txtImages = new YoloTrainer.UiTextBox();
            this.btnPickLabels = new YoloTrainer.UiButton();
            this.txtLabels = new YoloTrainer.UiTextBox();
            this.cardParam = new YoloTrainer.UiCard();
            this.lblParamTitle = new System.Windows.Forms.Label();
            this.btnCancel = new YoloTrainer.UiButton();
            this.btnStart = new YoloTrainer.UiButton();
            this.btnScan = new YoloTrainer.UiButton();
            this.btnProbe = new YoloTrainer.UiButton();
            this.numPatience = new System.Windows.Forms.NumericUpDown();
            this.lblPatience = new System.Windows.Forms.Label();
            this.numBatch = new System.Windows.Forms.NumericUpDown();
            this.lblBatch = new System.Windows.Forms.Label();
            this.cboModel = new System.Windows.Forms.ComboBox();
            this.lblModel = new System.Windows.Forms.Label();
            this.numEpochs = new System.Windows.Forms.NumericUpDown();
            this.lblEpochs = new System.Windows.Forms.Label();
            this.progressBar = new YoloTrainer.UiProgressBar();
            this.lblEpoch = new System.Windows.Forms.Label();
            this.lblEta = new System.Windows.Forms.Label();
            this.cardEpochs = new YoloTrainer.UiCard();
            this.lblListTitle = new System.Windows.Forms.Label();
            this.lvEpochs = new YoloTrainer.UiListView();
            this.chEpoch = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chLoss = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chMap = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chSec = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chEta = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.cardLog = new YoloTrainer.UiCard();
            this.lblLogTitle = new System.Windows.Forms.Label();
            this.txtLog = new System.Windows.Forms.TextBox();
            this.btnExport = new YoloTrainer.UiButton();
            this.btnDeploy = new YoloTrainer.UiButton();
            this.lblResult = new System.Windows.Forms.Label();
            this.cardData.SuspendLayout();
            this.cardParam.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.numPatience)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numBatch)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numEpochs)).BeginInit();
            this.cardEpochs.SuspendLayout();
            this.cardLog.SuspendLayout();
            this.SuspendLayout();
            //
            // lblTitle
            //
            this.lblTitle.AutoSize = true;
            this.lblTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblTitle.Font = YoloTrainer.Ui.Font(16F, System.Drawing.FontStyle.Bold);
            this.lblTitle.ForeColor = YoloTrainer.Ui.Text;
            this.lblTitle.Location = new System.Drawing.Point(20, 16);
            this.lblTitle.Name = "lblTitle";
            this.lblTitle.Size = new System.Drawing.Size(160, 30);
            this.lblTitle.Text = "YOLO 模型训练";
            //
            // lblSubtitle
            //
            this.lblSubtitle.AutoSize = true;
            this.lblSubtitle.BackColor = System.Drawing.Color.Transparent;
            this.lblSubtitle.Font = YoloTrainer.Ui.Font(9F);
            this.lblSubtitle.ForeColor = YoloTrainer.Ui.Muted;
            this.lblSubtitle.Location = new System.Drawing.Point(22, 50);
            this.lblSubtitle.Name = "lblSubtitle";
            this.lblSubtitle.Size = new System.Drawing.Size(420, 18);
            this.lblSubtitle.Text = "导入图片与 YOLO 标注，自动切片并训练；每轮指标实时可见";
            //
            // cardData
            //
            this.cardData.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardData.Controls.Add(this.lblDataTitle);
            this.cardData.Controls.Add(this.btnPickImages);
            this.cardData.Controls.Add(this.btnEnv);
            this.cardData.Controls.Add(this.txtImages);
            this.cardData.Controls.Add(this.btnPickLabels);
            this.cardData.Controls.Add(this.txtLabels);
            this.cardData.Location = new System.Drawing.Point(20, 82);
            this.cardData.Name = "cardData";
            this.cardData.Size = new System.Drawing.Size(940, 116);
            this.cardData.TabIndex = 0;
            //
            // lblDataTitle
            //
            this.lblDataTitle.AutoSize = true;
            this.lblDataTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblDataTitle.Font = YoloTrainer.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblDataTitle.ForeColor = YoloTrainer.Ui.Text;
            this.lblDataTitle.Location = new System.Drawing.Point(20, 12);
            this.lblDataTitle.Name = "lblDataTitle";
            this.lblDataTitle.Text = "数据集";
            //
            // btnPickImages
            //
            this.btnPickImages.Kind = YoloTrainer.UiButtonKind.Secondary;
            this.btnPickImages.Location = new System.Drawing.Point(20, 42);
            this.btnPickImages.Name = "btnPickImages";
            this.btnPickImages.Size = new System.Drawing.Size(100, 28);
            this.btnPickImages.TabIndex = 0;
            this.btnPickImages.Text = "选择图片";
            this.btnPickImages.Click += new System.EventHandler(this.btnPickImages_Click);
            //
            // btnEnv
            //
            this.btnEnv.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnEnv.Kind = YoloTrainer.UiButtonKind.Secondary;
            this.btnEnv.Location = new System.Drawing.Point(816, 8);
            this.btnEnv.Name = "btnEnv";
            this.btnEnv.Size = new System.Drawing.Size(104, 28);
            this.btnEnv.TabIndex = 12;
            this.btnEnv.Text = "环境检查";
            this.btnEnv.Click += new System.EventHandler(this.btnEnv_Click);
            //
            // txtImages
            //
            this.txtImages.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtImages.Location = new System.Drawing.Point(132, 42);
            this.txtImages.Name = "txtImages";
            this.txtImages.ReadOnly = true;
            this.txtImages.Size = new System.Drawing.Size(788, 28);
            this.txtImages.TabIndex = 1;
            //
            // btnPickLabels
            //
            this.btnPickLabels.Kind = YoloTrainer.UiButtonKind.Secondary;
            this.btnPickLabels.Location = new System.Drawing.Point(20, 76);
            this.btnPickLabels.Name = "btnPickLabels";
            this.btnPickLabels.Size = new System.Drawing.Size(100, 28);
            this.btnPickLabels.TabIndex = 2;
            this.btnPickLabels.Text = "选择标注";
            this.btnPickLabels.Click += new System.EventHandler(this.btnPickLabels_Click);
            //
            // txtLabels
            //
            this.txtLabels.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtLabels.Location = new System.Drawing.Point(132, 76);
            this.txtLabels.Name = "txtLabels";
            this.txtLabels.ReadOnly = true;
            this.txtLabels.Size = new System.Drawing.Size(788, 28);
            this.txtLabels.TabIndex = 3;
            //
            // cardParam
            //
            this.cardParam.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardParam.Controls.Add(this.lblParamTitle);
            this.cardParam.Controls.Add(this.btnCancel);
            this.cardParam.Controls.Add(this.btnStart);
            this.cardParam.Controls.Add(this.btnScan);
            this.cardParam.Controls.Add(this.btnProbe);
            this.cardParam.Controls.Add(this.numPatience);
            this.cardParam.Controls.Add(this.lblPatience);
            this.cardParam.Controls.Add(this.numBatch);
            this.cardParam.Controls.Add(this.lblBatch);
            this.cardParam.Controls.Add(this.cboModel);
            this.cardParam.Controls.Add(this.lblModel);
            this.cardParam.Controls.Add(this.numEpochs);
            this.cardParam.Controls.Add(this.lblEpochs);
            this.cardParam.Location = new System.Drawing.Point(20, 210);
            this.cardParam.Name = "cardParam";
            this.cardParam.Size = new System.Drawing.Size(940, 84);
            this.cardParam.TabIndex = 1;
            //
            // lblParamTitle
            //
            this.lblParamTitle.AutoSize = true;
            this.lblParamTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblParamTitle.Font = YoloTrainer.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblParamTitle.ForeColor = YoloTrainer.Ui.Text;
            this.lblParamTitle.Location = new System.Drawing.Point(20, 12);
            this.lblParamTitle.Name = "lblParamTitle";
            this.lblParamTitle.Text = "训练参数";
            //
            // lblEpochs
            //
            this.lblEpochs.AutoSize = true;
            this.lblEpochs.BackColor = System.Drawing.Color.Transparent;
            this.lblEpochs.ForeColor = YoloTrainer.Ui.Muted;
            this.lblEpochs.Location = new System.Drawing.Point(20, 50);
            this.lblEpochs.Name = "lblEpochs";
            this.lblEpochs.Text = "轮数";
            //
            // numEpochs
            //
            this.numEpochs.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numEpochs.Font = YoloTrainer.Ui.Font(9F);
            this.numEpochs.Location = new System.Drawing.Point(58, 46);
            this.numEpochs.Maximum = new decimal(new int[] { 1000, 0, 0, 0 });
            this.numEpochs.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.numEpochs.Name = "numEpochs";
            this.numEpochs.Size = new System.Drawing.Size(64, 23);
            this.numEpochs.TabIndex = 1;
            this.numEpochs.Value = new decimal(new int[] { 60, 0, 0, 0 });
            //
            // lblModel
            //
            this.lblModel.AutoSize = true;
            this.lblModel.BackColor = System.Drawing.Color.Transparent;
            this.lblModel.ForeColor = YoloTrainer.Ui.Muted;
            this.lblModel.Location = new System.Drawing.Point(138, 50);
            this.lblModel.Name = "lblModel";
            this.lblModel.Text = "模型";
            //
            // cboModel
            //
            this.cboModel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboModel.Font = YoloTrainer.Ui.Font(9F);
            this.cboModel.FormattingEnabled = true;
            this.cboModel.Items.AddRange(new object[] { "yolov8n", "yolov8s", "yolov8m", "yolov8l", "yolov8x", "yolo11n", "yolo11s", "yolo11m", "yolo11l", "yolo11x", "yolo26n", "yolo26s", "yolo26m", "yolo26l", "yolo26x" });
            this.cboModel.Location = new System.Drawing.Point(176, 45);
            this.cboModel.Name = "cboModel";
            this.cboModel.Size = new System.Drawing.Size(96, 25);
            this.cboModel.TabIndex = 3;
            //
            // lblBatch
            //
            this.lblBatch.AutoSize = true;
            this.lblBatch.BackColor = System.Drawing.Color.Transparent;
            this.lblBatch.ForeColor = YoloTrainer.Ui.Muted;
            this.lblBatch.Location = new System.Drawing.Point(288, 50);
            this.lblBatch.Name = "lblBatch";
            this.lblBatch.Text = "Batch";
            //
            // numBatch
            //
            this.numBatch.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numBatch.Font = YoloTrainer.Ui.Font(9F);
            this.numBatch.Location = new System.Drawing.Point(336, 46);
            this.numBatch.Maximum = new decimal(new int[] { 64, 0, 0, 0 });
            this.numBatch.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.numBatch.Name = "numBatch";
            this.numBatch.Size = new System.Drawing.Size(60, 23);
            this.numBatch.TabIndex = 5;
            this.numBatch.Value = new decimal(new int[] { 8, 0, 0, 0 });
            //
            // lblPatience
            //
            this.lblPatience.AutoSize = true;
            this.lblPatience.BackColor = System.Drawing.Color.Transparent;
            this.lblPatience.ForeColor = YoloTrainer.Ui.Muted;
            this.lblPatience.Location = new System.Drawing.Point(412, 50);
            this.lblPatience.Name = "lblPatience";
            this.lblPatience.Text = "耐心值";
            //
            // numPatience
            //
            this.numPatience.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numPatience.Font = YoloTrainer.Ui.Font(9F);
            this.numPatience.Location = new System.Drawing.Point(466, 46);
            this.numPatience.Maximum = new decimal(new int[] { 100, 0, 0, 0 });
            this.numPatience.Name = "numPatience";
            this.numPatience.Size = new System.Drawing.Size(60, 23);
            this.numPatience.TabIndex = 7;
            this.numPatience.Value = new decimal(new int[] { 20, 0, 0, 0 });
            //
            // btnProbe
            //
            this.btnProbe.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnProbe.Kind = YoloTrainer.UiButtonKind.Secondary;
            this.btnProbe.Location = new System.Drawing.Point(444, 42);
            this.btnProbe.Name = "btnProbe";
            this.btnProbe.Size = new System.Drawing.Size(96, 32);
            this.btnProbe.TabIndex = 11;
            this.btnProbe.Text = "检测设备";
            this.btnProbe.Click += new System.EventHandler(this.btnProbe_Click);
            //
            // btnScan
            //
            this.btnScan.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnScan.Kind = YoloTrainer.UiButtonKind.Secondary;
            this.btnScan.Location = new System.Drawing.Point(556, 42);
            this.btnScan.Name = "btnScan";
            this.btnScan.Size = new System.Drawing.Size(116, 32);
            this.btnScan.TabIndex = 8;
            this.btnScan.Text = "检查数据集";
            this.btnScan.Click += new System.EventHandler(this.btnScan_Click);
            //
            // btnStart
            //
            this.btnStart.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnStart.Kind = YoloTrainer.UiButtonKind.Primary;
            this.btnStart.Location = new System.Drawing.Point(684, 42);
            this.btnStart.Name = "btnStart";
            this.btnStart.Size = new System.Drawing.Size(116, 32);
            this.btnStart.TabIndex = 9;
            this.btnStart.Text = "开始训练";
            this.btnStart.Click += new System.EventHandler(this.btnStart_Click);
            //
            // btnCancel
            //
            this.btnCancel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnCancel.Enabled = false;
            this.btnCancel.Kind = YoloTrainer.UiButtonKind.Danger;
            this.btnCancel.Location = new System.Drawing.Point(812, 42);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(108, 32);
            this.btnCancel.TabIndex = 10;
            this.btnCancel.Text = "取消";
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            //
            // progressBar
            //
            this.progressBar.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.progressBar.Location = new System.Drawing.Point(22, 312);
            this.progressBar.Name = "progressBar";
            this.progressBar.Size = new System.Drawing.Size(744, 10);
            this.progressBar.TabIndex = 2;
            //
            // lblEpoch
            //
            this.lblEpoch.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblEpoch.BackColor = System.Drawing.Color.Transparent;
            this.lblEpoch.Font = YoloTrainer.Ui.Font(9F, System.Drawing.FontStyle.Bold);
            this.lblEpoch.ForeColor = YoloTrainer.Ui.Text;
            this.lblEpoch.Location = new System.Drawing.Point(780, 304);
            this.lblEpoch.Name = "lblEpoch";
            this.lblEpoch.Size = new System.Drawing.Size(180, 20);
            this.lblEpoch.Text = "未开始";
            this.lblEpoch.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            // lblEta
            //
            this.lblEta.AutoSize = true;
            this.lblEta.BackColor = System.Drawing.Color.Transparent;
            this.lblEta.Font = YoloTrainer.Ui.Font(8.5F);
            this.lblEta.ForeColor = YoloTrainer.Ui.Muted;
            this.lblEta.Location = new System.Drawing.Point(22, 328);
            this.lblEta.Name = "lblEta";
            this.lblEta.Text = "训练尚未开始";
            //
            // cardEpochs
            //
            this.cardEpochs.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)));
            this.cardEpochs.Controls.Add(this.lblListTitle);
            this.cardEpochs.Controls.Add(this.lvEpochs);
            this.cardEpochs.Location = new System.Drawing.Point(20, 356);
            this.cardEpochs.Name = "cardEpochs";
            this.cardEpochs.Size = new System.Drawing.Size(466, 320);
            this.cardEpochs.TabIndex = 5;
            //
            // lblListTitle
            //
            this.lblListTitle.AutoSize = true;
            this.lblListTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblListTitle.Font = YoloTrainer.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblListTitle.ForeColor = YoloTrainer.Ui.Text;
            this.lblListTitle.Location = new System.Drawing.Point(18, 12);
            this.lblListTitle.Name = "lblListTitle";
            this.lblListTitle.Text = "每轮指标";
            //
            // lvEpochs
            //
            this.lvEpochs.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lvEpochs.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.chEpoch,
            this.chLoss,
            this.chMap,
            this.chSec,
            this.chEta});
            this.lvEpochs.Location = new System.Drawing.Point(10, 42);
            this.lvEpochs.Name = "lvEpochs";
            this.lvEpochs.Size = new System.Drawing.Size(446, 266);
            this.lvEpochs.TabIndex = 0;
            //
            // chEpoch
            //
            this.chEpoch.Text = "轮";
            this.chEpoch.Width = 48;
            //
            // chLoss
            //
            this.chLoss.Text = "box_loss";
            this.chLoss.Width = 92;
            //
            // chMap
            //
            this.chMap.Text = "mAP50";
            this.chMap.Width = 82;
            //
            // chSec
            //
            this.chSec.Text = "耗时 s";
            this.chSec.Width = 76;
            //
            // chEta
            //
            this.chEta.Text = "剩余 min";
            this.chEta.Width = 92;
            //
            // cardLog
            //
            this.cardLog.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardLog.Controls.Add(this.lblLogTitle);
            this.cardLog.Controls.Add(this.txtLog);
            this.cardLog.Location = new System.Drawing.Point(500, 356);
            this.cardLog.Name = "cardLog";
            this.cardLog.Size = new System.Drawing.Size(460, 320);
            this.cardLog.TabIndex = 6;
            //
            // lblLogTitle
            //
            this.lblLogTitle.AutoSize = true;
            this.lblLogTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblLogTitle.Font = YoloTrainer.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblLogTitle.ForeColor = YoloTrainer.Ui.Text;
            this.lblLogTitle.Location = new System.Drawing.Point(18, 12);
            this.lblLogTitle.Name = "lblLogTitle";
            this.lblLogTitle.Text = "运行日志";
            //
            // txtLog
            //
            this.txtLog.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtLog.BackColor = System.Drawing.Color.FromArgb(250, 251, 253);
            this.txtLog.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.txtLog.Font = new System.Drawing.Font("Consolas", 9F);
            this.txtLog.ForeColor = System.Drawing.Color.FromArgb(71, 85, 105);
            this.txtLog.Location = new System.Drawing.Point(18, 44);
            this.txtLog.Multiline = true;
            this.txtLog.Name = "txtLog";
            this.txtLog.ReadOnly = true;
            this.txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtLog.Size = new System.Drawing.Size(424, 262);
            this.txtLog.TabIndex = 0;
            this.txtLog.WordWrap = false;
            //
            // btnExport
            //
            this.btnExport.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnExport.Enabled = false;
            this.btnExport.Kind = YoloTrainer.UiButtonKind.Secondary;
            this.btnExport.Location = new System.Drawing.Point(20, 692);
            this.btnExport.Name = "btnExport";
            this.btnExport.Size = new System.Drawing.Size(170, 34);
            this.btnExport.TabIndex = 7;
            this.btnExport.Text = "导出 ONNX / OpenVINO";
            this.btnExport.Click += new System.EventHandler(this.btnExport_Click);
            //
            // btnDeploy
            //
            this.btnDeploy.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnDeploy.Enabled = false;
            this.btnDeploy.Kind = YoloTrainer.UiButtonKind.Secondary;
            this.btnDeploy.Location = new System.Drawing.Point(202, 692);
            this.btnDeploy.Name = "btnDeploy";
            this.btnDeploy.Size = new System.Drawing.Size(140, 34);
            this.btnDeploy.TabIndex = 8;
            this.btnDeploy.Text = "部署到检测页";
            this.btnDeploy.Click += new System.EventHandler(this.btnDeploy_Click);
            //
            // lblResult
            //
            this.lblResult.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblResult.AutoEllipsis = true;
            this.lblResult.BackColor = System.Drawing.Color.Transparent;
            this.lblResult.ForeColor = YoloTrainer.Ui.Muted;
            this.lblResult.Location = new System.Drawing.Point(356, 700);
            this.lblResult.Name = "lblResult";
            this.lblResult.Size = new System.Drawing.Size(604, 20);
            this.lblResult.Text = "训练完成后可导出或部署";
            //
            // TrainerForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = YoloTrainer.Ui.Bg;
            this.ClientSize = new System.Drawing.Size(980, 744);
            this.Controls.Add(this.lblResult);
            this.Controls.Add(this.btnDeploy);
            this.Controls.Add(this.btnExport);
            this.Controls.Add(this.cardLog);
            this.Controls.Add(this.cardEpochs);
            this.Controls.Add(this.lblEta);
            this.Controls.Add(this.lblEpoch);
            this.Controls.Add(this.progressBar);
            this.Controls.Add(this.cardParam);
            this.Controls.Add(this.cardData);
            this.Controls.Add(this.lblSubtitle);
            this.Controls.Add(this.lblTitle);
            this.Font = YoloTrainer.Ui.Font(9F);
            this.MinimumSize = new System.Drawing.Size(1000, 780);
            this.Name = "TrainerForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "YOLO 训练工具";
            this.cardData.ResumeLayout(false);
            this.cardData.PerformLayout();
            this.cardParam.ResumeLayout(false);
            this.cardParam.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.numPatience)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numBatch)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numEpochs)).EndInit();
            this.cardEpochs.ResumeLayout(false);
            this.cardEpochs.PerformLayout();
            this.cardLog.ResumeLayout(false);
            this.cardLog.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Label lblTitle;
        private System.Windows.Forms.Label lblSubtitle;
        private YoloTrainer.UiCard cardData;
        private System.Windows.Forms.Label lblDataTitle;
        private YoloTrainer.UiButton btnPickImages;
        private YoloTrainer.UiButton btnEnv;
        private YoloTrainer.UiTextBox txtImages;
        private YoloTrainer.UiButton btnPickLabels;
        private YoloTrainer.UiTextBox txtLabels;
        private YoloTrainer.UiCard cardParam;
        private System.Windows.Forms.Label lblParamTitle;
        private YoloTrainer.UiButton btnCancel;
        private YoloTrainer.UiButton btnStart;
        private YoloTrainer.UiButton btnScan;
        private YoloTrainer.UiButton btnProbe;
        private System.Windows.Forms.NumericUpDown numPatience;
        private System.Windows.Forms.Label lblPatience;
        private System.Windows.Forms.NumericUpDown numBatch;
        private System.Windows.Forms.Label lblBatch;
        private System.Windows.Forms.ComboBox cboModel;
        private System.Windows.Forms.Label lblModel;
        private System.Windows.Forms.NumericUpDown numEpochs;
        private System.Windows.Forms.Label lblEpochs;
        private YoloTrainer.UiProgressBar progressBar;
        private System.Windows.Forms.Label lblEpoch;
        private System.Windows.Forms.Label lblEta;
        private YoloTrainer.UiCard cardEpochs;
        private System.Windows.Forms.Label lblListTitle;
        private YoloTrainer.UiListView lvEpochs;
        private System.Windows.Forms.ColumnHeader chEpoch;
        private System.Windows.Forms.ColumnHeader chLoss;
        private System.Windows.Forms.ColumnHeader chMap;
        private System.Windows.Forms.ColumnHeader chSec;
        private System.Windows.Forms.ColumnHeader chEta;
        private YoloTrainer.UiCard cardLog;
        private System.Windows.Forms.Label lblLogTitle;
        private System.Windows.Forms.TextBox txtLog;
        private YoloTrainer.UiButton btnExport;
        private YoloTrainer.UiButton btnDeploy;
        private System.Windows.Forms.Label lblResult;
    }
}
