using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace THP8KoreanPatcher
{
    public sealed class MonotonicProgress
    {
        private int value;
        private readonly Action<int> report;
        public MonotonicProgress(Action<int> report) { this.report = report; }
        public int Value { get { return value; } }
        public void Set(int next)
        {
            if (next < 0) next = 0; if (next > 10000) next = 10000;
            lock (this) { if (next > value) { value = next; if (report != null) report(value); } }
        }
    }

    public static class Storage
    {
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        public static string Hash(byte[] bytes) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(bytes)); }
        public static string HashStream(Stream stream) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(stream)); }
        public static string HashFile(string path) { using (var f = File.OpenRead(path)) return HashRange(f, 0, f.Length, null); }
        public static string HashRange(Stream stream, long offset, long length, Action<long> progress)
        {
            stream.Position = offset;
            using (var hash = SHA256.Create())
            {
                byte[] buffer = new byte[1024 * 1024]; long done = 0;
                while (done < length)
                {
                    int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length - done));
                    if (n == 0) throw new EndOfStreamException();
                    hash.TransformBlock(buffer, 0, n, buffer, 0); done += n;
                    if (progress != null) progress(done);
                }
                hash.TransformFinalBlock(new byte[0], 0, 0); return Hex(hash.Hash);
            }
        }
        public static T Json<T>(string text)
        {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024, RecursionLimit = 40 }.Deserialize<T>(text);
        }
        public static void ReadExactly(Stream source, byte[] b, int count)
        {
            int at = 0;
            while (at < count) { int n = source.Read(b, at, count - at); if (n == 0) throw new EndOfStreamException(); at += n; }
        }
        public static void Require(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
    }
}
