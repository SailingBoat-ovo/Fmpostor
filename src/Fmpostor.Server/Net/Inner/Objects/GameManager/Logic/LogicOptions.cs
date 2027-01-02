using System.Threading.Tasks;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Server.Events;
using Fmpostor.Server.Net.State;

namespace Fmpostor.Server.Net.Inner.Objects.GameManager.Logic;

internal abstract class LogicOptions : GameLogicComponent
{
    private readonly Game _game;
    private readonly IEventManager _eventManager;

    protected LogicOptions(Game game, IEventManager eventManager)
    {
        _game = game;
        _eventManager = eventManager;
    }

    public override ValueTask<bool> SerializeAsync(IMessageWriter writer, bool initialState)
    {
        GameOptionsFactory.Serialize(writer, _game.Options);
        return ValueTask.FromResult(true);
    }

    public override async ValueTask DeserializeAsync(IMessageReader reader, bool initialState)
    {
        GameOptionsFactory.DeserializeInto(reader, _game.Options);

        var cap = _game.GetEffectiveMaxPlayersCap();
        if (_game.Options.MaxPlayers > cap)
        {
            _game.Options.MaxPlayers = (byte)cap;
        }

        await _eventManager.CallAsync(new GameOptionsChangedEvent(
            _game,
            Api.Events.IGameOptionsChangedEvent.ChangeReason.Host
        ));
    }
}
