using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Runs;
using SpireLounge.Core;
using SpireLounge.Game;
using SpireLounge.Host;

namespace SpireLounge.UI;

/// <summary>
/// What <see cref="CharacterRuleSection"/> edits: the rule of a lobby being hosted (the hosting settings, #30), or
/// the rule a room will start with (the Lounge's room setup, #36, before any lobby exists).
/// </summary>
internal interface ICharacterRuleTarget
{
    /// <summary>The rule now.</summary>
    CharacterRule Rule { get; }

    /// <summary>Takes a new rule (a lobby applies it at once).</summary>
    void SetRule(CharacterRule rule);

    /// <summary>False where there is no rule (daily, a continued run); <see cref="NoRuleKey"/> says why.</summary>
    bool Applies { get; }

    string NoRuleKey { get; }

    /// <summary>The characters to choose from.</summary>
    CharacterCatalog Catalog { get; }

    /// <summary>The lobby whose players the note talks about, or null before there is one.</summary>
    StartRunLobby? Lobby { get; }

    /// <summary>The hint under a rule that is set, and under fixed seats.</summary>
    string HintKey { get; }

    string SeatsHintKey { get; }
}

/// <summary>A hosted lobby's rule (#30): every change is in effect at once.</summary>
internal sealed class SessionRuleTarget : ICharacterRuleTarget
{
    private readonly HostSession _session;

    public SessionRuleTarget(HostSession session)
    {
        _session = session;
        Applies = CharacterRuleHost.Applies(session);
        // #124: modes by name (GameCompat): a beta custom run is "standard + custom", Dread takes no rule.
        RoomGameMode? run = session.Lobby.Lobby is StartRunLobby s ? GameCompat.RunMode(s) : null;
        Catalog = session.Lobby.Lobby is StartRunLobby lobby ? LobbyCharacters.Catalog(lobby) : LobbyCharacters.StandardCatalog(false);
        NoRuleKey = run switch
        {
            RoomGameMode.Daily => "HOST.char.daily",
            RoomGameMode.Dread => "HOST.char.dread",
            _ => "HOST.char.loaded",
        };
    }

    public CharacterRule Rule => _session.CharacterRule;

    public void SetRule(CharacterRule rule) => _session.SetCharacterRule(rule);

    public bool Applies { get; }

    public string NoRuleKey { get; }

    public CharacterCatalog Catalog { get; }

    public StartRunLobby? Lobby => _session.Lobby.Lobby as StartRunLobby;

    public string HintKey => "HOST.char.hint";

    public string SeatsHintKey => "HOST.char.seatsHint";
}

/// <summary>
/// The rule a room will start with (#36). The mode is not chosen yet, so the choices are a standard lobby's
/// (random included); a custom run turns random seats free, and a daily run uses no rule (the hints say so).
/// </summary>
internal sealed class DraftRuleTarget : ICharacterRuleTarget
{
    public DraftRuleTarget(CharacterRule rule)
    {
        Catalog = LobbyCharacters.StandardCatalog(randomSelectable: true);
        Rule = CharacterRules.Normalize(rule, Catalog);
    }

    public CharacterRule Rule { get; private set; }

    /// <summary>Raised after <see cref="Rule"/> was set (#205: [Reset] dims while everything is as it starts).</summary>
    public event System.Action? Changed;

    public void SetRule(CharacterRule rule)
    {
        Rule = CharacterRules.Normalize(rule, Catalog);
        Changed?.Invoke();
    }

    public bool Applies => true;

    public string NoRuleKey => "HOST.char.daily";

    public CharacterCatalog Catalog { get; }

    public StartRunLobby? Lobby => null;

    public string HintKey => "SETUP.char.hint";

    public string SeatsHintKey => "SETUP.char.seatsHint";
}
