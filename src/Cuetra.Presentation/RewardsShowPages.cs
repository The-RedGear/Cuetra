namespace Cuetra.Presentation;

/// <summary>Rewards > Scenes: create scenes, pick the one this show is on, and see the Twitch game. Stream modes have their own page.</summary>
public sealed class RewardsModesPage : PageViewModel, IPageMenu
{
    public RewardsModesPage(RewardsPage rewards)
    {
        Rewards = rewards;
        rewards.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RewardsPage.SceneChips)
                or nameof(RewardsPage.NewSceneText) or nameof(RewardsPage.Scene) or nameof(RewardsPage.HasScene)
                or nameof(RewardsPage.GameLine) or nameof(RewardsPage.GameHint) or nameof(RewardsPage.HeldLine)
                or nameof(RewardsPage.TwitchLine) or nameof(RewardsPage.TwitchConnected) or nameof(RewardsPage.Note) or nameof(RewardsPage.HasNote))
                Raise(e.PropertyName);
        };
    }

    public RewardsPage Rewards { get; }
    public override string Title => "Scenes";
    public override string? Subtitle => "Create scenes, then pick the one this show is on. The Twitch game is detected here. Stream modes are on Modes.";

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New scene...", () => Rewards.NewScene.Execute(null), Glyphs.Add),
        MenuEntry.Do("Sync with Twitch", () => Rewards.Sync.Execute(null), Glyphs.Twitch),
    };
}

/// <summary>Rewards > Tags: create tags, rename or remove them, and switch Auto, Off or On.</summary>
public sealed class RewardsTagsPage : PageViewModel, IPageMenu
{
    public RewardsTagsPage(RewardsPage rewards)
    {
        Rewards = rewards;
        rewards.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RewardsPage.TagRows) or nameof(RewardsPage.HasTags) or nameof(RewardsPage.NewTagText)
                or nameof(RewardsPage.Note) or nameof(RewardsPage.HasNote))
                Raise(e.PropertyName);
        };
    }

    public RewardsPage Rewards { get; }
    public override string Title => "Tags";
    public override string? Subtitle => "Create tags, rename or remove them, and switch Auto, Off, or On. Rewards pick these tags in the editor.";

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New tag...", () => Rewards.NewTag.Execute(null), Glyphs.Add),
    };
}
