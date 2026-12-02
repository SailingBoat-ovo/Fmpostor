using System;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Api.Net.Messages;
using Fmpostor.Api.Net.Messages.C2S;
using Impostor.Hazel;
using Impostor.Hazel.Abstractions;
using Impostor.Hazel.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.ObjectPool;
using Xunit;

namespace Fmpostor.Tests
{
    public class HostModdedGameMessageTests
    {
        private static readonly ObjectPool<MessageReader> ReaderPool = CreateReaderPool();

        private static ObjectPool<MessageReader> CreateReaderPool()
        {
            var services = new ServiceCollection();
            services.AddHazel();
            return services.BuildServiceProvider().GetRequiredService<ObjectPool<MessageReader>>();
        }

        [Fact]
        public void HostModdedGameRoundTripsOptionsAndGuid()
        {
            var modGuid = Guid.Parse("316e7f61-f150-4ac0-b2cd-7f3cc7225963");
            var options = new NormalGameOptions { MaxPlayers = 13, NumImpostors = 2, Map = MapTypes.Polus };

            using var writer = MessageWriter.Get(MessageType.Unreliable);
            Message00HostGameC2S.SerializeModded(writer, options, CrossplayFlags.All, GameFilterOptions.CreateDefault(), modGuid);

            var bytes = writer.Buffer.AsSpan(0, writer.Length).ToArray();
            using var root = ReaderPool.Get();
            root.Update(bytes, 1);
            using var message = root.ReadMessage();

            Assert.Equal(MessageFlags.HostModdedGame, message.Tag);

            Message00HostGameC2S.DeserializeModded(message, out var readOptions, out var crossplay, out _, out var readGuid);

            Assert.Equal(modGuid, readGuid);
            Assert.Equal(CrossplayFlags.All, crossplay);
            var normal = Assert.IsType<NormalGameOptions>(readOptions);
            Assert.Equal(13, normal.MaxPlayers);
            Assert.Equal(2, normal.NumImpostors);
            Assert.Equal(MapTypes.Polus, normal.Map);
            Assert.Equal(message.Length, message.Position);
        }

        [Fact]
        public void HostModdedGameIsAKnownFlag()
        {
            Assert.Equal(25, MessageFlags.HostModdedGame);
            Assert.Equal("HostModdedGame", MessageFlags.FlagToString(25));
        }
    }
}
