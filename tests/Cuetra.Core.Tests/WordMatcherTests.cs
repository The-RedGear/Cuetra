using Cuetra.Core.Moderation;

namespace Cuetra.Core.Tests;

/// <summary>Closer match on the Spam filter and Word filter pages: what it catches, what it leaves alone, and what it puts in place.</summary>
public class WordMatcherTests
{
    static readonly WordMatcher Filter = new(["ass", "shit", "*fuck*", "dick", "tit", "cunt", "whore", "hell", "god", "rapist", "bitch", "piss*", "heck off", "\u99AC\u9E7F"]);
    static string Clean(string text) => Filter.Replace(text, "beep");

    [Theory]
    [InlineData("oh shit, that hurt", "oh beep, that hurt")]
    [InlineData("SHIT!", "beep!")]
    [InlineData("\"shit\" (ass)", "\"beep\" (beep)")]
    [InlineData("motherfucker", "beep")]                   // * at both ends
    [InlineData("pissed off", "beep off")]                 // * at the end
    [InlineData("pisssy", "beep")]
    [InlineData("just HECK   off now", "just beep now")]   // a phrase
    [InlineData("bitch's turn", "beep's turn")]
    [InlineData("shit/ass talk", "beep/beep talk")]
    [InlineData("#shit", "#beep")]
    public void Listed_words_are_caught_and_the_rest_stays_as_written(string said, string clean) => Assert.Equal(clean, Clean(said));

    [Theory]
    [InlineData("sh1t")]
    [InlineData("5h1t")]
    [InlineData("$hit")]
    [InlineData("sh!t")]
    [InlineData("d1ck")]
    [InlineData("a$$")]
    [InlineData("@$$")]
    [InlineData("f*ck")]
    [InlineData("f**k")]
    [InlineData("f#ck")]
    [InlineData("sh*t")]
    [InlineData("shi*")]
    [InlineData("s.h.i.t.")]
    [InlineData("f-u-c-k")]
    [InlineData("f_u_c_k")]
    [InlineData("sh.it")]
    [InlineData("f'uck")]
    [InlineData("s h i t")]
    [InlineData("s. h. i. t.")]
    [InlineData("f * c k")]
    [InlineData("s h 1 t")]
    [InlineData("fuuuuck")]
    [InlineData("shiit")]
    [InlineData("assssss")]
    [InlineData("sh\u00EFt")]                  // an accent
    [InlineData("sh\u0456t")]                  // a Cyrillic i
    [InlineData("\uFF53\uFF48\uFF49\uFF54")]   // full width
    [InlineData("\U0001D42C\U0001D421\U0001D422\U0001D42D")]   // math bold
    [InlineData("sh\u200Bit")]                 // an invisible space
    [InlineData("s\u0336h\u0336i\u0336t\u0336")]   // struck through
    [InlineData("shit69")]
    [InlineData("xXshitXx")]
    public void Simple_disguises_are_seen_through(string said)
    {
        Assert.True(Filter.Has(said));
        Assert.DoesNotMatch("[a-zA-Z0-9$*]", Clean($"so {said} ok").Replace("so beep", "").Replace("ok", "").Replace(".", ""));
    }

    [Theory]
    [InlineData("class glass grass bass pass assassin assume embassy")]
    [InlineData("Scunthorpe, Dickson, title, constitution, shiitake, hello, shell, therapist")]
    [InlineData("good goods godly godsend")]
    [InlineData("he'll be there, who're you, it's hit or miss")]
    [InlineData("455 A55 a5 1080p 4K 80085")]
    [InlineData("a s a p and g l a s s")]
    [InlineData("a hot-item, a pass.it on, as-is")]
    [InlineData("as* a footnote, 5*4*3, ***")]
    [InlineData("pASS cLASSic")]
    [InlineData("what the heck, get off then")]
    [InlineData("s h")]
    [InlineData("\u0430\u0441\u0441 \u043F\u0440\u0438\u0432\u0435\u0442")]
    [InlineData("")]
    public void Innocent_words_that_contain_a_listed_one_are_left_alone(string said)
    {
        Assert.Empty(Filter.Find(said));
        Assert.Equal(said, Clean(said));
    }

    [Theory]
    [InlineData("BigDick says hi", "beep says hi")]
    [InlineData("xX_BigDick99_Xx says hi", "beep says hi")]
    [InlineData("big_ass_truck says hi", "beep says hi")]
    [InlineData("@FuckFaceMia hi", "@beep hi")]
    [InlineData("Dick69 joined", "beep joined")]
    [InlineData("BigD1ck joined", "beep joined")]
    [InlineData("MrsDickson joined", "MrsDickson joined")]
    [InlineData("Glass_Cannon and PassTheSalt joined", "Glass_Cannon and PassTheSalt joined")]
    [InlineData("PenIsland joined", "PenIsland joined")]
    public void Names_are_split_at_capitals_numbers_and_underscores(string said, string clean) => Assert.Equal(clean, Clean(said));

    [Fact]
    public void A_viewers_name_counts_wherever_it_is_said_even_in_small_letters()
    {
        Assert.Equal("bigdickmia says hi", Clean("bigdickmia says hi"));   // on its own it could be anything
        Assert.Equal("beep says hi", Filter.Replace("bigdickmia says hi", "beep", "BigDickMia", "bigdickmia"));
        Assert.Equal("bigdickmias says hi", Filter.Replace("bigdickmias says hi", "beep", "BigDickMia"));
        Assert.Equal("mia says beep", Filter.Replace("mia says shit", "beep", "Mia", null, " "));
    }

    [Theory]
    [InlineData("i f u c k u", "i beep u")]
    [InlineData("s h i t s", "beep s")]
    public void A_spelled_out_word_has_room_for_a_letter_around_it(string said, string clean) =>
        Assert.Equal(clean, new WordMatcher(["fuck", "shit"]).Replace(said, "beep"));

    [Fact]
    public void Writing_without_spaces_is_searched_anywhere_and_other_alphabets_as_whole_words()
    {
        Assert.Equal("\u304A\u524D\u306F beep \u3060", new WordMatcher(["\u99AC\u9E7F"]).Replace("\u304A\u524D\u306F \u99AC\u9E7F \u3060", "beep"));
        Assert.True(Filter.Has("\u304A\u524D\u306F\u99AC\u9E7F\u3060"));
        var russian = new WordMatcher(["\u0445\u0443\u0439"]);
        Assert.True(russian.Has("\u0425\u0423\u0419!"));
        Assert.False(russian.Has("\u043F\u043E\u0445\u0443\u0439\u0434\u0430"));
        // The tilde makes another letter: a year is not the other word.
        Assert.False(new WordMatcher(["ano"]).Has("a\u00F1o an\u0303o"));
        Assert.True(new WordMatcher(["a\u00F1o"]).Has("A\u00D1O"));
    }

    [Fact]
    public void An_empty_replacement_leaves_the_word_out_and_an_empty_list_catches_nothing()
    {
        Assert.Equal("oh that hurt", Filter.Replace("oh shit that hurt", ""));
        Assert.Equal("shit", new WordMatcher([" ", "*", ""]).Replace("shit", "beep"));
    }

    /// <summary>Timed on the clock, so it runs alone, after the tests that run side by side.</summary>
    [Collection(SpeedChecks.Name)]
    public class Speed
    {
        [Fact]
        public void A_full_list_on_the_longest_message_is_quick()
        {
            var filter = new WordMatcher(Enumerable.Range(0, 1000).Select(n => "*zq" + (char)('a' + n % 26) + (char)('a' + n / 26 % 26) + n + "*"));
            var text = string.Join(" ", Enumerable.Repeat("Some_Name99 l33t w0rds", 45));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.False(filter.Has(text));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"It took {watch.Elapsed.TotalMilliseconds:0} ms.");
        }
    }

    [Fact]
    public void The_starter_swear_words_leave_everyday_words_alone()
    {
        var filter = new WordMatcher(SpamPresets.Make("Swear words: strong").Words.Concat(SpamPresets.Make("Swear words: mild").Words));
        Assert.True(filter.Has("what the fuck"));
        Assert.True(filter.Has("shitty"));
        Assert.Empty(filter.Find("Scunthorpe shiitake Dickens Moby pitch switch twatter swank cocktail class scrap arsenal"));
    }
}
