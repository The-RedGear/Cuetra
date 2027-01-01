using Cuetra.Core.Chat;
using Xunit;

namespace Cuetra.Core.Tests;

public class EmojiTextTests
{
    [Fact]
    public void Chat_text_splits_into_words_and_whole_emoji()
    {
        var pieces = EmojiText.Split("RUN! here \U0001F640 ok \U0001F44B\U0001F3FD\U0001F468\u200D\U0001F469\u200D\U0001F467!");
        Assert.Equal(new[] { ("RUN! here ", false), ("\U0001F640", true), (" ok ", false), ("\U0001F44B\U0001F3FD", true), ("\U0001F468\u200D\U0001F469\u200D\U0001F467", true), ("!", false) },
            pieces.Select(p => (p.Text, p.IsEmoji)));
        Assert.True(EmojiText.IsEmoji("\u2764\uFE0F"));      // a heart asking for emoji style
        Assert.True(EmojiText.IsEmoji("\u2B50"));            // a star shows as emoji on its own
        Assert.True(EmojiText.IsEmoji("1\uFE0F\u20E3"));     // keycap one
        Assert.False(EmojiText.IsEmoji("\u2764"));           // a plain heart stays text
        Assert.False(EmojiText.IsEmoji("1"));
        Assert.False(EmojiText.HasEmoji("just words, <3 and \u00A9"));
        Assert.Empty(EmojiText.Split(""));
    }
}
