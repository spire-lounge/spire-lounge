using SpireLounge.Core;
using Xunit;

namespace SpireLounge.Core.Tests;

/// <summary>#187: a refused pick's hover tip only opens when the game will take it away again.</summary>
public class RefusedPickTipTests
{
    [Fact]
    public void TheGamesOwnPickOnJoiningSaysNothing() =>
        Assert.False(RefusedPickTip.Shows(on: false, visible: false, focused: false)); // the screen isn't shown yet

    [Fact]
    public void APickOnAShownScreenWithoutMouseOrFocusSaysNothing() =>
        Assert.False(RefusedPickTip.Shows(on: false, visible: true, focused: false));

    [Theory]
    [InlineData(true)]  // clicked, or a controller moved onto it
    [InlineData(false)] // the mouse is on it, the focus elsewhere
    public void APressedCharacterSaysWhy(bool focused) =>
        Assert.True(RefusedPickTip.Shows(on: true, visible: true, focused));

    [Fact]
    public void FocusLeftBehindByAClickIsNotEnough() =>
        Assert.False(RefusedPickTip.Shows(on: false, visible: true, focused: true)); // the mouse left: nothing would close the tip

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)] // hidden: never, whatever has the focus
    public void WithoutTheGamesStateTheFocusDecides(bool visible, bool focused, bool shows) =>
        Assert.Equal(shows, RefusedPickTip.Shows(on: null, visible, focused));
}
