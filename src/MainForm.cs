using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace THP8KoreanPatcher
{
    public sealed class MainForm : Form
    {
        private const string HomePageUrl = "https://rnrmfdlapdlf.github.io/";
        // 게임에 원래 있는 치트 코드는 패치하지 않고 페이지로 연결한다.
        private const string CheatPageUrl = "https://gamefaqs.gamespot.com/xbox360/932714-tony-hawks-project-8/cheats";
        private static readonly string AssetsRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");

        private readonly ThemedProgressBar progress = new ThemedProgressBar();
        private readonly TextBox log = new TextBox();
        private BadgeLink homePage;
        private StatusLabel sourceLabel;
        private CheckBox outputIso, outputGod, outputXex, gameCheats, noTattoos;
        private MenuBarButton patchButton;
        private XboxSource source;
        private bool working;

        public MainForm()
        {
            UiTheme.LoadFonts(Path.Combine(AssetsRoot, "Fonts"));
            Text = "토니 호크의 프로젝트 8 한글 패치";
            Font = new Font("Malgun Gothic", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = UiTheme.PageBackground; ForeColor = UiTheme.Text;
            Size = new Size(1100, 664);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.CenterScreen;

            SpaceTableLayout root = new SpaceTableLayout { ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 12) };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 128F));

            // 본문 3열: 원본 파일 / 패치 옵션 / 한글 패치 버튼 (imas 패처와 같은 배치)
            SpaceTableLayout body = new SpaceTableLayout { ColumnCount = 3, RowCount = 1, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            body.Controls.Add(BuildDropPanel(), 0, 0);
            body.Controls.Add(BuildOptionsPanel(), 1, 0);
            body.Controls.Add(BuildButtonPanel(patchButton = new MenuBarButton("한글 패치", "btn-a.png", 14F) { Anchor = AnchorStyles.None, Size = new Size(230, 66), Enabled = false }), 2, 0);
            root.Controls.Add(body, 0, 0);

            progress.Dock = DockStyle.Fill; progress.Margin = new Padding(0, 0, 0, 2); progress.Minimum = 0; progress.Maximum = 10000;
            root.Controls.Add(progress, 0, 1);

            WinPanel logCard = new WinPanel(null, "win-log.png") { Dock = DockStyle.Fill, Margin = new Padding(0) };
            log.Dock = DockStyle.Fill; log.BorderStyle = BorderStyle.None; log.BackColor = UiTheme.Fill; log.ForeColor = UiTheme.Text;
            log.ReadOnly = true; log.Multiline = true; log.ScrollBars = ScrollBars.Vertical; log.WordWrap = false; log.ShortcutsEnabled = true; log.TabStop = true;
            log.AccessibleName = "로그";
            logCard.Controls.Add(log);
            root.Controls.Add(logCard, 0, 2);

            Controls.Add(BuildTopBar());
            Controls.Add(root);
            root.BringToFront();

            patchButton.Click += async delegate { if (patchButton.Enabled) await Install(); };
            foreach (var output in new[] { outputIso, outputGod, outputXex }) output.CheckedChanged += delegate { RefreshState(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (working) e.Cancel = true; };

            SetStatus("원본 게임(ISO 파일 / XEX 폴더 / GOD 폴더)을 넣고 [한글 패치] 버튼을 눌러 주세요.");
            RefreshState();
        }

        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x02000000; return p; }
        }

        // ---------- 화면 구성 ----------

        private Control BuildTopBar()
        {
            TopBar bar = new TopBar(BuildInfo.Version);
            homePage = new BadgeLink("배포 사이트", "btn-b.png") { Size = new Size(150, 40), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            homePage.Click += delegate
            {
                try { Process.Start(HomePageUrl); }
                catch (Exception ex) { AppendStatus("배포 사이트를 열 수 없습니다: " + HomePageUrl + Environment.NewLine + ex.Message); }
            };
            bar.Controls.Add(homePage);
            bar.Resize += delegate { homePage.Location = new Point(bar.ClientSize.Width - 20 - homePage.Width, (60 - homePage.Height) / 2); };
            return bar;
        }

        private static TableLayoutPanel InnerLayout() { return new SpaceTableLayout { ColumnCount = 1, Dock = DockStyle.Fill, Margin = new Padding(0) }; }

        private Control BuildDropPanel()
        {
            sourceLabel = new StatusLabel { Dock = DockStyle.Fill, Margin = new Padding(0), AccessibleName = "원본 상태" };
            WinPanel panel = new WinPanel("원본 파일", "win-left.png") { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 8), Cursor = Cursors.Hand };
            TableLayoutPanel inner = InnerLayout();
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 130F));
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 14F));
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            inner.RowCount = inner.RowStyles.Count;
            panel.Controls.Add(inner);
            var zone = new DropZone("원본 게임을 여기에 드래그 & 드롭", "ISO 파일 · XEX 폴더 · GOD 폴더 지원\n(클릭해서 파일 선택)") { Dock = DockStyle.Fill, Margin = new Padding(0) };
            inner.Controls.Add(zone, 0, 0);
            inner.Controls.Add(sourceLabel, 0, 2);
            AttachDropHandlers(panel);
            return panel;
        }

        private void AttachDropHandlers(Control control)
        {
            control.AllowDrop = true;
            control.Click += delegate { if (!working) ChooseFile(); };
            control.DragEnter += delegate(object sender, DragEventArgs e) { e.Effect = !working && DroppedPaths(e.Data).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None; };
            control.DragDrop += delegate(object sender, DragEventArgs e) { if (!working) SelectPaths(DroppedPaths(e.Data)); };
            foreach (Control child in control.Controls) AttachDropHandlers(child);
        }

        private Control BuildOptionsPanel()
        {
            WinPanel panel = new WinPanel("패치 옵션", "win-middle.png") { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 8) };
            // 표준 배치(imas·SO4): 치트 구역, 구분선, 출력 형식 구역.
            TableLayoutPanel layout = InnerLayout();
            const float sectionHeight = 34F, optionHeight = 30F, sectionSpace = 14F;
            const int cheatRows = 3;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, sectionHeight));
            for (int i = 0; i < cheatRows; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, optionHeight));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, sectionHeight + sectionSpace));
            for (int i = 0; i < 3; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, optionHeight));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowCount = layout.RowStyles.Count;
            panel.Controls.Add(layout);
            layout.Controls.Add(new SectionHeading("치트", 0) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) }, 0, 0);
            var cheats = new InkLink("치트 코드 보기 (GameFAQs)") { Dock = DockStyle.Fill, Margin = new Padding(0) };
            cheats.Click += delegate
            {
                try { Process.Start(CheatPageUrl); }
                catch (Exception ex) { AppendStatus("치트 코드 페이지를 열 수 없습니다: " + CheatPageUrl + Environment.NewLine + ex.Message); }
            };
            layout.Controls.Add(gameCheats = CreateOption("게임 내 치트 추가 (포인트 2배, 시간제한 없음)"), 0, 1);
            layout.Controls.Add(noTattoos = CreateOption("플레이어 타투 제거"), 0, 2);
            layout.Controls.Add(cheats, 0, 3);
            layout.Controls.Add(new SectionHeading("출력 형식", (int)sectionSpace) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) }, 0, 1 + cheatRows);
            // 출력 형식은 여러 개를 함께 고를 수 있다.
            layout.Controls.Add(outputIso = CreateOption("ISO"), 0, 2 + cheatRows); outputIso.Checked = true;
            layout.Controls.Add(outputGod = CreateOption("GOD (Games on Demand)"), 0, 3 + cheatRows);
            layout.Controls.Add(outputXex = CreateOption("XEX (폴더 추출형)"), 0, 4 + cheatRows);
            return panel;
        }

        private static CheckBox CreateOption(string text) { return new GameCheckBox(text) { Dock = DockStyle.Fill, Margin = new Padding(0) }; }

        private Control BuildButtonPanel(MenuBarButton patch)
        {
            TableLayoutPanel layout = InnerLayout();
            layout.Padding = new Padding(12, 0, 0, 0); layout.Margin = new Padding(0, 0, 0, 8);
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            layout.RowCount = layout.RowStyles.Count;
            layout.Controls.Add(patch, 0, 1);
            return layout;
        }

        // ---------- 상태 표시 ----------

        private void RefreshState()
        {
            bool idle = !working;
            foreach (var option in new[] { outputIso, outputGod, outputXex, gameCheats, noTattoos }) option.Enabled = idle;
            if (source != null && source.Exists()) { sourceLabel.Text = "[" + source.KindLabel + "]  " + source.DisplayName; sourceLabel.State = StatusState.Ready; }
            else { sourceLabel.Text = "(필수) 토니 호크의 프로젝트 8 원본"; sourceLabel.State = StatusState.Missing; }
            patchButton.Enabled = idle && source != null && source.Exists() && (outputIso.Checked || outputGod.Checked || outputXex.Checked);
        }

        private void SetStatus(string message)
        {
            log.Text = message; log.SelectionStart = log.TextLength; log.SelectionLength = 0; log.ScrollToCaret();
        }

        private void AppendStatus(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            string[] lines = log.Lines;
            if (lines.Length > 0 && string.Equals(lines[lines.Length - 1], message, StringComparison.Ordinal)) return;
            if (log.TextLength > 0) log.AppendText(Environment.NewLine);
            log.AppendText(message); log.SelectionStart = log.TextLength; log.SelectionLength = 0; log.ScrollToCaret();
        }

        // ---------- 원본 선택 ----------

        private void ChooseFile()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "원본 게임 선택 (XEX는 default.xex, GOD는 헤더 파일 선택)";
                dialog.Filter = "지원 파일 (*.iso; default.xex; GOD 헤더)|*.iso;default.xex;*.|ISO files (*.iso)|*.iso|XEX (default.xex)|default.xex|All files (*.*)|*.*";
                if (dialog.ShowDialog(this) == DialogResult.OK) SelectPaths(dialog.FileNames);
            }
        }

        private static string[] DroppedPaths(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return new string[0];
            return (data.GetData(DataFormats.FileDrop) as string[]) ?? new string[0];
        }

        private void SelectPaths(string[] paths)
        {
            var sources = paths.SelectMany(XboxSource.Detect).ToList();
            if (sources.Count == 0) { AppendStatus("지원하는 원본 게임(ISO 파일 / XEX 폴더 / GOD 폴더)을 넣어 주세요."); return; }
            PatchManifest plan;
            try { plan = XboxPatchEngine.LoadManifest(Path.Combine(AssetsRoot, "Xbox360")); }
            catch (Exception e) { AppendStatus(e.Message); return; }
            foreach (var candidate in sources)
            {
                bool ok;
                try { using (var input = XboxPatchEngine.Open(candidate)) ok = XboxPatchEngine.Match(input, plan); }
                catch (IOException e) { AppendStatus(e.Message); continue; }
                catch (InvalidDataException e) { AppendStatus(e.Message); continue; }
                catch (UnauthorizedAccessException e) { AppendStatus(e.Message); continue; }
                if (!ok) { AppendStatus("토니 호크의 프로젝트 8 원본이 아닙니다: [" + candidate.KindLabel + "] " + candidate.DisplayName); continue; }
                source = candidate;
                AppendStatus("원본(" + candidate.KindLabel + ")을 선택했습니다: " + candidate.DisplayName + "  [한글 패치] 버튼을 눌러 주세요.");
                break;
            }
            RefreshState();
        }

        // ---------- 패치 ----------

        private async Task Install()
        {
            var selected = source;
            var outputs = new XboxPatchEngine.Outputs { Iso = outputIso.Checked, God = outputGod.Checked, Xex = outputXex.Checked, NoTattoos = noTattoos.Checked, GameCheats = gameCheats.Checked };
            if (!outputs.Any) { AppendStatus("출력 형식을 하나 이상 선택해 주세요."); return; }
            working = true; progress.Value = 0; RefreshState();
            AppendStatus("한글 패치를 시작합니다. 원본은 바꾸지 않고 원본 옆에 결과를 만듭니다.");
            var report = new Progress<int>(value => { if (value > progress.Value) progress.Value = value; });
            var messages = new Progress<string>(AppendStatus);
            try
            {
                string[] result = await Task.Run(() => new XboxPatchEngine(v => ((IProgress<int>)report).Report(v), m => ((IProgress<string>)messages).Report(m)).Run(selected, Path.Combine(AssetsRoot, "Xbox360"), outputs));
                progress.Value = 10000;
                string text = "패치가 완료되었습니다." + Environment.NewLine + string.Join(Environment.NewLine, result.Select(r => "결과: " + r));
                AppendStatus(text);
                MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception e)
            {
                Program.Log(e);
                AppendStatus("패치를 완료하지 못했습니다. " + e.Message.Replace("\n", Environment.NewLine));
                MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { working = false; RefreshState(); }
        }

        public void RenderPreview(string path)
        {
            ShowInTaskbar = false; Opacity = 0; Show(); PerformLayout(); Application.DoEvents();
            using (var image = new Bitmap(Width, Height)) { DrawToBitmap(image, new Rectangle(0, 0, Width, Height)); image.Save(path); }
            Close();
        }
    }
}

