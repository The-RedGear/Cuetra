using System.Globalization;
using System.Net;
using System.Text.Json;
using Cuetra.Core.Ads;
using Cuetra.Core.Recipes;

namespace Cuetra.Twitch;

/// <summary>
/// Ads through Helix: Start Commercial, Get Ad Schedule and Snooze Next Ad.
/// https://dev.twitch.tv/docs/api/reference/#start-commercial (read 29 December 2026). Twitch gives
/// ad times as Unix seconds, and 0 for none.
/// </summary>
public sealed partial class TwitchApi
{
    /// <summary>Every fresh ad schedule Twitch gives, for Core's AdService. Set by the integration.</summary>
    public Action<AdSchedule>? AdScheduleRead { get; set; }

    /// <summary>Run ad break worked: the length Twitch runs and the seconds before the next may run.</summary>
    public Action<int, int>? AdStarted { get; set; }

    DateTimeOffset _adAllowedAt;

    /// <summary>The schedule in one Get Ad Schedule answer's data[0].</summary>
    internal static AdSchedule ReadSchedule(JsonElement s) => new(
        Time(Num(s, "next_ad_at")), Time(Num(s, "last_ad_at")), (int)Num(s, "duration"), (int)Num(s, "preroll_free_time"),
        (int)Num(s, "snooze_count"), Time(Num(s, "snooze_refresh_at")));

    static DateTimeOffset? Time(long unix) => unix > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix) : null;

    async Task<IReadOnlyDictionary<string, string>> AdsAsync(string kind, Dictionary<string, string> a, TwitchAccount me, string id, CancellationToken ct)
    {
        switch (kind)
        {
            case "twitch.ad":
            {
                var ad = First(await Send(HttpMethod.Post, "channels/commercial", new { broadcaster_id = me.UserId, length = int.Parse(a["length"], CultureInfo.InvariantCulture) }, ct).ConfigureAwait(false));
                var length = (int)Num(ad, "length");
                var retry = (int)Num(ad, "retry_after");
                _adAllowedAt = DateTimeOffset.UtcNow.AddSeconds(retry);
                AdStarted?.Invoke(length, retry);
                return new Dictionary<string, string> { ["adLength"] = Str(ad, "length"), ["adRetryAfter"] = Str(ad, "retry_after"), ["adMessage"] = Str(ad, "message") };
            }
            case "twitch.ad-snooze":
            {
                var snooze = First(await Send(HttpMethod.Post, $"channels/ads/schedule/snooze?broadcaster_id={id}", null, ct).ConfigureAwait(false));
                // Snooze answers only part of the schedule: read the rest, so the Ads page and triggers see it all.
                var schedule = await ScheduleAsync(id, ct).ConfigureAwait(false);
                var next = Time(Num(snooze, "next_ad_at")) ?? schedule.NextAdAt;
                var vars = new Dictionary<string, string>
                {
                    ["adSnoozes"] = Str(snooze, "snooze_count"), ["adSnoozeRefreshAt"] = AdService.Iso(Time(Num(snooze, "snooze_refresh_at"))),
                    ["nextAdAt"] = AdService.Iso(next),
                };
                AddCountdown(vars, next);
                return vars;
            }
            default:
            {
                var s = await ScheduleAsync(id, ct).ConfigureAwait(false);
                var vars = new Dictionary<string, string>
                {
                    ["nextAdAt"] = AdService.Iso(s.NextAdAt), ["lastAdAt"] = AdService.Iso(s.LastAdAt),
                    ["adDuration"] = s.NextAdLength.ToString(CultureInfo.InvariantCulture),
                    ["prerollFreeSeconds"] = s.PrerollFreeSeconds.ToString(CultureInfo.InvariantCulture),
                    ["prerollFreeText"] = s.PrerollFreeSeconds > 0 ? AdService.Clock(TimeSpan.FromSeconds(s.PrerollFreeSeconds)) : "",
                    ["adSnoozes"] = s.Snoozes.ToString(CultureInfo.InvariantCulture), ["adSnoozeRefreshAt"] = AdService.Iso(s.SnoozeRefreshAt),
                };
                AddCountdown(vars, s.NextAdAt);
                return vars;
            }
        }
    }

    static void AddCountdown(Dictionary<string, string> vars, DateTimeOffset? next)
    {
        var left = next is { } at ? at - DateTimeOffset.UtcNow : TimeSpan.Zero;
        vars["nextAdIn"] = left > TimeSpan.Zero ? ((long)Math.Ceiling(left.TotalSeconds)).ToString(CultureInfo.InvariantCulture) : "0";
        vars["nextAdInText"] = left > TimeSpan.Zero ? AdService.Clock(left) : "";
    }

    async Task<AdSchedule> ScheduleAsync(string id, CancellationToken ct)
    {
        var reply = First(await Send(HttpMethod.Get, $"channels/ads?broadcaster_id={id}", null, ct).ConfigureAwait(false));
        if (reply.ValueKind != JsonValueKind.Object) throw new StepException("Twitch sent no ad schedule. Try again in a minute.");
        var schedule = ReadSchedule(reply);
        AdScheduleRead?.Invoke(schedule);
        return schedule;
    }

    static string Sentence(string text) => text.Trim().TrimEnd('.') + ".";

    /// <summary>What Twitch's ad refusals mean, in a streamer's words. Null for other calls.</summary>
    string? AdsRefused(string path, HttpStatusCode status, string message)
    {
        if (path.StartsWith("channels/commercial", StringComparison.Ordinal))
        {
            if (status == HttpStatusCode.TooManyRequests)
            {
                var wait = _adAllowedAt - DateTimeOffset.UtcNow;
                return wait > TimeSpan.Zero
                    ? $"Twitch needs a break between ad breaks. You can run the next one in {AdService.Clock(wait)}."
                    : "Twitch needs a break between ad breaks, or another ad or snooze is still going through. Try again in a few minutes.";
            }
            if (status == HttpStatusCode.BadRequest)
                return $"Twitch did not start the ad: {Sentence(message)} Ads only run while you are live, on an affiliate or partner channel.";
        }
        if (path.StartsWith("channels/ads/schedule/snooze", StringComparison.Ordinal))
        {
            if (status == HttpStatusCode.TooManyRequests)
                return "Twitch did not snooze the ad: you have no snoozes left, or another ad or snooze is still going through. Get ad schedule says when you get another.";
            if (status == HttpStatusCode.BadRequest)
                return $"Twitch did not snooze the ad: {Sentence(message)} You need to be live with an ad scheduled.";
        }
        return null;
    }
}
