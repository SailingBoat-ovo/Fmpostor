using System.Threading.Tasks;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Custom;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Api.Net.Inner.Objects;
using Fmpostor.Server.Net.State;

namespace Fmpostor.Server.Net.Inner.Objects
{
    internal class InnerLobbyBehaviour : InnerNetObject, IInnerLobbyBehaviour
    {
        public InnerLobbyBehaviour(ICustomMessageManager<ICustomRpc> customMessageManager, Game game) : base(customMessageManager, game)
        {
            Components.Add(this);
        }

        public override ValueTask<bool> SerializeAsync(IMessageWriter writer, bool initialState)
        {
            return new ValueTask<bool>(false);
        }

        public override ValueTask DeserializeAsync(IClientPlayer sender, IClientPlayer? target, IMessageReader reader, bool initialState)
        {
            return default;
        }

        public override async ValueTask<bool> HandleRpcAsync(ClientPlayer sender, ClientPlayer? target, RpcCalls call, IMessageReader reader)
        {
            switch (call)
            {
                case RpcCalls.LobbyTimeExpiring:
                    if (!await ValidateHost(call, sender))
                    {
                        return false;
                    }

                    if (reader.Position < reader.Length)
                    {
                        _ = reader.ReadPackedInt32();
                    }

                    if (reader.Position < reader.Length)
                    {
                        _ = reader.ReadBoolean();
                    }

                    return true;

                case RpcCalls.ExtendLobbyTimer:
                    if (!await ValidateHost(call, sender))
                    {
                        return false;
                    }

                    if (reader.Position < reader.Length)
                    {
                        _ = reader.ReadBoolean();
                    }

                    return true;

                default:
                    return await base.HandleRpcAsync(sender, target, call, reader);
            }
        }
    }
}
