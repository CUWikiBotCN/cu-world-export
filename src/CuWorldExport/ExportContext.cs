using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace CuWorldExport
{
    // Shared state of one export: registries, skip counters and caught errors.
    internal sealed class ExportContext
    {
        private const int MaxSamples = 10;
        private const int MaxErrors = 500;

        internal readonly SpriteTable Sprites = new SpriteTable();
        internal readonly MaterialTable Materials = new MaterialTable();
        internal readonly TextureTable Textures = new TextureTable();
        internal readonly TileAssetTable TileAssets;
        internal readonly FieldDumper Fields;
        internal readonly List<string> Warnings = new List<string>();
        internal readonly Dictionary<string, long> Timings = new Dictionary<string, long>();
        internal HashSet<int> ForcedIk = new HashSet<int>();
        internal Compat.MultiplayerState Multiplayer;
        internal LocalizedNames Names;
        internal readonly Dictionary<string, long> Stats = new Dictionary<string, long>();

        // Sink writes of data already captured in the snapshot frame. They run on a worker
        // thread after that frame; nothing else touches the sink while they run.
        internal readonly List<Action> Deferred = new List<Action>();

        private readonly Dictionary<string, int> _skipCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, List<string>> _skipSamples = new Dictionary<string, List<string>>();
        private readonly JArray _errors = new JArray();
        private int _errorCount;

        internal ExportContext(int maxCollectionItems, int maxDepth)
        {
            Fields = new FieldDumper(maxCollectionItems, maxDepth);
            TileAssets = new TileAssetTable(Sprites);
        }

        internal void Skip(string reason, string path)
        {
            _skipCounts.TryGetValue(reason, out var n);
            _skipCounts[reason] = n + 1;
            if (!_skipSamples.TryGetValue(reason, out var list))
            {
                list = new List<string>();
                _skipSamples[reason] = list;
            }
            if (list.Count < MaxSamples)
            {
                list.Add(path);
            }
        }

        internal void Error(string path, string component, Exception e)
        {
            _errorCount++;
            if (_errors.Count < MaxErrors)
            {
                _errors.Add(new JObject
                {
                    ["path"] = path,
                    ["component"] = component,
                    ["message"] = e.GetType().Name + ": " + e.Message,
                });
            }
        }

        internal int ErrorCount => _errorCount;

        internal JObject SkippedJson()
        {
            var counts = new JObject();
            foreach (var kv in _skipCounts)
            {
                counts[kv.Key] = kv.Value;
            }
            var samples = new JObject();
            foreach (var kv in _skipSamples)
            {
                samples[kv.Key] = new JArray(kv.Value);
            }
            return new JObject
            {
                ["counts"] = counts,
                ["samples"] = samples,
                ["errors"] = _errors,
                ["error_count"] = _errorCount,
            };
        }
    }
}
