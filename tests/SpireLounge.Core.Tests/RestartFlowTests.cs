using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#155: what comes before what when the Lounge closes the game, and at the next start.</summary>
public class RestartFlowTests
{
    // ───────────── closing ─────────────

    private static (Task<bool> Run, List<string> Log) Quit(bool noteWritten = true, bool noteMatters = true, bool quitFails = false)
    {
        var log = new List<string>();
        Func<Task> Step(string name, bool fails = false) => () =>
        {
            log.Add(name);
            return fails ? Task.FromException(new InvalidOperationException(name)) : Task.CompletedTask;
        };
        Task<bool> run = QuitFlow.RunAsync(() => { log.Add("note"); return noteWritten; }, noteMatters, Step("tell"), Step("quit", quitFails), () => log.Add("take back"));
        return (run, log);
    }

    [Fact]
    public async Task TheNoteIsWritten_BeforeThePlayerIsToldToStartAgain()
    {
        var (run, log) = Quit();
        Assert.True(await run);
        Assert.Equal(new[] { "note", "tell", "quit" }, log);
    }

    [Fact]
    public async Task ANoteThatMattersAndCantBeWritten_KeepsTheGameOpen()
    {
        var (run, log) = Quit(noteWritten: false);
        Assert.False(await run);
        Assert.Equal(new[] { "note" }, log);
    }

    [Fact]
    public async Task AfterASaveRestore_AFailedNoteNeverKeepsTheGameOpen()
    {
        var (run, log) = Quit(noteWritten: false, noteMatters: false);
        Assert.True(await run);
        Assert.Contains("quit", log);
    }

    [Fact]
    public async Task AQuitThatFails_TakesTheNoteBack()
    {
        var (run, log) = Quit(quitFails: true);
        Assert.False(await run);
        Assert.Equal("take back", log.Last());
    }

    // ───────────── the next start ─────────────

    private sealed class Steps : IResumeSteps
    {
        public readonly List<string> Log = new();
        public readonly Queue<RoomLook> Looks = new();
        public readonly Queue<bool?> Answers = new();
        public bool SaveRestored;
        public bool JoinedElsewhere;

        public bool GameClosing { get; private set; }
        public bool MovedOn => JoinedElsewhere;

        public Task SaveCheckAsync()
        {
            Log.Add("save check");
            GameClosing = SaveRestored;
            return Task.CompletedTask;
        }

        public Task ScreenFreeAsync()
        {
            Log.Add("free");
            return Task.CompletedTask;
        }

        public Task<RoomLook> LookAsync()
        {
            Log.Add("look");
            return Task.FromResult(Looks.Count > 0 ? Looks.Dequeue() : RoomLook.Joinable);
        }

        public Task<bool?> AskAsync()
        {
            Log.Add("ask");
            return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : null);
        }

        public void ForgetNote() => Log.Add("forget");
    }

    private static Steps With(IEnumerable<RoomLook>? looks = null, params bool?[] answers)
    {
        var s = new Steps();
        foreach (RoomLook l in looks ?? Array.Empty<RoomLook>()) s.Looks.Enqueue(l);
        foreach (bool? a in answers) s.Answers.Enqueue(a);
        return s;
    }

    [Fact]
    public async Task TheSaveQuestionComesFirst_ThenTheRoom_ThenTheQuestion_ThenTheRoomAgain()
    {
        Steps s = With(null, true);
        Assert.Equal(ResumeEnd.Join, await ResumeFlow.RunAsync(s));
        Assert.Equal(new[] { "save check", "free", "look", "ask", "forget", "look" }, s.Log);
    }

    [Fact]
    public async Task ASaveRestore_LeavesTheNoteForTheNextStart()
    {
        Steps s = With(null, true);
        s.SaveRestored = true;
        Assert.Equal(ResumeEnd.Closing, await ResumeFlow.RunAsync(s));
        Assert.DoesNotContain("forget", s.Log);
        Assert.DoesNotContain("ask", s.Log);
    }

    [Fact]
    public async Task No_IsAsAnswer_AndUsesTheNoteUp()
    {
        Steps s = With(null, false);
        Assert.Equal(ResumeEnd.Declined, await ResumeFlow.RunAsync(s));
        Assert.Equal("forget", s.Log.Last());
    }

    [Fact]
    public async Task AQuestionThatWasNotShown_IsNoAnswer_AndIsAskedAgain()
    {
        Steps s = With(null, null, null, true);
        Assert.Equal(ResumeEnd.Join, await ResumeFlow.RunAsync(s));
        Assert.Equal(3, s.Log.Count(l => l == "ask"));
        Assert.Single(s.Log, l => l == "forget");
    }

    [Fact]
    public async Task AQuestionThatNeverShows_KeepsTheNote_AndStops()
    {
        Steps s = With();
        Assert.Equal(ResumeEnd.NotAsked, await ResumeFlow.RunAsync(s));
        Assert.Equal(ResumeFlow.MaxAsks, s.Log.Count(l => l == "ask"));
        Assert.DoesNotContain("forget", s.Log);
    }

    [Fact]
    public async Task SteamNotAnsweringOnce_IsAskedAgain_NotARoomGone()
    {
        Steps s = With(new[] { RoomLook.NoAnswer, RoomLook.Joinable }, true);
        Assert.Equal(ResumeEnd.Join, await ResumeFlow.RunAsync(s));
    }

    [Fact]
    public async Task SteamNotAnsweringTwice_SaysSo_AndKeepsTheNote()
    {
        Steps s = With(new[] { RoomLook.NoAnswer, RoomLook.NoAnswer });
        Assert.Equal(ResumeEnd.NoAnswer, await ResumeFlow.RunAsync(s));
        Assert.DoesNotContain("forget", s.Log);
        Assert.DoesNotContain("ask", s.Log);
    }

    [Theory]
    [InlineData(RoomLook.Gone, ResumeEnd.Gone)]
    [InlineData(RoomLook.NotAsIs, ResumeEnd.Show)]
    public async Task ARoomThatIsGoneOrDifferent_IsNotAskedAbout(RoomLook look, ResumeEnd end)
    {
        Steps s = With(new[] { look });
        Assert.Equal(end, await ResumeFlow.RunAsync(s));
        Assert.DoesNotContain("ask", s.Log);
        Assert.Contains("forget", s.Log);
    }

    [Fact]
    public async Task ARoomThatWentWhileTheQuestionStood_IsNotJoined()
    {
        Steps s = With(new[] { RoomLook.Joinable, RoomLook.Gone }, true);
        Assert.Equal(ResumeEnd.Gone, await ResumeFlow.RunAsync(s));
    }

    [Fact]
    public async Task APlayerAlreadyInAnotherRoom_IsLeftAlone()
    {
        Steps s = With(null, true);
        s.JoinedElsewhere = true;
        Assert.Equal(ResumeEnd.MovedOn, await ResumeFlow.RunAsync(s));
        Assert.DoesNotContain("ask", s.Log);
    }

    // ───────────── a lobby looked up by its id ─────────────

    private const long NowUnix = 1_800_000_000;

    [Theory]
    [InlineData(true, "", false, true)]      // in the list
    [InlineData(false, "ABC234", false, true)] // code-only rooms are never in the list
    [InlineData(false, "", true, true)]      // a friend waits there
    [InlineData(false, "", false, false)]    // its run started: off the list, code dropped, lobby still alive
    public void IsOpen(bool listed, string code, bool friend, bool open) =>
        Assert.Equal(open, RoomLookup.IsOpen(new RoomInfo { LobbyId = 5, Protocol = 1, Listed = listed, Code = code, HeartbeatUnix = NowUnix }, friend, NowUnix));

    [Fact]
    public void IsOpen_NotWithoutAHeartbeat_OrLoungeData()
    {
        Assert.False(RoomLookup.IsOpen(new RoomInfo { LobbyId = 5, Protocol = 1, Listed = true, HeartbeatUnix = NowUnix - LobbyLimits.HeartbeatStaleSeconds - 1 }, false, NowUnix));
        Assert.False(RoomLookup.IsOpen(null, true, NowUnix));
    }
}
