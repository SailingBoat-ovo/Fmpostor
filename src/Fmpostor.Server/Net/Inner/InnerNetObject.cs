using System.Threading.Tasks;
using Fmpostor.Api.Games;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Custom;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Server.Net.State;

namespace Fmpostor.Server.Net.Inner
{
    internal abstract partial class InnerNetObject : GameObject, IInnerNetObject
    {
        private const int HostInheritId = -2;

        private readonly ICustomMessageManager<ICustomRpc> _customMessageManager;

        protected InnerNetObject(ICustomMessageManager<ICustomRpc> customMessageManager, Game game)
        {
            _customMessageManager = customMessageManager;
            Game = game;
        }

        public uint NetId { get; internal set; }

        public int OwnerId { get; internal set; }

        public Game Game { get; }

        IGame IInnerNetObject.Game => Game;

        public SpawnFlags SpawnFlags { get; internal set; }

        public bool IsOwnedBy(IClientPlayer player)
        {
            return OwnerId == player.Client.Id ||
                   (OwnerId == HostInheritId && player.IsHost);
        }

        public abstract ValueTask<bool> SerializeAsync(IMessageWriter writer, bool initialState);

        public abstract ValueTask DeserializeAsync(IClientPlayer sender, IClientPlayer? target, IMessageReader reader, bool initialState);

        public virtual async ValueTask<bool> HandleRpcAsync(ClientPlayer sender, ClientPlayer? target, RpcCalls call, IMessageReader reader)
        {
            var customResult = await HandleCustomRpcAsync(sender, target, call, reader);
            if (customResult.HasValue)
            {
                return customResult.Value;
            }

            // Reactor custom RPC (id=255, e.g. CrowdedMod SetColorRpc): pass through for Reactor clients.
            if ((byte)call == byte.MaxValue && sender.Client.Items.ContainsKey("ReactorMods"))
            {
                return true;
            }

            return await UnregisteredCall(call, sender);
        }

        protected async ValueTask<bool?> HandleCustomRpcAsync(ClientPlayer sender, ClientPlayer? target, RpcCalls call, IMessageReader reader)
        {
            if (_customMessageManager.TryGet((byte)call, out var customRpc))
            {
                return await customRpc.HandleRpcAsync(this, sender, target, reader);
            }

            return null;
        }

        internal virtual ValueTask OnSpawnAsync()
        {
            return default;
        }
    }
}
