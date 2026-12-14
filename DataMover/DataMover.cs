// C 盘用户数据迁移工具 —— 把当前用户在 C 盘的数据迁到其他分区，原位置留目录联接(Junction)。
// 兼容 C# 5 / .NET Framework 4.x，用系统自带 csc 即可编译。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace DataMover
{
    class Item
    {
        public string Path;      // C 盘原路径
        public string Rel;       // 相对用户目录的显示路径
        public long Bytes;
        public bool Linked;      // 已迁移(原位置是联接，且目标里有数据)
        public bool Risky;
        public string NoteZh, NoteEn;
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    class MainForm : Form
    {
        // 绝不处理的目录: 系统/Windows 自管、UWP 沙盒、临时、同步盘
        static readonly HashSet<string> SkipTop = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "AppData","OneDrive","Application Data","Local Settings","Cookies","NetHood","PrintHood",
            "Recent","SendTo","Start Menu","Templates","My Documents" };
        static readonly HashSet<string> SkipApp = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Microsoft","Packages","Temp","Comms","ConnectedDevices","PlaceholderTileLogoFolder",
            "Publishers","VirtualStore","TileDataLayer","D3DSCache" };
        // 可以列出但默认不建议勾选的目录
        static readonly Dictionary<string, string> RiskyNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { ".claude", "Claude Code 配置，运行中的会话占用|Claude Code config; in use by the running session" },
            { "AMD", "显卡驱动相关，不建议|GPU driver related; not recommended" },
            { "comgr", "显卡驱动着色器缓存，不建议|GPU driver shader cache; not recommended" },
            { "NVIDIA", "显卡驱动相关，不建议|GPU driver related; not recommended" },
            { "Package Cache", "安装器缓存，不建议|Installer cache; not recommended" },
            { "Roblox", "反作弊可能不兼容联接|Anti-cheat may not work with junctions" } };

        TextBox txtTarget, txtFilter, txtLog;
        NumericUpDown numMin;
        Button btnBrowse, btnScan, btnPick, btnAll, btnNone, btnMigrate, btnRestore, btnStop;
        ListView lv;
        Label lblSum, lblStatus, lblTarget, lblMin, lblPick;
        Button btnLang;
        // 默认语言: 系统界面语言为中文则中文，否则英文；可用右上角按钮切换
        static bool En = !System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        const string Version = "1.1.0";
        static string L(string zh, string en) { return En ? en : zh; }
        List<Item> lastItems = new List<Item>();
        bool opIsCopy;
        ProgressBar pb;
        System.Windows.Forms.Timer timer;
        volatile bool busy, stop;
        bool updating;

        // 进度状态: 工作线程写，界面定时器读
        volatile string progText = "";
        volatile int progPermille;
        // 迁移/还原的整体进度
        int opIndex, opCount;
        long opTotal, opDone;
        string opName = "", opPhase = "", opVerb = "";
        Stopwatch opSw = new Stopwatch();
        long opCopiedAll;     // 本次累计已复制字节(算速度用)

        public MainForm()
        {
            Text = "C 盘数据迁移工具";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1020, 720);
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;

            // ---- 顶部 ----
            Panel top = new Panel { Dock = DockStyle.Top, Height = 80 };
            lblTarget = new Label { Left = 12, Top = 15, AutoSize = true }; top.Controls.Add(lblTarget);
            txtTarget = new TextBox { Left = 110, Top = 11, Width = 430, Text = @"E:\UserData" };
            btnBrowse = new Button { Text = "浏览...", Left = 548, Top = 9, Width = 70, Height = 27 };
            lblMin = new Label { Left = 640, Top = 15, AutoSize = true }; top.Controls.Add(lblMin);
            numMin = new NumericUpDown { Left = 735, Top = 11, Width = 70, Minimum = 0, Maximum = 100000, Value = 20 };
            btnScan = new Button { Text = "重新扫描", Left = 825, Top = 8, Width = 95, Height = 29 };
            lblPick = new Label { Left = 12, Top = 50, AutoSize = true }; top.Controls.Add(lblPick);
            txtFilter = new TextBox { Left = 110, Top = 46, Width = 300 };
            btnPick = new Button { Text = "勾选匹配项", Left = 418, Top = 44, Width = 125, Height = 27 };
            btnAll = new Button { Text = "勾选全部(未迁移)", Left = 551, Top = 44, Width = 165, Height = 27 };
            btnNone = new Button { Text = "清除勾选", Left = 724, Top = 44, Width = 100, Height = 27 };
            btnLang = new Button { Left = 928, Top = 8, Width = 80, Height = 29 };
            top.Controls.AddRange(new Control[] { txtTarget, btnBrowse, numMin, btnScan, txtFilter, btnPick, btnAll, btnNone, btnLang });

            // ---- 列表 ----
            lv = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, GridLines = true };
            lv.Columns.Add("位置(相对用户目录)", 380);
            lv.Columns.Add("大小", 90, HorizontalAlignment.Right);
            lv.Columns.Add("状态", 80);
            lv.Columns.Add("备注", 380);

            // ---- 底部 ----
            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 290 };
            Panel strip = new Panel { Dock = DockStyle.Top, Height = 94 };
            btnMigrate = new Button { Text = "迁移所选 →", Left = 12, Top = 8, Width = 160, Height = 31 };
            btnRestore = new Button { Text = "← 还原所选", Left = 180, Top = 8, Width = 160, Height = 31 };
            btnStop = new Button { Text = "停止", Left = 348, Top = 8, Width = 70, Height = 31, Enabled = false };
            lblSum = new Label { Left = 436, Top = 16, AutoSize = true, Text = "" };
            lblStatus = new Label { Left = 12, Top = 48, Width = 990, Height = 18, AutoEllipsis = true, Text = "就绪", Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            pb = new ProgressBar { Left = 12, Top = 70, Width = 990, Height = 18, Minimum = 0, Maximum = 1000, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            strip.Controls.AddRange(new Control[] { btnMigrate, btnRestore, btnStop, lblSum, lblStatus, pb });
            timer = new System.Windows.Forms.Timer { Interval = 200 };
            timer.Tick += delegate { ShowProgress(); };
            txtLog = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White };
            bottom.Controls.Add(txtLog);
            bottom.Controls.Add(strip);

            Controls.Add(lv);
            Controls.Add(bottom);
            Controls.Add(top);

            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = L("选择迁移目标目录(建议放在固定内置盘)", "Choose the target folder (a fixed internal drive is recommended)");
                    if (d.ShowDialog(this) == DialogResult.OK) txtTarget.Text = d.SelectedPath;
                }
            };
            btnScan.Click += delegate { StartScan(); };
            btnPick.Click += delegate { PickByName(); };
            btnAll.Click += delegate { SetChecks(delegate(Item it) { return !it.Linked && !it.Risky; }); };
            btnNone.Click += delegate { SetChecks(delegate(Item it) { return false; }); };
            btnMigrate.Click += delegate { StartOps(false); };
            btnRestore.Click += delegate { StartOps(true); };
            btnStop.Click += delegate { stop = true; Log(L("将在当前项目处理完后停止...", "Will stop after the current item finishes...")); };
            lv.ItemChecked += delegate { if (!updating) UpdateSum(); };
            btnLang.Click += delegate { En = !En; ApplyLang(); };
            ApplyLang();
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (busy)
                {
                    MessageBox.Show(this, L("正在执行任务，请等待完成或点击\"停止\"后再关闭，否则可能留下半份复制。", "A task is running. Wait for it to finish or click \"Stop\" before closing, otherwise a half-copied folder may be left behind."), Text);
                    e.Cancel = true;
                }
            };
            Shown += delegate
            {
                Log(L("提示：迁移前请先退出相关软件(浏览器/IM/IDE/网盘等)。被占用的目录会被自动跳过，退出软件后可重试。", "Tip: quit related apps (browsers/IM/IDEs/cloud drives) before migrating. Folders in use are skipped automatically; retry after quitting the app."));
                StartScan();
            };
        }

        void ApplyLang()
        {
            Text = L("C 盘数据迁移工具", "Drive C Data Migrator") + " v" + Version;
            lblTarget.Text = L("迁移目标目录:", "Target folder:");
            btnBrowse.Text = L("浏览...", "Browse...");
            lblMin.Text = L("最小体积(MB):", "Min size (MB):");
            btnScan.Text = L("重新扫描", "Rescan");
            lblPick.Text = L("按名称勾选:", "Select by name:");
            btnPick.Text = L("勾选匹配项", "Check matches");
            btnAll.Text = L("勾选全部(未迁移)", "Check all (unmigrated)");
            btnNone.Text = L("清除勾选", "Clear checks");
            btnMigrate.Text = L("迁移所选 →", "Migrate selected →");
            btnRestore.Text = L("← 还原所选", "← Restore selected");
            btnStop.Text = L("停止", "Stop");
            btnLang.Text = En ? "中文" : "English";
            lv.Columns[0].Text = L("位置(相对用户目录)", "Location (relative to profile)");
            lv.Columns[1].Text = L("大小", "Size");
            lv.Columns[2].Text = L("状态", "Status");
            lv.Columns[3].Text = L("备注", "Note");
            if (!busy) { progText = L("就绪", "Ready"); ShowProgress(); }
            FillList();
        }

        // 按 lastItems 重新渲染列表(切换语言时保留勾选)
        void FillList()
        {
            HashSet<Item> chk = new HashSet<Item>();
            foreach (ListViewItem x in lv.CheckedItems) chk.Add((Item)x.Tag);
            updating = true;
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (Item it in lastItems)
            {
                ListViewItem li = new ListViewItem(it.Rel);
                li.SubItems.Add(FmtSize(it.Bytes));
                li.SubItems.Add(it.Linked ? L("已迁移", "Migrated") : L("未迁移", "Not migrated"));
                li.SubItems.Add(it.Linked ? L("数据在目标目录，可还原", "Data is in the target folder; can be restored") : L(it.NoteZh, it.NoteEn));
                li.Tag = it;
                if (it.Linked) li.ForeColor = Color.Green;
                else if (it.Risky) li.ForeColor = Color.DarkOrange;
                li.Checked = chk.Contains(it);
                lv.Items.Add(li);
            }
            lv.EndUpdate();
            updating = false;
            UpdateSum();
        }

        // ============ UI 辅助 ============
        void Log(string s)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action<string>(Log), s); } catch { } return; }
            txtLog.AppendText(DateTime.Now.ToString("HH:mm:ss ") + s + "\r\n");
        }

        void SetBusy(bool b)
        {
            busy = b;
            Control[] cs = { btnScan, btnMigrate, btnRestore, btnAll, btnNone, btnPick, btnBrowse, txtTarget, numMin };
            foreach (Control c in cs) c.Enabled = !b;
            btnStop.Enabled = false;     // 仅迁移/还原时可用，扫描不可中止
            timer.Enabled = b;
            if (b) { progText = L("准备中...", "Preparing..."); progPermille = 0; }
            ShowProgress();
        }

        void ShowProgress()
        {
            lblStatus.Text = progText;
            int v = progPermille;
            pb.Value = v < 0 ? 0 : (v > 1000 ? 1000 : v);
        }

        // 迁移/还原过程中刷新整体进度文字: itemCopied = 当前项已复制字节
        void RefreshOpProgress(long itemCopied, long itemBytes)
        {
            if (itemCopied > itemBytes) itemCopied = itemBytes;
            long done = opDone + itemCopied;
            progPermille = opTotal > 0 ? (int)(done * 1000 / opTotal) : 0;
            double sec = opSw.Elapsed.TotalSeconds;
            long copiedNow = opCopiedAll + itemCopied;
            string speed = "", eta = "";
            if (sec > 2 && copiedNow > 0 && opIsCopy)
            {
                double bps = copiedNow / sec;
                speed = " · " + FmtSize((long)bps) + "/s";
                double left = (opTotal - done) / bps;
                eta = L(" · 剩余约 ", " · ETA ") + FmtTime(left);
            }
            progText = string.Format("[{0}/{1}] {2}{3}: {4}  —  {5} / {6} ({7}%){8}{9}",
                opIndex, opCount, opVerb, opPhase, opName, FmtSize(done), FmtSize(opTotal),
                progPermille / 10, speed, eta);
        }

        static string FmtTime(double sec)
        {
            if (sec < 60) return ((int)sec + 1) + L(" 秒", " s");
            if (sec < 3600) return ((int)(sec / 60)) + L(" 分 ", " min ") + ((int)sec % 60) + L(" 秒", " s");
            return ((int)(sec / 3600)) + L(" 时 ", " h ") + ((int)(sec % 3600 / 60)) + L(" 分", " min");
        }

        static string FmtSize(long b)
        {
            if (b >= 1L << 30) return (b / 1073741824.0).ToString("0.00") + " GB";
            return (b / 1048576.0).ToString("0") + " MB";
        }

        void UpdateSum()
        {
            long bytes = 0; int n = 0, linked = 0;
            foreach (ListViewItem li in lv.CheckedItems)
            {
                Item it = (Item)li.Tag; n++;
                if (it.Linked) linked++; else bytes += it.Bytes;
            }
            lblSum.Text = string.Format(L("共 {0} 项，已勾选 {1} 项(待迁移 {2} 项，约 {3}；待还原 {4} 项)", "{0} items, {1} checked ({2} to migrate, ~{3}; {4} to restore)"),
                lv.Items.Count, n, n - linked, FmtSize(bytes), linked);
        }

        void SetChecks(Func<Item, bool> pred)
        {
            updating = true;
            foreach (ListViewItem li in lv.Items) li.Checked = pred((Item)li.Tag);
            updating = false;
            UpdateSum();
        }

        void PickByName()
        {
            string[] toks = txtFilter.Text.Split(new[] { ' ', ',', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries);
            if (toks.Length == 0) { MessageBox.Show(this, L("请输入名称关键字，支持通配符 *，多个用空格或逗号分隔。\n例如: devin codex antigravity*", "Enter name keywords. Wildcard * is supported; separate several with spaces or commas.\nExample: devin codex antigravity*"), Text); return; }
            List<Regex> rx = toks.Select(t => new Regex("^" + Regex.Escape(t).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase)).ToList();
            // 先尝试精确/通配匹配目录名；没有通配符时也做"包含"匹配
            int hit = 0;
            updating = true;
            foreach (ListViewItem li in lv.Items)
            {
                Item it = (Item)li.Tag;
                if (it.Linked) continue;
                string leaf = Path.GetFileName(it.Path);
                bool m = false;
                for (int i = 0; i < toks.Length; i++)
                {
                    if (rx[i].IsMatch(leaf) || (toks[i].IndexOfAny(new[] { '*', '?' }) < 0 && leaf.IndexOf(toks[i], StringComparison.OrdinalIgnoreCase) >= 0)) { m = true; break; }
                }
                if (m) { li.Checked = true; hit++; }
            }
            updating = false;
            UpdateSum();
            Log(string.Format(L("按名称勾选，命中 {0} 项", "Selected by name: {0} matched"), hit));
        }

        // ============ 扫描 ============
        void StartScan()
        {
            if (busy) return;
            string target = txtTarget.Text.Trim();
            int minMB = (int)numMin.Value;
            SetBusy(true);
            Log(L("正在扫描 C 盘用户数据...", "Scanning user data on drive C..."));
            new Thread(delegate()
            {
                List<Item> items = new List<Item>();
                try
                {
                    string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    List<string> dirs = new List<string>();
                    foreach (string d in SafeDirs(user))
                        if (!SkipTop.Contains(Path.GetFileName(d))) dirs.Add(d);
                    foreach (string sub in new[] { "Local", "Roaming", "LocalLow" })
                        foreach (string d in SafeDirs(Path.Combine(user, "AppData", sub)))
                            if (!SkipApp.Contains(Path.GetFileName(d))) dirs.Add(d);

                    bool targetOk = Regex.IsMatch(target, @"^[A-Za-z]:\\");
                    int total = dirs.Count;
                    for (int idx = 0; idx < total; idx++)
                    {
                        string d = dirs[idx];
                        int n = idx + 1;
                        string leaf = Path.GetFileName(d);
                        string note;
                        bool risky = RiskyNames.TryGetValue(leaf, out note);
                        Item it = new Item { Path = d, Rel = d.Substring(user.Length).TrimStart('\\'), Risky = risky, NoteZh = risky ? note.Split('|')[0] : "", NoteEn = risky ? note.Split('|')[1] : "" };
                        string head = string.Format(L("扫描 {0}/{1}: {2}", "Scanning {0}/{1}: {2}"), n, total, it.Rel);
                        progPermille = idx * 1000 / total;
                        progText = head;
                        Action<long, long> tick = delegate(long bytes, long files)
                        { progText = head + L("  —  已统计 ", "  —  counted ") + FmtSize(bytes) + L("，", ", ") + files + L(" 个文件", " files"); };
                        if (IsLink(d))
                        {
                            if (!targetOk) continue;
                            string dest = DestFor(target, d);
                            if (!Directory.Exists(dest)) continue;   // 不是本工具迁的联接，忽略
                            it.Linked = true; it.Bytes = DirSize(dest, tick);
                            items.Add(it); continue;
                        }
                        long b = DirSize(d, tick);
                        if (b < minMB * 1048576L) continue;
                        it.Bytes = b;
                        items.Add(it);
                    }
                }
                catch (Exception ex) { Log(L("扫描出错: ", "Scan error: ") + ex.Message); }
                items = items.OrderBy(x => x.Linked).ThenByDescending(x => x.Bytes).ToList();
                BeginInvoke(new Action(delegate
                {
                    lastItems = items;
                    FillList();
                    progPermille = 1000;
                    progText = string.Format(L("扫描完成，共 {0} 个目录", "Scan complete: {0} folders"), items.Count);
                    SetBusy(false);
                    Log(string.Format(L("扫描完成，发现 {0} 个目录(橙色=不建议迁移，绿色=已迁移)", "Scan complete: {0} folders found (orange = not recommended, green = already migrated)"), items.Count));
                }));
            }) { IsBackground = true }.Start();
        }

        // ============ 迁移 / 还原 ============
        void StartOps(bool restore)
        {
            if (busy) return;
            string target = txtTarget.Text.Trim().TrimEnd('\\');
            if (!Regex.IsMatch(target, @"^[A-Za-z]:\\?"))
            { MessageBox.Show(this, L("迁移目标必须是带盘符的本地路径，例如 E:\\UserData", "The target must be a local path with a drive letter, e.g. E:\\UserData"), Text); return; }
            if (!Directory.Exists(target.Substring(0, 3)))
            { MessageBox.Show(this, L("目标盘不存在: ", "Target drive not found: ") + target.Substring(0, 3), Text); return; }

            List<Item> sel = new List<Item>();
            foreach (ListViewItem li in lv.CheckedItems)
            {
                Item it = (Item)li.Tag;
                if (it.Linked == restore) sel.Add(it);
            }
            if (sel.Count == 0)
            { MessageBox.Show(this, restore ? L("请先勾选\"已迁移\"的项目", "Check some \"Migrated\" items first") : L("请先勾选\"未迁移\"的项目", "Check some \"Not migrated\" items first"), Text); return; }

            if (!restore)
            {
                string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
                if (string.Equals(target.Substring(0, 3), sysDrive, StringComparison.OrdinalIgnoreCase))
                { MessageBox.Show(this, L("目标盘和系统盘相同，迁移没有意义。", "The target is on the system drive; migrating would be pointless."), Text); return; }
                long need = sel.Sum(x => x.Bytes);
                long free = new DriveInfo(target.Substring(0, 1)).AvailableFreeSpace;
                if (need * 1.05 > free)
                { MessageBox.Show(this, string.Format(L("目标盘剩余 {0}，不足以容纳 {1}。", "Target drive has {0} free; {1} is needed."), FmtSize(free), FmtSize(need)), Text); return; }
                if (sel.Any(x => x.Risky))
                {
                    if (MessageBox.Show(this, L("勾选项里包含\"不建议迁移\"的目录(橙色)，确定继续吗？", "Your selection includes folders marked \"not recommended\" (orange). Continue?"), Text,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                }
            }
            string msg = string.Format(L("即将{0} {1} 个目录({2})。\n\n请确认已退出相关软件。{3}\n继续吗？", "About to {0} {1} folders ({2}).\n\nMake sure the related apps are closed.{3}\nContinue?"),
                restore ? L("还原", "restore") : L("迁移", "migrate"), sel.Count, FmtSize(sel.Sum(x => x.Bytes)),
                restore ? "" : L("\n迁移成功后会删除 C 盘上的旧副本。", "\nAfter a successful migration the old copy on drive C is deleted."));
            if (MessageBox.Show(this, msg, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            stop = false;
            SetBusy(true);
            opCount = sel.Count; opTotal = sel.Sum(x => x.Bytes); opDone = 0; opCopiedAll = 0; opIndex = 0;
            opVerb = restore ? L("还原·", "Restore · ") : L("迁移·", "Migrate · ");
            opSw.Reset(); opSw.Start();
            btnStop.Enabled = true;
            new Thread(delegate()
            {
                int ok = 0, fail = 0, i = 0;
                foreach (Item it in sel)
                {
                    if (stop) { Log(L("已停止，剩余项目未处理", "Stopped; remaining items were not processed")); break; }
                    i++;
                    opIndex = i; opName = it.Rel; opPhase = L("检测", "Check"); opIsCopy = false;
                    RefreshOpProgress(0, it.Bytes);
                    Log(string.Format("[{0}/{1}] {2} {3}  ({4})", i, sel.Count, restore ? L("还原", "Restore") : L("迁移", "Migrate"), it.Path, FmtSize(it.Bytes)));
                    bool good = false;
                    try
                    {
                        if (restore) RestoreOne(it, target); else MigrateOne(it, target);
                        ok++; good = true; Log(L("    完成", "    Done"));
                    }
                    catch (Exception ex) { fail++; Log(L("    失败: ", "    Failed: ") + ex.Message); }
                    // 无论成功失败，这一项都算处理完(失败项不会拖住进度条)
                    opDone += it.Bytes;
                    if (good) opCopiedAll += it.Bytes;
                    RefreshOpProgress(0, it.Bytes);
                }
                opSw.Stop();
                progPermille = 1000;
                progText = string.Format(L("全部完成: 成功 {0}，失败/跳过 {1}，用时 {2}", "All done: {0} succeeded, {1} failed/skipped, took {2}"), ok, fail, FmtTime(opSw.Elapsed.TotalSeconds));
                Log(string.Format(L("===== 成功 {0}，失败/跳过 {1} =====  失败项多为被占用，退出相关软件后重新扫描并再次迁移即可。", "===== {0} succeeded, {1} failed/skipped =====  Failures are usually folders in use; quit the related apps, rescan and try again."), ok, fail));
                BeginInvoke(new Action(delegate { SetBusy(false); StartScan(); }));
            }) { IsBackground = true }.Start();
        }

        void MigrateOne(Item it, string target)
        {
            string src = it.Path.TrimEnd('\\');
            string dest = DestFor(target, src);
            string bak = src + ".__bak";
            if (Directory.Exists(dest)) throw new Exception(L("目标已存在: ", "Target already exists: ") + dest);
            if (Directory.Exists(bak)) throw new Exception(L("存在残留备份，请先处理: ", "A leftover backup exists; deal with it first: ") + bak);
            ProbeLock(src);

            Directory.CreateDirectory(dest);
            opPhase = L("复制", "Copy"); opIsCopy = true; RefreshOpProgress(0, it.Bytes);
            int rc = Robocopy(src, dest, delegate(long copied) { RefreshOpProgress(copied, it.Bytes); });
            if (rc >= 8) { SafeDelete(dest); throw new Exception(string.Format(L("复制失败(robocopy 返回 {0})，原目录未改动", "Copy failed (robocopy returned {0}); the original folder is untouched"), rc)); }

            opPhase = L("切换联接", "Link"); opIsCopy = false; RefreshOpProgress(it.Bytes, it.Bytes);
            try { Directory.Move(src, bak); }
            catch { SafeDelete(dest); throw new Exception(L("目录被占用，请先退出相关软件", "Folder is in use; quit the related apps first")); }

            string err;
            if (!MakeJunction(src, dest, out err))
            {
                try { Directory.Move(bak, src); } catch { }
                SafeDelete(dest);
                throw new Exception(L("创建联接失败，已回滚: ", "Creating the junction failed; rolled back: ") + err);
            }
            opPhase = L("删除旧副本", "Delete old copy"); opIsCopy = false; RefreshOpProgress(it.Bytes, it.Bytes);
            try { SafeDelete(bak); }
            catch (Exception ex) { Log(L("    警告: 已迁移成功，但旧副本未能删除，可手动删除 ", "    Warning: migrated, but the old copy could not be deleted; delete it manually: ") + bak + " (" + ex.Message + ")"); }
        }

        void RestoreOne(Item it, string target)
        {
            string src = it.Path.TrimEnd('\\');
            string dest = DestFor(target, src);
            if (!Directory.Exists(dest)) throw new Exception(L("目标目录里找不到数据: ", "No data found in the target folder: ") + dest);
            if (!IsLink(src)) throw new Exception(L("原位置不是联接，无法还原", "The original location is not a junction; cannot restore"));

            Directory.Delete(src, false);          // 只删除联接本身
            Directory.CreateDirectory(src);
            opPhase = L("复制", "Copy"); opIsCopy = true; RefreshOpProgress(0, it.Bytes);
            int rc = Robocopy(dest, src, delegate(long copied) { RefreshOpProgress(copied, it.Bytes); });
            if (rc >= 8)
            {
                try { SafeDelete(src); } catch { }
                string err; MakeJunction(src, dest, out err);   // 恢复联接
                throw new Exception(string.Format(L("还原复制失败(robocopy 返回 {0})，已恢复联接，数据仍在目标目录", "Restore copy failed (robocopy returned {0}); the junction was recreated and the data remains in the target folder"), rc));
            }
            opPhase = L("删除目标旧数据", "Delete old data in target"); opIsCopy = false; RefreshOpProgress(it.Bytes, it.Bytes);
            try { SafeDelete(dest); }
            catch (Exception ex) { Log(L("    警告: 已还原，但目标目录旧数据未能删除: ", "    Warning: restored, but the old data in the target could not be deleted: ") + dest + " (" + ex.Message + ")"); }
        }

        // ============ 文件系统工具 ============
        static string DestFor(string target, string src)
        {
            // E:\UserData\C\Users\xxx\...  (与 PowerShell 脚本布局一致)
            return Path.Combine(target.TrimEnd('\\'), src.Substring(0, 1).ToUpper(), src.Substring(3));
        }

        static bool IsLink(string p)
        {
            try { return (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0; } catch { return false; }
        }

        static IEnumerable<string> SafeDirs(string p)
        {
            try { return Directory.GetDirectories(p); } catch { return new string[0]; }
        }

        static long DirSize(string path, Action<long, long> tick)
        {
            long total = 0, files = 0;
            Stack<string> st = new Stack<string>();
            st.Push(path);
            while (st.Count > 0)
            {
                string d = st.Pop();
                try
                {
                    DirectoryInfo di = new DirectoryInfo(d);
                    foreach (FileInfo f in di.EnumerateFiles())
                    {
                        try { total += f.Length; } catch { }
                        if (tick != null && (++files & 255) == 0) tick(total, files);
                    }
                    foreach (DirectoryInfo s in di.EnumerateDirectories())
                    {
                        try { if ((s.Attributes & FileAttributes.ReparsePoint) == 0) st.Push(s.FullName); } catch { }
                    }
                }
                catch { }
            }
            return total;
        }

        // 先把目录改名再改回来：任何文件被占用都会让改名失败，可在复制前就发现，省得白复制几十 GB
        static void ProbeLock(string src)
        {
            string probe = src + ".__probe";
            try { Directory.Move(src, probe); Directory.Move(probe, src); }
            catch
            {
                try { if (Directory.Exists(probe) && !Directory.Exists(src)) Directory.Move(probe, src); } catch { }
                throw new Exception(L("目录被占用，请先退出相关软件", "Folder is in use; quit the related apps first"));
            }
        }

        // onLine 不为空时逐行回调且不累积输出(大目录输出很长)
        static int RunProc(string exe, string args, out string output, Action<string> onLine)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            try { psi.StandardOutputEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { psi.StandardOutputEncoding = Encoding.Default; }
            using (Process p = Process.Start(psi))
            {
                StringBuilder sb = new StringBuilder();
                DataReceivedEventHandler h = delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    if (onLine != null) onLine(e.Data); else sb.AppendLine(e.Data);
                };
                p.OutputDataReceived += h;
                p.ErrorDataReceived += h;
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                p.WaitForExit();
                output = sb.ToString();
                return p.ExitCode;
            }
        }

        static int RunProc(string exe, string args, out string output)
        {
            return RunProc(exe, args, out output, null);
        }

        // robocopy 逐文件输出形如 "\t新文件\t\t  1234\t路径"；用 /BYTES 拿到纯数字大小来累计进度
        static readonly Regex RoboLine = new Regex(@"\t\s*(\d+)\t(.+)$", RegexOptions.Compiled);

        // robocopy: 返回码 0-7 成功，>=8 失败。onCopied 回调累计已复制字节(按文件开始复制时计入)
        static int Robocopy(string from, string to, Action<long> onCopied)
        {
            string o;
            long copied = 0;
            return RunProc("robocopy.exe",
                "\"" + from + "\" \"" + to + "\" /E /COPY:DATSO /DCOPY:DAT /SJ /SL /R:1 /W:1 /NDL /NP /NJH /NJS /MT:8 /BYTES",
                out o,
                delegate(string line)
                {
                    Match m = RoboLine.Match(line);
                    long sz;
                    if (m.Success && long.TryParse(m.Groups[1].Value, out sz))
                    {
                        copied += sz;
                        if (onCopied != null) onCopied(copied);
                    }
                });
        }

        static bool MakeJunction(string link, string dest, out string err)
        {
            string o;
            int rc = RunProc("cmd.exe", "/c mklink /J \"" + link + "\" \"" + dest + "\"", out o);
            err = o.Trim();
            return rc == 0 && Directory.Exists(link);
        }

        // 删除目录；遇到超长路径等普通删除失败的情况，用 robocopy 空目录镜像清空
        static void SafeDelete(string path)
        {
            try { Directory.Delete(path, true); return; } catch { }
            string empty = Path.Combine(Path.GetTempPath(), "dm_empty_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(empty);
            try
            {
                string o;
                RunProc("robocopy.exe", "\"" + empty + "\" \"" + path + "\" /MIR /XJ /R:1 /W:1 /NFL /NDL /NP /NJH /NJS", out o);
            }
            finally { try { Directory.Delete(empty, true); } catch { } }
            Directory.Delete(path, true);
        }
    }
}
