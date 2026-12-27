using System;

namespace SpireLounge.Core.Chat;

/// <summary>
/// Where a small window over the chat's text field goes (#215: the "@" list, the emoji picker): right above the field;
/// right below it when there is no room above (the chat can be at the top of the screen); always inside the screen.
/// </summary>
public static class ChatPopupPlace
{
    public const float Gap = 8;

    /// <summary>Kept free at the screen's edges.</summary>
    public const float Edge = 12;

    /// <param name="field">The text field's row, on screen.</param>
    /// <param name="atRight">The window's right edge on the row's right edge; else the left on the left.</param>
    public static ScreenBox Place(ScreenBox field, float width, float height, float screenWidth, float screenHeight, bool atRight)
    {
        float roomAbove = field.Y1 - Gap - Edge;
        float roomBelow = screenHeight - Edge - field.Y2 - Gap;
        bool above = roomAbove >= height || (roomBelow < height && roomAbove >= roomBelow);
        float y = above ? field.Y1 - Gap - height : field.Y2 + Gap;
        float x = atRight ? field.X2 - width : field.X1;
        y = Math.Max(Edge, Math.Min(y, screenHeight - Edge - height));
        x = Math.Max(Edge, Math.Min(x, screenWidth - Edge - width));
        return new ScreenBox(x, y, x + width, y + height);
    }
}
