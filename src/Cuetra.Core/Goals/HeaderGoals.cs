using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Storage;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Goals;

/// <summary>
/// Before the Goals page, the Chat window's bar had its own two goals in Chat settings. Once, they become goals
/// with the same names, targets, amounts and progress, and the bar shows the one it showed before. The old
/// settings and Services/chat-header.json are left as they were.
/// </summary>
public static class HeaderGoals
{
    public const string SubGoalId = "sub-goal", DailyGoalId = "daily-goal";
    const string FileName = "chat-header.json";

    sealed record OldState { public int CombinedScore { get; init; } }

    public static void Move(ChatLook look, GoalService goals, TwitchSubCounter counter, string servicesDirectory, ActivityLog activity)
    {
        var settings = look.Settings;
        if (settings.Header.GoalId is not null || goals.Problem is not null) return;
        var old = settings.Header.Normalized();
        var usual = new ChatHeaderSettings();
        var combined = old.GoalMode == "advanced";
        OldState? state;
        try { state = AtomicFile.ReadJson<OldState>(Path.Combine(servicesDirectory, FileName)); }
        catch (JsonException ex)
        {
            activity.Error("goals", $"Services/{FileName} could not be read ({ex.Message}), so the daily goal starts at 0 on the Goals page. The file is left as it is.");
            state = null;
        }
        var score = Math.Max(0, state?.CombinedScore ?? 0);
        var tuned = old.CombinedGoal != usual.CombinedGoal || old.BitPoints != usual.BitPoints || old.Tier1Sub != usual.Tier1Sub || old.Tier2Sub != usual.Tier2Sub || old.Tier3Sub != usual.Tier3Sub
            || old.PrimeSub != usual.PrimeSub || old.DollarPoints != usual.DollarPoints || old.RewardPoints != usual.RewardPoints;
        try
        {
            var moved = new List<string>();
            if ((!combined || old.SimpleGoal != usual.SimpleGoal) && goals.Get(SubGoalId) is null)
                goals.Save(new GoalDefinition
                {
                    Id = SubGoalId, Name = "Sub goal", Type = GoalType.Subs, Target = old.SimpleGoal, FollowsSubCounter = true,
                    Parts = [new GoalPart { Kind = GoalKind.Subs, Platforms = ["twitch"] }],
                }, startAt: counter.State.Count);
            if (goals.Get(SubGoalId) is { } sub) moved.Add($"{sub.Name} ({sub.Display})");
            if ((combined || tuned || score > 0) && goals.Get(DailyGoalId) is null)
            {
                goals.Save(new GoalDefinition
                {
                    Id = DailyGoalId, Name = "Daily goal", Type = GoalType.Combined, Target = old.CombinedGoal,
                    Parts =
                    [
                        new GoalPart { Kind = GoalKind.Subs, Platforms = ["twitch"], Tier1 = old.Tier1Sub, Tier2 = old.Tier2Sub, Tier3 = old.Tier3Sub, Prime = old.PrimeSub },
                        new GoalPart { Kind = GoalKind.Bits, Weight = old.BitPoints * 100m, Per = 100, PowerUps = false },
                        new GoalPart { Kind = GoalKind.Tips, Weight = old.DollarPoints },   // points for each dollar, so dollars
                        new GoalPart { Kind = GoalKind.Rewards, Weight = old.RewardPoints },
                    ],
                }, startAt: score);
                // It only counted while it was the one on the bar.
                if (!combined) goals.Pause(DailyGoalId);
            }
            if (goals.Get(DailyGoalId) is { } daily) moved.Add($"{daily.Name} ({daily.Display})");
            settings.Header.GoalId = combined ? DailyGoalId : SubGoalId;
            look.Save(settings);
            activity.Info("goals", $"The Chat window's goal bar now shows a goal from the Goals page. Moved there: {string.Join(" and ", moved)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            activity.Error("goals", $"Could not move the Chat window's goal to the Goals page ({ex.Message}). Cuetra tries again at the next start.");
        }
    }
}
