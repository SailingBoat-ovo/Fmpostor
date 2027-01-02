using System;
using System.Linq;
using System.Threading.Tasks;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Api.Net.Messages;
using Fmpostor.Api.Net.Messages.S2C;
using Impostor.Hazel;
using Fmpostor.Server.Net.Inner;

namespace Fmpostor.Server.Net.State
{
    internal partial class Game
    {
        /// <summary>
        ///     Safe reliable UDP payload size (bytes) kept well below IPv4/IPv6 MTU so
        ///     100-player room join/sync packets are never fragmented or dropped.
        /// </summary>
        internal const int SafeUdpPayloadBytes = 950;

        private const int SinglePacketJoinedGameLimit = 1150;
        public async ValueTask SendToAllAsync(IMessageWriter writer, LimboStates states = LimboStates.NotLimbo)
        {
            foreach (var connection in GetConnections(x => x.Limbo.HasFlag(states)))
            {
                await connection.SendAsync(writer);
            }
        }

        public async ValueTask SendToAllExceptAsync(IMessageWriter writer, int senderId, LimboStates states = LimboStates.NotLimbo)
        {
            foreach (var connection in GetConnections(x =>
                x.Limbo.HasFlag(states) &&
                x.Client.Id != senderId))
            {
                await connection.SendAsync(writer);
            }
        }

        public async ValueTask SendToAsync(IMessageWriter writer, int id)
        {
            if (TryGetPlayer(id, out var player))
            {
                // Never write to a connection that is gone: Hazel's SendAsync throws
                // InvalidOperationException when the connection is not connected, and
                // with the reconnect grace period a disconnected player deliberately
                // stays in _players for a while. (The broadcast paths already filter
                // this out through GetConnections.)
                if (player.Client.Connection == null || !player.Client.Connection.IsConnected)
                {
                    return;
                }

                await player.Client.Connection.SendAsync(writer);
            }
        }

        public IMessageWriter StartRpc(uint targetNetId, RpcCalls callId, int? targetClientId = null, MessageType type = MessageType.Reliable)
        {
            var writer = StartGameData(targetClientId, type);

            writer.StartMessage(GameDataTag.RpcFlag);
            writer.WritePacked(targetNetId);
            writer.Write((byte)callId);

            return writer;
        }

        public ValueTask FinishRpcAsync(IMessageWriter writer, int? targetClientId = null)
        {
            writer.EndMessage();
            return FinishGameDataAsync(writer, targetClientId);
        }

        public IMessageWriter StartGameData(int? targetClientId = null, MessageType type = MessageType.Reliable)
        {
            var writer = MessageWriter.Get(type);

            if (targetClientId == null || targetClientId < 0)
            {
                writer.StartMessage(MessageFlags.GameData);
                Code.Serialize(writer);
            }
            else
            {
                writer.StartMessage(MessageFlags.GameDataTo);
                Code.Serialize(writer);
                writer.WritePacked(targetClientId.Value);
            }

            return writer;
        }

        public ValueTask FinishGameDataAsync(IMessageWriter writer, int? targetClientId = null)
        {
            writer.EndMessage();

            return targetClientId.HasValue
                ? SendToAsync(writer, targetClientId.Value)
                : SendToAllAsync(writer);
        }

        private void WriteRemovePlayerMessage(IMessageWriter message, bool clear, int playerId, DisconnectReason reason)
        {
            Message04RemovePlayerS2C.Serialize(message, clear, Code, playerId, HostId, reason);
        }

        private void WriteJoinedGameMessage(IMessageWriter message, bool clear, IClientPlayer player)
        {
            var players = _players
                .Where(x => x.Value != player)
                .Select(x => x.Value)
                .ToArray();

            Message07JoinedGameS2C.Serialize(message, clear, Code, player.Client.Id, HostId, players);
        }

        /// <summary>
        ///     Sends JoinedGame + AlterGame to a joining player. In normal rooms (&lt;=15 players and under MTU)
        ///     this stays a single packet; in large rooms (16..127 players) the host and initial slice go in
        ///     JoinedGame and the remaining existing players follow in MTU-safe JoinGame chunks.
        /// </summary>
        internal async ValueTask SendJoinedGameMessagesAsync(ClientPlayer sender)
        {
            var otherPlayers = _players.Values
                .Where(x => x != sender)
                .OrderByDescending(x => x.Client.Id == HostId)
                .Cast<IClientPlayer>()
                .ToArray();

            if (otherPlayers.Length <= 14)
            {
                using var single = MessageWriter.Get(MessageType.Reliable);
                Message07JoinedGameS2C.Serialize(single, false, Code, sender.Client.Id, HostId, otherPlayers);
                WriteAlterGameMessage(single, false, IsPublic);

                if (single.Length <= SinglePacketJoinedGameLimit)
                {
                    await SendToAsync(single, sender.Client.Id);
                    return;
                }
            }

            var firstCount = 0;
            if (otherPlayers.Length > 0)
            {
                using var probe = MessageWriter.Get(MessageType.Reliable);
                for (var i = 0; i < otherPlayers.Length; i++)
                {
                    probe.Clear(MessageType.Reliable);
                    var candidate = new IClientPlayer[i + 1];
                    Array.Copy(otherPlayers, candidate, i + 1);
                    Message07JoinedGameS2C.Serialize(probe, false, Code, sender.Client.Id, HostId, candidate);
                    WriteAlterGameMessage(probe, false, IsPublic);

                    if (probe.Length > SafeUdpPayloadBytes && i > 0)
                    {
                        break;
                    }

                    firstCount = i + 1;
                    if (probe.Length >= SafeUdpPayloadBytes)
                    {
                        break;
                    }
                }
            }

            var firstBatch = firstCount == 0
                ? Array.Empty<IClientPlayer>()
                : otherPlayers.Take(firstCount).ToArray();

            using (var joinedPacket = MessageWriter.Get(MessageType.Reliable))
            {
                Message07JoinedGameS2C.Serialize(joinedPacket, false, Code, sender.Client.Id, HostId, firstBatch);
                WriteAlterGameMessage(joinedPacket, false, IsPublic);
                await SendToAsync(joinedPacket, sender.Client.Id);
            }

            if (firstCount >= otherPlayers.Length)
            {
                return;
            }

            using var chunk = MessageWriter.Get(MessageType.Reliable);
            using var singleJoin = MessageWriter.Get(MessageType.Reliable);

            for (var i = firstCount; i < otherPlayers.Length; i++)
            {
                singleJoin.Clear(MessageType.Reliable);
                Message01JoinGameS2C.SerializeJoin(singleJoin, false, Code, otherPlayers[i], HostId);
                var entryBytes = singleJoin.Length - 3;

                if (chunk.Length > 3 && chunk.Length + entryBytes > SafeUdpPayloadBytes)
                {
                    await SendToAsync(chunk, sender.Client.Id);
                    chunk.Clear(MessageType.Reliable);
                }

                Message01JoinGameS2C.SerializeJoin(chunk, false, Code, otherPlayers[i], HostId);
            }

            if (chunk.Length > 3)
            {
                await SendToAsync(chunk, sender.Client.Id);
            }
        }

        private void WriteAlterGameMessage(IMessageWriter message, bool clear, bool isPublic)
        {
            Message10AlterGameS2C.Serialize(message, clear, Code, isPublic);
        }

        private void WriteKickPlayerMessage(IMessageWriter message, bool clear, int playerId, bool isBan)
        {
            Message11KickPlayerS2C.Serialize(message, clear, Code, playerId, isBan);
        }

        private void WriteWaitForHostMessage(IMessageWriter message, bool clear, IClientPlayer player)
        {
            Message12WaitForHostS2C.Serialize(message, clear, Code, player.Client.Id);
        }

        private async ValueTask WriteObjectSpawnPayloadAsync(IMessageWriter writer, InnerNetObject obj)
        {
            writer.StartMessage(GameDataTag.SpawnFlag);
            writer.WritePacked(SpawnableObjectIds[obj.GetType()]);
            writer.WritePacked(obj.OwnerId);
            writer.Write((byte)obj.SpawnFlags);

            var components = obj.GetComponentsInChildren<InnerNetObject>();
            writer.WritePacked(components.Count);
            foreach (var component in components)
            {
                writer.WritePacked(obj.NetId);
                writer.StartMessage(1);
                await component.SerializeAsync(writer, true);
                writer.EndMessage();
            }

            writer.EndMessage();
        }

        private async ValueTask SendObjectSpawnAsync(InnerNetObject obj, int? targetClientId = null)
        {
            using var writer = StartGameData(targetClientId);
            await WriteObjectSpawnPayloadAsync(writer, obj);
            await FinishGameDataAsync(writer, targetClientId);
        }

        private async ValueTask SendObjectDespawnAsync(InnerNetObject obj, int? targetClientId = null)
        {
            using var writer = StartGameData(targetClientId);
            writer.StartMessage(GameDataTag.DespawnFlag);
            writer.WritePacked(obj.NetId);
            writer.EndMessage();
            await FinishGameDataAsync(writer, targetClientId);
        }
    }
}
