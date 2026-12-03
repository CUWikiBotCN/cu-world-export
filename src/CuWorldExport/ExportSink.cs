using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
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

        private Stream OpenEntry(string path)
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
                return _archive.CreateEntry(path, level).Open();
            }
            var full = Path.Combine(_tempPath, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            return File.Create(full);
        }

        internal void Add(string path, byte[] data, long? count = null, bool listed = true)
        {
            using (var output = OpenEntry(path))
            {
                output.Write(data, 0, data.Length);
            }
            if (listed)
            {
                Record(path, data.LongLength, Sha256Hex(data), count);
            }
        }

        private void Record(string path, long bytes, string sha256, long? count)
        {
            var record = new JObject
            {
                ["path"] = path,
                ["bytes"] = bytes,
                ["sha256"] = sha256,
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
            using (var output = OpenEntry(path))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var content = new HashedOutput(output, hash);
                long count = 0;
                using (var text = new StreamWriter(content, Json.Utf8, 16384, leaveOpen: true))
                using (var writer = new JsonTextWriter(text) { Formatting = Formatting.None, CloseOutput = false })
                {
                    foreach (var line in lines)
                    {
                        line.WriteTo(writer);
                        text.Write('\n');
                        count++;
                    }
                }
                Record(path, content.BytesWritten, Hex(hash.GetHashAndReset()), count);
            }
        }

        // Count and hash the exact UTF-8 bytes before the archive compresses them.
        private sealed class HashedOutput : Stream
        {
            private readonly Stream _output;
            private readonly IncrementalHash _hash;

            internal HashedOutput(Stream output, IncrementalHash hash)
            {
                _output = output;
                _hash = hash;
            }

            internal long BytesWritten { get; private set; }
            public override void Write(byte[] buffer, int offset, int count)
            {
                _output.Write(buffer, offset, count);
                _hash.AppendData(buffer, offset, count);
                BytesWritten += count;
            }

            public override void Flush() => _output.Flush();
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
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
