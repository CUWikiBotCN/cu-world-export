using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;

namespace CuWorldExport.MapSync
{
    // Everything this plugin uses from Casualties Together, found by name. Together's block
    // sync: a client sends the hashes of an 8x8 region of 32x32 sync chunks, and the host
    // sends back every chunk whose hash differs from its own.
    internal sealed class TogetherLink
    {
        internal const string Guid = "CasualtiesMP";
        private const string RequestMessage = "SERVER_HeyUhhMyChunksAreLikeThisBruh";

        internal readonly string Version;
        internal readonly int ChunkTiles;
        internal readonly int Dimension;
        internal readonly int RegionSize;
        internal readonly MethodInfo ChunkReceiver;

        private readonly PropertyInfo _isRunning;
        private readonly PropertyInfo _isClient;
        private readonly PropertyInfo _isServer;
        private readonly MethodInfo _createWriter;
        private readonly MethodInfo _clientSend;
        private readonly MethodInfo _hashRegion;
        private readonly object _requestId;
        private readonly object _reliable;
        private MethodInfo _putByte;
        private MethodInfo _putUInt;

        private TogetherLink(Assembly together, string version, List<string> missing)
        {
            Version = version;
            T Need<T>(T member, string name) where T : class
            {
                if (member == null)
                {
                    missing.Add(name);
                }
                return member;
            }

            const BindingFlags statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var net = Need(together.GetType("Together.Net"), "Together.Net");
            var sync = Need(together.GetType("Together.WorldChunkSync"), "Together.WorldChunkSync");
            var messages = Need(together.GetType("Together.NetmsgId"), "Together.NetmsgId");
            if (net == null || sync == null || messages == null)
            {
                return;
            }
            _isRunning = Need(net.GetProperty("IsRunning", statics), "Net.IsRunning");
            _isClient = Need(net.GetProperty("IsClient", statics), "Net.IsClient");
            _isServer = Need(net.GetProperty("IsServer", statics), "Net.IsServer");
            _createWriter = Need(net.GetMethods(statics).FirstOrDefault(m => m.Name == "CreateWriter"
                && m.GetParameters().Length == 1 && ElementType(m.GetParameters()[0]) == typeof(Enum)), "Net.CreateWriter(Enum)");
            _clientSend = Need(net.GetMethods(statics).FirstOrDefault(m => m.Name == "Client_Send"
                && m.GetParameters().Length == 2 && ElementType(m.GetParameters()[0]).IsEnum
                && ElementType(m.GetParameters()[1]).Name == "NetDataWriter"), "Net.Client_Send(DeliveryMethod, NetDataWriter)");
            _hashRegion = Need(sync.GetMethod("HashRegion", statics), "WorldChunkSync.HashRegion");
            ChunkReceiver = Need(sync.GetMethod("ClientReceiver_WorldTilemapChunk", statics), "WorldChunkSync.ClientReceiver_WorldTilemapChunk");
            ChunkTiles = Constant(sync, "SYNCCHUNK_TILESIZE", missing);
            Dimension = Constant(sync, "SYNCCHUNK_DIMENSION", missing);
            RegionSize = Constant(sync, "SYNCREGION_SIZE", missing);
            if (Enum.GetNames(messages).Contains(RequestMessage))
            {
                _requestId = Enum.Parse(messages, RequestMessage);
            }
            else
            {
                missing.Add("NetmsgId." + RequestMessage);
            }
            if (_clientSend != null)
            {
                var delivery = ElementType(_clientSend.GetParameters()[0]);
                if (Enum.GetNames(delivery).Contains("ReliableUnordered"))
                {
                    _reliable = Enum.Parse(delivery, "ReliableUnordered");
                }
                else
                {
                    missing.Add("DeliveryMethod.ReliableUnordered");
                }
            }
        }

        internal static TogetherLink Find(out List<string> missing)
        {
            missing = new List<string>();
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info) || info.Instance == null)
            {
                return null;
            }
            return new TogetherLink(info.Instance.GetType().Assembly, info.Metadata.Version.ToString(), missing);
        }

        private static Type ElementType(ParameterInfo p) => p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType;

        private static int Constant(Type type, string name, List<string> missing)
        {
            if (type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetRawConstantValue() is int value)
            {
                return value;
            }
            missing.Add("WorldChunkSync." + name);
            return 0;
        }

        internal bool IsPureClient =>
            _isRunning.GetValue(null) is true && _isClient.GetValue(null) is true && _isServer.GetValue(null) is false;

        internal uint Hash(ushort[,] blocks, int chunkX, int chunkY)
        {
            var x0 = chunkX * ChunkTiles;
            var y0 = chunkY * ChunkTiles;
            return (uint)_hashRegion.Invoke(null, new object[] { blocks, x0, x0 + ChunkTiles, y0, y0 + ChunkTiles });
        }

        // The same message TilemapSyncUpdate sends: region corner, then one hash per chunk,
        // rows bottom to top, columns left to right.
        internal void SendRequest(int cornerX, int cornerY, uint[,] hashes)
        {
            var writer = _createWriter.Invoke(null, new[] { _requestId });
            if (_putByte == null)
            {
                _putByte = writer.GetType().GetMethod("Put", new[] { typeof(byte) });
                _putUInt = writer.GetType().GetMethod("Put", new[] { typeof(uint) });
                if (_putByte == null || _putUInt == null)
                {
                    throw new MissingMethodException(writer.GetType().FullName, "Put(byte) / Put(uint)");
                }
            }
            _putByte.Invoke(writer, new object[] { (byte)cornerX });
            _putByte.Invoke(writer, new object[] { (byte)cornerY });
            for (var y = 0; y < RegionSize; y++)
            {
                for (var x = 0; x < RegionSize; x++)
                {
                    _putUInt.Invoke(writer, new object[] { hashes[x, y] });
                }
            }
            _clientSend.Invoke(null, new[] { _reliable, writer });
        }
    }
}
