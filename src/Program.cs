using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace THP8KoreanPatcher
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                if (args.Length == 2 && args[0] == "--render-preview")
                { using (var form = new MainForm()) form.RenderPreview(Path.GetFullPath(args[1])); return 0; }
                // 개발용 확인: --patch <원본> <iso|god|xex 조합, 예: iso,xex> [no_tattoos,game_cheats]
                if ((args.Length == 3 || args.Length == 4 && args[3].Split(',').All(o => o == XboxPatchEngine.NoTattoos || o == XboxPatchEngine.GameCheats)) && args[0] == "--patch")
                {
                    var sources = XboxSource.Detect(args[1]);
                    Storage.Require(sources.Count == 1, "원본을 찾을 수 없습니다: " + args[1]);
                    string kinds = args[2].ToLowerInvariant();
                    var outputs = new XboxPatchEngine.Outputs { Iso = kinds.Contains("iso"), God = kinds.Contains("god"), Xex = kinds.Contains("xex"), NoTattoos = args.Length == 4 && args[3].Contains(XboxPatchEngine.NoTattoos), GameCheats = args.Length == 4 && args[3].Contains(XboxPatchEngine.GameCheats) };
                    string assets = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Xbox360");
                    int last = -1;
                    var result = new XboxPatchEngine(v => { if (v / 1000 != last) { last = v / 1000; Console.WriteLine("progress " + v / 100 + "%"); } }, Console.WriteLine).Run(sources[0], assets, outputs);
                    foreach (string r in result) Console.WriteLine("result " + r);
                    return 0;
                }
                if (args.Length != 0) throw new ArgumentException("지원하지 않는 인수입니다.");
                Application.Run(new MainForm()); return 0;
            }
            catch (Exception e)
            {
                Log(e);
                if (args.Length > 0) { Console.Error.WriteLine(e); return 1; }
                MessageBox.Show(e.Message, "THP8KoreanPatcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        internal static void Log(Exception error)
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "THP8KoreanPatcher", "logs");
                Directory.CreateDirectory(path); File.AppendAllText(Path.Combine(path, DateTime.Now.ToString("yyyyMMdd") + ".log"), DateTime.Now.ToString("o") + " " + error + Environment.NewLine);
            }
            catch { }
        }
    }
}
