using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Twitch;

/// <summary>
/// Spots chat pyramids, like Streamer.bot: one viewer types an emote once, then twice, up to a peak
/// of three or more, and back down to one. Finishing raises pyramid.success; someone else typing in
/// the middle of one (two or more wide) raises pyramid.broken, with the breaker as the viewer.
/// </summary>
public sealed class PyramidWatcher
{
    const int MinWidth = 3;
    Actor? _owner;
    string _word = "";
    int _last, _peak;
    bool _down;
    int _total, _totalBroken;

    /// <summary>Feeds one chat message. Returns an event when a pyramid finished or was broken.</summary>
    public ShowEvent? Feed(ChatMessage m)
    {
        var words = m.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var same = words.Length > 0 && words.All(w => w == words[0]);
        var n = same ? words.Length : 0;

        if (_owner is not null && string.Equals(_owner.UserId, m.Author.UserId, StringComparison.Ordinal) && same && words[0] == _word)
        {
            if (!_down && n == _last + 1) { _last = n; _peak = Math.Max(_peak, n); return null; }
            if (n == _last - 1 && _peak >= 2)
            {
                _down = true;
                _last = n;
                if (n > 1) return null;
                var done = _peak >= MinWidth ? Success(m) : null;
                Reset();
                return done;
            }
            Reset();
            if (n == 1) Start(m, words[0]);
            return null;
        }

        ShowEvent? broken = null;
        if (_owner is not null && _peak >= 2) broken = Broken(m);
        Reset();
        if (n == 1) Start(m, words[0]);
        return broken;
    }

    void Start(ChatMessage m, string word) { _owner = m.Author; _word = word; _last = 1; _peak = 1; _down = false; }

    void Reset() { _owner = null; _word = ""; _last = _peak = 0; _down = false; }

    ShowEvent Success(ChatMessage m)
    {
        _total++;
        return new ShowEvent
        {
            Source = TwitchChatConnection.PlatformName, Type = "pyramid.success", Actor = m.Author, Channel = m.Channel,
            Data = new Dictionary<string, object?> { ["totalPyramids"] = _total, ["pyramidWidth"] = _peak, ["pyramidEmote"] = _word },
        };
    }

    ShowEvent Broken(ChatMessage m)
    {
        _totalBroken++;
        return new ShowEvent
        {
            Source = TwitchChatConnection.PlatformName, Type = "pyramid.broken", Actor = m.Author, Channel = m.Channel,
            Data = new Dictionary<string, object?>
            {
                ["totalPyramidsBroken"] = _totalBroken, ["pyramidWidth"] = _peak, ["pyramidEmote"] = _word,
                ["pyramidOwnerId"] = _owner!.UserId, ["pyramidOwnerUsername"] = _owner.Login, ["pyramidOwnerDisplayName"] = _owner.DisplayName,
            },
        };
    }
}
