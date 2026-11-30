using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static CuWorldExport.Compat.ModReflection;

namespace CuWorldExport.Compat
{
    internal sealed class MultiplayerPlayer
    {
        internal int Index;
        internal ushort NetId;
        internal string Name;
        internal bool Local;
        internal bool Host;
        internal Body Body;
    }

    internal sealed class MultiplayerState
    {
        private static readonly string[] NamePrefixes =
        {
            "Character_", "Body_", "CharacterNametag_", "GenCharacter_", "PlayerObject_",
            "fingerpointercircle_", "fingerpointerarrow_",
        };

        internal string Role;
        internal bool Anonymized;
        internal readonly List<MultiplayerPlayer> Players = new List<MultiplayerPlayer>();
        internal readonly HashSet<int> ChunkSleepObjectIds = new HashSet<int>();
        internal readonly HashSet<int> NetSyncedObjectIds = new HashSet<int>();

        internal string Alias(MultiplayerPlayer player) => "Player " + player.Index;

        internal MultiplayerPlayer PlayerWithRoot(Transform root) =>
            Players.FirstOrDefault(p => p.Body != null && p.Body.transform.root == root);

        // Together names objects <prefix><name> or <prefix><name>_<suffix>, and the nametag
        // text is the name. Whole path segments are compared, so a name that is part of a
        // longer word is left alone.
        internal void ReplaceNames(JToken token)
        {
            switch (token)
            {
                case JObject o:
                    foreach (var property in o.Properties())
                    {
                        ReplaceNames(property.Value);
                    }
                    break;
                case JArray a:
                    foreach (var item in a)
                    {
                        ReplaceNames(item);
                    }
                    break;
                case JValue v when v.Type == JTokenType.String:
                    v.Value = ReplaceNames((string)v.Value);
                    break;
            }
        }

        private string ReplaceNames(string text)
        {
            var segments = text.Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                segments[i] = ReplaceSegment(segments[i]);
            }
            return string.Join("/", segments);
        }

        private string ReplaceSegment(string segment)
        {
            // Longest names first, so Body_A_B belongs to a player "A_B" before a player "A".
            foreach (var player in Players.Where(p => !string.IsNullOrEmpty(p.Name)).OrderByDescending(p => p.Name.Length))
            {
                if (segment == player.Name)
                {
                    return Alias(player);
                }
                foreach (var prefix in NamePrefixes)
                {
                    var named = prefix + player.Name;
                    if (segment == named || segment.StartsWith(named + "_"))
                    {
                        return prefix + Alias(player) + segment.Substring(named.Length);
                    }
                }
            }
            return segment;
        }
    }

    // Casualties Together switches itself off by destroying its plugin object, so a loaded
    // but switched-off Together has no state to read.
    internal static class TogetherCompat
    {
        internal const string Guid = "CasualtiesMP";
        internal const string Source = "casualties_together";
        internal const string ChunkSleepMark = Source + ":chunk_sleep";

        private static bool _probed;
        private static ModReflection _mod;
        private static PropertyInfo _isRunning;
        private static PropertyInfo _isClient;
        private static PropertyInfo _isHost;
        private static FieldInfo _players;
        private static FieldInfo _chunkSleepEntries;
        private static FieldInfo _syncRegistry;

        internal static ModReflection Mod
        {
            get
            {
                Probe();
                return _mod;
            }
        }

        private static void Probe()
        {
            if (_probed)
            {
                return;
            }
            _probed = true;
            _mod = ForLoadedPlugin(Guid);
            if (_mod == null)
            {
                return;
            }
            var net = _mod.FindType("Together.Net");
            _isRunning = _mod.FindStaticProperty(net, "IsRunning");
            _isClient = _mod.FindStaticProperty(net, "IsClient");
            _isHost = _mod.FindStaticProperty(net, "IsHost");
            _players = _mod.FindStaticField(_mod.FindType("Together.ScavPlayer"), "ClientIdToPlayerDict");
            _chunkSleepEntries = _mod.FindStaticField(_mod.FindType("Together.ChunkSleep"), "ById");
            _syncRegistry = _mod.FindStaticField(_mod.FindType("Together.NetObjectRegistry"), "SyncRegistry");
            if (_mod.MissingMembers.Count > 0)
            {
                Plugin.Log.LogWarning("Casualties Together members not found, their data is left out of exports: " + string.Join(", ", _mod.MissingMembers));
            }
        }

        internal static MultiplayerState Capture(bool anonymize, ExportContext ctx)
        {
            var state = new MultiplayerState { Anonymized = anonymize, Role = Role() };
            ReadSection(ctx, Source, "players", () => { ReadPlayers(state); return null; });
            ReadSection(ctx, Source, "chunk_sleep", () => { ReadChunkSleep(state); return null; });
            ReadSection(ctx, Source, "net_synced", () => { ReadSyncRegistry(state); return null; });
            return state;
        }

        internal static string Role()
        {
            if (!(_isRunning?.GetValue(null) is bool running))
            {
                return null;
            }
            if (!running)
            {
                return "offline";
            }
            if (_isClient?.GetValue(null) is true)
            {
                return "client";
            }
            return _isHost?.GetValue(null) is true ? "host" : "dedicated_server";
        }

        private static void ReadPlayers(MultiplayerState state)
        {
            if (!(_players?.GetValue(null) is IDictionary players))
            {
                return;
            }
            var list = new List<MultiplayerPlayer>();
            foreach (var player in players.Values)
            {
                var body = Member(player, "body") as Body;
                list.Add(new MultiplayerPlayer
                {
                    NetId = Member(Member(player, "playerId"), "id") is ushort id ? id : (ushort)0,
                    Name = Member(player, "playerName") as string,
                    Local = Member(player, "IsLocal") is true,
                    Host = Member(player, "IsHost") is true,
                    Body = body != null ? body : null,
                });
            }
            foreach (var player in list.OrderBy(p => p.NetId))
            {
                player.Index = state.Players.Count + 1;
                state.Players.Add(player);
            }
        }

        private static void ReadChunkSleep(MultiplayerState state)
        {
            if (!(_chunkSleepEntries?.GetValue(null) is IDictionary entries))
            {
                return;
            }
            foreach (DictionaryEntry kv in entries)
            {
                var go = Member(kv.Value, "Go") as GameObject;
                if (Member(kv.Value, "Asleep") is true && go != null && !go.activeSelf)
                {
                    state.ChunkSleepObjectIds.Add(go.GetInstanceID());
                }
            }
        }

        private static void ReadSyncRegistry(MultiplayerState state)
        {
            if (!(_syncRegistry?.GetValue(null) is IDictionary registry))
            {
                return;
            }
            foreach (var key in registry.Keys)
            {
                if (key is GameObject go && go != null)
                {
                    state.NetSyncedObjectIds.Add(go.GetInstanceID());
                }
            }
        }

        internal static JObject ToJson(MultiplayerState state)
        {
            var players = new JArray();
            foreach (var p in state.Players)
            {
                var hasBody = p.Body != null;
                players.Add(new JObject
                {
                    ["index"] = p.Index,
                    ["name"] = state.Anonymized ? state.Alias(p) : p.Name,
                    ["local"] = p.Local,
                    ["host"] = p.Host,
                    ["object"] = hasBody ? (JToken)p.Body.transform.root.gameObject.GetInstanceID() : null,
                    ["body"] = hasBody ? (JToken)p.Body.gameObject.GetInstanceID() : null,
                    ["char_type"] = hasBody ? (JToken)p.Body.charType : null,
                    ["position"] = hasBody ? Json.V2(p.Body.transform.position) : null,
                    ["alive"] = hasBody ? (JToken)(p.Body.brainHealth > 0f) : null,
                });
            }
            return new JObject
            {
                ["mod"] = Source,
                ["version"] = _mod.Version,
                ["role"] = state.Role,
                ["anonymized"] = state.Anonymized,
                ["players"] = players,
                ["chunk_sleep_objects"] = state.ChunkSleepObjectIds.Count,
                ["net_synced_objects"] = state.NetSyncedObjectIds.Count,
                ["lookups_missing"] = new JArray(_mod.MissingMembers),
            };
        }
    }
}
