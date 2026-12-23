using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;
using SpireLounge.Core;
using SpireLounge.Host;
using SpireLounge.Localization;
using SpireLounge.UI;
using Steamworks;

namespace SpireLounge.Game;

/// <summary>
/// Players' main languages (#65) and countries (#77). Every Lounge player — host or not — writes their main language
/// (<see cref="LobbyKeys.MemberLanguage"/>) and the country they show (<see cref="LobbyKeys.MemberCountry"/>; none when
/// they chose "don't show") into the Steam lobby they are in as member data, whenever a lobby screen comes on top and
/// again within a second of a settings change. Only members can read member data, so the host gathers everyone's into
/// <c>sl.pl</c> / <c>sl.pc</c> for the list (<see cref="Host.HostSession"/>).
/// On every lobby screen the game's player list (top left) gets each player's language and flag after their name
/// ("Moonfox  EN 🇺🇸"). Values from other players are checked (<see cref="MemberLanguages.Normalize"/>,
/// <see cref="MemberCountries.Normalize"/>) before they are shown.
/// </summary>
internal static class PlayerLanguages
{
    private const string TimerName = "SpireLoungeLanguages";
    private const string FlagName = "SpireLoungeFlag";

    /// <summary>From the stack watcher: a lobby screen came on top.</summary>
    public static void Attach(NSubmenu? screen)
    {
        if (screen == null || !LobbyScreens.IsLobbyScreen(screen)) return;
        // The lobby may come a moment later (daily); the timer below publishes once it is there. A new screen always
        // writes again: Steam drops member data when a player leaves, and they may come back into the same lobby.
        _published = default;
        Publish(screen);
        if (screen.GetNodeOrNull<Godot.Timer>(TimerName) != null) return;
        var timer = new Godot.Timer { Name = TimerName, WaitTime = 1.0, OneShot = false, Autostart = true };
        timer.Connect(Godot.Timer.SignalName.Timeout, Callable.From(() => Tick(screen)));
        screen.AddChild(timer);
    }

    private static CSteamID _published;
    private static string? _publishedLanguage;
    private static string? _publishedCountry;

    private static void Tick(NSubmenu screen)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(screen) || !screen.IsVisibleInTree()) return;
            Publish(screen);
            LabelPlayerList(screen);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("player languages: " + e.Message);
        }
    }

    /// <summary>Writes this player's language and country into the screen's Steam lobby (once per lobby and value).</summary>
    private static void Publish(NSubmenu screen)
    {
        if (LobbyScreens.FindLobby(screen) is not { } lobby || SteamLobby(lobby) is not { } id) return;
        string language = ProfileStore.MyLanguage;
        string country = ProfileStore.MyCountry ?? ""; // "" clears a country written before "don't show"
        // #82: Steam drops member data when a player leaves, so after leaving and joining the same lobby again the
        // remembered "written" was wrong and nothing was written: also write when Steam no longer holds it.
        bool fresh = id != _published || Lost(id, language);
        if (!fresh && language == _publishedLanguage && country == _publishedCountry) return;
        if (fresh || language != _publishedLanguage) SteamMatchmaking.SetLobbyMemberData(id, LobbyKeys.MemberLanguage, language);
        if (fresh || country != _publishedCountry) SteamMatchmaking.SetLobbyMemberData(id, LobbyKeys.MemberCountry, country);
        _published = id;
        _publishedLanguage = language;
        _publishedCountry = country;
        LoungeLog.Info($"my language {language}, country {(country.Length > 0 ? country : "none")} written into lobby {id.m_SteamID}");
    }

    /// <summary>This player's language isn't in <paramref name="lobby"/>'s member data any more (left and came back).</summary>
    private static bool Lost(CSteamID lobby, string language) =>
        SteamMatchmaking.GetLobbyMemberData(lobby, SteamUser.GetSteamID(), LobbyKeys.MemberLanguage) != language;

    /// <summary>The Steam lobby behind a game lobby, hosted or joined; null when it is not a Steam lobby.</summary>
    public static CSteamID? SteamLobby(object lobby)
    {
        INetGameService? service = lobby switch
        {
            StartRunLobby s => s.NetService,
            LoadRunLobby l => l.NetService,
            _ => null,
        };
        return SteamLobby(service);
    }

    /// <summary>The Steam lobby behind a net service (a lobby's, or a run's); null when it is not a Steam lobby.</summary>
    public static CSteamID? SteamLobby(INetGameService? service) => service switch
    {
        NetHostGameService { NetHost: SteamHost { LobbyId: { } id } } => id,
        NetClientGameService { NetClient: MegaCrit.Sts2.Core.Multiplayer.Transport.Steam.SteamClient { LobbyId: { } id } } => id,
        _ => null,
    };

    /// <summary>
    /// <paramref name="member"/>'s main language in <paramref name="lobby"/> (this player's own is known without Steam),
    /// or null when they didn't write one (no Lounge, or older than 0.23.0) or wrote something that isn't a language code.
    /// </summary>
    public static string? Of(CSteamID lobby, ulong member)
    {
        if (member == 0) return null;
        if (IsMe(member)) return ProfileStore.MyLanguage;
        return MemberLanguages.Normalize(SteamMatchmaking.GetLobbyMemberData(lobby, new CSteamID(member), LobbyKeys.MemberLanguage));
    }

    /// <summary>
    /// <paramref name="member"/>'s country in <paramref name="lobby"/> (this player's own is known without Steam), or null
    /// when they show none (hidden, no Lounge, older than #77) or wrote something that isn't a country code.
    /// </summary>
    public static string? CountryOf(CSteamID lobby, ulong member)
    {
        if (member == 0) return null;
        if (IsMe(member)) return ProfileStore.MyCountry;
        return MemberCountries.Normalize(SteamMatchmaking.GetLobbyMemberData(lobby, new CSteamID(member), LobbyKeys.MemberCountry));
    }

    /// <summary>What <paramref name="member"/> shows in <paramref name="lobby"/>, for the recent and blocked lists.</summary>
    public static PersonTag Tag(CSteamID lobby, ulong member) => new(member, Of(lobby, member), CountryOf(lobby, member));

    private static bool IsMe(ulong member)
    {
        try
        {
            return member == SteamUser.GetSteamID().m_SteamID;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Everyone's language for <c>sl.pl</c>, in <paramref name="order"/> (seat order) and then the other Steam lobby
    /// members. Players without one are left out.
    /// </summary>
    public static List<Core.MemberLanguage> All(CSteamID lobby, IEnumerable<ulong> order) =>
        Members(lobby, order).Select(id => (id, code: Of(lobby, id)))
            .Where(m => m.code != null).Select(m => new Core.MemberLanguage(m.id, m.code!)).ToList();

    /// <summary>Everyone's country for <c>sl.pc</c>, in the same order as <see cref="All"/>. Players who show none are left out.</summary>
    public static List<MemberCountry> Countries(CSteamID lobby, IEnumerable<ulong> order) =>
        Members(lobby, order).Select(id => (id, code: CountryOf(lobby, id)))
            .Where(m => m.code != null).Select(m => new MemberCountry(m.id, m.code!)).ToList();

    private static List<ulong> Members(CSteamID lobby, IEnumerable<ulong> order)
    {
        var ids = new List<ulong>(order);
        int n = SteamMatchmaking.GetNumLobbyMembers(lobby);
        for (int i = 0; i < n; i++)
        {
            ulong id = SteamMatchmaking.GetLobbyMemberByIndex(lobby, i).m_SteamID;
            if (!ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }

    /// <summary>
    /// "Moonfox  EN" and the flag on the game's player list lines (top left), for players whose language or country is
    /// known. The flag is a picture after the text (the game's fonts have no flags); a country the atlas lacks is text.
    /// </summary>
    private static void LabelPlayerList(NSubmenu screen)
    {
        if (LobbyScreens.FindLobby(screen) is not { } lobby || SteamLobby(lobby) is not { } id) return;
        if (FindList(screen) is not { } list) return;
        foreach (NRemoteLobbyPlayer line in Lines(list))
        {
            if (!line.IsNodeReady() || line.GetNodeOrNull<MegaLabel>("%NameplateLabel") is not { } nameplate) continue;
            AttachNameMenu(line, nameplate, id);
            string label = MemberLanguages.Label(Of(id, line.PlayerId));
            string? country = CountryOf(id, line.PlayerId);
            bool flag = Flags.Has(country);
            string tail = string.Join(" ", new[] { label, flag ? "" : country ?? "" }.Where(s => s.Length > 0));
            string text = PlatformUtil.GetPlayerNameRaw(PlatformType.Steam, line.PlayerId) + (tail.Length > 0 ? "  " + tail : "");
            if (tail.Length > 0 && nameplate.Text != text) nameplate.SetTextAutoSize(text);
            PlaceFlag(nameplate, flag ? country : null);
        }
    }

    private const string NameMenuNode = "SpireLoungeNameMenu";

    /// <summary>
    /// #72: a click (left or right) on a player's name in the game's list opens the name menu. A see-through control
    /// over the nameplate takes the click; the game's line has no click of its own, and no controller focus either, so
    /// on a controller the same menu is in the hosting settings' player lines.
    /// </summary>
    private static void AttachNameMenu(NRemoteLobbyPlayer line, MegaLabel nameplate, CSteamID lobby)
    {
        if (nameplate.GetNodeOrNull<Control>(NameMenuNode) != null) return;
        var hit = new Control { Name = NameMenuNode };
        hit.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        nameplate.AddChild(hit);
        ulong id = line.PlayerId;
        hit.SetMeta("person", id); // the autotest kit finds a player's click area by it
        PlayerMenu.AttachMouse(hit, () =>
        {
            if (!GodotObject.IsInstanceValid(line)) return null;
            string name = TextSanitizer.CleanText(PlatformUtil.GetPlayerNameRaw(PlatformType.Steam, id), LobbyLimits.HostNameMaxChars);
            return PlayerMenu.ForRoomMember(id, name, BlockSource.Lobby, Tag(lobby, id));
        });
    }

    /// <summary>The flag right after the nameplate's text, bottom-aligned like the text; removed when there is none.</summary>
    private static void PlaceFlag(MegaLabel nameplate, string? country)
    {
        if (nameplate.GetParent() is not Control container) return;
        TextureRect? rect = container.GetNodeOrNull<TextureRect>(FlagName);
        if (country == null)
        {
            if (rect != null) rect.Visible = false;
            return;
        }
        Font font = nameplate.GetThemeFont(ThemeConstants.Label.Font);
        int size = nameplate.GetThemeFontSize(ThemeConstants.Label.FontSize);
        float width = font.GetStringSize(nameplate.Text, HorizontalAlignment.Left, -1, size).X;
        int height = Math.Max(12, size - 4);
        if (rect == null)
        {
            rect = Flags.Icon(country, height);
            if (rect == null) return;
            rect.Name = FlagName;
            container.AddChild(rect);
        }
        else
        {
            Flags.Set(rect, country, height);
        }
        rect.Visible = true;
        float bottom = nameplate.Position.Y + nameplate.Size.Y;
        rect.Position = new Vector2(nameplate.Position.X + Math.Min(width, nameplate.Size.X) + 8, bottom - height - 4);
    }

    private static IEnumerable<NRemoteLobbyPlayer> Lines(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is NRemoteLobbyPlayer line) yield return line;
            else foreach (NRemoteLobbyPlayer inner in Lines(child)) yield return inner;
        }
    }

    private static NRemoteLobbyPlayerContainer? FindList(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is NRemoteLobbyPlayerContainer list) return list;
            if (FindList(child) is { } inner) return inner;
        }
        return null;
    }
}
