namespace yolotest
{
    partial class TrainerForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeTrainerExtras();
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
            this.lblHw = new System.Windows.Forms.Label();
            this.btnEnv = new yolotest.UiButton();
            this.cardData = new yolotest.UiCard();
            this.lblDataTitle = new System.Windows.Forms.Label();
            this.btnUseDataset = new yolotest.UiButton();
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
            this.btnKmodel = new yolotest.UiButton();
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
            this.lblTitle.Font = yolotest.Ui.Font(15F, System.Drawing.FontStyle.Bold);
            this.lblTitle.ForeColor = yolotest.Ui.Text;
            this.lblTitle.Location = new System.Drawing.Point(24, 10);
            this.lblTitle.Name = "lblTitle";
            this.lblTitle.Text = "步骤 3 · 训练缺陷识别模型";
            //
            this.lblSubtitle.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblSubtitle.AutoEllipsis = true;
            this.lblSubtitle.AutoSize = false;
            this.lblSubtitle.BackColor = System.Drawing.Color.Transparent;
            this.lblSubtitle.Font = yolotest.Ui.Font(8.5F);
            this.lblSubtitle.ForeColor = yolotest.Ui.Muted;
            this.lblSubtitle.Location = new System.Drawing.Point(25, 38);
            this.lblSubtitle.Name = "lblSubtitle";
            this.lblSubtitle.Size = new System.Drawing.Size(1070, 20);
            this.lblSubtitle.Text = "这一步干什么：自动读取全局数据集的「图片 + 标注」训练模型，产出最优权重 best.pt（也可临时改选其他目录，不改全局设置）。";
            //
            this.lblHw.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblHw.AutoEllipsis = true;
            this.lblHw.BackColor = System.Drawing.Color.Transparent;
            this.lblHw.Font = yolotest.Ui.Font(9F);
            this.lblHw.ForeColor = yolotest.Ui.AccentText;
            this.lblHw.Location = new System.Drawing.Point(500, 15);
            this.lblHw.Name = "lblHw";
            this.lblHw.Size = new System.Drawing.Size(474, 20);
            this.lblHw.Text = "正在连接训练服务…";
            this.lblHw.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            this.btnEnv.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnEnv.Kind = yolotest.UiButtonKind.Secondary;
            this.btnEnv.Location = new System.Drawing.Point(984, 11);
            this.btnEnv.Name = "btnEnv";
            this.btnEnv.Size = new System.Drawing.Size(112, 28);
            this.btnEnv.TabIndex = 20;
            this.btnEnv.Text = "检查运行环境";
            this.btnEnv.Click += new System.EventHandler(this.btnEnv_Click);
            //
            // cardData —— 01 数据集
            //
            this.cardData.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cardData.Controls.Add(this.lblDataTitle);
            this.cardData.Controls.Add(this.btnUseDataset);
            this.cardData.Controls.Add(this.lblImages);
            this.cardData.Controls.Add(this.txtImages);
            this.cardData.Controls.Add(this.btnPickImages);
            this.cardData.Controls.Add(this.lblLabels);
            this.cardData.Controls.Add(this.txtLabels);
            this.cardData.Controls.Add(this.btnPickLabels);
            this.cardData.Controls.Add(this.lblStatus);
            this.cardData.Controls.Add(this.btnScan);
            this.cardData.Controls.Add(this.chkValManual);
            this.cardData.Location = new System.Drawing.Point(24, 64);
            this.cardData.Name = "cardData";
            this.cardData.Size = new System.Drawing.Size(1072, 146);
            this.cardData.TabIndex = 0;
            //
            this.lblDataTitle.AutoSize = true;
            this.lblDataTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblDataTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblDataTitle.ForeColor = yolotest.Ui.Text;
            this.lblDataTitle.Location = new System.Drawing.Point(20, 12);
            this.lblDataTitle.Name = "lblDataTitle";
            this.lblDataTitle.Text = "01   训练数据集（自动同步全局数据集）";
            //
            this.btnUseDataset.Font = yolotest.Ui.Font(8F);
            this.btnUseDataset.Kind = yolotest.UiButtonKind.Secondary;
            this.btnUseDataset.Location = new System.Drawing.Point(296, 9);
            this.btnUseDataset.Name = "btnUseDataset";
            this.btnUseDataset.Size = new System.Drawing.Size(88, 24);
            this.btnUseDataset.TabIndex = 22;
            this.btnUseDataset.Text = "恢复数据集";
            this.btnUseDataset.Visible = false;
            this.btnUseDataset.Click += new System.EventHandler(this.btnUseDataset_Click);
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
            this.chkValManual.Location = new System.Drawing.Point(680, 11);
            this.chkValManual.Name = "chkValManual";
            this.chkValManual.Size = new System.Drawing.Size(376, 21);
            this.chkValManual.TabIndex = 5;
            this.chkValManual.Text = "验证集只用人工标注图（不拿伪标签当考卷，成绩更真实）";
            //
            this.lblImages.AutoSize = true;
            this.lblImages.BackColor = System.Drawing.Color.Transparent;
            this.lblImages.ForeColor = yolotest.Ui.Muted;
            this.lblImages.Location = new System.Drawing.Point(20, 44);
            this.lblImages.Name = "lblImages";
            this.lblImages.Text = "图片目录";
            //
            this.txtImages.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtImages.Location = new System.Drawing.Point(86, 38);
            this.txtImages.Name = "txtImages";
            this.txtImages.ReadOnly = true;
            this.txtImages.Size = new System.Drawing.Size(842, 30);
            this.txtImages.TabIndex = 0;
            //
            this.btnPickImages.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickImages.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickImages.Location = new System.Drawing.Point(936, 38);
            this.btnPickImages.Name = "btnPickImages";
            this.btnPickImages.Size = new System.Drawing.Size(116, 30);
            this.btnPickImages.TabIndex = 1;
            this.btnPickImages.Text = "选择图片目录";
            this.btnPickImages.Click += new System.EventHandler(this.btnPickImages_Click);
            //
            this.lblLabels.AutoSize = true;
            this.lblLabels.BackColor = System.Drawing.Color.Transparent;
            this.lblLabels.ForeColor = yolotest.Ui.Muted;
            this.lblLabels.Location = new System.Drawing.Point(20, 82);
            this.lblLabels.Name = "lblLabels";
            this.lblLabels.Text = "标注目录";
            //
            this.txtLabels.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtLabels.Location = new System.Drawing.Point(86, 76);
            this.txtLabels.Name = "txtLabels";
            this.txtLabels.ReadOnly = true;
            this.txtLabels.Size = new System.Drawing.Size(842, 30);
            this.txtLabels.TabIndex = 2;
            //
            this.btnPickLabels.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPickLabels.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPickLabels.Location = new System.Drawing.Point(936, 76);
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
            this.lblStatus.Location = new System.Drawing.Point(20, 116);
            this.lblStatus.Name = "lblStatus";
            this.lblStatus.Size = new System.Drawing.Size(900, 18);
            this.lblStatus.Text = "尚未设置数据集：请先点击顶部「选择数据集」或「迁移旧目录」";
            //
            this.btnScan.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnScan.Kind = yolotest.UiButtonKind.Secondary;
            this.btnScan.Location = new System.Drawing.Point(936, 111);
            this.btnScan.Name = "btnScan";
            this.btnScan.Size = new System.Drawing.Size(116, 26);
            this.btnScan.TabIndex = 4;
            this.btnScan.Text = "检查数据集";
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
            this.cardParam.Location = new System.Drawing.Point(24, 218);
            this.cardParam.Name = "cardParam";
            this.cardParam.Size = new System.Drawing.Size(1072, 156);
            this.cardParam.TabIndex = 1;
            //
            this.lblParamTitle.AutoSize = true;
            this.lblParamTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblParamTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblParamTitle.ForeColor = yolotest.Ui.Text;
            this.lblParamTitle.Location = new System.Drawing.Point(20, 12);
            this.lblParamTitle.Name = "lblParamTitle";
            this.lblParamTitle.Text = "02   训练参数（新手保持推荐值即可，鼠标悬停各项看说明）";
            //
            // 第一行
            //
            this.lblModel.AutoSize = true;
            this.lblModel.BackColor = System.Drawing.Color.Transparent;
            this.lblModel.ForeColor = yolotest.Ui.Muted;
            this.lblModel.Location = new System.Drawing.Point(20, 44);
            this.lblModel.Name = "lblModel";
            this.lblModel.Text = "模型";
            //
            this.cboModel.BackColor = yolotest.Ui.InputBg;
            this.cboModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboModel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboModel.Font = yolotest.Ui.Font(9F);
            this.cboModel.ForeColor = yolotest.Ui.Text;
            this.cboModel.FormattingEnabled = true;
            this.cboModel.Items.AddRange(new object[] { "yolov8n", "yolov8s", "yolov8m", "yolov8l", "yolov8x", "yolo11n", "yolo11s", "yolo11m", "yolo11l", "yolo11x", "yolo26n", "yolo26s", "yolo26m", "yolo26l", "yolo26x" });
            this.cboModel.Location = new System.Drawing.Point(74, 40);
            this.cboModel.Name = "cboModel";
            this.cboModel.Size = new System.Drawing.Size(124, 25);
            this.cboModel.TabIndex = 5;
            //
            this.lblEpochs.AutoSize = true;
            this.lblEpochs.BackColor = System.Drawing.Color.Transparent;
            this.lblEpochs.ForeColor = yolotest.Ui.Muted;
            this.lblEpochs.Location = new System.Drawing.Point(216, 44);
            this.lblEpochs.Name = "lblEpochs";
            this.lblEpochs.Text = "轮数";
            //
            this.numEpochs.BackColor = yolotest.Ui.InputBg;
            this.numEpochs.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numEpochs.Font = yolotest.Ui.Font(9F);
            this.numEpochs.ForeColor = yolotest.Ui.Text;
            this.numEpochs.Location = new System.Drawing.Point(262, 41);
            this.numEpochs.Maximum = new decimal(new int[] { 1000, 0, 0, 0 });
            this.numEpochs.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.numEpochs.Name = "numEpochs";
            this.numEpochs.Size = new System.Drawing.Size(68, 23);
            this.numEpochs.TabIndex = 6;
            this.numEpochs.Value = new decimal(new int[] { 60, 0, 0, 0 });
            //
            this.lblBatch.AutoSize = true;
            this.lblBatch.BackColor = System.Drawing.Color.Transparent;
            this.lblBatch.ForeColor = yolotest.Ui.Muted;
            this.lblBatch.Location = new System.Drawing.Point(408, 44);
            this.lblBatch.Name = "lblBatch";
            this.lblBatch.Text = "Batch";
            //
            this.numBatch.BackColor = yolotest.Ui.InputBg;
            this.numBatch.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numBatch.Font = yolotest.Ui.Font(9F);
            this.numBatch.ForeColor = yolotest.Ui.Text;
            this.numBatch.Location = new System.Drawing.Point(464, 41);
            this.numBatch.Maximum = new decimal(new int[] { 64, 0, 0, 0 });
            this.numBatch.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.numBatch.Name = "numBatch";
            this.numBatch.Size = new System.Drawing.Size(68, 23);
            this.numBatch.TabIndex = 7;
            this.numBatch.Value = new decimal(new int[] { 8, 0, 0, 0 });
            //
            this.lblImgsz.AutoSize = true;
            this.lblImgsz.BackColor = System.Drawing.Color.Transparent;
            this.lblImgsz.ForeColor = yolotest.Ui.Muted;
            this.lblImgsz.Location = new System.Drawing.Point(604, 44);
            this.lblImgsz.Name = "lblImgsz";
            this.lblImgsz.Text = "尺寸";
            //
            this.cboImgsz.BackColor = yolotest.Ui.InputBg;
            this.cboImgsz.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboImgsz.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboImgsz.Font = yolotest.Ui.Font(9F);
            this.cboImgsz.ForeColor = yolotest.Ui.Text;
            this.cboImgsz.FormattingEnabled = true;
            this.cboImgsz.Items.AddRange(new object[] { "320", "640", "960", "1280", "1920", "2560" });
            this.cboImgsz.Location = new System.Drawing.Point(660, 40);
            this.cboImgsz.Name = "cboImgsz";
            this.cboImgsz.Size = new System.Drawing.Size(92, 25);
            this.cboImgsz.TabIndex = 8;
            //
            this.lblDevice.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblDevice.AutoSize = true;
            this.lblDevice.BackColor = System.Drawing.Color.Transparent;
            this.lblDevice.ForeColor = yolotest.Ui.Muted;
            this.lblDevice.Location = new System.Drawing.Point(804, 44);
            this.lblDevice.Name = "lblDevice";
            this.lblDevice.Text = "设备";
            //
            this.cboDevice.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.cboDevice.BackColor = yolotest.Ui.InputBg;
            this.cboDevice.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboDevice.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboDevice.Font = yolotest.Ui.Font(9F);
            this.cboDevice.ForeColor = yolotest.Ui.Text;
            this.cboDevice.FormattingEnabled = true;
            this.cboDevice.Items.AddRange(new object[] { "自动（推荐）", "CPU" });
            this.cboDevice.Location = new System.Drawing.Point(842, 40);
            this.cboDevice.Name = "cboDevice";
            this.cboDevice.Size = new System.Drawing.Size(210, 25);
            this.cboDevice.TabIndex = 9;
            //
            // 第二行
            //
            this.lblLr0.AutoSize = true;
            this.lblLr0.BackColor = System.Drawing.Color.Transparent;
            this.lblLr0.ForeColor = yolotest.Ui.Muted;
            this.lblLr0.Location = new System.Drawing.Point(20, 86);
            this.lblLr0.Name = "lblLr0";
            this.lblLr0.Text = "学习率";
            //
            this.numLr0.BackColor = yolotest.Ui.InputBg;
            this.numLr0.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numLr0.DecimalPlaces = 4;
            this.numLr0.Font = yolotest.Ui.Font(9F);
            this.numLr0.ForeColor = yolotest.Ui.Text;
            this.numLr0.Increment = new decimal(new int[] { 1, 0, 0, 196608 });
            this.numLr0.Location = new System.Drawing.Point(74, 83);
            this.numLr0.Maximum = new decimal(new int[] { 1, 0, 0, 65536 });
            this.numLr0.Minimum = new decimal(new int[] { 1, 0, 0, 262144 });
            this.numLr0.Name = "numLr0";
            this.numLr0.Size = new System.Drawing.Size(84, 23);
            this.numLr0.TabIndex = 10;
            this.numLr0.Value = new decimal(new int[] { 1, 0, 0, 131072 });
            //
            this.lblWorkers.AutoSize = true;
            this.lblWorkers.BackColor = System.Drawing.Color.Transparent;
            this.lblWorkers.ForeColor = yolotest.Ui.Muted;
            this.lblWorkers.Location = new System.Drawing.Point(216, 86);
            this.lblWorkers.Name = "lblWorkers";
            this.lblWorkers.Text = "进程";
            //
            this.numWorkers.BackColor = yolotest.Ui.InputBg;
            this.numWorkers.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numWorkers.Font = yolotest.Ui.Font(9F);
            this.numWorkers.ForeColor = yolotest.Ui.Text;
            this.numWorkers.Location = new System.Drawing.Point(262, 83);
            this.numWorkers.Maximum = new decimal(new int[] { 16, 0, 0, 0 });
            this.numWorkers.Name = "numWorkers";
            this.numWorkers.Size = new System.Drawing.Size(68, 23);
            this.numWorkers.TabIndex = 11;
            this.numWorkers.Value = new decimal(new int[] { 4, 0, 0, 0 });
            //
            this.lblPatience.AutoSize = true;
            this.lblPatience.BackColor = System.Drawing.Color.Transparent;
            this.lblPatience.ForeColor = yolotest.Ui.Muted;
            this.lblPatience.Location = new System.Drawing.Point(408, 86);
            this.lblPatience.Name = "lblPatience";
            this.lblPatience.Text = "早停";
            //
            this.numPatience.BackColor = yolotest.Ui.InputBg;
            this.numPatience.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.numPatience.Font = yolotest.Ui.Font(9F);
            this.numPatience.ForeColor = yolotest.Ui.Text;
            this.numPatience.Location = new System.Drawing.Point(464, 83);
            this.numPatience.Maximum = new decimal(new int[] { 100, 0, 0, 0 });
            this.numPatience.Name = "numPatience";
            this.numPatience.Size = new System.Drawing.Size(68, 23);
            this.numPatience.TabIndex = 12;
            this.numPatience.Value = new decimal(new int[] { 20, 0, 0, 0 });
            //
            this.lblOpt.AutoSize = true;
            this.lblOpt.BackColor = System.Drawing.Color.Transparent;
            this.lblOpt.ForeColor = yolotest.Ui.Muted;
            this.lblOpt.Location = new System.Drawing.Point(604, 86);
            this.lblOpt.Name = "lblOpt";
            this.lblOpt.Text = "优化器";
            //
            this.cboOptimizer.BackColor = yolotest.Ui.InputBg;
            this.cboOptimizer.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboOptimizer.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.cboOptimizer.Font = yolotest.Ui.Font(9F);
            this.cboOptimizer.ForeColor = yolotest.Ui.Text;
            this.cboOptimizer.FormattingEnabled = true;
            this.cboOptimizer.Items.AddRange(new object[] { "auto", "SGD", "AdamW", "Adam" });
            this.cboOptimizer.Location = new System.Drawing.Point(660, 82);
            this.cboOptimizer.Name = "cboOptimizer";
            this.cboOptimizer.Size = new System.Drawing.Size(92, 25);
            this.cboOptimizer.TabIndex = 13;
            //
            this.chkCosAnneal.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.chkCosAnneal.AutoSize = true;
            this.chkCosAnneal.BackColor = System.Drawing.Color.Transparent;
            this.chkCosAnneal.ForeColor = yolotest.Ui.TextSecondary;
            this.chkCosAnneal.Location = new System.Drawing.Point(842, 85);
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
            this.lblModelDesc.Location = new System.Drawing.Point(20, 124);
            this.lblModelDesc.Name = "lblModelDesc";
            this.lblModelDesc.Size = new System.Drawing.Size(650, 18);
            this.lblModelDesc.Text = "";
            //
            this.btnPreset.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnPreset.Kind = yolotest.UiButtonKind.Secondary;
            this.btnPreset.Location = new System.Drawing.Point(892, 118);
            this.btnPreset.Name = "btnPreset";
            this.btnPreset.Size = new System.Drawing.Size(160, 28);
            this.btnPreset.TabIndex = 15;
            this.btnPreset.Text = "恢复硬件推荐参数";
            this.btnPreset.Click += new System.EventHandler(this.btnPreset_Click);
            //
            // 进度区
            //
            this.progressBar.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.progressBar.Location = new System.Drawing.Point(24, 386);
            this.progressBar.Name = "progressBar";
            this.progressBar.Size = new System.Drawing.Size(860, 8);
            this.progressBar.TabIndex = 2;
            //
            this.lblEpoch.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblEpoch.BackColor = System.Drawing.Color.Transparent;
            this.lblEpoch.Font = yolotest.Ui.Font(9F, System.Drawing.FontStyle.Bold);
            this.lblEpoch.ForeColor = yolotest.Ui.Text;
            this.lblEpoch.Location = new System.Drawing.Point(900, 379);
            this.lblEpoch.Name = "lblEpoch";
            this.lblEpoch.Size = new System.Drawing.Size(196, 22);
            this.lblEpoch.Text = "未开始";
            this.lblEpoch.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            this.lblEta.AutoSize = true;
            this.lblEta.BackColor = System.Drawing.Color.Transparent;
            this.lblEta.Font = yolotest.Ui.Font(8.5F);
            this.lblEta.ForeColor = yolotest.Ui.Muted;
            this.lblEta.Location = new System.Drawing.Point(24, 402);
            this.lblEta.Name = "lblEta";
            this.lblEta.Text = "下一步：确认数据集配对通过 → 保持推荐参数 → 点右下角「开始训练模型」（产出最优权重 best.pt）";
            //
            // cardEpochs —— 每轮指标（由 LayoutBottomCards 按 48%/52% 响应分配）
            //
            this.cardEpochs.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)));
            this.cardEpochs.Controls.Add(this.lblListTitle);
            this.cardEpochs.Controls.Add(this.lvEpochs);
            this.cardEpochs.Location = new System.Drawing.Point(24, 428);
            this.cardEpochs.Name = "cardEpochs";
            this.cardEpochs.Size = new System.Drawing.Size(510, 284);
            this.cardEpochs.TabIndex = 3;
            //
            this.lblListTitle.AutoSize = true;
            this.lblListTitle.BackColor = System.Drawing.Color.Transparent;
            this.lblListTitle.Font = yolotest.Ui.Font(10F, System.Drawing.FontStyle.Bold);
            this.lblListTitle.ForeColor = yolotest.Ui.Text;
            this.lblListTitle.Location = new System.Drawing.Point(18, 13);
            this.lblListTitle.Name = "lblListTitle";
            this.lblListTitle.Text = "每轮考试指标（mAP50 越高越准）";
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
            this.lvEpochs.Size = new System.Drawing.Size(486, 248);
            this.lvEpochs.TabIndex = 0;
            //
            this.chEpoch.Text = "轮";
            this.chEpoch.Width = 36;
            this.chBox.Text = "框损";
            this.chBox.Width = 50;
            this.chCls.Text = "类损";
            this.chCls.Width = 50;
            this.chPrec.Text = "查准P";
            this.chPrec.Width = 48;
            this.chRec.Text = "查全R";
            this.chRec.Width = 48;
            this.chMap.Text = "mAP50";
            this.chMap.Width = 60;
            this.chMap95.Text = "mAP95";
            this.chMap95.Width = 66;
            this.chSec.Text = "耗时s";
            this.chSec.Width = 48;
            this.chEta.Text = "余分";
            this.chEta.Width = 52;
            //
            // cardLog —— 运行日志
            //
            this.cardLog.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)));
            this.cardLog.Controls.Add(this.lblLogTitle);
            this.cardLog.Controls.Add(this.btnClearLog);
            this.cardLog.Controls.Add(this.txtLog);
            this.cardLog.Location = new System.Drawing.Point(546, 428);
            this.cardLog.Name = "cardLog";
            this.cardLog.Size = new System.Drawing.Size(550, 304);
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
            this.btnClearLog.Location = new System.Drawing.Point(440, 10);
            this.btnClearLog.Name = "btnClearLog";
            this.btnClearLog.Size = new System.Drawing.Size(96, 24);
            this.btnClearLog.TabIndex = 1;
            this.btnClearLog.Text = "清空日志";
            this.btnClearLog.Click += new System.EventHandler(this.btnClearLog_Click);
            //
            this.txtLog.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtLog.BackColor = yolotest.Ui.InputBg;
            this.txtLog.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.txtLog.Font = yolotest.Ui.MonoFont(9F);
            this.txtLog.ForeColor = yolotest.Ui.TextSecondary;
            this.txtLog.Location = new System.Drawing.Point(14, 42);
            this.txtLog.Multiline = true;
            this.txtLog.Name = "txtLog";
            this.txtLog.ReadOnly = true;
            this.txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtLog.Size = new System.Drawing.Size(522, 248);
            this.txtLog.TabIndex = 0;
            this.txtLog.WordWrap = false;
            //
            // 底部操作条（状态/自动部署独立成行 + 按钮行统一 36px 高度与 8px 间距，1120×780 与 1260×840 零重叠）
            //
            this.btnOpenWork.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnOpenWork.Enabled = false;
            this.btnOpenWork.Kind = yolotest.UiButtonKind.Secondary;
            this.btnOpenWork.Location = new System.Drawing.Point(330, 748);
            this.btnOpenWork.Name = "btnOpenWork";
            this.btnOpenWork.Size = new System.Drawing.Size(118, 36);
            this.btnOpenWork.TabIndex = 18;
            this.btnOpenWork.Text = "打开输出目录";
            this.btnOpenWork.Click += new System.EventHandler(this.btnOpenWork_Click);
            //
            this.btnExport.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnExport.Enabled = false;
            this.btnExport.Kind = yolotest.UiButtonKind.Secondary;
            this.btnExport.Location = new System.Drawing.Point(162, 748);
            this.btnExport.Name = "btnExport";
            this.btnExport.Size = new System.Drawing.Size(160, 36);
            this.btnExport.TabIndex = 17;
            this.btnExport.Text = "导出 ONNX / OpenVINO";
            this.btnExport.Click += new System.EventHandler(this.btnExport_Click);
            //
            this.btnDeploy.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnDeploy.Enabled = false;
            this.btnDeploy.Kind = yolotest.UiButtonKind.Secondary;
            this.btnDeploy.Location = new System.Drawing.Point(24, 748);
            this.btnDeploy.Name = "btnDeploy";
            this.btnDeploy.Size = new System.Drawing.Size(130, 36);
            this.btnDeploy.TabIndex = 16;
            this.btnDeploy.Text = "部署到检测页";
            this.btnDeploy.Click += new System.EventHandler(this.btnDeploy_Click);
            //
            this.btnKmodel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnKmodel.Enabled = false;
            this.btnKmodel.Kind = yolotest.UiButtonKind.Secondary;
            this.btnKmodel.Location = new System.Drawing.Point(456, 748);
            this.btnKmodel.Name = "btnKmodel";
            this.btnKmodel.Size = new System.Drawing.Size(168, 36);
            this.btnKmodel.TabIndex = 22;
            this.btnKmodel.Text = "生成 K230 kmodel";
            this.btnKmodel.Click += new System.EventHandler(this.btnKmodel_Click);
            //
            this.lblResult.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblResult.AutoEllipsis = true;
            this.lblResult.BackColor = System.Drawing.Color.Transparent;
            this.lblResult.ForeColor = yolotest.Ui.Muted;
            this.lblResult.Location = new System.Drawing.Point(232, 721);
            this.lblResult.Name = "lblResult";
            this.lblResult.Size = new System.Drawing.Size(864, 20);
            this.lblResult.Text = "训练完成后自动保存最佳权重 best.pt，勾选左侧即可自动部署（带旧权重备份与防退化保护）";
            //
            this.btnStart.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.btnStart.Font = yolotest.Ui.Font(9F, System.Drawing.FontStyle.Bold);
            this.btnStart.Kind = yolotest.UiButtonKind.Primary;
            this.btnStart.Location = new System.Drawing.Point(958, 748);
            this.btnStart.Name = "btnStart";
            this.btnStart.Size = new System.Drawing.Size(138, 36);
            this.btnStart.TabIndex = 19;
            this.btnStart.Text = "开始训练模型";
            this.btnStart.Click += new System.EventHandler(this.btnStart_Click);
            //
            this.btnCancel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.btnCancel.Enabled = false;
            this.btnCancel.Kind = yolotest.UiButtonKind.Danger;
            this.btnCancel.Location = new System.Drawing.Point(846, 748);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(104, 36);
            this.btnCancel.TabIndex = 21;
            this.btnCancel.Text = "停止训练";
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            //
            // TrainerForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = yolotest.Ui.Bg;
            this.ForeColor = yolotest.Ui.Text;
            this.ClientSize = new System.Drawing.Size(1120, 800);
            this.Controls.Add(this.lblResult);
            this.Controls.Add(this.btnStart);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOpenWork);
            this.Controls.Add(this.btnExport);
            this.Controls.Add(this.btnDeploy);
            this.Controls.Add(this.btnKmodel);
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
        private yolotest.UiButton btnUseDataset;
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
        private yolotest.UiButton btnKmodel;
        private System.Windows.Forms.Label lblResult;
        private yolotest.UiButton btnStart;
        private yolotest.UiButton btnCancel;
    }
}
