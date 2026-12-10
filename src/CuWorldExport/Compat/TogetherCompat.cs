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
        internal bool? BodyFrozen;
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
        // Object instance id to the mark of the first Together mechanism that switched it off.
        internal readonly Dictionary<int, string> InactiveBy = new Dictionary<int, string>();
        internal readonly HashSet<int> NetSyncedObjectIds = new HashSet<int>();

        internal string Alias(MultiplayerPlayer player) => "Player " + player.Index;

        internal void MarkInactive(GameObject go, string mark)
        {
            if (go != null && !go.activeSelf && !InactiveBy.ContainsKey(go.GetInstanceID()))
            {
                InactiveBy.Add(go.GetInstanceID(), mark);
            }
        }

        internal bool SwitchedOffOnlyByMods(Transform t)
        {
            for (var cur = t; cur != null; cur = cur.parent)
            {
                if (!cur.gameObject.activeSelf && !InactiveBy.ContainsKey(cur.gameObject.GetInstanceID()))
                {
                    return false;
                }
            }
            return true;
        }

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
        internal const string CullWorldMark = Source + ":cull_world";
        internal const string WallholeZonesMark = Source + ":wallhole_zones";

        private static bool _probed;
        private static ModReflection _mod;
        private static PropertyInfo _isRunning;
        private static PropertyInfo _isClient;
        private static PropertyInfo _isHost;
        private static FieldInfo _players;
        private static FieldInfo _chunkSleepEntries;
        private static FieldInfo _syncRegistry;
        private static FieldInfo _cullEntries;
        private static FieldInfo _wallholes;
        private static FieldInfo _farBodies;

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
            _cullEntries = _mod.FindStaticField(_mod.FindType("Together.CullWorld"), "Entries");
            _wallholes = _mod.FindStaticField(_mod.FindType("Together.WallholeZones"), "Holes");
            _farBodies = _mod.FindStaticField(_mod.FindType("Together.FarBody"), "Held");
            if (_mod.MissingMembers.Count > 0)
            {
                Plugin.Log.LogWarning("Casualties Together members not found, their data is left out of exports: " + string.Join(", ", _mod.MissingMembers));
            }
        }

        internal static MultiplayerState Capture(bool anonymize, ExportContext ctx)
        {
            var state = new MultiplayerState { Anonymized = anonymize, Role = Role() };
            ReadSection(ctx, Source, "players", () => { ReadPlayers(state); return null; });
            ReadSection(ctx, Source, "far_bodies", () => { ReadFarBodies(state); return null; });
            ReadSection(ctx, Source, "chunk_sleep", () => { ReadChunkSleep(state); return null; });
            ReadSection(ctx, Source, "cull_world", () => { ReadCullWorld(state); return null; });
            ReadSection(ctx, Source, "wallhole_zones", () => { ReadWallholeZones(state); return null; });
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

        // Up to 5.5.6. From 5.5.7 ChunkSleep only lists objects and leaves switching them off to CullWorld.
        private static void ReadChunkSleep(MultiplayerState state)
        {
            if (!(_chunkSleepEntries?.GetValue(null) is IDictionary entries))
            {
                return;
            }
            foreach (DictionaryEntry kv in entries)
            {
                if (Member(kv.Value, "Asleep") is true)
                {
                    state.MarkInactive(Member(kv.Value, "Go") as GameObject, ChunkSleepMark);
                }
            }
        }

        // In 5.5.6: props and enemies outside the camera view that ChunkSleep still keeps awake.
        // From 5.5.7: every far object, since ChunkSleep no longer switches any off.
        private static void ReadCullWorld(MultiplayerState state)
        {
            if (!(_cullEntries?.GetValue(null) is IEnumerable entries))
            {
                return;
            }
            foreach (var entry in entries)
            {
                if (Member(entry, "Parked") is true)
                {
                    state.MarkInactive(Member(entry, "Go") as GameObject, CullWorldMark);
                }
            }
        }

        // Wall holes outside the 3×3 chunks around this machine's own player.
        private static void ReadWallholeZones(MultiplayerState state)
        {
            if (!(_wallholes?.GetValue(null) is IEnumerable holes))
            {
                return;
            }
            foreach (var hole in holes)
            {
                if (Member(hole, "On") is false)
                {
                    state.MarkInactive(Member(hole, "Go") as GameObject, WallholeZonesMark);
                }
            }
        }

        // From 5.5.6 a client stops simulating remote players outside its view.
        private static void ReadFarBodies(MultiplayerState state)
        {
            var held = _farBodies?.GetValue(null) as IDictionary;
            var frozenBodies = new HashSet<Body>();
            if (held != null)
            {
                foreach (var netBody in held.Keys)
                {
                    if (Member(netBody, "body") is Body body && body != null)
                    {
                        frozenBodies.Add(body);
                    }
                }
            }
            foreach (var player in state.Players)
            {
                if (player.Local || state.Role != "client")
                {
                    player.BodyFrozen = false;
                }
                else if (held != null)
                {
                    player.BodyFrozen = player.Body != null && frozenBodies.Contains(player.Body);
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
                    ["body_frozen"] = p.BodyFrozen,
                });
            }
            return new JObject
            {
                ["mod"] = Source,
                ["version"] = _mod.Version,
                ["role"] = state.Role,
                ["anonymized"] = state.Anonymized,
                ["players"] = players,
                ["chunk_sleep_objects"] = state.InactiveBy.Values.Count(mark => mark == ChunkSleepMark),
                ["inactive_by_counts"] = JObject.FromObject(state.InactiveBy.Values.GroupBy(mark => mark).ToDictionary(g => g.Key, g => g.Count())),
                ["net_synced_objects"] = state.NetSyncedObjectIds.Count,
                ["lookups_missing"] = new JArray(_mod.MissingMembers),
            };
        }
    }
}
