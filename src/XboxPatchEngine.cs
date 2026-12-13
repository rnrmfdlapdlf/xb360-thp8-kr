using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace THP8KoreanPatcher
{
    public sealed class PatchFile
    {
        public string path, sha256, target_sha256, delta, delta_sha256;
        public long size, target_size;
    }
    public sealed class PatchTool { public string path, sha256; }
    public sealed class PatchManifest
    {
        public int schema, file_count;
        public string version, title_id, xex_sha256;
        public long xex_size;
        public PatchFile[] files;
        public PatchTool[] tools;
    }

    // 토니 호크의 프로젝트 8 (Xbox 360) 디스크 1장을 패치한다.
    // 원본의 모든 파일을 작업 폴더로 꺼내고, 바뀐 파일만 xdelta로 바꾼 뒤(원본·결과 해시 확인) ISO/GOD/XEX로 만든다.
    public sealed class XboxPatchEngine
    {
        private readonly MonotonicProgress progress;
        private readonly Action<string> message;
        private readonly string toolRoot;
        private Dictionary<string, string> releasedToolHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // 배포본에 넣은 검증된 도구의 해시. 변환이 실패했을 때만 비교해서 참고 사항으로 알린다.
        internal const string Iso2GodHash = "1459fcf8ff5a89e039b02c68c06b006b7a036f3b1ca237c2d7e03d61bd211d47", XexToolHash = "d93c1b814ad6ff124834f4235bf8aac9f09dba8d69c335ebecc8d6efe8d5a062";
        internal const string TitleId = "415607DD";
        private const string GameName = "토니 호크의 프로젝트 8";

        public XboxPatchEngine(Action<int> report, Action<string> message, string toolRoot = null)
        { progress = new MonotonicProgress(report); this.message = message ?? delegate { }; this.toolRoot = toolRoot; }

        public sealed class Outputs { public bool Iso, God, Xex; public bool Any { get { return Iso || God || Xex; } } }

        internal static string SafePath(string root, string name)
        {
            Storage.Require(!string.IsNullOrWhiteSpace(name) && !Path.IsPathRooted(name) && !name.Contains(":"), "패치 목록의 경로가 잘못되었습니다.");
            string prefix = Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(prefix, name));
            Storage.Require(path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase), "패치 목록의 경로가 폴더를 벗어났습니다.");
            return path;
        }

        private static bool Hash(string value) { return Regex.IsMatch(value ?? "", "^[a-f0-9]{64}$"); }

        internal static void ValidateManifest(PatchManifest plan)
        {
            Storage.Require(plan != null && plan.schema == 1 && plan.title_id == TitleId && plan.file_count > 0 && plan.xex_size > 0 && Hash(plan.xex_sha256), "패치 목록이 잘못되었습니다.");
            Storage.Require(plan.files != null && plan.files.Length > 0 && plan.files.All(f => f != null), "패치 파일 목록이 잘못되었습니다.");
            Storage.Require(plan.files.Select(f => f.path).Distinct(StringComparer.OrdinalIgnoreCase).Count() == plan.files.Length, "패치 파일 목록이 중복되었습니다.");
            foreach (var f in plan.files)
                Storage.Require(f.size > 0 && f.target_size > 0 && f.target_size < 0x100000000L && Hash(f.sha256) && Hash(f.target_sha256) && Hash(f.delta_sha256)
                    && Regex.IsMatch(f.delta ?? "", "^d/[0-9a-f]{16}\\.xdelta$") && !f.path.StartsWith("/"), "패치 파일 정보가 잘못되었습니다.");
            Storage.Require(plan.tools != null && plan.tools.Length == 2 && plan.tools.All(t => t != null && Hash(t.sha256)) && plan.tools.Select(t => t.path).OrderBy(n => n).SequenceEqual(new[] { "tools/exiso.exe", "tools/xdelta3.exe" }), "도구 목록이 잘못되었습니다.");
        }

        internal static PatchManifest LoadManifest(string package)
        {
            string manifest = Path.Combine(package, "manifest.json");
            Storage.Require(File.Exists(manifest), "패치 자료가 없습니다. 배포 압축 파일 전체를 해제해 주세요.");
            byte[] bytes = File.ReadAllBytes(manifest);
            Storage.Require(Storage.Hash(bytes) == XboxBuildInfo.ManifestHash, "패치 목록이 손상되었거나 실행 파일과 버전이 다릅니다.");
            var plan = Storage.Json<PatchManifest>(Storage.Utf8.GetString(bytes)); ValidateManifest(plan);
            return plan;
        }

        // 원본 1장: ISO·GOD는 디스크 이미지 안의 파일, XEX는 폴더 안의 파일을 읽는다.
        internal sealed class DiscInput : IDisposable
        {
            public XboxSource Source;
            public Stream Image;
            public Dictionary<string, Tuple<long, long>> Entries;
            public long Size(string path) { Tuple<long, long> e; return Entries.TryGetValue(path, out e) ? e.Item2 : -1; }
            public void CopyTo(string path, Stream target, Action<long> copied)
            {
                if (Image == null) using (var file = new FileStream(SafePath(Source.Path, path), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)) Copy(file, 0, file.Length, target, copied);
                else Copy(Image, Entries[path].Item1, Entries[path].Item2, target, copied);
            }
            private static void Copy(Stream source, long offset, long length, Stream target, Action<long> copied)
            {
                byte[] buffer = new byte[1 << 20]; source.Position = offset; long done = 0;
                while (done < length)
                {
                    int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, length - done));
                    Storage.Require(read > 0, "원본 파일을 끝까지 읽지 못했습니다.");
                    target.Write(buffer, 0, read); done += read; if (copied != null) copied(read);
                }
            }
            public void Dispose() { if (Image != null) Image.Dispose(); Image = null; }
        }

        internal static DiscInput Open(XboxSource source)
        {
            var input = new DiscInput { Source = source };
            if (source.Kind == XboxSourceKind.Xex)
            {
                string root = Path.GetFullPath(source.Path).TrimEnd('\\') + "\\";
                input.Entries = new Dictionary<string, Tuple<long, long>>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in Directory.GetFiles(source.Path, "*", SearchOption.AllDirectories))
                    input.Entries[file.Substring(root.Length).Replace('\\', '/')] = Tuple.Create(0L, new FileInfo(file).Length);
                return input;
            }
            input.Image = source.Kind == XboxSourceKind.Iso ? (Stream)new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20) : new GodImageStream(source.GodDataDirectory);
            try { input.Entries = XdvdfsReader.ReadFiles(input.Image); }
            catch (InvalidDataException) { input.Dispose(); throw new InvalidDataException("Xbox 360 디스크 이미지가 아닙니다: " + source.DisplayName); }
            catch { input.Dispose(); throw; }
            return input;
        }

        // 파일 수와 바뀔 파일의 크기로 지원판인지 먼저 본다. 원본인지는 패치할 때 해시로 확정한다.
        internal static bool Match(DiscInput input, PatchManifest plan)
        { return GameFiles(input.Entries) == plan.file_count && input.Size("default.xex") == plan.xex_size && plan.files.All(f => input.Size(f.path) == f.size); }

        // $SystemUpdate(시스템 업데이트)는 XEX 폴더에 없을 수 있어 개수에서 뺀다.
        internal static int GameFiles(Dictionary<string, Tuple<long, long>> entries) { return entries.Keys.Count(k => !k.StartsWith("$")); }

        internal string[] Run(XboxSource source, string package, Outputs outputs)
        {
            Storage.Require(outputs != null && outputs.Any, "출력 형식을 하나 이상 선택해 주세요.");
            Storage.Require(source != null && source.Exists(), "원본 게임을 선택해 주세요.");
            var plan = LoadManifest(package);
            progress.Set(100);
            foreach (var file in plan.files) RequireHash(SafePath(package, file.delta), file.delta_sha256);
            releasedToolHashes = plan.tools.ToDictionary(t => Path.GetFileName(t.path), t => t.sha256, StringComparer.OrdinalIgnoreCase);
            // 도구는 파일이 있는지만 본다. 해시·버전은 미리 검사하지 않는다.
            foreach (string tool in new[] { "xdelta3.exe", outputs.Iso || outputs.God ? "exiso.exe" : null, outputs.God ? "iso2god.exe" : null }.Where(t => t != null))
                Storage.Require(File.Exists(ToolPath(tool)), tool + "를 찾을 수 없습니다. 배포 압축 파일 전체를 해제해 주세요.");
            progress.Set(300);

            message("원본 확인 중: [" + source.KindLabel + "] " + source.DisplayName);
            using (var input = Open(source))
            {
                Storage.Require(Match(input, plan), "지원하는 " + GameName + " 원본이 아닙니다: " + source.DisplayName + "\n변경되지 않은 원본을 사용해 주세요.");
                return Patch(input, plan, package, outputs);
            }
        }

        private string[] Patch(DiscInput input, PatchManifest plan, string package, Outputs outputs)
        {
            var source = input.Source;
            string parent = source.OutputDirectory;
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(parent)));
            long total = input.Entries.Values.Sum(e => e.Item2);
            long required = total + (outputs.Iso || outputs.God ? total : 0) + (outputs.God ? total : 0) + 1024L * 1024 * 1024;
            if (outputs.Iso || outputs.God) Storage.Require(!string.Equals(drive.DriveFormat, "FAT32", StringComparison.OrdinalIgnoreCase), "결과 ISO는 4 GB를 넘습니다. NTFS 또는 exFAT 위치에서 실행해 주세요.");
            Storage.Require(drive.AvailableFreeSpace >= required, "원본 위치(" + drive.Name + ")에 약 " + (required / (1024 * 1024 * 1024) + 1) + " GB의 여유 공간이 필요합니다.");

            var changed = plan.files.ToDictionary(f => f.path, StringComparer.OrdinalIgnoreCase);
            var created = new List<string>();
            string work = Path.Combine(parent, ".thp8-work-" + Guid.NewGuid().ToString("N")), extracted = Path.Combine(work, "extracted");
            Directory.CreateDirectory(extracted);
            try
            {
                // 1) 모든 파일 꺼내기 (3% → 55%)
                message("원본 파일 꺼내는 중 (" + input.Entries.Count + "개)");
                long copied = 0;
                foreach (var entry in input.Entries.OrderBy(e => e.Value.Item1))
                {
                    PatchFile f; bool patch = changed.TryGetValue(entry.Key, out f);
                    string target = SafePath(extracted, entry.Key);
                    string file = patch ? SafePath(work, "source/" + entry.Key) : target;
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    using (var dst = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
                        input.CopyTo(entry.Key, dst, n => { copied += n; progress.Set(300 + (int)(5200L * copied / Math.Max(1, total))); });
                    if (entry.Key.Equals("default.xex", StringComparison.OrdinalIgnoreCase))
                    {
                        if (source.Kind != XboxSourceKind.Iso) CheckTitle(file, work);
                        Storage.Require(Storage.HashFile(file) == plan.xex_sha256, "지원하는 " + GameName + " 원본이 아닙니다(default.xex).\n변경되지 않은 원본을 사용해 주세요.");
                    }
                }

                // 2) 바뀔 파일에 차분 적용 (55% → 65%)
                int done = 0;
                foreach (var f in plan.files)
                {
                    string original = SafePath(work, "source/" + f.path), target = SafePath(extracted, f.path);
                    Storage.Require(Storage.HashFile(original) == f.sha256, "지원하는 " + GameName + " 원본이 아닙니다(" + f.path + ").\n변경되지 않은 원본을 사용해 주세요.");
                    message("한글 패치 적용 중: " + f.path);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    RunTool("xdelta3.exe", "-d -f -s " + DeltaTool.Q(original) + " " + DeltaTool.Q(SafePath(package, f.delta)) + " " + DeltaTool.Q(target), Path.Combine(work, "xdelta_" + done + ".log"));
                    Storage.Require(new FileInfo(target).Length == f.target_size, "패치된 파일 크기가 다릅니다: " + f.path);
                    RequireHash(target, f.target_sha256);
                    File.Delete(original);
                    progress.Set(5500 + 1000 * ++done / plan.files.Length);
                }

                // 3) ISO (65% → 85%)
                string iso = null;
                if (outputs.Iso || outputs.God)
                {
                    message("ISO 만드는 중");
                    string partial = Path.Combine(work, "result.iso");
                    RunTool("exiso.exe", "-q -c " + DeltaTool.Q(extracted) + " " + DeltaTool.Q(partial), Path.Combine(work, "exiso.log"));
                    progress.Set(8000); message("ISO 확인 중");
                    VerifyIso(partial, plan);
                    if (outputs.Iso)
                    {
                        iso = AvailableFile(Path.Combine(parent, source.BaseName + "_repacked.iso"));
                        File.Move(partial, iso); created.Add(iso);
                    }
                    else iso = partial;
                }
                progress.Set(8500);

                // 4) GOD (85% → 95%)
                if (outputs.God)
                {
                    message("GOD로 변환 중");
                    string god = AvailableDirectory(Path.Combine(parent, source.BaseName + "_GOD"));
                    Directory.CreateDirectory(god); created.Add(god);
                    RunTool("iso2god.exe", DeltaTool.Q(iso) + " " + DeltaTool.Q(god), Path.Combine(work, "iso2god.log"));
                    Storage.Require(Directory.GetFiles(god, "*", SearchOption.AllDirectories).Any(XboxSource.IsGodHeader), "GOD 변환 결과가 없습니다.");
                }
                progress.Set(9500);

                // 5) XEX 폴더
                if (outputs.Xex)
                {
                    message("XEX 폴더 저장 중");
                    string xex = AvailableDirectory(Path.Combine(parent, source.BaseName + "_XEX"));
                    Directory.Move(extracted, xex); created.Add(xex);
                }
                progress.Set(9900);
                return created.ToArray();
            }
            catch
            {
                foreach (string path in created) TryDelete(path);
                throw;
            }
            finally { DeleteWork(work); }
        }

        // XEX·GOD 입력은 Title ID로 먼저 알린다. 도구가 실행되지 않으면 해시 검증으로 넘어간다.
        private void CheckTitle(string xex, string work)
        {
            string tool = ToolPath("xextool.exe");
            if (!File.Exists(tool)) return;
            string output;
            try { output = RunTool("xextool.exe", "-l " + DeltaTool.Q(xex), Path.Combine(work, "xextool.log")); }
            catch (InvalidDataException e) { message(e.Message); return; }
            var match = Regex.Match(output, @"Title Id:\s*([0-9A-Fa-f]{8})");
            if (match.Success) Storage.Require(string.Equals(match.Groups[1].Value, TitleId, StringComparison.OrdinalIgnoreCase), GameName + " XEX가 아닙니다(Title ID " + match.Groups[1].Value.ToUpperInvariant() + ").");
        }

        internal string ToolPath(string name)
        {
            string assets = toolRoot ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
            string bundled = Path.Combine(assets, "Tools", name);
            string patchTool = Path.Combine(assets, "Xbox360", "tools", name);
            return File.Exists(patchTool) ? patchTool : bundled;
        }

        // 같은 이름이 있으면 _2, _3… 으로 새로 만든다.
        internal static string AvailableFile(string desired)
        {
            if (!File.Exists(desired) && !Directory.Exists(desired)) return desired;
            string dir = Path.GetDirectoryName(desired), name = Path.GetFileNameWithoutExtension(desired), ext = Path.GetExtension(desired);
            for (int i = 2; i < 1000; i++) { string c = Path.Combine(dir, name + "_" + i + ext); if (!File.Exists(c) && !Directory.Exists(c)) return c; }
            throw new IOException("사용할 수 있는 결과 파일 이름이 없습니다: " + desired);
        }

        internal static string AvailableDirectory(string desired)
        {
            if (!File.Exists(desired) && !Directory.Exists(desired)) return desired;
            for (int i = 2; i < 1000; i++) { string c = desired + "_" + i; if (!File.Exists(c) && !Directory.Exists(c)) return c; }
            throw new IOException("사용할 수 있는 결과 폴더 이름이 없습니다: " + desired);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                else if (Directory.Exists(path) && (new DirectoryInfo(path).Attributes & FileAttributes.ReparsePoint) == 0) DeleteTree(path);
            }
            catch { }
        }

        // 이번 실행이 만든 고유 폴더 안의 것만 지운다.
        private static void DeleteWork(string work) { try { if (Directory.Exists(work)) DeleteTree(work); } catch { } }

        private static void DeleteTree(string root)
        {
            string prefix = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                Storage.Require((new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) == 0, "링크 폴더가 있어 정리를 중단했습니다: " + dir);
            foreach (string temp in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                Storage.Require(Path.GetFullPath(temp).StartsWith(prefix, StringComparison.OrdinalIgnoreCase), "임시 경로 확인 실패");
                File.SetAttributes(temp, FileAttributes.Normal); File.Delete(temp);
            }
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(n => n.Length)) Directory.Delete(dir);
            Directory.Delete(root);
        }

        private static void RequireHash(string path, string hash)
        { Storage.Require(File.Exists(path) && Storage.HashFile(path) == hash, "파일이 없거나 해시가 다릅니다: " + path); }

        private string RunTool(string name, string arguments, string log)
        {
            string path = ToolPath(name);
            var info = new ProcessStartInfo(path, arguments) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(log) };
            info.EnvironmentVariables.Remove("XDELTA");
            int code; string output, details;
            try
            {
                using (var process = Process.Start(info))
                {
                    var error = process.StandardError.ReadToEndAsync(); var stdout = process.StandardOutput.ReadToEndAsync(); process.WaitForExit();
                    output = stdout.GetAwaiter().GetResult(); details = error.GetAwaiter().GetResult(); code = process.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception e) { throw new InvalidDataException(name + "를 실행하지 못했습니다. " + e.Message + ToolNote(name)); }
            catch (IOException e) { throw new InvalidDataException(name + "를 실행하지 못했습니다. " + e.Message + ToolNote(name)); }
            File.WriteAllText(log, output + details, Storage.Utf8);
            if (code != 0) throw new InvalidDataException(name + " 처리에 실패했습니다. " + (details.Trim().Length > 0 ? details.Trim() : output.Trim()) + ToolNote(name));
            return output;
        }

        // 변환이 실패했을 때만 도구를 배포본과 비교해서 참고 사항으로 붙인다.
        internal string ToolNote(string name)
        {
            try
            {
                string path = ToolPath(name), expected;
                if (!File.Exists(path)) return "";
                string actual = Storage.HashFile(path);
                bool same = releasedToolHashes.TryGetValue(name, out expected) ? actual == expected
                    : string.Equals(name, "iso2god.exe", StringComparison.OrdinalIgnoreCase) ? actual == Iso2GodHash
                    : string.Equals(name, "xextool.exe", StringComparison.OrdinalIgnoreCase) ? actual == XexToolHash : true;
                return same ? "" : "\n참고: " + name + "가 배포본과 다릅니다.";
            }
            catch { return ""; }
        }

        internal static void VerifyIso(string path, PatchManifest plan)
        {
            using (var stream = File.OpenRead(path))
            {
                Dictionary<string, Tuple<long, long>> found;
                try { found = XdvdfsReader.ReadFiles(stream); }
                catch (InvalidDataException) { throw new InvalidDataException("결과 ISO의 파일 시스템이 잘못되었습니다."); }
                Storage.Require(GameFiles(found) == plan.file_count, "결과 ISO 파일 수가 다릅니다.");
                foreach (var f in plan.files)
                {
                    Tuple<long, long> entry;
                    Storage.Require(found.TryGetValue(f.path, out entry) && entry.Item2 == f.target_size, "결과 ISO에 파일이 없거나 크기가 다릅니다: " + f.path);
                    Storage.Require(Storage.HashRange(stream, entry.Item1, entry.Item2, null) == f.target_sha256, "결과 ISO 파일 해시가 다릅니다: " + f.path);
                }
            }
        }
    }
}

