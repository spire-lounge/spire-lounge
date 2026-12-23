using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.Multiplayer;
using SpireLounge.Core;
using Steamworks;

namespace SpireLounge.Game;

/// <summary>Reads the facts the game's handshake uses, so the Lounge judges rooms exactly like the game will.</summary>
internal static class GameFacts
{
    public static LocalProfile LocalProfile()
    {
        PeerVersionInfo v = PeerVersionInfo.LocalDefault();
        List<InstalledMod> installed = InstalledMods();
        return new LocalProfile
        {
            SteamId = SteamUser.GetSteamID().m_SteamID,
            GameVersion = v.version,
            DbHash = v.idDatabaseHash,
            Branch = MyBranch,
            Mods = installed.Where(m => m.IsLoaded).Select(m => m.ToEntry()).ToList(),
            Installed = installed,
            Characters = Characters(),
            MaxAscension = MaxMultiplayerAscension(),
            MaxBlitzAscension = GameCompat.MyMaxBlitzAscension(), // #124: null in a game without Blitz
            UnlockedModes = GameCompat.MyUnlockedModes(),
        };
    }

    /// <summary>
    /// The highest multiplayer ascension this player has unlocked (the cap of the lobby's ascension arrows,
    /// <c>Progress.MaxMultiplayerAscension</c>, #25). Null when the save can't be read: no room is blocked then.
    /// </summary>
    public static int? MaxMultiplayerAscension()
    {
        try
        {
            return System.Math.Clamp(SaveManager.Instance.Progress.MaxMultiplayerAscension, 0, RoomMatch.MaxAscension);
        }
        catch (System.Exception e)
        {
            LoungeLog.Warn("could not read the unlocked ascension: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// The game's characters and the ones this player has unlocked (#31), read the way the character select screen
    /// reads them (<c>SaveManager.GenerateUnlockStateFromProgress</c>). Null when the save can't be read: no rule blocks then.
    /// </summary>
    public static CharacterUnlocks? Characters()
    {
        try
        {
            UnlockState unlocks = SaveManager.Instance.GenerateUnlockStateFromProgress();
            return new CharacterUnlocks(
                ModelDb.AllCharacters.Select(c => c.Id.Entry).ToList(),
                LobbyCharacters.RandomId,
                unlocks.Characters.Select(c => c.Id.Entry).ToHashSet());
        }
        catch (System.Exception e)
        {
            LoungeLog.Warn("could not read unlocked characters: " + e.Message);
            return null;
        }
    }

    /// <summary>Loaded mods in load order, as "{id}-{version}" pairs plus Workshop id and gameplay flag.</summary>
    public static List<ModEntry> LoadedMods() =>
        InstalledMods().Where(m => m.IsLoaded).Select(m => m.ToEntry()).ToList();

    /// <summary>
    /// Every copy of every mod the game found at startup (mods folder and subscribed, installed Workshop items),
    /// in the game's order: loaded ones first in load order, then the rest.
    /// <c>ModManager.Mods</c> already reflects <c>settings.save</c>'s <c>mod_settings</c>: a mod turned off there is
    /// <c>Disabled</c>, so the settings file needs no separate read. Copies that failed to load are left out
    /// (turning them on would not help). A Workshop item that is subscribed but not downloaded is not in the list,
    /// which is right for a diff: it has to be downloaded either way.
    /// </summary>
    public static List<InstalledMod> InstalledMods()
    {
        var list = new List<InstalledMod>();
        foreach (Mod m in ModManager.Mods)
        {
            if (m.manifest?.id is not { } id) continue;
            InstalledState? state = m.state switch
            {
                ModLoadState.Loaded => InstalledState.Loaded,
                // Disabled: off in settings, or the player hasn't accepted the game's mods warning yet.
                ModLoadState.Disabled or ModLoadState.DisabledDuplicate or ModLoadState.AddedAtRuntime => InstalledState.Off,
                _ => null, // None, Failed
            };
            if (state == null) continue;
            ModOrigin origin = m.modSource == ModSource.SteamWorkshop ? ModOrigin.Workshop : ModOrigin.ModsFolder;
            list.Add(new InstalledMod(id, m.manifest.version ?? "", m.workshopId, m.manifest.affectsGameplay, origin, state.Value));
        }
        return list;
    }

    /// <summary>False until the player has accepted the game's mods warning; turning a mod on then also needs that step (M3).</summary>
    public static bool ModsAllowed => ModManager.PlayerAgreedToModLoading;

    public static string GameVersion => PeerVersionInfo.LocalDefault().version;

    /// <summary>
    /// This game's Steam branch as <c>sl.br</c> holds it (the name of the game's enum member). The game asks the Steam
    /// client, which knows the library's copy; a copy SteamCMD put in its own folder (#126) has its own manifest, and
    /// that one counts (#161). It can't change while the game runs, so it is read once.
    /// </summary>
    public static string Branch => _branch ??= OwnManifestBranch() ?? SteamBranch;

    private static string? _branch;

    /// <summary>What the game itself says (its handshake sends this).</summary>
    public static string SteamBranch => PeerVersionInfo.LocalDefault().branch.ToString();

    public static GameBranch MyBranch => GameBranches.Parse(Branch);

    /// <summary>
    /// The branch in the game folder's own <c>steamapps/appmanifest_2868840.acf</c>, or null when it has none: a Steam
    /// library copy, whose manifest is two folders up.
    /// </summary>
    private static string? OwnManifestBranch()
    {
        try
        {
            string? exeDir = Path.GetDirectoryName(OS.GetExecutablePath());
            if (string.IsNullOrEmpty(exeDir)) return null;
            // Windows: the .exe is in the game folder. Mac: it is in SlayTheSpire2.app, three folders down.
            foreach (string dir in new[] { exeDir, Path.Combine(exeDir, "..", "..", "..") })
            {
                var acf = new FileInfo(Path.GetFullPath(Path.Combine(dir, "steamapps", "appmanifest_2868840.acf")));
                if (!acf.Exists || acf.Length > 1024 * 1024) continue;
                string? branch = SteamManifest.BranchName(File.ReadAllText(acf.FullName));
                if (branch == null) continue;
                LoungeLog.Info($"game branch {branch} (SteamCMD copy; Steam says {SteamBranch})");
                return branch;
            }
        }
        catch (System.Exception e)
        {
            LoungeLog.Warn("could not read the game folder's Steam manifest: " + e.Message);
        }
        return null;
    }

    public static uint DbHash => PeerVersionInfo.LocalDefault().idDatabaseHash;

    public static IEnumerable<string> GameplayModKeys => LoadedMods().Where(m => m.AffectsGameplay).Select(m => m.Key);
}
