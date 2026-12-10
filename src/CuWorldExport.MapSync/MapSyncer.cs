using System;
using HarmonyLib;
using UnityEngine;

namespace CuWorldExport.MapSync
{
    // Asks the host about one region of sync chunks at a time, away from the region Together
    // already checks around the player.
    //
    // Each region is sent twice. Every request carries one wrong hash (the probe), so the host
    // always sends that chunk back; its arrival shows the request got through. A chunk counts as
    // confirmed after the second request: either the host sent it (the client now holds the
    // host's copy) or the host found it equal. A correction lost in both passes still looks
    // like a match.
    //
    // From Together 5.5.7 the host does not send the same chunk to the same player again within
    // 2 s. The probe is therefore a chunk that has not arrived lately, and the second pass waits
    // until the region has been quiet that long, so the host can resend corrections lost in the first.
    internal sealed class MapSyncer
    {
        private const int AscentDepth = 10;
        private const int FixedSceneDepth = 11;
        private const float LayerSettleSeconds = 15f;
        private const float MinWaitSeconds = 1.5f;
        private const float QuietSeconds = 1f;
        private const float MaxWaitSeconds = 15f;
        private const int MaxAttempts = 3;
        private const int MaxProbeMisses = 5;
        private const uint ProbeMask = 0xA5A5A5A5u;
        private const float ResendCooldownSeconds = 2.5f;

        private static readonly AccessTools.FieldRef<WorldGeneration, ushort[,]> WorldBlocks =
            AccessTools.FieldRefAccess<WorldGeneration, ushort[,]>("worldBlocks");

        private sealed class Request
        {
            internal int X;
            internal int Y;
            internal int Pass;
            internal int Attempt;
            internal int ProbeX;
            internal int ProbeY;
            internal float SentAt;
        }

        private readonly TogetherLink _link;
        private readonly Plugin _plugin;
        private WorldGeneration _world;
        private int _depth = int.MinValue;
        private float _layerStart;
        private float _nextAt;
        private int _probeMisses;
        private Request _pending;
        private Request _retry;

        internal MapSyncer(TogetherLink link, Plugin plugin)
        {
            _link = link;
            _plugin = plugin;
        }

        internal bool Stopped { get; private set; }

        internal void Tick()
        {
            var world = WorldGeneration.world;
            if (world == null || world.generatingWorld || !world.worldExists || !_link.IsPureClient)
            {
                MapSyncState.State = "waiting";
                return;
            }
            var now = Time.realtimeSinceStartup;
            if (world != _world || world.biomeDepth != _depth)
            {
                StartLayer(world, now);
            }
            if (world.biomeDepth == FixedSceneDepth || now < _layerStart + LayerSettleSeconds || now < _nextAt)
            {
                return;
            }
            if (Time.unscaledDeltaTime * 1000f > _plugin.MaxFrameMilliseconds.Value)
            {
                _nextAt = now + 1f;
                return;
            }
            MapSyncState.State = "running";
            if (_retry != null)
            {
                Send(world, _retry.X, _retry.Y, _retry.Pass, _retry.Attempt + 1, now);
                _retry = null;
                return;
            }
            if (_pending == null)
            {
                StartRegion(world, now);
                return;
            }
            var waited = now - _pending.SentAt;
            var hostStillSending = now - ChunkReplies.LastAnyAt < QuietSeconds;
            var regionInCooldown = _pending.Pass == 1 && now - LastReplyIn(_pending) < ResendCooldownSeconds;
            if (waited < MinWaitSeconds || ((hostStillSending || regionInCooldown) && waited < MaxWaitSeconds))
            {
                return;
            }
            if (ChunkReplies.ReceivedAt[_pending.ProbeX, _pending.ProbeY] < _pending.SentAt)
            {
                ProbeMissed(now);
                return;
            }
            _probeMisses = 0;
            if (_pending.Pass == 1)
            {
                Send(world, _pending.X, _pending.Y, 2, 0, now);
                return;
            }
            Confirm(_pending);
            _pending = null;
            _nextAt = now + _plugin.IntervalSeconds.Value;
        }

        private void StartLayer(WorldGeneration world, float now)
        {
            _world = world;
            _depth = world.biomeDepth;
            _layerStart = now;
            _pending = null;
            _retry = null;
            var dimension = _link.Dimension;
            var confirmed = new float[dimension, dimension];
            for (var x = 0; x < dimension; x++)
            {
                for (var y = 0; y < dimension; y++)
                {
                    confirmed[x, y] = float.NaN;
                }
            }
            MapSyncState.ConfirmedAt = confirmed;
            ChunkReplies.Reset(dimension, _link.ChunkTiles);
        }

        private void StartRegion(WorldGeneration world, float now)
        {
            if (!PickRegion(world, now, out var x, out var y))
            {
                MapSyncState.State = "idle";
                _nextAt = now + _plugin.IntervalSeconds.Value * 5f;
                return;
            }
            Send(world, x, y, 1, 0, now);
        }

        private void ProbeMissed(float now)
        {
            _probeMisses++;
            if (MapSyncState.ReceiverCalls > 0 && MapSyncState.ChunksReceived == 0)
            {
                Stop("host chunks arrive, but their coordinates could not be noted");
                return;
            }
            if (_probeMisses >= MaxProbeMisses)
            {
                Stop("the host did not answer " + MaxProbeMisses + " region requests in a row");
                return;
            }
            // The host drops requests while its queue is long, so wait before asking again.
            if (_pending.Attempt + 1 < MaxAttempts)
            {
                _retry = _pending;
            }
            _pending = null;
            _nextAt = now + _plugin.IntervalSeconds.Value * 5f;
        }

        private float LastReplyIn(Request request)
        {
            var size = _link.RegionSize;
            var last = float.NegativeInfinity;
            for (var x = request.X; x < request.X + size; x++)
            {
                for (var y = request.Y; y < request.Y + size; y++)
                {
                    last = Mathf.Max(last, ChunkReplies.ReceivedAt[x, y]);
                }
            }
            return last;
        }

        // Falls back to the first candidate when every chunk arrived lately; a probe the host
        // leaves unanswered is retried by ProbeMissed.
        private int ProbeIndex(int cornerX, int cornerY, int pass, int attempt, float now)
        {
            var size = _link.RegionSize;
            var count = size * size;
            var first = (pass * 27 + attempt * 11) % count;
            for (var i = 0; i < count; i++)
            {
                var candidate = (first + i) % count;
                if (now - ChunkReplies.ReceivedAt[cornerX + candidate % size, cornerY + candidate / size] >= ResendCooldownSeconds)
                {
                    return candidate;
                }
            }
            return first;
        }

        private void Confirm(Request request)
        {
            var confirmed = MapSyncState.ConfirmedAt;
            var size = _link.RegionSize;
            for (var x = request.X; x < request.X + size; x++)
            {
                for (var y = request.Y; y < request.Y + size; y++)
                {
                    var receivedAt = ChunkReplies.ReceivedAt[x, y];
                    confirmed[x, y] = receivedAt >= request.SentAt ? receivedAt : request.SentAt;
                }
            }
        }

        private void Stop(string reason)
        {
            Stopped = true;
            _pending = null;
            MapSyncState.State = "stopped: " + reason;
            Plugin.Log.LogWarning("Map sync stopped: " + reason + " (requests " + MapSyncState.RegionsRequested
                + ", receiver calls " + MapSyncState.ReceiverCalls + ", chunks noted " + MapSyncState.ChunksReceived + ").");
        }

        private void Send(WorldGeneration world, int cornerX, int cornerY, int pass, int attempt, float now)
        {
            var size = _link.RegionSize;
            var probe = ProbeIndex(cornerX, cornerY, pass, attempt, now);
            var request = new Request
            {
                X = cornerX,
                Y = cornerY,
                Pass = pass,
                Attempt = attempt,
                ProbeX = cornerX + probe % size,
                ProbeY = cornerY + probe / size,
                SentAt = now,
            };
            var blocks = WorldBlocks(world);
            var hashes = new uint[size, size];
            for (var x = 0; x < size; x++)
            {
                for (var y = 0; y < size; y++)
                {
                    hashes[x, y] = _link.Hash(blocks, cornerX + x, cornerY + y);
                }
            }
            hashes[request.ProbeX - cornerX, request.ProbeY - cornerY] ^= ProbeMask;
            _link.SendRequest(cornerX, cornerY, hashes);
            _pending = request;
            MapSyncState.RegionsRequested++;
        }

        // Layers are a descent: players spawn at the top and leave at the bottom, except on the
        // ascent layer. Together already checks the player's own region, and as the player
        // goes on it checks a strip about one region wide below them. Chunks ahead but beside
        // that strip come first, then the strip further ahead, then what lies behind.
        // Chunks never confirmed come before chunks whose confirmation has aged out.
        private bool PickRegion(WorldGeneration world, float now, out int cornerX, out int cornerY)
        {
            var dimension = _link.Dimension;
            var size = _link.RegionSize;
            var half = size / 2;
            var player = SyncChunkAt(world, PlayerPosition());
            var ownX = Mathf.Clamp(player.x - half, 0, dimension - size);
            var ownY = Mathf.Clamp(player.y - half - 1, 0, dimension - size);
            var ascent = world.biomeDepth == AscentDepth;
            var recheck = _plugin.RecheckSeconds.Value;
            var confirmed = MapSyncState.ConfirmedAt;

            var best = int.MaxValue;
            var bestChunk = Vector2Int.zero;
            for (var x = 0; x < dimension; x++)
            {
                for (var y = 0; y < dimension; y++)
                {
                    if (x >= ownX && x < ownX + size && y >= ownY && y < ownY + size)
                    {
                        continue;
                    }
                    var at = confirmed[x, y];
                    var never = float.IsNaN(at);
                    if (!never && now - at < recheck)
                    {
                        continue;
                    }
                    var ahead = ascent ? y - player.y : player.y - y;
                    var aside = Math.Abs(x - player.x);
                    var tier = ahead <= 0 ? 2 : aside > half ? 0 : 1;
                    if (!never)
                    {
                        tier += 3;
                    }
                    var score = tier * 10000 + Math.Abs(ahead) * 100 + aside;
                    if (score < best)
                    {
                        best = score;
                        bestChunk = new Vector2Int(x, y);
                    }
                }
            }
            cornerX = Mathf.Clamp(bestChunk.x - half, 0, dimension - size);
            // The region reaches away from the player, so it covers what lies beyond the chunk.
            var below = bestChunk.y < player.y;
            cornerY = Mathf.Clamp(below ? bestChunk.y - (size - 1) : bestChunk.y, 0, dimension - size);
            return best != int.MaxValue;
        }

        // The position Together's TilemapSyncUpdate uses.
        private static Vector2 PlayerPosition()
        {
            var body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (body != null && body.alive)
            {
                return body.transform.position;
            }
            return Camera.main != null ? (Vector2)Camera.main.transform.position : Vector2.zero;
        }

        private Vector2Int SyncChunkAt(WorldGeneration world, Vector2 pos)
        {
            var last = _link.Dimension - 1;
            var bx = (int)(pos.x + world.halfWidth);
            var by = (int)(pos.y + world.halfHeight);
            return new Vector2Int(Mathf.Clamp(bx / _link.ChunkTiles, 0, last), Mathf.Clamp(by / _link.ChunkTiles, 0, last));
        }
    }
}
