using System;
using System.IO;
using Godot;
using SpireLounge.Core;

namespace SpireLounge.Sync;

/// <summary>
/// The Lounge's own matching files, next to its settings in the game's mod config folder
/// (%APPDATA%\SlayTheSpire2\mod_configs\SpireLounge\ on Windows, the same under the game's user folder on Mac):
/// <c>profiles/before-&lt;time&gt;.json</c> (snapshots, kept) and <c>sync-session.json</c> (the match in progress).
/// </summary>
internal static class SyncFiles
{
    private static string Folder => Path.Combine(OS.GetUserDataDir(), "mod_configs", "SpireLounge");
    private static string ProfilesFolder => Path.Combine(Folder, "profiles");
    private static string SessionPath => Path.Combine(Folder, "sync-session.json");

    /// <summary>Writes the snapshot and returns its file name. Throws on failure: matching must not go on without it.</summary>
    public static string SaveSnapshot(ModSettingsSnapshot snapshot)
    {
        Directory.CreateDirectory(ProfilesFolder);
        string name = snapshot.FileName;
        string path = Path.Combine(ProfilesFolder, name);
        for (int i = 2; File.Exists(path); i++)
        {
            name = Path.GetFileNameWithoutExtension(snapshot.FileName) + "-" + i + ".json";
            path = Path.Combine(ProfilesFolder, name);
        }
        WriteAtomically(path, snapshot.ToJson());
        LoungeLog.Info($"sync: snapshot of {snapshot.Entries.Count} mod settings saved as profiles/{name}");
        return name;
    }

    public static ModSettingsSnapshot? LoadSnapshot(string fileName)
    {
        try
        {
            // Only a bare file name from our own session file; never a path.
            if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || fileName.Contains("..")) return null;
            string path = Path.Combine(ProfilesFolder, fileName);
            return File.Exists(path) ? ModSettingsSnapshot.FromJson(File.ReadAllText(path)) : null;
        }
        catch (Exception e)
        {
            LoungeLog.Warn($"sync: could not read snapshot {fileName}: {e.Message}");
            return null;
        }
    }

    public static SyncSession? LoadSession()
    {
        try
        {
            return File.Exists(SessionPath) ? SyncSession.FromJson(File.ReadAllText(SessionPath)) : null;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("sync: could not read the session file: " + e.Message);
            return null;
        }
    }

    /// <summary>Throws on failure: a restart without the session would lose the way back.</summary>
    public static void SaveSession(SyncSession session)
    {
        Directory.CreateDirectory(Folder);
        WriteAtomically(SessionPath, session.ToJson());
    }

    public static void ClearSession()
    {
        try
        {
            if (File.Exists(SessionPath)) File.Delete(SessionPath);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("sync: could not clear the session file: " + e.Message);
        }
    }

    private static void WriteAtomically(string path, string text)
    {
        string temp = path + ".new";
        try
        {
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
