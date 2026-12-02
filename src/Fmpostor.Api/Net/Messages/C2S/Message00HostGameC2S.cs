using System;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.GameOptions;

namespace Fmpostor.Api.Net.Messages.C2S
{
    public static class Message00HostGameC2S
    {
        public static void Serialize(IMessageWriter writer, IGameOptions gameOptions, CrossplayFlags crossplayFlags, GameFilterOptions gameFilterOptions)
        {
            writer.StartMessage(MessageFlags.HostGame);
            GameOptionsFactory.Serialize(writer, gameOptions);
            writer.Write((int)crossplayFlags);
            gameFilterOptions.Serialize(writer);
            writer.EndMessage();
        }

        /// <summary>
        /// Serializes a HostModdedGame message: the same body as HostGame followed by the mod's 16-byte GUID.
        /// </summary>
        public static void SerializeModded(IMessageWriter writer, IGameOptions gameOptions, CrossplayFlags crossplayFlags, GameFilterOptions gameFilterOptions, Guid modGuid)
        {
            writer.StartMessage(MessageFlags.HostModdedGame);
            GameOptionsFactory.Serialize(writer, gameOptions);
            writer.Write((int)crossplayFlags);
            gameFilterOptions.Serialize(writer);
            writer.Write(modGuid.ToByteArray());
            writer.EndMessage();
        }

        public static void Deserialize(IMessageReader reader, out IGameOptions gameOptions, out CrossplayFlags crossplayFlags, out GameFilterOptions gameFilterOptions)
        {
            gameOptions = GameOptionsFactory.Deserialize(reader);
            crossplayFlags = (CrossplayFlags)reader.ReadInt32();
            gameFilterOptions = GameFilterOptions.Deserialize(reader);
        }

        /// <summary>
        /// Deserializes a HostModdedGame message, sent by mods that register a mod GUID when hosting.
        /// </summary>
        public static void DeserializeModded(IMessageReader reader, out IGameOptions gameOptions, out CrossplayFlags crossplayFlags, out GameFilterOptions gameFilterOptions, out Guid modGuid)
        {
            Deserialize(reader, out gameOptions, out crossplayFlags, out gameFilterOptions);
            modGuid = new Guid(reader.ReadBytes(16).Span);
        }
    }
}
