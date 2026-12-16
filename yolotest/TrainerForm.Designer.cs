namespace yolotest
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
            this.lblHw = new System.Windows.Forms.Label();
            this.btnEnv = new yolotest.UiButton();
            this.cardData = new yolotest.UiCard();
            this.lblDataTitle = new System.Windows.Forms.Label();
            this.lblImages = new System.Windows.Forms.Label();
            this.txtImages = new yolotest.UiTextBox();
            this.btnPickImages = new yolotest.UiButton();
            this.lblLabels = new System.Windows.Forms.Label();
            this.txtLabels = new yolotest.UiTextBox();
            this.btnPickLabels = new yolotest.UiButton();
            this.lblStatus = new System.Windows.Forms.Label();
            this.btnScan = new yolotest.UiButton();
            this.cardParam = new yolotest.UiCard();
            this.lblParamTitle = new System.Windows.Forms.Label();
            this.lblModel = new System.Windows.Forms.Label();
            this.cboModel = new System.Windows.Forms.ComboBox();
            this.lblEpochs = new System.Windows.Forms.Label();
            this.numEpochs = new System.Windows.Forms.NumericUpDown();
            this.lblBatch = new System.Windows.Forms.Label();
            this.numBatch = new System.Windows.Forms.NumericUpDown();
            this.lblImgsz = new System.Windows.Forms.Label();
            this.cboImgsz = new System.Windows.Forms.ComboBox();
            this.lblDevice = new System.Windows.Forms.Label();
            this.cboDevice = new System.Windows.Forms.ComboBox();
            this.lblLr0 = new System.Windows.Forms.Label();
            this.numLr0 = new System.Windows.Forms.NumericUpDown();
            this.lblWorkers = new System.Windows.Forms.Label();
            this.numWorkers = new System.Windows.Forms.NumericUpDown();
            this.lblPatience = new System.Windows.Forms.Label();
            this.numPatience = new System.Windows.Forms.NumericUpDown();
            this.lblOpt = new System.Windows.Forms.Label();
            this.cboOptimizer = new System.Windows.Forms.ComboBox();
            this.chkCosAnneal = new System.Windows.Forms.CheckBox();
            this.chkValManual = new System.Windows.Forms.CheckBox();
            this.lblModelDesc = new System.Windows.Forms.Label();
            this.btnPreset = new yolotest.UiButton();
            this.progressBar = new yolotest.UiProgressBar();
            this.lblEpoch = new System.Windows.Forms.Label();
            this.lblEta = new System.Windows.Forms.Label();
            this.cardEpochs = new yolotest.UiCard();
            this.lblListTitle = new System.Windows.Forms.Label();
            this.lvEpochs = new yolotest.UiListView();
            this.chEpoch = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chBox = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chCls = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chPrec = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chRec = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chMap = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chMap95 = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chSec = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.chEta = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.cardLog = new yolotest.UiCard();
            this.lblLogTitle = new System.Windows.Forms.Label();
            this.btnClearLog = new yolotest.UiButton();
            this.txtLog = new System.Windows.Forms.TextBox();
            this.btnOpenWork = new yolotest.UiButton();
            this.btnExport = new yolotest.UiButton();
            this.btnDeploy = new yolotest.UiButton();
            this.lblResult = new System.Windows.Forms.Label();
            this.btnStart = new yolotest.UiButton();
            this.btnCancel = new yolotest.UiButton();
            this.cardData.SuspendLayout();
            this.cardParam.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.numEpochs)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numBatch)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numLr0)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numWorkers)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numPatience)).BeginInit();
            this.cardEpochs.SuspendLayout();
            this.cardLog.SuspendLayout();
            this.SuspendLayout();
            //
            // 顶部
            //
            this.lblTitle.AutoSize = true;
            this.lblTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblTitle.Font = yolotest.Ui.Font(16F, System.Drawing.FontStyle.Bold);
            this.lblTitle.ForeColor = yolotest.Ui.Text;
            this.lblTitle.Location = new System.Drawing.Point(24, 16);
            this.lblTitle.Name = "lblTitle";
            this.lblTitle.Text = "YOLO 模型训练";
            //
            this.lblSubtitle.AutoSize = true;
            this.lblSubtitle.BackColor = System.Drawing.Color.Transparent;
            this.lblSubtitle.Font = yolotest.Ui.Font(9F);
            this.lblSubtitle.ForeColor = yolotest.Ui.Muted;
            this.lblSubtitle.Location = new System.Drawing.Point(25, 46);
            this.lblSubtitle.Name = "lblSubtitle";
            this.lblSubtitle.Text = "选数据集 → 自动预检与切块 → 训练并实时看指标 → 导出 / 部署";
            //
            this.lblHw.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblHw.BackColor = System.Drawing.Color.Transparent;
            this.lblHw.Font = yolotest.Ui.Font(9F);
            this.lblHw.ForeColor = yolotest.Ui.Accent;
            this.lblHw.Location = new System.Drawing.Point(420, 22);
            this.lblHw.Name = "lblHw";
            this.lblHw.Size = new System.Drawing.Size(568, 20);
            this.lblHw.Text = "正在连接训练服务…";
            this.lblHw.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            this.btnEnv.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnEnv.Kind = yolotest.UiButtonKind.Secondary;
            this.btnEnv.Location = new System.Drawing.Point(1000, 18);
            this.btnEnv.Name = "btnEnv";
            this.btnEnv.Size = new System.Drawing.Size(96, 28);
            this.btnEnv.TabIndex = 20;
            this.btnEnv.Text = "环境检查";
            this.btnEnv.Click += new System.EventHandler(this.btnEnv_Click);
            //
            // cardData —— 01 数据集
            //
            this.cardData.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardData.Controls.Add(this.lblDataTitle);
            this.cardData.Controls.Add(this.lblImages);
            this.cardData.Controls.Add(this.txtImages);
            this.cardData.Controls.Add(this.btnPickImages);
            this.cardData.Controls.Add(this.lblLabels);
            this.cardData.Controls.Add(this.txtLabels);
            this.cardData.Controls.Add(this.btnPickLabels);
            this.cardData.Controls.Add(this.lblStatus);
            this.cardData.Controls.Add(this.btnScan);
            this.cardData.Controls.Add(this.chkValManual);
            this.cardData.Location = new System.Drawing.Point(24, 76);
            this.cardData.Name = "cardData";
            this.cardData.Size = new System.Drawing.Size(1072, 150);
            this.cardData.TabIndex = 0;
            //
            this.lblDataTitle.AutoSize = true;
            this.lblDataTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblDataTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblDataTitle.ForeColor = yolotest.Ui.Text;
            this.lblDataTitle.Location = new System.Drawing.Point(20, 13);
            this.lblDataTitle.Name = "lblDataTitle";
            this.lblDataTitle.Text = "01   数据集";
            //
            // 验证集只用人工标注：避免模型拿自己标的伪标签当考卷，成绩虚高
            //
            this.chkValManual.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.chkValManual.AutoSize = true;
            this.chkValManual.BackColor = System.Drawing.Color.Transparent;
            this.chkValManual.Checked = true;
            this.chkValManual.CheckState = System.Windows.Forms.CheckState.Checked;
            this.chkValManual.Font = yolotest.Ui.Font(8.5F);
            this.chkValManual.ForeColor = yolotest.Ui.Muted;
            this.chkValManual.Location = new System.Drawing.Point(760, 10);
            this.chkValManual.Name = "chkValManual";
            this.chkValManual.Size = new System.Drawing.Size(298, 21);
            this.chkValManual.TabIndex = 5;
            this.chkValManual.Text = "只用人工标注的图做验证（成绩更可信）";
            //
            this.lblImages.AutoSize = true;
            this.lblImages.BackColor = System.Drawing.Color.Transparent;
            this.lblImages.ForeColor = yolotest.Ui.Muted;
            this.lblImages.Location = new System.Drawing.Point(20, 47);
            this.lblImages.Name = "lblImages";
            this.lblImages.Text = "图片目录";
            //
            this.txtImages.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtImages.Location = new System.Drawing.Point(86, 40);
            this.txtImages.Name = "txtImages";
            this.txtImages.ReadOnly = true;
            this.txtImages.Size = new System.Drawing.Size(838, 30);
            this.txtImages.TabIndex = 0;
            //
            this.btnPickImages.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickImages.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickImages.Location = new System.Drawing.Point(936, 40);
            this.btnPickImages.Name = "btnPickImages";
            this.btnPickImages.Size = new System.Drawing.Size(116, 30);
            this.btnPickImages.TabIndex = 1;
            this.btnPickImages.Text = "选择图片目录";
            this.btnPickImages.Click += new System.EventHandler(this.btnPickImages_Click);
            //
            this.lblLabels.AutoSize = true;
            this.lblLabels.BackColor = System.Drawing.Color.Transparent;
            this.lblLabels.ForeColor = yolotest.Ui.Muted;
            this.lblLabels.Location = new System.Drawing.Point(20, 87);
            this.lblLabels.Name = "lblLabels";
            this.lblLabels.Text = "标注目录";
            //
            this.txtLabels.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtLabels.Location = new System.Drawing.Point(86, 80);
            this.txtLabels.Name = "txtLabels";
            this.txtLabels.ReadOnly = true;
            this.txtLabels.Size = new System.Drawing.Size(838, 30);
            this.txtLabels.TabIndex = 2;
            //
            this.btnPickLabels.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickLabels.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickLabels.Location = new System.Drawing.Point(936, 80);
            this.btnPickLabels.Name = "btnPickLabels";
            this.btnPickLabels.Size = new System.Drawing.Size(116, 30);
            this.btnPickLabels.TabIndex = 3;
            this.btnPickLabels.Text = "选择标注目录";
            this.btnPickLabels.Click += new System.EventHandler(this.btnPickLabels_Click);
            //
            this.lblStatus.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblStatus.AutoEllipsis = true;
            this.lblStatus.BackColor = System.Drawing.Color.Transparent;
            this.lblStatus.Font = yolotest.Ui.Font(8.5F);
            this.lblStatus.ForeColor = yolotest.Ui.Muted;
            this.lblStatus.Location = new System.Drawing.Point(20, 119);
            this.lblStatus.Name = "lblStatus";
            this.lblStatus.Size = new System.Drawing.Size(900, 18);
            this.lblStatus.Text = "尚未选择数据集";
            //
            this.btnScan.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnScan.Kind = yolotest.UiButtonKind.Secondary;
            this.btnScan.Location = new System.Drawing.Point(936, 113);
            this.btnScan.Name = "btnScan";
            this.btnScan.Size = new System.Drawing.Size(116, 26);
            this.btnScan.TabIndex = 4;
            this.btnScan.Text = "重新检查";
            this.btnScan.Click += new System.EventHandler(this.btnScan_Click);
            //
            // cardParam —— 02 训练参数
            //
            this.cardParam.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardParam.Controls.Add(this.lblParamTitle);
            this.cardParam.Controls.Add(this.lblModel);
            this.cardParam.Controls.Add(this.cboModel);
            this.cardParam.Controls.Add(this.lblEpochs);
            this.cardParam.Controls.Add(this.numEpochs);
            this.cardParam.Controls.Add(this.lblBatch);
            this.cardParam.Controls.Add(this.numBatch);
            this.cardParam.Controls.Add(this.lblImgsz);
            this.cardParam.Controls.Add(this.cboImgsz);
            this.cardParam.Controls.Add(this.lblDevice);
            this.cardParam.Controls.Add(this.cboDevice);
            this.cardParam.Controls.Add(this.lblLr0);
            this.cardParam.Controls.Add(this.numLr0);
            this.cardParam.Controls.Add(this.lblWorkers);
            this.cardParam.Controls.Add(this.numWorkers);
            this.cardParam.Controls.Add(this.lblPatience);
            this.cardParam.Controls.Add(this.numPatience);
            this.cardParam.Controls.Add(this.lblOpt);
            this.cardParam.Controls.Add(this.cboOptimizer);
            this.cardParam.Controls.Add(this.chkCosAnneal);
            this.cardParam.Controls.Add(this.lblModelDesc);
            this.cardParam.Controls.Add(this.btnPreset);
            this.cardParam.Location = new System.Drawing.Point(24, 238);
            this.cardParam.Name = "cardParam";
            this.cardParam.Size = new System.Drawing.Size(1072, 158);
            this.cardParam.TabIndex = 1;
            //
            this.lblParamTitle.AutoSize = true;
            this.lblParamTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblParamTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblParamTitle.ForeColor = yolotest.Ui.Text;
            this.lblParamTitle.Location = new System.Drawing.Point(20, 13);
            this.lblParamTitle.Name = "lblParamTitle";
            this.lblParamTitle.Text = "02   训练参数";
            //
            // 第一行
            //
            this.lblModel.AutoSize = true;
            this.lblModel.BackColor = System.Drawing.Color.Transparent;
            this.lblModel.ForeColor = yolotest.Ui.Muted;
            this.lblModel.Location = new System.Drawing.Point(20, 46);
            this.lblModel.Name = "lblModel";
            this.lblModel.Text = "模型";
            //
            this.cboModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboModel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboModel.Font = yolotest.Ui.Font(9F);
            this.cboModel.FormattingEnabled = true;
            this.cboModel.Items.AddRange(new object[] { "yolov8n", "yolov8s", "yolov8m", "yolov8l", "yolov8x", "yolo11n", "yolo11s", "yolo11m", "yolo11l", "yolo11x", "yolo26n", "yolo26s", "yolo26m", "yolo26l", "yolo26x" });
            this.cboModel.Location = new System.Drawing.Point(64, 42);
            this.cboModel.Name = "cboModel";
            this.cboModel.Size = new System.Drawing.Size(130, 25);
            this.cboModel.TabIndex = 5;
            //
            this.lblEpochs.AutoSize = true;
            this.lblEpochs.BackColor = System.Drawing.Color.Transparent;
            this.lblEpochs.ForeColor = yolotest.Ui.Muted;
            this.lblEpochs.Location = new System.Drawing.Point(216, 46);
            this.lblEpochs.Name = "lblEpochs";
            this.lblEpochs.Text = "轮数";
            //
            this.numEpochs.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numEpochs.Font = yolotest.Ui.Font(9F);
            this.numEpochs.Location = new System.Drawing.Point(262, 42);
            this.numEpochs.Maximum = new decimal(new int[] { 1000, 0, 0, 0 });
            this.numEpochs.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.numEpochs.Name = "numEpochs";
            this.numEpochs.Size = new System.Drawing.Size(66, 23);
            this.numEpochs.TabIndex = 6;
            this.numEpochs.Value = new decimal(new int[] { 60, 0, 0, 0 });
            //
            this.lblBatch.AutoSize = true;
            this.lblBatch.BackColor = System.Drawing.Color.Transparent;
            this.lblBatch.ForeColor = yolotest.Ui.Muted;
            this.lblBatch.Location = new System.Drawing.Point(412, 46);
            this.lblBatch.Name = "lblBatch";
            this.lblBatch.Text = "Batch";
            //
            this.numBatch.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numBatch.Font = yolotest.Ui.Font(9F);
            this.numBatch.Location = new System.Drawing.Point(464, 42);
            this.numBatch.Maximum = new decimal(new int[] { 64, 0, 0, 0 });
            this.numBatch.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.numBatch.Name = "numBatch";
            this.numBatch.Size = new System.Drawing.Size(66, 23);
            this.numBatch.TabIndex = 7;
            this.numBatch.Value = new decimal(new int[] { 8, 0, 0, 0 });
            //
            this.lblImgsz.AutoSize = true;
            this.lblImgsz.BackColor = System.Drawing.Color.Transparent;
            this.lblImgsz.ForeColor = yolotest.Ui.Muted;
            this.lblImgsz.Location = new System.Drawing.Point(608, 46);
            this.lblImgsz.Name = "lblImgsz";
            this.lblImgsz.Text = "尺寸";
            //
            this.cboImgsz.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboImgsz.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboImgsz.Font = yolotest.Ui.Font(9F);
            this.cboImgsz.FormattingEnabled = true;
            this.cboImgsz.Items.AddRange(new object[] { "640", "960", "1280", "1920", "2560" });
            this.cboImgsz.Location = new System.Drawing.Point(648, 42);
            this.cboImgsz.Name = "cboImgsz";
            this.cboImgsz.Size = new System.Drawing.Size(78, 25);
            this.cboImgsz.TabIndex = 8;
            //
            this.lblDevice.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblDevice.AutoSize = true;
            this.lblDevice.BackColor = System.Drawing.Color.Transparent;
            this.lblDevice.ForeColor = yolotest.Ui.Muted;
            this.lblDevice.Location = new System.Drawing.Point(804, 46);
            this.lblDevice.Name = "lblDevice";
            this.lblDevice.Text = "设备";
            //
            this.cboDevice.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.cboDevice.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboDevice.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboDevice.Font = yolotest.Ui.Font(9F);
            this.cboDevice.FormattingEnabled = true;
            this.cboDevice.Items.AddRange(new object[] { "自动（推荐）", "CPU" });
            this.cboDevice.Location = new System.Drawing.Point(842, 42);
            this.cboDevice.Name = "cboDevice";
            this.cboDevice.Size = new System.Drawing.Size(210, 25);
            this.cboDevice.TabIndex = 9;
            //
            // 第二行
            //
            this.lblLr0.AutoSize = true;
            this.lblLr0.BackColor = System.Drawing.Color.Transparent;
            this.lblLr0.ForeColor = yolotest.Ui.Muted;
            this.lblLr0.Location = new System.Drawing.Point(20, 88);
            this.lblLr0.Name = "lblLr0";
            this.lblLr0.Text = "学习率";
            //
            this.numLr0.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numLr0.DecimalPlaces = 4;
            this.numLr0.Font = yolotest.Ui.Font(9F);
            this.numLr0.Increment = new decimal(new int[] { 1, 0, 0, 196608 });
            this.numLr0.Location = new System.Drawing.Point(78, 84);
            this.numLr0.Maximum = new decimal(new int[] { 1, 0, 0, 65536 });
            this.numLr0.Minimum = new decimal(new int[] { 1, 0, 0, 262144 });
            this.numLr0.Name = "numLr0";
            this.numLr0.Size = new System.Drawing.Size(80, 23);
            this.numLr0.TabIndex = 10;
            this.numLr0.Value = new decimal(new int[] { 1, 0, 0, 131072 });
            //
            this.lblWorkers.AutoSize = true;
            this.lblWorkers.BackColor = System.Drawing.Color.Transparent;
            this.lblWorkers.ForeColor = yolotest.Ui.Muted;
            this.lblWorkers.Location = new System.Drawing.Point(216, 88);
            this.lblWorkers.Name = "lblWorkers";
            this.lblWorkers.Text = "进程";
            //
            this.numWorkers.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numWorkers.Font = yolotest.Ui.Font(9F);
            this.numWorkers.Location = new System.Drawing.Point(262, 84);
            this.numWorkers.Maximum = new decimal(new int[] { 16, 0, 0, 0 });
            this.numWorkers.Name = "numWorkers";
            this.numWorkers.Size = new System.Drawing.Size(60, 23);
            this.numWorkers.TabIndex = 11;
            this.numWorkers.Value = new decimal(new int[] { 4, 0, 0, 0 });
            //
            this.lblPatience.AutoSize = true;
            this.lblPatience.BackColor = System.Drawing.Color.Transparent;
            this.lblPatience.ForeColor = yolotest.Ui.Muted;
            this.lblPatience.Location = new System.Drawing.Point(412, 88);
            this.lblPatience.Name = "lblPatience";
            this.lblPatience.Text = "早停";
            //
            this.numPatience.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numPatience.Font = yolotest.Ui.Font(9F);
            this.numPatience.Location = new System.Drawing.Point(464, 84);
            this.numPatience.Maximum = new decimal(new int[] { 100, 0, 0, 0 });
            this.numPatience.Name = "numPatience";
            this.numPatience.Size = new System.Drawing.Size(66, 23);
            this.numPatience.TabIndex = 12;
            this.numPatience.Value = new decimal(new int[] { 20, 0, 0, 0 });
            //
            this.lblOpt.AutoSize = true;
            this.lblOpt.BackColor = System.Drawing.Color.Transparent;
            this.lblOpt.ForeColor = yolotest.Ui.Muted;
            this.lblOpt.Location = new System.Drawing.Point(608, 88);
            this.lblOpt.Name = "lblOpt";
            this.lblOpt.Text = "优化器";
            //
            this.cboOptimizer.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboOptimizer.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboOptimizer.Font = yolotest.Ui.Font(9F);
            this.cboOptimizer.FormattingEnabled = true;
            this.cboOptimizer.Items.AddRange(new object[] { "auto", "SGD", "AdamW", "Adam" });
            this.cboOptimizer.Location = new System.Drawing.Point(664, 84);
            this.cboOptimizer.Name = "cboOptimizer";
            this.cboOptimizer.Size = new System.Drawing.Size(90, 25);
            this.cboOptimizer.TabIndex = 13;
            //
            this.chkCosAnneal.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.chkCosAnneal.AutoSize = true;
            this.chkCosAnneal.BackColor = System.Drawing.Color.Transparent;
            this.chkCosAnneal.ForeColor = yolotest.Ui.Text;
            this.chkCosAnneal.Location = new System.Drawing.Point(842, 86);
            this.chkCosAnneal.Name = "chkCosAnneal";
            this.chkCosAnneal.TabIndex = 14;
            this.chkCosAnneal.Text = "余弦退火";
            //
            // 第三行：模型说明 + 恢复推荐值
            //
            this.lblModelDesc.AutoEllipsis = true;
            this.lblModelDesc.BackColor = System.Drawing.Color.Transparent;
            this.lblModelDesc.Font = yolotest.Ui.Font(8F);
            this.lblModelDesc.ForeColor = yolotest.Ui.Muted;
            this.lblModelDesc.Location = new System.Drawing.Point(20, 126);
            this.lblModelDesc.Name = "lblModelDesc";
            this.lblModelDesc.Size = new System.Drawing.Size(650, 18);
            this.lblModelDesc.Text = "";
            //
            this.btnPreset.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPreset.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPreset.Location = new System.Drawing.Point(892, 120);
            this.btnPreset.Name = "btnPreset";
            this.btnPreset.Size = new System.Drawing.Size(160, 28);
            this.btnPreset.TabIndex = 15;
            this.btnPreset.Text = "按当前模型恢复推荐值";
            this.btnPreset.Click += new System.EventHandler(this.btnPreset_Click);
            //
            // 进度区
            //
            this.progressBar.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.progressBar.Location = new System.Drawing.Point(24, 416);
            this.progressBar.Name = "progressBar";
            this.progressBar.Size = new System.Drawing.Size(860, 10);
            this.progressBar.TabIndex = 2;
            //
            this.lblEpoch.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblEpoch.BackColor = System.Drawing.Color.Transparent;
            this.lblEpoch.Font = yolotest.Ui.Font(9F, System.Drawing.FontStyle.Bold);
            this.lblEpoch.ForeColor = yolotest.Ui.Text;
            this.lblEpoch.Location = new System.Drawing.Point(900, 408);
            this.lblEpoch.Name = "lblEpoch";
            this.lblEpoch.Size = new System.Drawing.Size(196, 22);
            this.lblEpoch.Text = "未开始";
            this.lblEpoch.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            this.lblEta.AutoSize = true;
            this.lblEta.BackColor = System.Drawing.Color.Transparent;
            this.lblEta.Font = yolotest.Ui.Font(8.5F);
            this.lblEta.ForeColor = yolotest.Ui.Muted;
            this.lblEta.Location = new System.Drawing.Point(24, 434);
            this.lblEta.Name = "lblEta";
            this.lblEta.Text = "选择数据集后点「开始训练」";
            //
            // cardEpochs —— 每轮指标
            //
            this.cardEpochs.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)));
            this.cardEpochs.Controls.Add(this.lblListTitle);
            this.cardEpochs.Controls.Add(this.lvEpochs);
            this.cardEpochs.Location = new System.Drawing.Point(24, 462);
            this.cardEpochs.Name = "cardEpochs";
            this.cardEpochs.Size = new System.Drawing.Size(520, 270);
            this.cardEpochs.TabIndex = 3;
            //
            this.lblListTitle.AutoSize = true;
            this.lblListTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblListTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblListTitle.ForeColor = yolotest.Ui.Text;
            this.lblListTitle.Location = new System.Drawing.Point(18, 13);
            this.lblListTitle.Name = "lblListTitle";
            this.lblListTitle.Text = "每轮指标";
            //
            this.lvEpochs.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lvEpochs.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.chEpoch,
            this.chBox,
            this.chCls,
            this.chPrec,
            this.chRec,
            this.chMap,
            this.chMap95,
            this.chSec,
            this.chEta});
            this.lvEpochs.Location = new System.Drawing.Point(12, 42);
            this.lvEpochs.Name = "lvEpochs";
            this.lvEpochs.Size = new System.Drawing.Size(496, 214);
            this.lvEpochs.TabIndex = 0;
            //
            this.chEpoch.Text = "轮";
            this.chEpoch.Width = 36;
            this.chBox.Text = "box";
            this.chBox.Width = 50;
            this.chCls.Text = "cls";
            this.chCls.Width = 50;
            this.chPrec.Text = "P";
            this.chPrec.Width = 44;
            this.chRec.Text = "R";
            this.chRec.Width = 44;
            this.chMap.Text = "mAP50";
            this.chMap.Width = 60;
            this.chMap95.Text = "mAP50-95";
            this.chMap95.Width = 76;
            this.chSec.Text = "秒";
            this.chSec.Width = 44;
            this.chEta.Text = "余分";
            this.chEta.Width = 52;
            //
            // cardLog —— 运行日志
            //
            this.cardLog.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardLog.Controls.Add(this.lblLogTitle);
            this.cardLog.Controls.Add(this.btnClearLog);
            this.cardLog.Controls.Add(this.txtLog);
            this.cardLog.Location = new System.Drawing.Point(556, 462);
            this.cardLog.Name = "cardLog";
            this.cardLog.Size = new System.Drawing.Size(540, 270);
            this.cardLog.TabIndex = 4;
            //
            this.lblLogTitle.AutoSize = true;
            this.lblLogTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblLogTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblLogTitle.ForeColor = yolotest.Ui.Text;
            this.lblLogTitle.Location = new System.Drawing.Point(18, 13);
            this.lblLogTitle.Name = "lblLogTitle";
            this.lblLogTitle.Text = "运行日志";
            //
            this.btnClearLog.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnClearLog.Kind = yolotest.UiButtonKind.Secondary;
            this.btnClearLog.Location = new System.Drawing.Point(430, 8);
            this.btnClearLog.Name = "btnClearLog";
            this.btnClearLog.Size = new System.Drawing.Size(96, 24);
            this.btnClearLog.TabIndex = 1;
            this.btnClearLog.Text = "清空日志";
            this.btnClearLog.Click += new System.EventHandler(this.btnClearLog_Click);
            //
            this.txtLog.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtLog.BackColor = System.Drawing.Color.FromArgb(250, 250, 251);
            this.txtLog.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.txtLog.Font = new System.Drawing.Font("Consolas", 9F);
            this.txtLog.ForeColor = System.Drawing.Color.FromArgb(17, 18, 20);
            this.txtLog.Location = new System.Drawing.Point(14, 42);
            this.txtLog.Multiline = true;
            this.txtLog.Name = "txtLog";
            this.txtLog.ReadOnly = true;
            this.txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtLog.Size = new System.Drawing.Size(512, 214);
            this.txtLog.TabIndex = 0;
            this.txtLog.WordWrap = false;
            //
            // 底部操作条
            //
            this.btnOpenWork.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnOpenWork.Enabled = false;
            this.btnOpenWork.Kind = yolotest.UiButtonKind.Secondary;
            this.btnOpenWork.Location = new System.Drawing.Point(334, 746);
            this.btnOpenWork.Name = "btnOpenWork";
            this.btnOpenWork.Size = new System.Drawing.Size(118, 34);
            this.btnOpenWork.TabIndex = 18;
            this.btnOpenWork.Text = "打开输出目录";
            this.btnOpenWork.Click += new System.EventHandler(this.btnOpenWork_Click);
            //
            this.btnExport.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnExport.Enabled = false;
            this.btnExport.Kind = yolotest.UiButtonKind.Secondary;
            this.btnExport.Location = new System.Drawing.Point(166, 746);
            this.btnExport.Name = "btnExport";
            this.btnExport.Size = new System.Drawing.Size(156, 34);
            this.btnExport.TabIndex = 17;
            this.btnExport.Text = "导出 ONNX / OpenVINO";
            this.btnExport.Click += new System.EventHandler(this.btnExport_Click);
            //
            this.btnDeploy.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnDeploy.Enabled = false;
            this.btnDeploy.Kind = yolotest.UiButtonKind.Secondary;
            this.btnDeploy.Location = new System.Drawing.Point(24, 746);
            this.btnDeploy.Name = "btnDeploy";
            this.btnDeploy.Size = new System.Drawing.Size(130, 34);
            this.btnDeploy.TabIndex = 16;
            this.btnDeploy.Text = "部署到检测页";
            this.btnDeploy.Click += new System.EventHandler(this.btnDeploy_Click);
            //
            this.lblResult.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblResult.AutoEllipsis = true;
            this.lblResult.BackColor = System.Drawing.Color.Transparent;
            this.lblResult.ForeColor = yolotest.Ui.Muted;
            this.lblResult.Location = new System.Drawing.Point(464, 753);
            this.lblResult.Name = "lblResult";
            this.lblResult.Size = new System.Drawing.Size(364, 20);
            this.lblResult.Text = "训练完成后可导出或部署";
            //
            this.btnStart.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.btnStart.Kind = yolotest.UiButtonKind.Primary;
            this.btnStart.Location = new System.Drawing.Point(960, 742);
            this.btnStart.Name = "btnStart";
            this.btnStart.Size = new System.Drawing.Size(136, 40);
            this.btnStart.TabIndex = 19;
            this.btnStart.Text = "开始训练";
            this.btnStart.Click += new System.EventHandler(this.btnStart_Click);
            //
            this.btnCancel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.btnCancel.Enabled = false;
            this.btnCancel.Kind = yolotest.UiButtonKind.Danger;
            this.btnCancel.Location = new System.Drawing.Point(842, 742);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(106, 40);
            this.btnCancel.TabIndex = 21;
            this.btnCancel.Text = "取消";
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            //
            // TrainerForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = yolotest.Ui.Bg;
            this.ClientSize = new System.Drawing.Size(1120, 800);
            this.Controls.Add(this.lblResult);
            this.Controls.Add(this.btnStart);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOpenWork);
            this.Controls.Add(this.btnExport);
            this.Controls.Add(this.btnDeploy);
            this.Controls.Add(this.cardLog);
            this.Controls.Add(this.cardEpochs);
            this.Controls.Add(this.lblEta);
            this.Controls.Add(this.lblEpoch);
            this.Controls.Add(this.progressBar);
            this.Controls.Add(this.cardParam);
            this.Controls.Add(this.cardData);
            this.Controls.Add(this.lblHw);
            this.Controls.Add(this.btnEnv);
            this.Controls.Add(this.lblSubtitle);
            this.Controls.Add(this.lblTitle);
            this.Font = yolotest.Ui.Font(9F);
            this.MinimumSize = new System.Drawing.Size(1136, 760);
            this.Name = "TrainerForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "YOLO 训练工具";
            this.cardData.ResumeLayout(false);
            this.cardData.PerformLayout();
            this.cardParam.ResumeLayout(false);
            this.cardParam.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.numEpochs)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numBatch)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numLr0)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numWorkers)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numPatience)).EndInit();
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
        private System.Windows.Forms.Label lblHw;
        private yolotest.UiButton btnEnv;
        private yolotest.UiCard cardData;
        private System.Windows.Forms.Label lblDataTitle;
        private System.Windows.Forms.Label lblImages;
        private yolotest.UiTextBox txtImages;
        private yolotest.UiButton btnPickImages;
        private System.Windows.Forms.Label lblLabels;
        private yolotest.UiTextBox txtLabels;
        private yolotest.UiButton btnPickLabels;
        private System.Windows.Forms.Label lblStatus;
        private yolotest.UiButton btnScan;
        private yolotest.UiCard cardParam;
        private System.Windows.Forms.Label lblParamTitle;
        private System.Windows.Forms.Label lblModel;
        private System.Windows.Forms.ComboBox cboModel;
        private System.Windows.Forms.Label lblEpochs;
        private System.Windows.Forms.NumericUpDown numEpochs;
        private System.Windows.Forms.Label lblBatch;
        private System.Windows.Forms.NumericUpDown numBatch;
        private System.Windows.Forms.Label lblImgsz;
        private System.Windows.Forms.ComboBox cboImgsz;
        private System.Windows.Forms.Label lblDevice;
        private System.Windows.Forms.ComboBox cboDevice;
        private System.Windows.Forms.Label lblLr0;
        private System.Windows.Forms.NumericUpDown numLr0;
        private System.Windows.Forms.Label lblWorkers;
        private System.Windows.Forms.NumericUpDown numWorkers;
        private System.Windows.Forms.Label lblPatience;
        private System.Windows.Forms.NumericUpDown numPatience;
        private System.Windows.Forms.Label lblOpt;
        private System.Windows.Forms.ComboBox cboOptimizer;
        private System.Windows.Forms.CheckBox chkCosAnneal;
        private System.Windows.Forms.CheckBox chkValManual;
        private System.Windows.Forms.Label lblModelDesc;
        private yolotest.UiButton btnPreset;
        private yolotest.UiProgressBar progressBar;
        private System.Windows.Forms.Label lblEpoch;
        private System.Windows.Forms.Label lblEta;
        private yolotest.UiCard cardEpochs;
        private System.Windows.Forms.Label lblListTitle;
        private yolotest.UiListView lvEpochs;
        private System.Windows.Forms.ColumnHeader chEpoch;
        private System.Windows.Forms.ColumnHeader chBox;
        private System.Windows.Forms.ColumnHeader chCls;
        private System.Windows.Forms.ColumnHeader chPrec;
        private System.Windows.Forms.ColumnHeader chRec;
        private System.Windows.Forms.ColumnHeader chMap;
        private System.Windows.Forms.ColumnHeader chMap95;
        private System.Windows.Forms.ColumnHeader chSec;
        private System.Windows.Forms.ColumnHeader chEta;
        private yolotest.UiCard cardLog;
        private System.Windows.Forms.Label lblLogTitle;
        private yolotest.UiButton btnClearLog;
        private System.Windows.Forms.TextBox txtLog;
        private yolotest.UiButton btnOpenWork;
        private yolotest.UiButton btnExport;
        private yolotest.UiButton btnDeploy;
        private System.Windows.Forms.Label lblResult;
        private yolotest.UiButton btnStart;
        private yolotest.UiButton btnCancel;
    }
}
