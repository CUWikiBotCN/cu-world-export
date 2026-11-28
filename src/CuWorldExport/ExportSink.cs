using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace CuWorldExport
{
    // Writes export files into a ZIP or a folder. Both use a temporary name
    // until Finish() so a crash never leaves a file that looks complete.
    internal sealed class ExportSink : IDisposable
    {
        private readonly bool _zip;
        private readonly string _finalPath;
        private readonly string _tempPath;
        private readonly FileStream _stream;
        private readonly ZipArchive _archive;
        private readonly JArray _files = new JArray();
        private readonly HashSet<string> _written = new HashSet<string>();

        internal string FinalPath => _finalPath;

        internal ExportSink(string outputDir, string baseName, bool zip)
        {
            _zip = zip;
            _finalPath = Path.Combine(outputDir, zip ? baseName + ".cuwe.zip" : baseName);
            _tempPath = _finalPath + ".partial";
            if (zip)
            {
                _stream = new FileStream(_tempPath, FileMode.Create, FileAccess.ReadWrite);
                _archive = new ZipArchive(_stream, ZipArchiveMode.Create, leaveOpen: false);
            }
            else
            {
                if (Directory.Exists(_tempPath))
                {
                    Directory.Delete(_tempPath, true);
                }
                Directory.CreateDirectory(_tempPath);
            }
        }

        internal bool Has(string path) => _written.Contains(path);

        internal void Add(string path, byte[] data, long? count = null, bool listed = true)
        {
            if (!_written.Add(path))
            {
                throw new InvalidOperationException("Duplicate export path: " + path);
            }
            if (_zip)
            {
                var level = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    ? CompressionLevel.NoCompression
                    : CompressionLevel.Optimal;
                var entry = _archive.CreateEntry(path, level);
                using (var s = entry.Open())
                {
                    s.Write(data, 0, data.Length);
                }
            }
            else
            {
                var full = Path.Combine(_tempPath, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                File.WriteAllBytes(full, data);
            }
            if (!listed)
            {
                return;
            }
            var record = new JObject
            {
                ["path"] = path,
                ["bytes"] = data.LongLength,
                ["sha256"] = Sha256Hex(data),
            };
            if (count.HasValue)
            {
                record["count"] = count.Value;
            }
            _files.Add(record);
        }

        internal void AddJson(string path, JToken token, long? count = null) => Add(path, Json.Bytes(token), count);

        internal void AddJsonLines(string path, IEnumerable<JToken> lines)
        {
            var sb = new StringBuilder();
            long n = 0;
            foreach (var line in lines)
            {
                sb.Append(Json.Line(line)).Append('\n');
                n++;
            }
            Add(path, Json.Utf8.GetBytes(sb.ToString()), n);
        }

        internal JArray Files => _files;

        internal void Finish(JObject manifest)
        {
            Add("manifest.json", Json.Bytes(manifest), listed: false);
            if (_zip)
            {
                _archive.Dispose();
                _stream.Dispose();
                if (File.Exists(_finalPath))
                {
                    File.Delete(_finalPath);
                }
                File.Move(_tempPath, _finalPath);
            }
            else
            {
                if (Directory.Exists(_finalPath))
                {
                    Directory.Delete(_finalPath, true);
                }
                Directory.Move(_tempPath, _finalPath);
            }
        }

        internal void Abort()
        {
            Dispose();
            if (_zip)
            {
                if (File.Exists(_tempPath))
                {
                    File.Delete(_tempPath);
                }
            }
            else if (Directory.Exists(_tempPath))
            {
                Directory.Delete(_tempPath, true);
            }
        }

        public void Dispose()
        {
            if (_zip)
            {
                _archive?.Dispose();
                _stream?.Dispose();
            }
        }

        internal static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return Hex(sha.ComputeHash(data));
            }
        }

        internal static string Sha1Hex(byte[] data)
        {
            using (var sha = SHA1.Create())
            {
                return Hex(sha.ComputeHash(data));
            }
        }

        private static string Hex(byte[] hash)
        {
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
            {
                sb.Append(b.ToString("x2"));
            }
            return sb.ToString();
        }
    }
}
