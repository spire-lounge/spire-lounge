using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using SpireLounge.Core;

namespace SpireLounge.Game;

/// <summary>
/// The restart record on disk: <c>mod_configs/SpireLounge/after_restart.json</c> in the game's user folder
/// (Windows <c>%APPDATA%\SlayTheSpire2</c>, macOS <c>~/Library/Application Support/SlayTheSpire2</c>).
/// Written by <see cref="QuitToRestart"/> just before the game quits; read at the next start, however the player starts
/// the game (#155). Readers take their own note with <see cref="Take"/> (one read; the note is gone afterwards).
/// </summary>
internal static class AfterRestartStore
{
    private static readonly object Gate = new();

    // This process has left a record for the next start: its notes are not this process's to read.
    private static bool _leftForNextStart;

    public static string FilePath => Path.Combine(OS.GetUserDataDir(), "mod_configs", "SpireLounge", "after_restart.json");

    /// <summary>
    /// The record found at this start (the Lounge closed the game last time), or null. Set by <see cref="CheckAtStartup"/>,
    /// also when its notes were too old to follow.
    /// </summary>
    public static RestartRecord? Startup { get; private set; }

    /// <summary>Runs once when the mod loads: finds the record, drops the notes this start must not follow, and logs both.</summary>
    public static void CheckAtStartup()
    {
        lock (Gate)
        {
            if (Read() is not { } found)
            {
                Delete(); // nothing there, or unreadable
                return;
            }
            DateTimeOffset now = DateTimeOffset.UtcNow;
            ulong? invitedTo = RestartRecords.InvitedTo(OS.GetCmdlineArgs());
            RestartRecord record = RestartRecords.AtStartup(found, invitedTo, now);
            Startup = record;
            LoungeLog.Info($"started again {(now - record.RequestedUtc).TotalSeconds:F0} s after the Lounge closed the game ({record.Reason}); " +
                $"notes: {(record.Notes.Count == 0 ? "none" : string.Join(", ", record.Notes.Select(n => n.Kind)))}");
            int dropped = found.Notes.Count - record.Notes.Count;
            if (dropped > 0) LoungeLog.Info($"after-restart notes dropped: {dropped} ({(invitedTo != null ? "started from a Steam invite" : "too old")})");
            Save(record);
        }
    }

    /// <summary>Writes the record (replacing any older one). Throws when it can't: the game must not close then.</summary>
    public static void WriteForNextStart(RestartRecord record)
    {
        lock (Gate)
        {
            Write(record);
            _leftForNextStart = true;
        }
    }

    /// <summary>The game stays open after all: nothing is left for the next start.</summary>
    public static void Withdraw()
    {
        lock (Gate)
        {
            Delete();
            _leftForNextStart = false;
        }
    }

    /// <summary>The notes this start was left and nobody has taken yet: a save restore hands them on.</summary>
    public static IReadOnlyList<AfterRestartNote> Unread()
    {
        lock (Gate)
        {
            if (Startup == null || _leftForNextStart || Read() is not { } record) return Array.Empty<AfterRestartNote>();
            return RestartRecords.AtStartup(record, null, DateTimeOffset.UtcNow).Notes;
        }
    }

    /// <summary>Like <see cref="Take"/>, but the note stays for the question it belongs to.</summary>
    public static AfterRestartNote? Peek(string kind) => Unread().FirstOrDefault(n => n.Kind == kind);

    /// <summary>The first live note of <paramref name="kind"/> left for this start, removed from the file. Null when there is none.</summary>
    public static AfterRestartNote? Take(string kind)
    {
        lock (Gate)
        {
            if (Startup == null || _leftForNextStart) return null;
            RestartRecord? record = Read();
            if (record == null) return null;
            (AfterRestartNote? note, RestartRecord rest) = RestartRecords.Take(record, kind, DateTimeOffset.UtcNow);
            Save(rest);
            if (note != null) LoungeLog.Info($"after-restart note '{kind}' taken");
            else if (record.Notes.Any(n => n.Kind == kind)) LoungeLog.Info($"after-restart note '{kind}' expired");
            return note;
        }
    }

    private static void Write(RestartRecord record)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tmp = FilePath + ".new";
        File.WriteAllText(tmp, RestartRecords.Serialize(record));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Keeps what is left for the other readers; no notes left = no file.</summary>
    private static void Save(RestartRecord record)
    {
        try
        {
            if (record.Notes.Count == 0) Delete();
            else Write(record);
        }
        catch (Exception e)
        {
            // Never leave a note that was taken or dropped: the next start would follow it again.
            LoungeLog.Warn("could not update the restart record; removing it: " + e.Message);
            Delete();
        }
    }

    private static RestartRecord? Read()
    {
        try
        {
            return File.Exists(FilePath) ? RestartRecords.Parse(File.ReadAllText(FilePath)) : null;
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not read the restart record: " + e.Message);
            return null;
        }
    }

    private static void Delete()
    {
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch (Exception e)
        {
            LoungeLog.Warn("could not remove the restart record: " + e.Message);
        }
    }
}
